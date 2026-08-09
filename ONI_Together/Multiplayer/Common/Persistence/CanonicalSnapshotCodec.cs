using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public sealed class CanonicalSnapshotCodec
    {
        private const uint Magic = 0x504e5343;
        private const int MaximumIdentityBytes = 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly int _schemaVersion;
        private readonly int _maximumSnapshotBytes;
        private readonly int _maximumSectionBytes;

        public CanonicalSnapshotCodec(
            int schemaVersion,
            int maximumSnapshotBytes,
            int maximumSectionBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumSnapshotBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumSnapshotBytes));
            if (maximumSectionBytes <= 0 || maximumSectionBytes >= maximumSnapshotBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumSectionBytes));
            _schemaVersion = schemaVersion;
            _maximumSnapshotBytes = maximumSnapshotBytes;
            _maximumSectionBytes = maximumSectionBytes;
        }

        public ImmutablePayload Encode(CanonicalSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(Magic);
            writer.Write(ProtocolCompatibility.Current);
            writer.Write(_schemaVersion);
            WriteManifestIdentity(writer, snapshot.Manifest);
            WriteSection(writer, snapshot.NativeSaveArtifact);
            CanonicalDeterministicSnapshotState state = snapshot.DeterministicState;
            WriteSection(writer, state.SchedulerState);
            WriteSection(writer, state.RandomState);
            WriteSection(writer, state.EntityAllocatorState);
            WriteSection(writer, state.LifecycleState);
            WriteNativeSimulationState(writer, state.NativeSimulationState);
            WriteSection(writer, state.SemanticSeals);
            WriteSection(writer, state.PendingCommands);
            writer.Flush();
            if (stream.Length > _maximumSnapshotBytes)
                throw new ArgumentException("Canonical snapshot exceeds its configured limit.");
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out CanonicalSnapshot snapshot,
            out string failure)
        {
            snapshot = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > _maximumSnapshotBytes)
                    throw new InvalidDataException("Canonical snapshot is absent or oversized.");
                using var stream = new MemoryStream(canonicalBytes.ToArray(), false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadUInt32() != Magic)
                    throw new InvalidDataException("Canonical snapshot magic does not match.");
                if (reader.ReadInt32() != ProtocolCompatibility.Current)
                    throw new InvalidDataException("Canonical snapshot protocol is unsupported.");
                if (reader.ReadInt32() != _schemaVersion)
                    throw new InvalidDataException("Canonical snapshot schema is unsupported.");
                SnapshotManifestIdentity identity = ReadManifestIdentity(reader);
                ImmutablePayload nativeSave = ReadSection(reader);
                var state = new CanonicalDeterministicSnapshotState(
                    ReadSection(reader), ReadSection(reader), ReadSection(reader),
                    ReadSection(reader), ReadNativeSimulationState(reader),
                    ReadSection(reader), ReadSection(reader));
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Canonical snapshot has trailing bytes.");
                var request = new CanonicalSnapshotCaptureRequest(
                    identity.SnapshotId, identity.GameBuildId, identity.Anchor,
                    identity.ProposalFingerprint, identity.RegistryFingerprint);
                snapshot = CanonicalSnapshot.Create(
                    request, new CanonicalSnapshotCaptureSections(nativeSave, state));
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                failure = exception.Message;
                return false;
            }
        }

        private static void WriteManifestIdentity(
            BinaryWriter writer,
            CanonicalSnapshotManifest manifest)
        {
            WriteString(writer, manifest.SnapshotId);
            WriteString(writer, manifest.GameBuildId);
            CommandPrefixAnchor anchor = manifest.PrefixAnchor;
            writer.Write(anchor.CanonicalGeneration.Value);
            writer.Write(anchor.CutTick);
            writer.Write(anchor.CutSequence);
            writer.Write(anchor.MarkerOrdinal);
            WriteCommitment(writer, anchor.PrefixCommitment);
            writer.Write(manifest.ProposalRegistryFingerprint.Digest.ToArray());
            writer.Write(manifest.RegistryFingerprint.Digest.ToArray());
        }

        private static SnapshotManifestIdentity ReadManifestIdentity(BinaryReader reader)
        {
            string snapshotId = ReadString(reader);
            string gameBuildId = ReadString(reader);
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long cutTick = reader.ReadInt64();
            long cutSequence = reader.ReadInt64();
            long markerOrdinal = reader.ReadInt64();
            JournalPrefixCommitment commitment = ReadCommitment(reader);
            var anchor = new CommandPrefixAnchor(
                generation, cutTick, cutSequence, markerOrdinal, commitment);
            var proposal = new ProposalRegistryFingerprint(
                new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length)));
            var registry = new SyncRegistryFingerprint(
                new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length)));
            return new SnapshotManifestIdentity(
                snapshotId, gameBuildId, anchor, proposal, registry);
        }

        private static void WriteCommitment(
            BinaryWriter writer,
            JournalPrefixCommitment commitment)
        {
            writer.Write(commitment.CanonicalGeneration.Value);
            writer.Write(commitment.FrameOrdinal);
            writer.Write(commitment.LastPublishedCommandSequence);
            writer.Write(commitment.PrefixDigest.ToArray());
        }

        private static JournalPrefixCommitment ReadCommitment(BinaryReader reader)
            => new JournalPrefixCommitment(
                new CanonicalEpochGeneration(reader.ReadInt64()), reader.ReadInt64(), reader.ReadInt64(),
                new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length)));

        private void WriteSection(BinaryWriter writer, ImmutablePayload payload)
        {
            if (payload == null || payload.Length == 0
                || payload.Length > _maximumSectionBytes)
                throw new ArgumentException("Canonical snapshot section is absent or oversized.");
            byte[] bytes = payload.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private void WriteNativeSimulationState(
            BinaryWriter writer,
            NativeSimulationState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            writer.Write(state.SchemaVersion);
            WriteSection(writer, state.Payload);
        }

        private NativeSimulationState ReadNativeSimulationState(BinaryReader reader)
            => new NativeSimulationState(reader.ReadInt32(), ReadSection(reader));

        private ImmutablePayload ReadSection(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > _maximumSectionBytes)
                throw new InvalidDataException("Canonical snapshot section length is invalid.");
            return new ImmutablePayload(ReadExact(reader, length));
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length == 0 || bytes.Length > MaximumIdentityBytes)
                throw new ArgumentException("Canonical snapshot identity is absent or oversized.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > MaximumIdentityBytes)
                throw new InvalidDataException("Canonical snapshot identity length is invalid.");
            return Utf8.GetString(ReadExact(reader, length));
        }

        private static byte[] ReadExact(BinaryReader reader, int length)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > remaining)
                throw new InvalidDataException("Canonical snapshot field is truncated.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Canonical snapshot field is truncated.");
            return bytes;
        }

        private sealed class SnapshotManifestIdentity
        {
            internal string SnapshotId { get; }
            internal string GameBuildId { get; }
            internal CommandPrefixAnchor Anchor { get; }
            internal ProposalRegistryFingerprint ProposalFingerprint { get; }
            internal SyncRegistryFingerprint RegistryFingerprint { get; }

            internal SnapshotManifestIdentity(
                string snapshotId,
                string gameBuildId,
                CommandPrefixAnchor anchor,
                ProposalRegistryFingerprint proposalFingerprint,
                SyncRegistryFingerprint registryFingerprint)
            {
                SnapshotId = snapshotId;
                GameBuildId = gameBuildId;
                Anchor = anchor;
                ProposalFingerprint = proposalFingerprint;
                RegistryFingerprint = registryFingerprint;
            }
        }
    }
}
