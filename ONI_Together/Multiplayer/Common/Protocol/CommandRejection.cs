using System;

namespace ONI_Together.Multiplayer.Common.Protocol
{
    public enum CommandRejectionCode
    {
        InvalidWireFormat = 1,
        UnsupportedSchema = 2,
        CommandTooLarge = 3,
        InvalidCommand = 4,
        UnknownRegistration = 5,
        RegistrationMismatch = 6,
        InvalidPayload = 7,
        TargetUnavailable = 8,
        TargetRevisionMismatch = 9,
        TargetTombstoned = 10,
        Unauthorized = 11
    }

    public sealed class CommandRejection
    {
        public CommandRejectionCode Code { get; }
        public string Detail { get; }

        public CommandRejection(CommandRejectionCode code, string detail)
        {
            if (!Enum.IsDefined(typeof(CommandRejectionCode), code))
                throw new ArgumentOutOfRangeException(nameof(code));
            if (string.IsNullOrWhiteSpace(detail))
                throw new ArgumentException("Rejection detail is required.", nameof(detail));

            Code = code;
            Detail = detail;
        }

        public override string ToString() => Code + ": " + Detail;
    }
}
