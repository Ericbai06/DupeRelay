using System;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public enum RandomStreamKind
    {
        Command = 1,
        Tick = 2,
        Control = 3,
        Load = 4
    }

    public sealed class RandomStreamId : IEquatable<RandomStreamId>
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion { get; }
        public RandomStreamKind Kind { get; }
        public CanonicalEpochGeneration Generation { get; }
        public int WorldId { get; }
        public long SequenceOrTick { get; }
        public string Domain { get; }
        public long RevisionOrOrdinal { get; }
        public ImmutableDigest SnapshotDigest { get; }

        private RandomStreamId(
            RandomStreamKind kind,
            CanonicalEpochGeneration generation,
            int worldId,
            long sequenceOrTick,
            string domain,
            long revisionOrOrdinal,
            ImmutableDigest snapshotDigest)
        {
            if (!Enum.IsDefined(typeof(RandomStreamKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (generation.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            if (worldId < -1)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            if (sequenceOrTick < 0 || revisionOrOrdinal < 0)
                throw new ArgumentOutOfRangeException(nameof(sequenceOrTick));
            SchemaVersion = CurrentSchemaVersion;
            Kind = kind;
            Generation = generation;
            WorldId = worldId;
            SequenceOrTick = sequenceOrTick;
            Domain = domain ?? string.Empty;
            RevisionOrOrdinal = revisionOrOrdinal;
            SnapshotDigest = snapshotDigest;
        }

        public static RandomStreamId Command(
            CanonicalEpochGeneration generation,
            int worldId,
            long sequence)
        {
            if (sequence <= 0)
                throw new ArgumentOutOfRangeException(nameof(sequence));
            return new RandomStreamId(
                RandomStreamKind.Command, generation, worldId, sequence,
                string.Empty, 0, null);
        }

        public static RandomStreamId Tick(
            CanonicalEpochGeneration generation,
            int worldId,
            long tick)
            => new(RandomStreamKind.Tick, generation, worldId, tick, string.Empty, 0, null);

        public static RandomStreamId Control(
            CanonicalEpochGeneration generation,
            string controlKind,
            long controlRevision)
        {
            if (string.IsNullOrWhiteSpace(controlKind))
                throw new ArgumentException("Control kind is required.", nameof(controlKind));
            if (controlRevision <= 0)
                throw new ArgumentOutOfRangeException(nameof(controlRevision));
            return new RandomStreamId(
                RandomStreamKind.Control, generation, -1, 0,
                controlKind, controlRevision, null);
        }

        public static RandomStreamId Load(
            CanonicalEpochGeneration generation,
            ImmutableDigest snapshotDigest)
            => new(
                RandomStreamKind.Load, generation, -1, 0, string.Empty, 0,
                snapshotDigest ?? throw new ArgumentNullException(nameof(snapshotDigest)));

        public byte[] ToCanonicalBytes()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write((int)Kind);
            writer.Write(Generation.Value);
            writer.Write(WorldId);
            writer.Write(SequenceOrTick);
            byte[] domainBytes = Encoding.UTF8.GetBytes(Domain);
            writer.Write(domainBytes.Length);
            writer.Write(domainBytes);
            writer.Write(RevisionOrOrdinal);
            byte[] digest = SnapshotDigest?.ToArray() ?? Array.Empty<byte>();
            writer.Write(digest.Length);
            writer.Write(digest);
            writer.Flush();
            return stream.ToArray();
        }

        public bool Equals(RandomStreamId other)
            => other != null && ToCanonicalBytes().SequenceEqual(other.ToCanonicalBytes());
        public override bool Equals(object obj) => Equals(obj as RandomStreamId);

        public override int GetHashCode()
        {
            byte[] bytes = ToCanonicalBytes();
            int hash = 17;
            foreach (byte value in bytes)
                hash = unchecked(hash * 31 + value);
            return hash;
        }

        public override string ToString() => Convert.ToBase64String(ToCanonicalBytes());
    }
}
