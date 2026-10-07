namespace ONI_Together.Multiplayer.Common.Recovery
{
    public enum SessionFailureKind
    {
        Unknown = 0,
        ProposalRejected = 1,
        TransportInterrupted = 2,
        ClientStateMismatch = 3,
        HostExecutionFailed = 4,
        IncompatibleVersion = 5,
        InvalidSnapshot = 6,
        ProtocolViolation = 7
    }

    public enum SessionRecoveryAction
    {
        PauseForUser = 0,
        RejectProposal = 1,
        ReloadHostSnapshot = 2,
        RestoreTrustedCheckpoint = 3
    }

    /// <summary>
    /// Classifies the recovery boundary, without resuming a simulator or
    /// asserting that an available snapshot has passed its restore checks.
    /// The caller supplies trust established by the current authority and
    /// checkpoint validation; exception text is never a source of trust.
    /// </summary>
    public static class SessionFailurePolicy
    {
        public static SessionRecoveryAction Classify(
            SessionFailureKind kind,
            bool commandCommitted,
            bool hostStateTrusted,
            bool hasTrustedCheckpoint)
        {
            switch (kind)
            {
                case SessionFailureKind.ProposalRejected:
                    // Once published, a failed operation can no longer be
                    // refused locally, even if it reports an ordinary reason
                    // such as a missing target or an occupied cell.
                    if (!commandCommitted)
                        return SessionRecoveryAction.RejectProposal;
                    return CheckpointOrPause(hasTrustedCheckpoint);

                case SessionFailureKind.TransportInterrupted:
                case SessionFailureKind.ClientStateMismatch:
                    return hostStateTrusted
                        ? SessionRecoveryAction.ReloadHostSnapshot
                        : SessionRecoveryAction.PauseForUser;

                case SessionFailureKind.HostExecutionFailed:
                    // An exception may follow a partial native write. The
                    // failed world's current state cannot become a snapshot
                    // merely because its authority was trusted before entry.
                    return CheckpointOrPause(hasTrustedCheckpoint);

                default:
                    // Bad versions, corrupt material, protocol conflicts and
                    // unknown causes require an explicit choice. Adding a new
                    // cause must not silently broaden automatic recovery.
                    return SessionRecoveryAction.PauseForUser;
            }
        }

        private static SessionRecoveryAction CheckpointOrPause(bool available)
            => available
                ? SessionRecoveryAction.RestoreTrustedCheckpoint
                : SessionRecoveryAction.PauseForUser;
    }
}
