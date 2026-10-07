using System;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.Common.Session
{
    public enum RoomReloadPacketKind : byte
    {
        Prepare = 1, Prepared = 2, Snapshot = 3, Loaded = 4,
        Release = 5, Released = 6, Failure = 7
    }

    /// <summary>One immutable reload proposal, echoed in every acknowledgement.</summary>
    public sealed class RoomReloadIdentity : IEquatable<RoomReloadIdentity>
    {
        public string OperationId { get; }
        public long Round { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public long Tick { get; }
        public long Sequence { get; }
        public ImmutableDigest StateHash { get; }
        public JournalPrefixCommitment RequiredCommitment { get; }
        public ImmutableDigest SnapshotDigest { get; }

        public RoomReloadIdentity(string operationId, long round,
            CanonicalEpochGeneration canonicalGeneration, SnapshotGeneration snapshotGeneration,
            long tick, long sequence, ImmutableDigest stateHash,
            JournalPrefixCommitment requiredCommitment, ImmutableDigest snapshotDigest)
        {
            if (!Guid.TryParseExact(operationId, "N", out Guid parsed)
                || parsed == Guid.Empty || parsed.ToString("N") != operationId)
                throw new ArgumentException("Reload operation identity must be a canonical GUID.", nameof(operationId));
            if (round <= 0) throw new ArgumentOutOfRangeException(nameof(round));
            if (canonicalGeneration.Value <= 0) throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (snapshotGeneration.Value <= 0) throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            if (sequence < 0) throw new ArgumentOutOfRangeException(nameof(sequence));
            StateHash = stateHash ?? throw new ArgumentNullException(nameof(stateHash));
            if (stateHash.Equals(StateHashCadence.Unsealed))
                throw new ArgumentException("Reload requires a sealed state hash.", nameof(stateHash));
            RequiredCommitment = requiredCommitment ?? throw new ArgumentNullException(nameof(requiredCommitment));
            if (requiredCommitment.CanonicalGeneration != canonicalGeneration
                || requiredCommitment.LastPublishedCommandSequence != sequence)
                throw new ArgumentException("Reload journal commitment must match its generation and sequence.", nameof(requiredCommitment));
            SnapshotDigest = snapshotDigest ?? throw new ArgumentNullException(nameof(snapshotDigest));
            OperationId = operationId;
            Round = round;
            CanonicalGeneration = canonicalGeneration;
            SnapshotGeneration = snapshotGeneration;
            Tick = tick;
            Sequence = sequence;
        }

        public bool Equals(RoomReloadIdentity other)
            => other != null && OperationId == other.OperationId && Round == other.Round
                && CanonicalGeneration == other.CanonicalGeneration
                && SnapshotGeneration == other.SnapshotGeneration && Tick == other.Tick
                && Sequence == other.Sequence && StateHash.Equals(other.StateHash)
                && RequiredCommitment.Equals(other.RequiredCommitment)
                && SnapshotDigest.Equals(other.SnapshotDigest);
        public override bool Equals(object obj) => Equals(obj as RoomReloadIdentity);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = OperationId.GetHashCode();
                hash = hash * 397 ^ Round.GetHashCode();
                hash = hash * 397 ^ CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ SnapshotGeneration.GetHashCode();
                hash = hash * 397 ^ Tick.GetHashCode();
                hash = hash * 397 ^ Sequence.GetHashCode();
                hash = hash * 397 ^ StateHash.GetHashCode();
                hash = hash * 397 ^ RequiredCommitment.GetHashCode();
                return hash * 397 ^ SnapshotDigest.GetHashCode();
            }
        }
    }

    public sealed class RoomReloadPacket
    {
        public RoomReloadPacketKind Kind { get; }
        public RoomReloadIdentity Identity { get; }
        public ImmutablePayload SnapshotBytes { get; }
        public string Reason { get; }

        private RoomReloadPacket(RoomReloadPacketKind kind, RoomReloadIdentity identity,
            ImmutablePayload snapshotBytes, string reason)
        {
            if (kind < RoomReloadPacketKind.Prepare || kind > RoomReloadPacketKind.Failure)
                throw new ArgumentOutOfRangeException(nameof(kind));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (kind == RoomReloadPacketKind.Snapshot)
            {
                if (snapshotBytes == null || snapshotBytes.Length == 0
                    || snapshotBytes.Length > RoomReloadCodec.MaximumPacketBytes - RoomReloadCodec.HeaderBytes - sizeof(int)
                    || !snapshotBytes.Digest.Equals(identity.SnapshotDigest))
                    throw new ArgumentException("Reload snapshot bytes must match their committed digest and size.", nameof(snapshotBytes));
            }
            else if (snapshotBytes != null)
                throw new ArgumentException("Only snapshot packets may carry snapshot bytes.", nameof(snapshotBytes));
            if (kind == RoomReloadPacketKind.Failure)
            {
                if (string.IsNullOrEmpty(reason)
                    || RoomReloadCodec.Utf8.GetByteCount(reason) > RoomReloadCodec.MaximumReasonBytes)
                    throw new ArgumentException("Reload failure reason must contain 1 to 512 UTF-8 bytes.", nameof(reason));
            }
            else if (!string.IsNullOrEmpty(reason))
                throw new ArgumentException("Only failure packets may carry a reason.", nameof(reason));
            Kind = kind;
            SnapshotBytes = snapshotBytes;
            Reason = reason ?? string.Empty;
        }

        public static RoomReloadPacket Create(RoomReloadPacketKind kind, RoomReloadIdentity identity,
            ImmutablePayload snapshotBytes = null, string reason = null)
            => new RoomReloadPacket(kind, identity, snapshotBytes, reason);
    }

    /// <summary>Out-of-band envelope which remains usable while canonical simulation is paused.</summary>
    public sealed class RoomReloadCodec
    {
        // NativeIngress adds a 10-byte envelope (magic, version, category,
        // body length). The canonical packet must leave that space on the wire.
        public const int NativeEnvelopeBytes = sizeof(uint) + sizeof(byte) + sizeof(byte) + sizeof(int);
        public const int MaximumPacketBytes = SnapshotTransferCodec.MaximumTransferBytes - NativeEnvelopeBytes;
        public const int MaximumReasonBytes = 512;
        // Magic, version, kind, GUID bytes, eight 64-bit values, and three digests.
        internal const int HeaderBytes = 4 + 4 + 1 + 16 + 8 * 8 + 32 * 3;
        public const uint ControlMagic = 0x44524e4f;
        public const uint SnapshotMagic = 0x53524e4f;
        private const int Version = 1;
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static bool IsRoomReload(ImmutablePayload bytes) => bytes != null && (bytes.StartsWith(ControlMagic) || bytes.StartsWith(SnapshotMagic));

        public ImmutablePayload Encode(RoomReloadPacket packet)
        {
            if (packet == null) throw new ArgumentNullException(nameof(packet));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Utf8, true);
            writer.Write(packet.Kind == RoomReloadPacketKind.Snapshot ? SnapshotMagic : ControlMagic);
            writer.Write(Version);
            writer.Write((byte)packet.Kind);
            WriteIdentity(writer, packet.Identity);
            if (packet.Kind == RoomReloadPacketKind.Snapshot)
            {
                writer.Write(packet.SnapshotBytes.Length);
                writer.Write(packet.SnapshotBytes.ToArray());
            }
            else if (packet.Kind == RoomReloadPacketKind.Failure)
            {
                byte[] reason = Utf8.GetBytes(packet.Reason);
                writer.Write(reason.Length);
                writer.Write(reason);
            }
            writer.Flush();
            if (stream.Length > MaximumPacketBytes)
                throw new ArgumentException("Reload packet exceeds its wire limit.", nameof(packet));
            return new ImmutablePayload(stream.ToArray());
        }

        public bool TryDecode(ImmutablePayload bytes, out RoomReloadPacket packet, out string failure)
        {
            packet = null;
            failure = string.Empty;
            try
            {
                if (bytes == null || bytes.Length < HeaderBytes || bytes.Length > MaximumPacketBytes)
                    throw new InvalidDataException("Reload packet is truncated or oversized.");
                using var stream = new MemoryStream(bytes.ToArray(), false);
                using var reader = new BinaryReader(stream, Utf8, true);
                uint magic = reader.ReadUInt32();
                if ((magic != ControlMagic && magic != SnapshotMagic) || reader.ReadInt32() != Version)
                    throw new InvalidDataException("Reload packet header is unsupported.");
                var kind = (RoomReloadPacketKind)reader.ReadByte();
                if ((kind == RoomReloadPacketKind.Snapshot) != (magic == SnapshotMagic))
                    throw new InvalidDataException("Reload packet magic does not match its category.");
                RoomReloadIdentity identity = ReadIdentity(reader);
                ImmutablePayload snapshot = null;
                string reason = null;
                if (kind == RoomReloadPacketKind.Snapshot)
                    snapshot = new ImmutablePayload(ReadSized(reader, MaximumPacketBytes - HeaderBytes - sizeof(int)));
                else if (kind == RoomReloadPacketKind.Failure)
                    reason = Utf8.GetString(ReadSized(reader, MaximumReasonBytes));
                if (stream.Position != stream.Length)
                    throw new InvalidDataException("Reload packet carries trailing bytes.");
                packet = RoomReloadPacket.Create(kind, identity, snapshot, reason);
                return true;
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is ArgumentException)
            {
                failure = error.Message;
                return false;
            }
        }

        private static void WriteIdentity(BinaryWriter writer, RoomReloadIdentity identity)
        {
            writer.Write(Guid.ParseExact(identity.OperationId, "N").ToByteArray());
            writer.Write(identity.Round);
            writer.Write(identity.CanonicalGeneration.Value);
            writer.Write(identity.SnapshotGeneration.Value);
            writer.Write(identity.Tick);
            writer.Write(identity.Sequence);
            writer.Write(identity.StateHash.ToArray());
            writer.Write(identity.RequiredCommitment.CanonicalGeneration.Value);
            writer.Write(identity.RequiredCommitment.FrameOrdinal);
            writer.Write(identity.RequiredCommitment.LastPublishedCommandSequence);
            writer.Write(identity.RequiredCommitment.PrefixDigest.ToArray());
            writer.Write(identity.SnapshotDigest.ToArray());
        }

        private static RoomReloadIdentity ReadIdentity(BinaryReader reader)
        {
            string operation = new Guid(ReadExact(reader, 16)).ToString("N");
            long round = reader.ReadInt64();
            var generation = new CanonicalEpochGeneration(reader.ReadInt64());
            var snapshotGeneration = new SnapshotGeneration(reader.ReadInt64());
            long tick = reader.ReadInt64();
            long sequence = reader.ReadInt64();
            var hash = new ImmutableDigest(ReadExact(reader, 32));
            var commitment = new JournalPrefixCommitment(new CanonicalEpochGeneration(reader.ReadInt64()),
                reader.ReadInt64(), reader.ReadInt64(), new ImmutableDigest(ReadExact(reader, 32)));
            return new RoomReloadIdentity(operation, round, generation, snapshotGeneration, tick, sequence,
                hash, commitment, new ImmutableDigest(ReadExact(reader, 32)));
        }

        private static byte[] ReadSized(BinaryReader reader, int maximum)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > maximum)
                throw new InvalidDataException("Reload payload length is invalid.");
            return ReadExact(reader, length);
        }

        private static byte[] ReadExact(BinaryReader reader, int length)
        {
            if (length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Reload packet is truncated.");
            byte[] result = reader.ReadBytes(length);
            if (result.Length != length) throw new EndOfStreamException("Reload packet is truncated.");
            return result;
        }
    }
}
