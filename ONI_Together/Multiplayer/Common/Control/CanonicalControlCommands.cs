using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Common.Control
{
    public static class ControlCommandContracts
    {
        public static RegistryId CutRegistrationId { get; }
            = new RegistryId("control.cut.execute.v1");
        public static RegistryId RestoreRegistrationId { get; }
            = new RegistryId("control.restore.execute.v1");
        public static CommandKind CutKind => CommandKind.ControlCut;
        public static CommandKind RestoreKind => CommandKind.ControlRestore;
        public const string CutHandlerId = "control.cut.execute.v1";
        public const string RestoreHandlerId = "control.restore.execute.v1";
        public const string CutExecutionSchemaId = "control.cut.payload.v1/global/v1";
        public const string RestoreExecutionSchemaId = "control.restore.payload.v1/global/v1";

        public static RegistryId JoinPointRegistrationId { get; }
            = new RegistryId("control.joinpoint.execute.v1");
        public static CommandKind JoinPointKind => CommandKind.ControlJoinPoint;
        public const string JoinPointHandlerId = "control.joinpoint.execute.v1";
        public const string JoinPointExecutionSchemaId
            = "control.joinpoint.payload.v1/global/v1";
    }

    public sealed class CanonicalCutIdentity : IEquatable<CanonicalCutIdentity>
    {
        public string SnapshotId { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long CutTick { get; }
        public long CutSequence { get; }
        public long MarkerFrameOrdinal { get; }
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }

        public CanonicalCutIdentity(
            string snapshotId,
            CanonicalEpochGeneration canonicalGeneration,
            long cutTick,
            long cutSequence,
            long markerFrameOrdinal,
            int protocolVersion,
            string gameBuildId)
        {
            SnapshotId = CanonicalControlCodec.RequireString(snapshotId, nameof(snapshotId));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (cutTick < 0) throw new ArgumentOutOfRangeException(nameof(cutTick));
            if (cutSequence <= 0) throw new ArgumentOutOfRangeException(nameof(cutSequence));
            if (markerFrameOrdinal <= 0) throw new ArgumentOutOfRangeException(nameof(markerFrameOrdinal));
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            CanonicalGeneration = canonicalGeneration;
            CutTick = cutTick;
            CutSequence = cutSequence;
            MarkerFrameOrdinal = markerFrameOrdinal;
            ProtocolVersion = protocolVersion;
            GameBuildId = CanonicalControlCodec.RequireString(gameBuildId, nameof(gameBuildId));
        }

        public bool Equals(CanonicalCutIdentity other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && CutTick == other.CutTick
                && CutSequence == other.CutSequence
                && MarkerFrameOrdinal == other.MarkerFrameOrdinal
                && ProtocolVersion == other.ProtocolVersion
                && string.Equals(SnapshotId, other.SnapshotId, StringComparison.Ordinal)
                && string.Equals(GameBuildId, other.GameBuildId, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as CanonicalCutIdentity);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(SnapshotId);
                hash = hash * 397 ^ CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ CutTick.GetHashCode();
                hash = hash * 397 ^ CutSequence.GetHashCode();
                hash = hash * 397 ^ MarkerFrameOrdinal.GetHashCode();
                hash = hash * 397 ^ ProtocolVersion;
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(GameBuildId);
            }
        }
    }

    public sealed class CanonicalCutPayload : ICommandPayload
    {
        public CanonicalCutIdentity Cut { get; }
        public CanonicalCutPayload(CanonicalCutIdentity cut)
            => Cut = cut ?? throw new ArgumentNullException(nameof(cut));
    }

    public sealed class CanonicalRestorePayload : ICommandPayload
    {
        public CanonicalCutIdentity Cut { get; }
        public JournalPrefixCommitment CutJournalCommitment { get; }

        public CanonicalRestorePayload(
            CanonicalCutIdentity cut,
            JournalPrefixCommitment cutJournalCommitment)
        {
            Cut = cut ?? throw new ArgumentNullException(nameof(cut));
            CutJournalCommitment = cutJournalCommitment
                ?? throw new ArgumentNullException(nameof(cutJournalCommitment));
            if (cutJournalCommitment.CanonicalGeneration != cut.CanonicalGeneration
                || cutJournalCommitment.FrameOrdinal < cut.MarkerFrameOrdinal
                || cutJournalCommitment.LastPublishedCommandSequence < cut.CutSequence)
                throw new ArgumentException(
                    "Restore must bind the exact journal lineage covering CUT.",
                    nameof(cutJournalCommitment));
        }
    }

    /// <summary>
    /// The one canonical instant every peer round-trips a save at.
    /// </summary>
    /// <remarks>
    /// The digest is not decoration. It is what makes "every peer loaded the
    /// same bytes" checkable rather than assumed: a peer that resolves the
    /// named snapshot generation to different content refuses the reload and
    /// terminates itself, which is the failure the whole mechanism exists to
    /// prevent.
    /// </remarks>
    public sealed class CanonicalJoinPointIdentity
        : IEquatable<CanonicalJoinPointIdentity>
    {
        public string ArtifactId { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long JoinPointTick { get; }
        public long JoinPointSequence { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public ImmutableDigest ArtifactDigest { get; }
        public int ProtocolVersion { get; }
        public string GameBuildId { get; }

        public CanonicalJoinPointIdentity(
            string artifactId,
            CanonicalEpochGeneration canonicalGeneration,
            long joinPointTick,
            long joinPointSequence,
            SnapshotGeneration snapshotGeneration,
            ImmutableDigest artifactDigest,
            int protocolVersion,
            string gameBuildId)
        {
            ArtifactId = CanonicalControlCodec.RequireString(
                artifactId, nameof(artifactId));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (joinPointTick <= 0)
                throw new ArgumentOutOfRangeException(nameof(joinPointTick));
            if (joinPointSequence <= 0)
                throw new ArgumentOutOfRangeException(nameof(joinPointSequence));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (protocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            CanonicalGeneration = canonicalGeneration;
            JoinPointTick = joinPointTick;
            JoinPointSequence = joinPointSequence;
            SnapshotGeneration = snapshotGeneration;
            ArtifactDigest = artifactDigest
                ?? throw new ArgumentNullException(nameof(artifactDigest));
            ProtocolVersion = protocolVersion;
            GameBuildId = CanonicalControlCodec.RequireString(
                gameBuildId, nameof(gameBuildId));
        }

        public bool Equals(CanonicalJoinPointIdentity other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && JoinPointTick == other.JoinPointTick
                && JoinPointSequence == other.JoinPointSequence
                && SnapshotGeneration == other.SnapshotGeneration
                && ArtifactDigest.Equals(other.ArtifactDigest)
                && ProtocolVersion == other.ProtocolVersion
                && string.Equals(ArtifactId, other.ArtifactId, StringComparison.Ordinal)
                && string.Equals(GameBuildId, other.GameBuildId, StringComparison.Ordinal);
        public override bool Equals(object obj)
            => Equals(obj as CanonicalJoinPointIdentity);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(ArtifactId);
                hash = hash * 397 ^ CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ JoinPointTick.GetHashCode();
                hash = hash * 397 ^ JoinPointSequence.GetHashCode();
                hash = hash * 397 ^ SnapshotGeneration.GetHashCode();
                hash = hash * 397 ^ ArtifactDigest.GetHashCode();
                hash = hash * 397 ^ ProtocolVersion;
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(GameBuildId);
            }
        }
    }

    public sealed class CanonicalJoinPointPayload : ICommandPayload
    {
        public CanonicalJoinPointIdentity JoinPoint { get; }
        public CanonicalJoinPointPayload(CanonicalJoinPointIdentity joinPoint)
            => JoinPoint = joinPoint
                ?? throw new ArgumentNullException(nameof(joinPoint));
    }

    public sealed class CanonicalCutPayloadCodec : ICommandPayloadCodec<CanonicalCutPayload>
    {
        public int SchemaVersion => 1;
        public int MaximumPayloadBytes => 4096;

        public ImmutablePayload Encode(CanonicalCutPayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            return CanonicalControlCodec.Encode(
                CanonicalControlCodec.CutMagic, SchemaVersion,
                writer => CanonicalControlCodec.WriteCut(writer, payload.Cut),
                MaximumPayloadBytes);
        }

        public bool TryDecode(
            ImmutablePayload encoded,
            out CanonicalCutPayload payload,
            out string error)
        {
            payload = null;
            return CanonicalControlCodec.TryDecode(
                encoded, CanonicalControlCodec.CutMagic, SchemaVersion,
                reader => new CanonicalCutPayload(CanonicalControlCodec.ReadCut(reader)),
                MaximumPayloadBytes, out payload, out error);
        }
    }

    public sealed class CanonicalRestorePayloadCodec
        : ICommandPayloadCodec<CanonicalRestorePayload>
    {
        public int SchemaVersion => 1;
        public int MaximumPayloadBytes => 4096;

        public ImmutablePayload Encode(CanonicalRestorePayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            return CanonicalControlCodec.Encode(
                CanonicalControlCodec.RestoreMagic, SchemaVersion,
                writer =>
                {
                    CanonicalControlCodec.WriteCut(writer, payload.Cut);
                    CanonicalControlCodec.WriteCommitment(
                        writer, payload.CutJournalCommitment);
                },
                MaximumPayloadBytes);
        }

        public bool TryDecode(
            ImmutablePayload encoded,
            out CanonicalRestorePayload payload,
            out string error)
        {
            payload = null;
            return CanonicalControlCodec.TryDecode(
                encoded, CanonicalControlCodec.RestoreMagic, SchemaVersion,
                reader => new CanonicalRestorePayload(
                    CanonicalControlCodec.ReadCut(reader),
                    CanonicalControlCodec.ReadCommitment(reader)),
                MaximumPayloadBytes, out payload, out error);
        }
    }

    public sealed class CanonicalJoinPointPayloadCodec
        : ICommandPayloadCodec<CanonicalJoinPointPayload>
    {
        public int SchemaVersion => 1;
        public int MaximumPayloadBytes => 4096;

        public ImmutablePayload Encode(CanonicalJoinPointPayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            return CanonicalControlCodec.Encode(
                CanonicalControlCodec.JoinPointMagic, SchemaVersion,
                writer => CanonicalControlCodec.WriteJoinPoint(
                    writer, payload.JoinPoint),
                MaximumPayloadBytes);
        }

        public bool TryDecode(
            ImmutablePayload encoded,
            out CanonicalJoinPointPayload payload,
            out string error)
        {
            payload = null;
            return CanonicalControlCodec.TryDecode(
                encoded, CanonicalControlCodec.JoinPointMagic, SchemaVersion,
                reader => new CanonicalJoinPointPayload(
                    CanonicalControlCodec.ReadJoinPoint(reader)),
                MaximumPayloadBytes, out payload, out error);
        }
    }

    internal static class CanonicalControlCodec
    {
        internal const uint CutMagic = 0x54554343;
        internal const uint RestoreMagic = 0x54535243;
        internal const uint JoinPointMagic = 0x54504A43;
        internal const int MaximumStringBytes = 1024;
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static ImmutablePayload Encode(
            uint magic,
            int schemaVersion,
            Action<BinaryWriter> write,
            int maximumBytes)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(magic);
            writer.Write(ProtocolCompatibility.Current);
            writer.Write(schemaVersion);
            write(writer);
            writer.Flush();
            if (stream.Length > maximumBytes)
                throw new ArgumentException("Canonical control payload exceeds its limit.");
            return new ImmutablePayload(stream.ToArray());
        }

        internal static bool TryDecode<T>(
            ImmutablePayload encoded,
            uint magic,
            int schemaVersion,
            Func<BinaryReader, T> read,
            int maximumBytes,
            out T value,
            out string error)
            where T : class
        {
            value = null;
            error = string.Empty;
            try
            {
                if (encoded == null || encoded.Length == 0
                    || encoded.Length > maximumBytes)
                    throw new InvalidDataException(
                        "Canonical control payload is absent or oversized.");
                using var stream = new MemoryStream(encoded.ToArray(), false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadUInt32() != magic)
                    throw new InvalidDataException("Canonical control payload magic does not match.");
                if (reader.ReadInt32() != ProtocolCompatibility.Current)
                    throw new InvalidDataException("Canonical control payload protocol is unsupported.");
                if (reader.ReadInt32() != schemaVersion)
                    throw new InvalidDataException("Canonical control payload schema is unsupported.");
                value = read(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Canonical control payload has trailing bytes.");
                return true;
            }
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                error = exception.Message;
                return false;
            }
        }

        internal static void WriteCut(BinaryWriter writer, CanonicalCutIdentity cut)
        {
            WriteString(writer, cut.SnapshotId);
            writer.Write(cut.CanonicalGeneration.Value);
            writer.Write(cut.CutTick);
            writer.Write(cut.CutSequence);
            writer.Write(cut.MarkerFrameOrdinal);
            writer.Write(cut.ProtocolVersion);
            WriteString(writer, cut.GameBuildId);
        }

        internal static CanonicalCutIdentity ReadCut(BinaryReader reader)
            => new CanonicalCutIdentity(
                ReadString(reader), new CanonicalEpochGeneration(reader.ReadInt64()), reader.ReadInt64(),
                reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt32(),
                ReadString(reader));

        internal static void WriteJoinPoint(
            BinaryWriter writer,
            CanonicalJoinPointIdentity joinPoint)
        {
            WriteString(writer, joinPoint.ArtifactId);
            writer.Write(joinPoint.CanonicalGeneration.Value);
            writer.Write(joinPoint.JoinPointTick);
            writer.Write(joinPoint.JoinPointSequence);
            writer.Write(joinPoint.SnapshotGeneration.Value);
            writer.Write(joinPoint.ArtifactDigest.ToArray());
            writer.Write(joinPoint.ProtocolVersion);
            WriteString(writer, joinPoint.GameBuildId);
        }

        internal static CanonicalJoinPointIdentity ReadJoinPoint(BinaryReader reader)
            => new CanonicalJoinPointIdentity(
                ReadString(reader),
                new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(),
                reader.ReadInt64(),
                new SnapshotGeneration(reader.ReadInt64()),
                new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length)),
                reader.ReadInt32(),
                ReadString(reader));

        internal static void WriteCommitment(
            BinaryWriter writer,
            JournalPrefixCommitment commitment)
        {
            writer.Write(commitment.CanonicalGeneration.Value);
            writer.Write(commitment.FrameOrdinal);
            writer.Write(commitment.LastPublishedCommandSequence);
            writer.Write(commitment.PrefixDigest.ToArray());
        }

        internal static JournalPrefixCommitment ReadCommitment(BinaryReader reader)
            => new JournalPrefixCommitment(
                new CanonicalEpochGeneration(reader.ReadInt64()), reader.ReadInt64(), reader.ReadInt64(),
                new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length)));

        internal static string RequireString(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("A canonical control identity is required.", parameterName);
            if (Utf8.GetByteCount(value) > MaximumStringBytes)
                throw new ArgumentOutOfRangeException(parameterName);
            return value;
        }

        internal static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Utf8.GetBytes(RequireString(value, nameof(value)));
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        internal static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            return RequireString(Utf8.GetString(ReadExact(reader, length)), "wireValue");
        }

        internal static byte[] ReadExact(BinaryReader reader, int length)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > MaximumStringBytes || length > remaining)
                throw new InvalidDataException("Canonical control field length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("Canonical control field is truncated.");
            return bytes;
        }
    }
}
