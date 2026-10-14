using System;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public static class ProtocolCompatibility
    {
        public const int Current = 14;
    }

    public readonly struct CommandKind : IEquatable<CommandKind>, IComparable<CommandKind>
    {
        public static CommandKind Schedule { get; } = new CommandKind(1);
        public static CommandKind Speed { get; } = new CommandKind(2);
        public static CommandKind Research { get; } = new CommandKind(3);
        public static CommandKind Build { get; } = new CommandKind(4);
        public static CommandKind DragTool { get; } = new CommandKind(5);
        public static CommandKind DuplicantPriority { get; } = new CommandKind(6);
        public static CommandKind EntityLifecycle { get; } = new CommandKind(7);
        public static CommandKind GameplayEvent { get; } = new CommandKind(8);
        public static CommandKind ControlCut { get; } = new CommandKind(100);
        public static CommandKind ControlRestore { get; } = new CommandKind(101);
        public static CommandKind ControlJoinPoint { get; } = new CommandKind(102);

        public int Value { get; }
        public bool IsValid => Value > 0;

        public CommandKind(int value)
        {
            if (value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public bool Equals(CommandKind other) => Value == other.Value;
        public override bool Equals(object obj) => obj is CommandKind other && Equals(other);
        public override int GetHashCode() => Value;
        public int CompareTo(CommandKind other) => Value.CompareTo(other.Value);
        public override string ToString() => Value.ToString();
        public static bool operator ==(CommandKind left, CommandKind right) => left.Equals(right);
        public static bool operator !=(CommandKind left, CommandKind right) => !left.Equals(right);
    }

    public enum CommandScope
    {
        Global = 0,
        World = 1,
        Entity = 2,
        Building = 3,
        CellRange = 4
    }

    public enum AuthorityFrameKind
    {
        Command = 1,
        TickStart = 2,
        TickCompletion = 3
    }

    public sealed class RegistryId : IEquatable<RegistryId>, IComparable<RegistryId>
    {
        public string Value { get; }

        public RegistryId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Registry id is required.", nameof(value));
            if (value.Length
                > CanonicalWireProtocol.MaximumRegistryIdCharacters)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    "Registry id exceeds its canonical character limit.");
            if (value.IndexOf('|') >= 0)
                throw new ArgumentException("Registry id cannot contain '|'.", nameof(value));

            Value = value;
        }

        public bool Equals(RegistryId other)
            => other != null && string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as RegistryId);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

        public int CompareTo(RegistryId other)
            => other == null ? 1 : string.Compare(Value, other.Value, StringComparison.Ordinal);

        public override string ToString() => Value;
    }

    public sealed class ProposalRegistryId : IEquatable<ProposalRegistryId>, IComparable<ProposalRegistryId>
    {
        public string Value { get; }

        public ProposalRegistryId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Proposal registry id is required.", nameof(value));
            if (value.Length
                > CanonicalWireProtocol.MaximumProposalRegistryIdCharacters)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    "Proposal registry id exceeds its canonical character limit.");
            if (value.IndexOf('|') >= 0)
                throw new ArgumentException("Proposal registry id cannot contain '|'.", nameof(value));
            Value = value;
        }

        public bool Equals(ProposalRegistryId other)
            => other != null && string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as ProposalRegistryId);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public int CompareTo(ProposalRegistryId other)
            => other == null ? 1 : string.Compare(Value, other.Value, StringComparison.Ordinal);
        public override string ToString() => Value;
    }
}
