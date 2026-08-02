using System;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class LogicalPeerId : IEquatable<LogicalPeerId>
    {
        public static LogicalPeerId HostSystem { get; } = new LogicalPeerId("host-system");

        public string Value { get; }

        public LogicalPeerId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Logical peer id is required.", nameof(value));
            if (value.Length > 128)
                throw new ArgumentOutOfRangeException(nameof(value), "Logical peer id exceeds 128 characters.");

            Value = value;
        }

        public bool Equals(LogicalPeerId other)
            => other != null && string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as LogicalPeerId);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value;
    }
}
