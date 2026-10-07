using ONI_Together.Multiplayer.Common.Recovery;

namespace ONI_Together.HeadlessTests;

internal static class SessionFailurePolicyTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS session failure policy");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL session failure policy: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        foreach (bool trustedHost in new[] { false, true })
        foreach (bool checkpoint in new[] { false, true })
        {
            Expect(SessionFailureKind.ProposalRejected, false, trustedHost,
                checkpoint, SessionRecoveryAction.RejectProposal);
            Expect(SessionFailureKind.ProposalRejected, true, trustedHost,
                checkpoint, checkpoint
                    ? SessionRecoveryAction.RestoreTrustedCheckpoint
                    : SessionRecoveryAction.PauseForUser);

            foreach (bool committed in new[] { false, true })
            {
                // An execution exception invalidates current host state even
                // when no command was marked committed by its caller.
                Expect(SessionFailureKind.HostExecutionFailed, committed,
                    trustedHost, checkpoint, checkpoint
                        ? SessionRecoveryAction.RestoreTrustedCheckpoint
                        : SessionRecoveryAction.PauseForUser);
                foreach (var kind in new[] { SessionFailureKind.ClientStateMismatch,
                    SessionFailureKind.TransportInterrupted })
                    Expect(kind, committed, trustedHost, checkpoint, trustedHost
                        ? SessionRecoveryAction.ReloadHostSnapshot
                        : SessionRecoveryAction.PauseForUser);

                foreach (var kind in new[] { SessionFailureKind.IncompatibleVersion,
                    SessionFailureKind.InvalidSnapshot, SessionFailureKind.ProtocolViolation,
                    SessionFailureKind.Unknown, (SessionFailureKind)int.MaxValue })
                    Expect(kind, committed, trustedHost, checkpoint,
                        SessionRecoveryAction.PauseForUser);
            }
        }
    }

    private static void Expect(SessionFailureKind kind, bool committed,
        bool trustedHost, bool checkpoint, SessionRecoveryAction expected)
    {
        var actual = SessionFailurePolicy.Classify(kind, committed, trustedHost, checkpoint);
        if (actual != expected)
            throw new InvalidOperationException(
                $"{kind} (committed={committed}, host={trustedHost}, checkpoint={checkpoint}) "
                + $"selected {actual}, expected {expected}.");
    }
}
