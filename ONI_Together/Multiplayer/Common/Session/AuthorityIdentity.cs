using System;
using System.Globalization;

namespace ONI_Together.Multiplayer.Common.Session
{
    public readonly struct CanonicalEpochGeneration
        : IEquatable<CanonicalEpochGeneration>, IComparable<CanonicalEpochGeneration>
    {
        public long Value { get; }

        public CanonicalEpochGeneration(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(CanonicalEpochGeneration other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is CanonicalEpochGeneration other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(CanonicalEpochGeneration other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(CanonicalEpochGeneration left, CanonicalEpochGeneration right)
            => left.Equals(right);
        public static bool operator !=(CanonicalEpochGeneration left, CanonicalEpochGeneration right)
            => !left.Equals(right);
        public static bool operator <(CanonicalEpochGeneration left, CanonicalEpochGeneration right)
            => left.CompareTo(right) < 0;
        public static bool operator >(CanonicalEpochGeneration left, CanonicalEpochGeneration right)
            => left.CompareTo(right) > 0;
    }

    public readonly struct ConnectionGeneration
        : IEquatable<ConnectionGeneration>, IComparable<ConnectionGeneration>
    {
        public long Value { get; }

        public ConnectionGeneration(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(ConnectionGeneration other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is ConnectionGeneration other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(ConnectionGeneration other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(ConnectionGeneration left, ConnectionGeneration right)
            => left.Equals(right);
        public static bool operator !=(ConnectionGeneration left, ConnectionGeneration right)
            => !left.Equals(right);
        public static bool operator <(ConnectionGeneration left, ConnectionGeneration right)
            => left.CompareTo(right) < 0;
        public static bool operator >(ConnectionGeneration left, ConnectionGeneration right)
            => left.CompareTo(right) > 0;
    }

    public readonly struct PeerLeaseRevision
        : IEquatable<PeerLeaseRevision>, IComparable<PeerLeaseRevision>
    {
        public long Value { get; }

        public PeerLeaseRevision(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(PeerLeaseRevision other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is PeerLeaseRevision other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(PeerLeaseRevision other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(PeerLeaseRevision left, PeerLeaseRevision right)
            => left.Equals(right);
        public static bool operator !=(PeerLeaseRevision left, PeerLeaseRevision right)
            => !left.Equals(right);
        public static bool operator <(PeerLeaseRevision left, PeerLeaseRevision right)
            => left.CompareTo(right) < 0;
        public static bool operator >(PeerLeaseRevision left, PeerLeaseRevision right)
            => left.CompareTo(right) > 0;
    }

    public readonly struct SnapshotGeneration
        : IEquatable<SnapshotGeneration>, IComparable<SnapshotGeneration>
    {
        public long Value { get; }

        public SnapshotGeneration(long value)
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(SnapshotGeneration other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is SnapshotGeneration other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(SnapshotGeneration other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(SnapshotGeneration left, SnapshotGeneration right)
            => left.Equals(right);
        public static bool operator !=(SnapshotGeneration left, SnapshotGeneration right)
            => !left.Equals(right);
        public static bool operator <(SnapshotGeneration left, SnapshotGeneration right)
            => left.CompareTo(right) < 0;
        public static bool operator >(SnapshotGeneration left, SnapshotGeneration right)
            => left.CompareTo(right) > 0;
    }

    public readonly struct CoordinatorProgressRevision
        : IEquatable<CoordinatorProgressRevision>, IComparable<CoordinatorProgressRevision>
    {
        public long Value { get; }

        public CoordinatorProgressRevision(long value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(CoordinatorProgressRevision other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is CoordinatorProgressRevision other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(CoordinatorProgressRevision other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
        public static bool operator ==(CoordinatorProgressRevision left, CoordinatorProgressRevision right)
            => left.Equals(right);
        public static bool operator !=(CoordinatorProgressRevision left, CoordinatorProgressRevision right)
            => !left.Equals(right);
        public static bool operator <(CoordinatorProgressRevision left, CoordinatorProgressRevision right)
            => left.CompareTo(right) < 0;
        public static bool operator >(CoordinatorProgressRevision left, CoordinatorProgressRevision right)
            => left.CompareTo(right) > 0;
    }

    public sealed class AuthorityEnvelopeOrigin : IEquatable<AuthorityEnvelopeOrigin>
    {
        public LogicalPeerId AuthorityPeer { get; }
        public ConnectionBinding Connection { get; }
        public CanonicalEpochGeneration Generation { get; }
        public PeerLeaseRevision LeaseRevision { get; }

        public AuthorityEnvelopeOrigin(
            LogicalPeerId authorityPeer,
            ConnectionBinding connection,
            CanonicalEpochGeneration generation,
            PeerLeaseRevision leaseRevision)
        {
            AuthorityPeer = authorityPeer ?? throw new ArgumentNullException(nameof(authorityPeer));
            Connection = connection ?? throw new ArgumentNullException(nameof(connection));
            if (generation.Value <= 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (leaseRevision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            Generation = generation;
            LeaseRevision = leaseRevision;
        }

        public bool Equals(AuthorityEnvelopeOrigin other)
            => other != null
                && AuthorityPeer.Equals(other.AuthorityPeer)
                && Connection.Equals(other.Connection)
                && Generation == other.Generation
                && LeaseRevision == other.LeaseRevision;

        public override bool Equals(object obj) => Equals(obj as AuthorityEnvelopeOrigin);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = AuthorityPeer.GetHashCode();
                hash = hash * 397 ^ Connection.GetHashCode();
                hash = hash * 397 ^ Generation.GetHashCode();
                return hash * 397 ^ LeaseRevision.GetHashCode();
            }
        }
    }
}
