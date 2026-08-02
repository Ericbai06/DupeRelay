using System;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Control
{
    public sealed class ReadyHandoffBinding : IEquatable<ReadyHandoffBinding>
    {
        public P13LeaseBinding LeaseBinding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public string CapabilityId { get; }
        public string BarrierOwnerId { get; }
        public string TailOwnerId { get; }

        public ReadyHandoffBinding(
            P13LeaseBinding leaseBinding,
            PeerLeaseRevision leaseRevision,
            string capabilityId,
            string barrierOwnerId,
            string tailOwnerId)
        {
            LeaseBinding = leaseBinding ?? throw new ArgumentNullException(nameof(leaseBinding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            CapabilityId = CanonicalControlCodec.RequireString(capabilityId, nameof(capabilityId));
            BarrierOwnerId = CanonicalControlCodec.RequireString(barrierOwnerId, nameof(barrierOwnerId));
            TailOwnerId = CanonicalControlCodec.RequireString(tailOwnerId, nameof(tailOwnerId));
        }

        public bool Equals(ReadyHandoffBinding other)
            => other != null
                && LeaseBinding.Equals(other.LeaseBinding)
                && LeaseRevision == other.LeaseRevision
                && string.Equals(CapabilityId, other.CapabilityId, StringComparison.Ordinal)
                && string.Equals(BarrierOwnerId, other.BarrierOwnerId, StringComparison.Ordinal)
                && string.Equals(TailOwnerId, other.TailOwnerId, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as ReadyHandoffBinding);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = LeaseBinding.GetHashCode();
                hash = hash * 397 ^ LeaseRevision.GetHashCode();
                hash = hash * 397 ^ StringComparer.Ordinal.GetHashCode(CapabilityId);
                hash = hash * 397 ^ StringComparer.Ordinal.GetHashCode(BarrierOwnerId);
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(TailOwnerId);
            }
        }
    }

    public sealed class ReadyHandoffProof : IEquatable<ReadyHandoffProof>
    {
        public LogicalPeerId Peer { get; }
        public ReadyHandoffBinding Binding { get; }
        public string SnapshotId { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public JournalPrefixCommitment JournalCommitment { get; }

        public ReadyHandoffProof(
            LogicalPeerId peer,
            ReadyHandoffBinding binding,
            string snapshotId,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment journalCommitment)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            SnapshotId = CanonicalControlCodec.RequireString(snapshotId, nameof(snapshotId));
            AppliedReceipt = appliedReceipt ?? throw new ArgumentNullException(nameof(appliedReceipt));
            JournalCommitment = journalCommitment
                ?? throw new ArgumentNullException(nameof(journalCommitment));
            if (!Peer.Equals(AppliedReceipt.Peer))
                throw new ArgumentException(
                    "Ready proof peer must match its semantic receipt.", nameof(appliedReceipt));
            if (!JournalCommitment.Equals(AppliedReceipt.RequiredJournalCommitment))
                throw new ArgumentException(
                    "Ready proof must bind the exact receipt journal commitment.",
                    nameof(journalCommitment));
        }

        public bool Equals(ReadyHandoffProof other)
            => other != null
                && Peer.Equals(other.Peer)
                && Binding.Equals(other.Binding)
                && string.Equals(SnapshotId, other.SnapshotId, StringComparison.Ordinal)
                && ReceiptsEqual(AppliedReceipt, other.AppliedReceipt)
                && JournalCommitment.Equals(other.JournalCommitment);

        public override bool Equals(object obj) => Equals(obj as ReadyHandoffProof);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Peer.GetHashCode();
                hash = hash * 397 ^ Binding.GetHashCode();
                hash = hash * 397 ^ StringComparer.Ordinal.GetHashCode(SnapshotId);
                hash = hash * 397 ^ AppliedReceipt.CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ AppliedReceipt.CompletedTick.GetHashCode();
                hash = hash * 397 ^ AppliedReceipt.LastExecutedSequence.GetHashCode();
                hash = hash * 397 ^ AppliedReceipt.StateHash.GetHashCode();
                return hash * 397 ^ JournalCommitment.GetHashCode();
            }
        }

        private static bool ReceiptsEqual(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left != null
                && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && left.RequiredJournalCommitment.Equals(right.RequiredJournalCommitment);
        }
    }

    public readonly struct ReadyHandoffRevision
        : IEquatable<ReadyHandoffRevision>, IComparable<ReadyHandoffRevision>
    {
        public long Value { get; }

        public ReadyHandoffRevision(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(ReadyHandoffRevision other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is ReadyHandoffRevision other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(ReadyHandoffRevision other) => Value.CompareTo(other.Value);
        public static bool operator ==(ReadyHandoffRevision left, ReadyHandoffRevision right)
            => left.Equals(right);
        public static bool operator !=(ReadyHandoffRevision left, ReadyHandoffRevision right)
            => !left.Equals(right);
    }

    public sealed class ReadyCommitToken : IEquatable<ReadyCommitToken>
    {
        internal const int MaximumOpaqueBytes = 1024;
        public ImmutablePayload OpaqueBytes { get; }

        public ReadyCommitToken(ImmutablePayload opaqueBytes)
        {
            if (opaqueBytes == null || opaqueBytes.Length == 0
                || opaqueBytes.Length > MaximumOpaqueBytes)
                throw new ArgumentException(
                    "An opaque Ready token within the configured limit is required.",
                    nameof(opaqueBytes));
            OpaqueBytes = new ImmutablePayload(opaqueBytes.ToArray());
        }

        public bool Equals(ReadyCommitToken other)
            => other != null && OpaqueBytes.Equals(other.OpaqueBytes);
        public override bool Equals(object obj) => Equals(obj as ReadyCommitToken);
        public override int GetHashCode() => OpaqueBytes.GetHashCode();
    }

    public interface IReadyHandoffMessage
    {
        ReadyHandoffProof Proof { get; }
        ReadyHandoffRevision Revision { get; }
        ReadyCommitToken Token { get; }
    }

    public sealed class ReadyPreparedMessage : IReadyHandoffMessage
    {
        public ReadyHandoffProof Proof { get; }
        public ReadyHandoffRevision Revision { get; }
        public ReadyCommitToken Token { get; }

        public ReadyPreparedMessage(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
            if (revision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
            Token = token ?? throw new ArgumentNullException(nameof(token));
        }
    }

    public sealed class ReadyPreparedAck : IReadyHandoffMessage
    {
        public ReadyHandoffProof Proof { get; }
        public ReadyHandoffRevision Revision { get; }
        public ReadyCommitToken Token { get; }

        public ReadyPreparedAck(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
            if (revision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
            Token = token ?? throw new ArgumentNullException(nameof(token));
        }
    }

    public sealed class ReadyCommittedMessage : IReadyHandoffMessage
    {
        public ReadyHandoffProof Proof { get; }
        public ReadyHandoffRevision Revision { get; }
        public ReadyCommitToken Token { get; }

        public ReadyCommittedMessage(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
            if (revision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
            Token = token ?? throw new ArgumentNullException(nameof(token));
        }
    }

    public enum ReadyHandoffStage
    {
        Prepared = 1,
        PreparedAcknowledged = 2,
        Committed = 3
    }

    public sealed class ReadyHandoffRecord
    {
        public ReadyHandoffProof Proof { get; }
        public ReadyHandoffRevision Revision { get; }
        public ReadyCommitToken Token { get; }
        public ReadyHandoffStage Stage { get; }

        public ReadyHandoffRecord(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token,
            ReadyHandoffStage stage)
        {
            Proof = proof ?? throw new ArgumentNullException(nameof(proof));
            if (revision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
            if (!Enum.IsDefined(typeof(ReadyHandoffStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));
            Revision = revision;
            Token = token ?? throw new ArgumentNullException(nameof(token));
            Stage = stage;
        }
    }

    public sealed class ReadyPreparedMessageCodec
    {
        private const uint Magic = 0x44525052;
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ReadyPreparedMessageCodec(int schemaVersion, int maximumMessageBytes)
        {
            ReadyHandoffWire.ValidateCodecBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ReadyPreparedMessage message)
            => ReadyHandoffWire.Encode(Magic, SchemaVersion, MaximumMessageBytes, message);

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ReadyPreparedMessage message,
            out string failure)
            => ReadyHandoffWire.TryDecode(
                canonicalBytes, Magic, SchemaVersion, MaximumMessageBytes,
                (proof, revision, token) => new ReadyPreparedMessage(proof, revision, token),
                out message, out failure);
    }

    public sealed class ReadyPreparedAckCodec
    {
        private const uint Magic = 0x4b415052;
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ReadyPreparedAckCodec(int schemaVersion, int maximumMessageBytes)
        {
            ReadyHandoffWire.ValidateCodecBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ReadyPreparedAck message)
            => ReadyHandoffWire.Encode(Magic, SchemaVersion, MaximumMessageBytes, message);

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ReadyPreparedAck message,
            out string failure)
            => ReadyHandoffWire.TryDecode(
                canonicalBytes, Magic, SchemaVersion, MaximumMessageBytes,
                (proof, revision, token) => new ReadyPreparedAck(proof, revision, token),
                out message, out failure);
    }

    public sealed class ReadyCommittedMessageCodec
    {
        private const uint Magic = 0x59445243;
        public int SchemaVersion { get; }
        public int MaximumMessageBytes { get; }

        public ReadyCommittedMessageCodec(int schemaVersion, int maximumMessageBytes)
        {
            ReadyHandoffWire.ValidateCodecBounds(schemaVersion, maximumMessageBytes);
            SchemaVersion = schemaVersion;
            MaximumMessageBytes = maximumMessageBytes;
        }

        public ImmutablePayload Encode(ReadyCommittedMessage message)
            => ReadyHandoffWire.Encode(Magic, SchemaVersion, MaximumMessageBytes, message);

        public bool TryDecode(
            ImmutablePayload canonicalBytes,
            out ReadyCommittedMessage message,
            out string failure)
            => ReadyHandoffWire.TryDecode(
                canonicalBytes, Magic, SchemaVersion, MaximumMessageBytes,
                (proof, revision, token) => new ReadyCommittedMessage(proof, revision, token),
                out message, out failure);
    }

    internal static class ReadyHandoffWire
    {
        internal static void ValidateCodecBounds(int schemaVersion, int maximumMessageBytes)
        {
            if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            if (maximumMessageBytes <= 0 || maximumMessageBytes > 262144)
                throw new ArgumentOutOfRangeException(nameof(maximumMessageBytes));
        }

        internal static ImmutablePayload Encode(
            uint magic,
            int schemaVersion,
            int maximumMessageBytes,
            IReadyHandoffMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            return CanonicalControlCodec.Encode(
                magic,
                schemaVersion,
                writer => WriteMessage(writer, message),
                maximumMessageBytes);
        }

        internal static bool TryDecode<TMessage>(
            ImmutablePayload canonicalBytes,
            uint magic,
            int schemaVersion,
            int maximumMessageBytes,
            Func<ReadyHandoffProof, ReadyHandoffRevision, ReadyCommitToken, TMessage> create,
            out TMessage message,
            out string failure)
            where TMessage : class
        {
            return CanonicalControlCodec.TryDecode(
                canonicalBytes,
                magic,
                schemaVersion,
                reader => ReadMessage(reader, create),
                maximumMessageBytes,
                out message,
                out failure);
        }

        private static void WriteMessage(BinaryWriter writer, IReadyHandoffMessage message)
        {
            WriteProof(writer, message.Proof);
            writer.Write(message.Revision.Value);
            byte[] token = message.Token.OpaqueBytes.ToArray();
            writer.Write(token.Length);
            writer.Write(token);
        }

        private static TMessage ReadMessage<TMessage>(
            BinaryReader reader,
            Func<ReadyHandoffProof, ReadyHandoffRevision, ReadyCommitToken, TMessage> create)
            where TMessage : class
        {
            ReadyHandoffProof proof = ReadProof(reader);
            var revision = new ReadyHandoffRevision(reader.ReadInt64());
            int tokenLength = reader.ReadInt32();
            ImmutablePayload tokenBytes = new ImmutablePayload(
                CanonicalControlCodec.ReadExact(reader, tokenLength));
            return create(proof, revision, new ReadyCommitToken(tokenBytes));
        }

        private static void WriteProof(BinaryWriter writer, ReadyHandoffProof proof)
        {
            if (proof == null) throw new ArgumentNullException(nameof(proof));
            CanonicalControlCodec.WriteString(writer, proof.Peer.Value);
            WriteBinding(writer, proof.Binding);
            CanonicalControlCodec.WriteString(writer, proof.SnapshotId);
            WriteReceipt(writer, proof.AppliedReceipt);
            CanonicalControlCodec.WriteCommitment(writer, proof.JournalCommitment);
        }

        private static ReadyHandoffProof ReadProof(BinaryReader reader)
        {
            var peer = new LogicalPeerId(CanonicalControlCodec.ReadString(reader));
            ReadyHandoffBinding binding = ReadBinding(reader);
            string snapshotId = CanonicalControlCodec.ReadString(reader);
            AppliedSimulationReceipt receipt = ReadReceipt(reader);
            JournalPrefixCommitment commitment = CanonicalControlCodec.ReadCommitment(reader);
            return new ReadyHandoffProof(peer, binding, snapshotId, receipt, commitment);
        }

        private static void WriteBinding(BinaryWriter writer, ReadyHandoffBinding binding)
        {
            P13LeaseBinding leaseBinding = binding.LeaseBinding;
            CanonicalControlCodec.WriteString(writer, leaseBinding.LeaseBindingId);
            writer.Write(leaseBinding.ConnectionGeneration.Value);
            writer.Write(binding.LeaseRevision.Value);
            CanonicalControlCodec.WriteString(writer, binding.CapabilityId);
            CanonicalControlCodec.WriteString(writer, binding.BarrierOwnerId);
            CanonicalControlCodec.WriteString(writer, binding.TailOwnerId);
        }

        private static ReadyHandoffBinding ReadBinding(BinaryReader reader)
        {
            var leaseBinding = new P13LeaseBinding(
                CanonicalControlCodec.ReadString(reader),
                new ConnectionGeneration(reader.ReadInt64()));
            return new ReadyHandoffBinding(
                leaseBinding,
                new PeerLeaseRevision(reader.ReadInt64()),
                CanonicalControlCodec.ReadString(reader),
                CanonicalControlCodec.ReadString(reader),
                CanonicalControlCodec.ReadString(reader));
        }

        private static void WriteReceipt(BinaryWriter writer, AppliedSimulationReceipt receipt)
        {
            CanonicalControlCodec.WriteString(writer, receipt.Peer.Value);
            writer.Write(receipt.CanonicalGeneration.Value);
            writer.Write(receipt.CompletedTick);
            writer.Write(receipt.LastExecutedSequence);
            writer.Write(receipt.StateHash.ToArray());
            CanonicalControlCodec.WriteCommitment(writer, receipt.RequiredJournalCommitment);
        }

        private static AppliedSimulationReceipt ReadReceipt(BinaryReader reader)
        {
            return new AppliedSimulationReceipt(
                new LogicalPeerId(CanonicalControlCodec.ReadString(reader)),
                new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(),
                reader.ReadInt64(),
                new ImmutableDigest(CanonicalControlCodec.ReadExact(
                    reader, ImmutableDigest.Sha256Length)),
                CanonicalControlCodec.ReadCommitment(reader));
        }
    }
}
