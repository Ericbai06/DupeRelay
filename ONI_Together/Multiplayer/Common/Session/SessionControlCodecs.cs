using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class ClientHelloCodec
    {
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ClientHelloCodec(int schemaVersion, int maximumMessageBytes)
        {
            SessionControlWire.ValidateBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ClientHello hello)
        {
            if (hello == null) throw new ArgumentNullException(nameof(hello));
            return SessionControlWire.Encode(
                SessionControlDiscriminant.Hello,
                SchemaVersion,
                MaximumMessageBytes,
                writer => SessionControlWire.WriteHello(writer, hello));
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ClientHello hello,
            out string failure)
            => SessionControlWire.TryDecode(
                canonicalBytes,
                SessionControlDiscriminant.Hello,
                SchemaVersion,
                MaximumMessageBytes,
                SessionControlWire.ReadHello,
                out hello,
                out failure);
    }

    public sealed class ClientAdmissionCodec
    {
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ClientAdmissionCodec(int schemaVersion, int maximumMessageBytes)
        {
            SessionControlWire.ValidateBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ClientAdmission admission)
        {
            if (admission == null) throw new ArgumentNullException(nameof(admission));
            return SessionControlWire.Encode(
                SessionControlDiscriminant.Admission,
                SchemaVersion,
                MaximumMessageBytes,
                writer => SessionControlWire.WriteAdmission(writer, admission));
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ClientAdmission admission,
            out string failure)
            => SessionControlWire.TryDecode(
                canonicalBytes,
                SessionControlDiscriminant.Admission,
                SchemaVersion,
                MaximumMessageBytes,
                SessionControlWire.ReadAdmission,
                out admission,
                out failure);
    }

    public sealed class ClientAdmissionRefusalCodec
    {
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ClientAdmissionRefusalCodec(int schemaVersion, int maximumMessageBytes)
        {
            SessionControlWire.ValidateBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ClientAdmissionRefusal refusal)
        {
            if (refusal == null) throw new ArgumentNullException(nameof(refusal));
            return SessionControlWire.Encode(
                SessionControlDiscriminant.Refusal,
                SchemaVersion,
                MaximumMessageBytes,
                writer => SessionControlWire.WriteRefusal(writer, refusal));
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ClientAdmissionRefusal refusal,
            out string failure)
            => SessionControlWire.TryDecode(
                canonicalBytes,
                SessionControlDiscriminant.Refusal,
                SchemaVersion,
                MaximumMessageBytes,
                SessionControlWire.ReadRefusal,
                out refusal,
                out failure);
    }

    public sealed class ClientProgressReportCodec
    {
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ClientProgressReportCodec(int schemaVersion, int maximumMessageBytes)
        {
            SessionControlWire.ValidateBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ClientProgressReport progress)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            return SessionControlWire.Encode(
                SessionControlDiscriminant.Progress,
                SchemaVersion,
                MaximumMessageBytes,
                writer => SessionControlWire.WriteProgress(writer, progress));
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ClientProgressReport progress,
            out string failure)
            => SessionControlWire.TryDecode(
                canonicalBytes,
                SessionControlDiscriminant.Progress,
                SchemaVersion,
                MaximumMessageBytes,
                SessionControlWire.ReadProgress,
                out progress,
                out failure);
    }

    public sealed class AuthorityProposalRefusalCodec
    {
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public AuthorityProposalRefusalCodec(
            int schemaVersion, int maximumMessageBytes)
        {
            SessionControlWire.ValidateBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(AuthorityProposalRefusal refusal)
        {
            if (refusal == null) throw new ArgumentNullException(nameof(refusal));
            return SessionControlWire.Encode(
                SessionControlDiscriminant.ProposalRefusal,
                SchemaVersion,
                MaximumMessageBytes,
                writer => SessionControlWire.WriteProposalRefusal(writer, refusal));
        }

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out AuthorityProposalRefusal refusal,
            out string failure)
            => SessionControlWire.TryDecode(
                canonicalBytes,
                SessionControlDiscriminant.ProposalRefusal,
                SchemaVersion,
                MaximumMessageBytes,
                SessionControlWire.ReadProposalRefusal,
                out refusal,
                out failure);
    }

    internal static class SessionControlWire
    {
        private const uint WireSignature = 0x53503331;
        private const byte FieldAbsent = 0;
        private const byte FieldPresent = 1;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static void ValidateBounds(int schemaVersion, int maximumMessageBytes)
        {
            if (schemaVersion != SessionControlProtocol.CurrentSchemaVersion)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumMessageBytes <= 0
                || maximumMessageBytes > SessionControlValues.MaximumControlBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumMessageBytes));
        }

        internal static ImmutablePayload Encode(
            SessionControlDiscriminant discriminant,
            int schemaVersion,
            int maximumMessageBytes,
            Action<BinaryWriter> writeBody)
        {
            if (!Enum.IsDefined(typeof(SessionControlDiscriminant), discriminant))
                throw new ArgumentOutOfRangeException(nameof(discriminant));
            if (writeBody == null) throw new ArgumentNullException(nameof(writeBody));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(WireSignature);
            writer.Write(ProtocolCompatibility.Current);
            writer.Write(schemaVersion);
            writer.Write((int)discriminant);
            writeBody(writer);
            writer.Flush();
            if (stream.Length > maximumMessageBytes)
                throw new ArgumentException("session control message exceeds its limit.");
            return new ImmutablePayload(stream.ToArray());
        }

        internal static bool TryDecode<TMessage>(
            ImmutablePayload canonicalBytes,
            SessionControlDiscriminant expectedDiscriminant,
            int schemaVersion,
            int maximumMessageBytes,
            Func<BinaryReader, TMessage> readBody,
            out TMessage message,
            out string failure)
            where TMessage : class
        {
            message = null;
            failure = string.Empty;
            try
            {
                if (canonicalBytes == null || canonicalBytes.Length == 0
                    || canonicalBytes.Length > maximumMessageBytes)
                    throw new InvalidDataException(
                        "session control message is absent or oversized.");
                using var stream = new MemoryStream(canonicalBytes.ToArray(), false);
                using var reader = new BinaryReader(stream, Utf8, true);
                if (reader.ReadUInt32() != WireSignature)
                    throw new InvalidDataException(
                        "session control wire signature does not match.");
                if (reader.ReadInt32() != ProtocolCompatibility.Current)
                    throw new InvalidDataException("session control protocol is unsupported.");
                if (reader.ReadInt32() != schemaVersion)
                    throw new InvalidDataException("session control schema is unsupported.");
                if (reader.ReadInt32() != (int)expectedDiscriminant)
                    throw new InvalidDataException("session control discriminant is unsupported.");
                message = readBody(reader);
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("session control message has trailing bytes.");
                return true;
            }
            // InvalidDataException derives from SystemException, not from
            // IOException, so every rejection thrown above used to escape this
            // method instead of reporting failure. SessionControlIngress probes
            // the codecs in order, so a client decoding an admission threw out
            // of the very first hello probe and tore its transport down.
            catch (Exception exception) when (
                exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException)
            {
                failure = exception.Message;
                return false;
            }
        }

        internal static void WriteHello(BinaryWriter writer, ClientHello hello)
        {
            writer.Write(hello.ProtocolVersion);
            WriteString(writer, hello.GameBuildId);
            WriteFingerprint(writer, hello.ProposalRegistryFingerprint);
            WriteFingerprint(writer, hello.ExecutionRegistryFingerprint);
            WritePayload(writer, hello.FrozenManifest.Bytes, FrozenManifest.MaximumBytes);
            writer.Write(hello.LobbyPassword.Digest.ToArray());
        }

        internal static ClientHello ReadHello(BinaryReader reader)
        {
            int protocolVersion = reader.ReadInt32();
            string gameBuildId = ReadString(reader);
            ProposalRegistryFingerprint proposalFingerprint = ReadProposalFingerprint(reader);
            SyncRegistryFingerprint executionFingerprint = ReadExecutionFingerprint(reader);
            var frozenManifest = new FrozenManifest(
                ReadPayload(reader, FrozenManifest.MaximumBytes));
            // Fixed width and unconditional: ReadDigest throws on a hello that
            // stops here, so "no password field" is a decode failure and never
            // reaches admission as an empty password or as a skipped check.
            LobbyPasswordProof lobbyPassword =
                LobbyPasswordProof.FromDigest(ReadDigest(reader));
            return new ClientHello(
                protocolVersion,
                gameBuildId,
                proposalFingerprint,
                executionFingerprint,
                frozenManifest,
                lobbyPassword);
        }

        internal static void WriteAdmission(BinaryWriter writer, ClientAdmission admission)
        {
            WriteRestoreDescriptor(writer, admission.RestoreDescriptor);
            WriteString(writer, admission.Peer.Value);
            writer.Write(admission.CanonicalGeneration.Value);
            writer.Write(admission.LeaseRevision.Value);
            WriteLeaseBinding(writer, admission.LeaseBinding);
            WriteReadyBinding(writer, admission.ReadyBinding);
            WriteString(writer, admission.WorldFenceId);
            WriteSnapshotTransfer(writer, admission.SnapshotTransfer);
            WriteReceipt(writer, admission.InitialReceipt);
            WriteCommitment(writer, admission.InitialPrefix);
            WriteCommitment(writer, admission.TailReplayTarget);
            WriteCapacities(writer, admission.Capacities);
            WritePayload(writer, admission.ReadyToken.OpaqueBytes, ReadyCommitToken.MaximumOpaqueBytes);
        }

        internal static ClientAdmission ReadAdmission(BinaryReader reader)
        {
            ClientRestoreDescriptor descriptor = ReadRestoreDescriptor(
                reader);
            var peer = new LogicalPeerId(ReadString(reader));
            var canonicalGeneration = new CanonicalEpochGeneration(reader.ReadInt64());
            var leaseRevision = new PeerLeaseRevision(reader.ReadInt64());
            LeaseBinding binding = ReadLeaseBinding(reader);
            ReadyHandoffBinding readyBinding = ReadReadyBinding(reader);
            string worldFenceId = ReadString(reader);
            SnapshotTransferIdentity transfer = ReadSnapshotTransfer(reader);
            AppliedSimulationReceipt receipt = ReadReceipt(reader);
            JournalPrefixCommitment prefix = ReadCommitment(reader);
            JournalPrefixCommitment tailReplayTarget = ReadCommitment(reader);
            SessionCapacities capacities = ReadCapacities(reader);
            var readyToken = new ReadyCommitToken(
                ReadPayload(reader, ReadyCommitToken.MaximumOpaqueBytes));
            return new ClientAdmission(
                descriptor.Mode,
                descriptor,
                peer,
                canonicalGeneration,
                leaseRevision,
                binding,
                readyBinding,
                worldFenceId,
                transfer,
                receipt,
                prefix,
                tailReplayTarget,
                capacities,
                readyToken);
        }

        private static void WriteRestoreDescriptor(
            BinaryWriter writer,
            ClientRestoreDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            descriptor.Validate();
            writer.Write((int)descriptor.Mode);
            writer.Write((int)descriptor.SourceKind);
            writer.Write((int)descriptor.ExecutionKind);
            WriteCheckpointIdentity(writer, descriptor.ExpectedCheckpointIdentity);
            WriteCommitment(writer, descriptor.TailReplayTarget);
        }

        private static ClientRestoreDescriptor ReadRestoreDescriptor(
            BinaryReader reader)
        {
            var mode = (AdmissionMode)reader.ReadInt32();
            var sourceKind = (ClientRestoreSourceKind)reader.ReadInt32();
            var executionKind = (ClientRestoreExecutionKind)reader.ReadInt32();
            ClientAppliedCheckpointIdentity expectedIdentity = ReadCheckpointIdentity(reader);
            JournalPrefixCommitment descriptorTail = ReadCommitment(reader);
            return new ClientRestoreDescriptor(
                mode, sourceKind, executionKind, expectedIdentity, descriptorTail);
        }

        private static void WriteCheckpointIdentity(
            BinaryWriter writer,
            ClientAppliedCheckpointIdentity identity)
        {
            if (identity == null) throw new ArgumentNullException(nameof(identity));
            WriteString(writer, identity.Peer.Value);
            writer.Write(identity.CanonicalGeneration.Value);
            WriteString(writer, identity.SnapshotId);
            WriteFingerprint(writer, identity.ProposalRegistryFingerprint);
            WriteFingerprint(writer, identity.RegistryFingerprint);
            WriteCommitment(writer, identity.SnapshotCommitment);
        }

        private static ClientAppliedCheckpointIdentity ReadCheckpointIdentity(
            BinaryReader reader)
            => new ClientAppliedCheckpointIdentity(
                new LogicalPeerId(ReadString(reader)),
                new CanonicalEpochGeneration(reader.ReadInt64()),
                ReadString(reader),
                ReadProposalFingerprint(reader),
                ReadExecutionFingerprint(reader),
                ReadCommitment(reader));

        internal static void WriteRefusal(
            BinaryWriter writer,
            ClientAdmissionRefusal refusal)
            => WriteString(writer, refusal.Reason);

        internal static ClientAdmissionRefusal ReadRefusal(BinaryReader reader)
            => new ClientAdmissionRefusal(ReadString(reader));

        internal static void WriteProposalRefusal(
            BinaryWriter writer,
            AuthorityProposalRefusal refusal)
        {
            WriteString(writer, refusal.ProposalId);
            WriteString(writer, refusal.CausalKey);
            WriteString(writer, refusal.Reason);
        }

        internal static AuthorityProposalRefusal ReadProposalRefusal(
            BinaryReader reader)
            => new AuthorityProposalRefusal(
                ReadString(reader),
                ReadString(reader),
                ReadString(reader));

        internal static void WriteProgress(
            BinaryWriter writer,
            ClientProgressReport progress)
        {
            WriteString(writer, progress.Peer.Value);
            writer.Write(progress.TicksBehind);
            writer.Write(progress.FrameTimeMicroseconds);
        }

        internal static ClientProgressReport ReadProgress(BinaryReader reader)
            => new ClientProgressReport(
                new LogicalPeerId(ReadString(reader)),
                reader.ReadInt64(),
                reader.ReadInt64());

        private static void WriteLeaseBinding(BinaryWriter writer, LeaseBinding binding)
        {
            WriteString(writer, binding.LeaseBindingId);
            writer.Write(binding.ConnectionGeneration.Value);
        }

        private static LeaseBinding ReadLeaseBinding(BinaryReader reader)
            => new LeaseBinding(
                ReadString(reader), new ConnectionGeneration(reader.ReadInt64()));

        private static void WriteReadyBinding(
            BinaryWriter writer,
            ReadyHandoffBinding binding)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            WriteLeaseBinding(writer, binding.LeaseBinding);
            writer.Write(binding.LeaseRevision.Value);
            WriteString(writer, binding.CapabilityId);
            WriteString(writer, binding.BarrierOwnerId);
            WriteString(writer, binding.TailOwnerId);
        }

        private static ReadyHandoffBinding ReadReadyBinding(BinaryReader reader)
            => new ReadyHandoffBinding(
                ReadLeaseBinding(reader),
                new PeerLeaseRevision(reader.ReadInt64()),
                ReadString(reader),
                ReadString(reader),
                ReadString(reader));

        private static void WriteSnapshotTransfer(
            BinaryWriter writer,
            SnapshotTransferIdentity transfer)
        {
            WriteString(writer, transfer.TransferId);
            WriteSnapshotManifest(writer, transfer.Manifest);
            writer.Write(transfer.TransferDigest.ToArray());
        }

        private static SnapshotTransferIdentity ReadSnapshotTransfer(BinaryReader reader)
        {
            string transferId = ReadString(reader);
            SnapshotManifestIdentity manifest = ReadSnapshotManifest(reader);
            return new SnapshotTransferIdentity(transferId, manifest, ReadDigest(reader));
        }

        private static void WriteSnapshotManifest(
            BinaryWriter writer,
            SnapshotManifestIdentity manifest)
        {
            WriteString(writer, manifest.SnapshotId);
            WriteString(writer, manifest.GameBuildId);
            writer.Write(manifest.SnapshotGeneration.Value);
            writer.Write(manifest.CanonicalGeneration.Value);
            WriteAnchor(writer, manifest.PrefixAnchor);
            WriteFingerprint(writer, manifest.ProposalRegistryFingerprint);
            WriteFingerprint(writer, manifest.ExecutionRegistryFingerprint);
            writer.Write(manifest.ManifestDigest.ToArray());
        }

        private static SnapshotManifestIdentity ReadSnapshotManifest(BinaryReader reader)
        {
            string snapshotId = ReadString(reader);
            string gameBuildId = ReadString(reader);
            var snapshotGeneration = new SnapshotGeneration(reader.ReadInt64());
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            CommandPrefixAnchor anchor = ReadAnchor(reader);
            ProposalRegistryFingerprint proposal = ReadProposalFingerprint(reader);
            SyncRegistryFingerprint execution = ReadExecutionFingerprint(reader);
            return new SnapshotManifestIdentity(
                snapshotId, gameBuildId, snapshotGeneration, generation,
                anchor, proposal, execution, ReadDigest(reader));
        }

        private static void WriteAnchor(BinaryWriter writer, CommandPrefixAnchor anchor)
        {
            writer.Write(anchor.CanonicalGeneration.Value);
            writer.Write(anchor.CutTick);
            writer.Write(anchor.CutSequence);
            writer.Write(anchor.MarkerOrdinal);
            WriteCommitment(writer, anchor.PrefixCommitment);
        }

        private static CommandPrefixAnchor ReadAnchor(BinaryReader reader)
        {
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long cutTick = reader.ReadInt64();
            long cutSequence = reader.ReadInt64();
            long markerOrdinal = reader.ReadInt64();
            return new CommandPrefixAnchor(
                generation, cutTick, cutSequence, markerOrdinal, ReadCommitment(reader));
        }

        private static void WriteReceipt(BinaryWriter writer, AppliedSimulationReceipt receipt)
        {
            WriteString(writer, receipt.Peer.Value);
            writer.Write(receipt.CanonicalGeneration.Value);
            writer.Write(receipt.CompletedTick);
            writer.Write(receipt.LastExecutedSequence);
            writer.Write(receipt.StateHash.ToArray());
            WriteCommitment(writer, receipt.RequiredJournalCommitment);
        }

        private static AppliedSimulationReceipt ReadReceipt(BinaryReader reader)
        {
            var peer = new LogicalPeerId(ReadString(reader));
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            long completedTick = reader.ReadInt64();
            long lastExecutedSequence = reader.ReadInt64();
            ImmutableDigest stateHash = ReadDigest(reader);
            return new AppliedSimulationReceipt(
                peer, generation, completedTick, lastExecutedSequence, stateHash, ReadCommitment(reader));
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
        {
            return new JournalPrefixCommitment(
                new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(),
                reader.ReadInt64(),
                ReadDigest(reader));
        }

        private static void WriteCapacities(BinaryWriter writer, SessionCapacities capacities)
        {
            writer.Write(capacities.MaximumAuthorityFrameBytes);
            writer.Write(capacities.MaximumCommandBytes);
            writer.Write(capacities.MaximumProposalBytes);
            writer.Write(capacities.MaximumReadyHandoffBytes);
        }

        private static SessionCapacities ReadCapacities(BinaryReader reader)
        {
            return new SessionCapacities(
                reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        }

        private static void WriteFingerprint(BinaryWriter writer, ProposalRegistryFingerprint fingerprint)
            => writer.Write(fingerprint.Digest.ToArray());

        private static void WriteFingerprint(BinaryWriter writer, SyncRegistryFingerprint fingerprint)
            => writer.Write(fingerprint.Digest.ToArray());

        private static ProposalRegistryFingerprint ReadProposalFingerprint(BinaryReader reader)
            => new ProposalRegistryFingerprint(ReadDigest(reader));

        private static SyncRegistryFingerprint ReadExecutionFingerprint(BinaryReader reader)
            => new SyncRegistryFingerprint(ReadDigest(reader));

        private static ImmutableDigest ReadDigest(BinaryReader reader)
            => new ImmutableDigest(ReadExact(reader, ImmutableDigest.Sha256Length));

        private static void WritePayload(
            BinaryWriter writer,
            ImmutablePayload payload,
            int maximumBytes)
        {
            if (payload == null || payload.Length == 0 || payload.Length > maximumBytes)
                throw new ArgumentException("session payload is absent or oversized.");
            byte[] bytes = payload.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static ImmutablePayload ReadPayload(BinaryReader reader, int maximumBytes)
        {
            int length = reader.ReadInt32();
            return new ImmutablePayload(ReadExact(reader, length, maximumBytes));
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            string checkedValue = SessionControlValues.RequireIdentity(value, nameof(value));
            byte[] bytes = Utf8.GetBytes(checkedValue);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            return SessionControlValues.RequireIdentity(
                Utf8.GetString(ReadExact(reader, length, SessionControlValues.MaximumIdentityBytes)),
                "wireValue");
        }

        private static byte[] ReadExact(BinaryReader reader, int length)
            => ReadExact(reader, length, int.MaxValue);

        private static byte[] ReadExact(BinaryReader reader, int length, int maximumBytes)
        {
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > maximumBytes || length > remaining)
                throw new InvalidDataException("session field length is invalid.");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("session field is truncated.");
            return bytes;
        }
    }
}
