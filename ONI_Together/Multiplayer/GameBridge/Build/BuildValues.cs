using System;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    public readonly struct WorldPosition : IEquatable<WorldPosition>
    {
        public float X { get; }
        public float Y { get; }
        public float Z { get; }

        public WorldPosition(float x, float y, float z)
        {
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
                throw new ArgumentOutOfRangeException(nameof(x));
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(WorldPosition other)
            => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        public override bool Equals(object obj)
            => obj is WorldPosition other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public readonly struct WorldRotation : IEquatable<WorldRotation>
    {
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float W { get; }

        public WorldRotation(float x, float y, float z, float w)
        {
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z) || !IsFinite(w))
                throw new ArgumentOutOfRangeException(nameof(x));
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public bool Equals(WorldRotation other)
            => X.Equals(other.X) && Y.Equals(other.Y)
                && Z.Equals(other.Z) && W.Equals(other.W);

        public override bool Equals(object obj)
            => obj is WorldRotation other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public readonly struct BuildOrientation : IEquatable<BuildOrientation>
    {
        public static BuildOrientation Neutral { get; } = new(0);
        public static BuildOrientation R90 { get; } = new(1);
        public static BuildOrientation R180 { get; } = new(2);
        public static BuildOrientation R270 { get; } = new(3);
        public static BuildOrientation FlipH { get; } = new(4);
        public static BuildOrientation FlipV { get; } = new(5);

        public int Value { get; }

        public BuildOrientation(int value)
        {
            Value = value;
        }

        public bool Equals(BuildOrientation other) => Value == other.Value;
        public override bool Equals(object obj)
            => obj is BuildOrientation other && Equals(other);
        public override int GetHashCode() => Value;
    }
}
