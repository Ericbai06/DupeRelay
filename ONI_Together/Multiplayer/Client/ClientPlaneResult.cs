using System;

namespace ONI_Together.Multiplayer.Client
{
    public enum ClientStepStatus
    {
        Ignored = 1,
        Accepted = 2,
        Duplicate = 3,
        Waiting = 4,
        Ready = 5,
        Applied = 6,
        Frozen = 7,
        Terminal = 8
    }

    public enum ClientFailureCode
    {
        None = 0,
        ConflictingDuplicate = 2,
        FrameGap = 3,
        SequenceGap = 4,
        TickRegression = 5,
        JournalCommitmentMismatch = 7,
        RegistrationMissing = 8,
        RegistrationMismatch = 9,
        TargetMissing = 10,
        TargetRevisionMismatch = 11,
        TargetTombstoned = 12,
        TargetScopeMismatch = 13,
        HandlerRejected = 14,
        HandlerThrew = 15,
        EpochConflict = 16,
        EpochNotBound = 17,
        SnapshotLoadFailed = 18,
        SnapshotValidationFailed = 19,
        TailPageMismatch = 20,
        ReadyProofMismatch = 21,
        InvalidStateTransition = 22,
        HostBindingMismatch = 23,
        PayloadDecodeFailed = 24,
        TickStartMismatch = 25,
        TickCompletionMismatch = 26,
        StateHashFailed = 28,
        StateHashMismatch = 29,
        BufferCapacityExceeded = 30,
        AuthorityEnvelopeInvalid = 31,
        CheckpointPersistenceFailed = 32
    }

    public sealed class ClientStepResult
    {
        public ClientStepStatus Status { get; }
        public ClientFailureCode FailureCode { get; }
        public string Detail { get; }
        public bool CanMutate => Status == ClientStepStatus.Ready;
        public bool IsFailure => Status == ClientStepStatus.Frozen || Status == ClientStepStatus.Terminal;

        private ClientStepResult(
            ClientStepStatus status,
            ClientFailureCode failureCode,
            string detail)
        {
            Status = status;
            FailureCode = failureCode;
            Detail = detail ?? string.Empty;
        }

        public static ClientStepResult Of(ClientStepStatus status)
        {
            if (status == ClientStepStatus.Frozen || status == ClientStepStatus.Terminal)
                throw new ArgumentOutOfRangeException(nameof(status));
            return new ClientStepResult(status, ClientFailureCode.None, string.Empty);
        }

        public static ClientStepResult Freeze(ClientFailureCode code, string detail)
            => Failure(ClientStepStatus.Frozen, code, detail);

        public static ClientStepResult Terminal(ClientFailureCode code, string detail)
            => Failure(ClientStepStatus.Terminal, code, detail);

        private static ClientStepResult Failure(
            ClientStepStatus status,
            ClientFailureCode code,
            string detail)
        {
            if (code == ClientFailureCode.None)
                throw new ArgumentOutOfRangeException(nameof(code));
            if (string.IsNullOrWhiteSpace(detail))
                throw new ArgumentException("Failure detail is required.", nameof(detail));
            return new ClientStepResult(status, code, detail);
        }
    }
}
