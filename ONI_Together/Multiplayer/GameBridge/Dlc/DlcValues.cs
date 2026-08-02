using System;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class DlcRevisionTransition
    {
        public long ExpectedRevision { get; }
        public long CommittedRevision { get; }

        public DlcRevisionTransition(long expectedRevision, long committedRevision)
        {
            if (expectedRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedRevision));
            if (committedRevision != checked(expectedRevision + 1))
                throw new ArgumentException(
                    "Committed DLC revision must immediately follow expected revision.",
                    nameof(committedRevision));
            ExpectedRevision = expectedRevision;
            CommittedRevision = committedRevision;
        }
    }

    public sealed class ExpectedBooleanTransition
    {
        public bool Expected { get; }
        public bool Desired { get; }

        public ExpectedBooleanTransition(bool expected, bool desired)
        {
            if (expected == desired)
                throw new ArgumentException("Expected and desired values must differ.");
            Expected = expected;
            Desired = desired;
        }
    }

    public sealed class ExpectedIntegerTransition
    {
        public int Expected { get; }
        public int Desired { get; }

        public ExpectedIntegerTransition(int expected, int desired)
        {
            if (expected == desired)
                throw new ArgumentException("Expected and desired values must differ.");
            Expected = expected;
            Desired = desired;
        }
    }

    public readonly struct AxialCoordinateValue : IEquatable<AxialCoordinateValue>
    {
        public int Q { get; }
        public int R { get; }

        public AxialCoordinateValue(int q, int r)
        {
            const int maximumCoordinate = 1024;
            if (q < -maximumCoordinate || q > maximumCoordinate
                || r < -maximumCoordinate || r > maximumCoordinate)
                throw new ArgumentOutOfRangeException(nameof(q));
            Q = q;
            R = r;
        }

        public bool Equals(AxialCoordinateValue other) => Q == other.Q && R == other.R;
        public override bool Equals(object obj)
            => obj is AxialCoordinateValue other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Q, R);
    }

    internal static class DlcTargetInvariant
    {
        internal static SyncTargetId RequireEntity(
            SyncTargetId target,
            string parameterName)
        {
            if (target?.Scope != CommandScope.Entity)
                throw new ArgumentException("A lifecycle-bound entity target is required.", parameterName);
            return target;
        }

        internal static SyncTargetId RequireOptionalBuilding(
            SyncTargetId target,
            string parameterName)
        {
            if (target != null && target.Scope != CommandScope.Building)
                throw new ArgumentException("Optional target must be a lifecycle-bound building.", parameterName);
            return target;
        }
    }
}
