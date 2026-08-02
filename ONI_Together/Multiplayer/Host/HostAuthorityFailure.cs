using System;

namespace ONI_Together.Multiplayer.Host
{
    public enum HostAuthorityFailureCode
    {
        SequenceConflict = 1,
        TickConflict = 2,
        FrameConflict = 3,
        JournalConflict = 4,
        BindingConflict = 5,
        QueueRejected = 6,
        ReceiptConflict = 7,
        InvalidStateTransition = 8,
        CausalConflict = 9,
        SimulationFailure = 10
    }

    public sealed class HostAuthorityTerminalException : InvalidOperationException
    {
        public HostAuthorityFailureCode Code { get; }

        public HostAuthorityTerminalException(HostAuthorityFailureCode code, string message)
            : base(message)
        {
            if (!Enum.IsDefined(typeof(HostAuthorityFailureCode), code))
                throw new ArgumentOutOfRangeException(nameof(code));
            Code = code;
        }
    }
}
