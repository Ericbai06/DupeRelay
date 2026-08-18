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
            : this(code, message, null)
        {
        }

        /// <summary>
        /// Always prefer this overload when converting a caught exception. Every
        /// conversion site used to copy only <c>exception.Message</c>, so the
        /// exception that actually failed -- its type, its stack, its own inner
        /// chain -- was gone by the time the patch boundary logged anything. A
        /// failed build reported "Native entity materialization failed after an
        /// observable side effect" and nothing whatsoever about which check
        /// inside it refused.
        /// </summary>
        public HostAuthorityTerminalException(
            HostAuthorityFailureCode code,
            string message,
            Exception innerException)
            : base(message, innerException)
        {
            if (!Enum.IsDefined(typeof(HostAuthorityFailureCode), code))
                throw new ArgumentOutOfRangeException(nameof(code));
            Code = code;
        }
    }
}
