using System.Reflection;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class SessionRecoveryRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS session recovery regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL session recovery regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        var tracker = new Tracker();
        Require(!tracker.Read().IsHoldingWorld, "a new session started held");
        Require(tracker.Request("digest-mismatch", true), "first mismatch was not scheduled");
        Require(tracker.Read().IsActive && tracker.Read().IsHoldingWorld, "scheduled recovery failed to hold world");
        tracker.Complete();
        Require(tracker.Read().Phase == SessionRecoveryPhase.Scheduled, "success before loading released the hold");
        Require(tracker.Start() && !tracker.Start(), "one scheduled attempt was started more than once");
        Require(tracker.Read().Attempt == 1, "first actual attempt was counted incorrectly");
        Require(!tracker.Request("late-packet", true) && tracker.Read().Reason == "digest-mismatch",
            "an in-flight fault replaced or rescheduled the recovery");
        tracker.Complete();
        Require(!tracker.Read().IsHoldingWorld, "verified restoration retained hold");
        Require(tracker.Request("digest-mismatch", true) && tracker.Start(), "second permitted attempt was denied");
        tracker.Complete();
        Require(!tracker.Request("digest-mismatch", true) && tracker.Read().IsPaused
            && tracker.Read().Attempt == 2, "repeated failure restarted an unbounded recovery loop");
        tracker.Complete();
        Require(tracker.Read().IsPaused, "a delayed successful callback resumed paused recovery");
        Require(!tracker.Request("different-error", true) && tracker.Read().IsPaused,
            "an unrelated automatic request silently resumed paused recovery");
        Require(tracker.Retry() && !tracker.Retry() && tracker.Start()
            && tracker.Read().Attempt == 1, "manual retry did not start exactly one fresh budget");
        tracker.Pause("snapshot-integrity-failed");
        Require(tracker.Read().Reason == "snapshot-integrity-failed" && tracker.Read().IsHoldingWorld,
            "snapshot failure lost its diagnostic or released the hold");
        tracker.Complete();
        Require(tracker.Read().IsPaused, "late completion released failed snapshot pause");
        tracker.Clear();
        Require(tracker.Read().Phase == SessionRecoveryPhase.None && tracker.Read().Reason.Length == 0,
            "explicit session exit retained recovery state");
        Require(tracker.Request("digest-mismatch", true) && tracker.Start() && tracker.Read().Attempt == 1,
            "new session inherited old failure budget");
        tracker.Complete();
        Require(!tracker.Request("version-incompatible", false) && tracker.Read().IsPaused,
            "unrecoverable incompatibility was automatically attempted");
        VerifyReasonBudgetsSurviveDifferentFailures();
        VerifyFailedAttemptsRemainBounded();
        VerifyBoundActions();
    }

    private static void VerifyFailedAttemptsRemainBounded()
    {
        var tracker = new Tracker();
        Require(tracker.Request("reconnect", true) && tracker.Start(), "reconnect was not started");
        Require(tracker.Fail("connect timed out", true) && tracker.Read().IsHoldingWorld
            && tracker.Read().Attempt == 1, "first transient failure did not queue one retry");
        Require(!tracker.Fail("late callback", true) && tracker.Read().Reason == "connect timed out",
            "late failure callback overwrote the queued retry");
        Require(tracker.Start() && tracker.Read().Attempt == 2, "retry start did not count the actual attempt");
        Require(!tracker.Fail("another timeout", true) && tracker.Read().IsPaused,
            "transient failure escaped its original reason budget");
        Require(tracker.Retry() && tracker.Start(), "explicit retry was not accepted");
        Require(!tracker.Fail("corrupt snapshot", false) && tracker.Read().IsPaused,
            "non-retryable failure was automatically attempted again");
    }

    private static void VerifyReasonBudgetsSurviveDifferentFailures()
    {
        var tracker = new Tracker();
        foreach (string reason in new[] { "A", "B", "A", "B" })
        {
            Require(tracker.Request(reason, true) && tracker.Start(), "available per-reason budget was denied");
            tracker.Complete();
        }
        Require(!tracker.Request("A", true) && tracker.Read().IsPaused,
            "alternating failures evaded the same-reason retry cap");
    }

    private static void VerifyBoundActions()
    {
        Type type = typeof(SessionRecovery);
        object? Call(string method, params object[] args) => type.GetMethod(method,
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args);
        int retries = 0, exits = 0, previous = 0;
        Call("Clear");
        Call("BindActions", (Action)(() => { retries++; Call("Retry"); }),
            (Action)(() => { exits++; Call("Clear"); }),
            (Action)(() => { previous++; Call("Retry"); }));
        try
        {
            Call("RetryFromPresentation");
            Require(retries == 0, "retry UI fired outside a paused recovery");
            Call("Pause", "test-failure");
            Call("RetryFromPresentation");
            Call("RetryFromPresentation");
            Require(retries == 1 && SessionRecovery.Read().IsActive,
                "double click dispatched duplicate retries");
            Call("Pause", "test-failure");
            Call("ExitFromPresentation");
            Require(exits == 1 && !SessionRecovery.IsHoldingWorld, "exit action did not release ended session");
            Call("Pause", "test-failure");
            Call("PreviousCheckpointFromPresentation");
            Call("PreviousCheckpointFromPresentation");
            Require(previous == 1 && SessionRecovery.Read().IsActive,
                "previous checkpoint selection was ignored or dispatched twice");
            Call("BindActions", (Action)(() => throw new InvalidOperationException("retry failed")), (Action)(() => { }), null!);
            Call("Pause", "test-failure");
            Call("RetryFromPresentation");
            Require(SessionRecovery.Read().IsPaused && SessionRecovery.Read().Reason == "retry failed",
                "failed UI callback escaped or dismissed the pause");
        }
        finally
        {
            Call("Clear");
            Call("BindActions", new object[] { null!, null!, null! });
        }
    }

    private sealed class Tracker
    {
        private readonly Type _type = typeof(SessionRecovery).Assembly.GetType(
            "ONI_Together.Multiplayer.Integration.Runtime.SessionRecoveryTracker", true)!;
        private readonly object _value;
        internal Tracker() => _value = Activator.CreateInstance(_type, true)!;
        private object? Call(string method, params object[] args) => _type.GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_value, args);
        internal bool Request(string reason, bool automaticAllowed) => (bool)Call("Request", reason, automaticAllowed)!;
        internal bool Start() => (bool)Call("TryStartAttempt")!;
        internal bool Retry() => (bool)Call("Retry")!;
        internal bool Fail(string detail, bool retryAllowed) => (bool)Call("FailAttempt", detail, retryAllowed)!;
        internal void Complete() => Call("Complete");
        internal void Pause(string reason) => Call("Pause", reason);
        internal void Clear() => Call("Clear");
        internal SessionRecoverySnapshot Read() => (SessionRecoverySnapshot)Call("Read")!;
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
