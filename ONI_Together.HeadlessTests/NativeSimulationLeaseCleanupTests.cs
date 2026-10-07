using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;

internal static class NativeSimulationLeaseCleanupTests
{
    internal static int RunCli()
    {
        try
        {
            CompleteFailureReleasesNativeLeaseWithoutMaskingCause();
            AbortFailureStillReleasesExactNativeLease();
            Console.WriteLine("PASS native simulation lease cleanup");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL native simulation lease cleanup: " + error);
            return 1;
        }
    }

    private static void CompleteFailureReleasesNativeLeaseWithoutMaskingCause()
    {
        var native = new LeaseTrackingNativeState();
        var expected = new TestCompletionException("expected completion failure");
        var sink = new ThrowingCompletionSink(expected);
        var adapter = new NativeSimulationLoopAdapter(sink, native);

        float deltaTime = 0.016f;
        var start = adapter.BeginSimEveryTick(ref deltaTime)
            as SimulationTickStart.Execute
            ?? throw Failure("first native tick did not acquire a lease");
        Exception actual = Capture(
            () => adapter.CompleteSimEveryTick(start.Lease));

        Require(ReferenceEquals(expected, actual),
            "completion failure was masked: " + actual.GetType().Name);
        Require(!native.IsActive,
            "sink completion failure stranded the native state lease");
        RequireEqual(1, native.AbortCount,
            "native state abort count after failed completion");

        deltaTime = 0.016f;
        Require(adapter.BeginSimEveryTick(ref deltaTime)
                is SimulationTickStart.Execute,
            "a later native tick could not acquire a lease");
    }

    private static Exception Capture(Action action)
    {
        try { action(); }
        catch (Exception error) { return error; }
        throw Failure("completion unexpectedly succeeded");
    }

    private static void AbortFailureStillReleasesExactNativeLease()
    {
        foreach (bool nativeAlsoThrows in new[] { false, true })
        {
            var native = new LeaseTrackingNativeState();
            var expected = new TestCompletionException("detached sink rejects abort");
            var secondary = new TestCompletionException("secondary native abort failure");
            native.AbortFailure = nativeAlsoThrows ? secondary : null;
            var sink = new ThrowingCompletionSink(expected) { AbortFailure = expected };
            var adapter = new NativeSimulationLoopAdapter(sink, native);
            float dt = 0.016f;
            var start = adapter.BeginSimEveryTick(ref dt) as SimulationTickStart.Execute
                ?? throw Failure("abort fixture did not acquire native lease");
            var terminalCause = new TestCompletionException("original terminal cause");
            Exception actual = Capture(() => adapter.AbortSimEveryTick(start.Lease, terminalCause));
            Require(ReferenceEquals(expected, actual), "secondary native abort masked sink failure");
            Require(ReferenceEquals(start.Lease, sink.AbortedLease)
                && ReferenceEquals(terminalCause, sink.AbortedBecause), "abort did not preserve exact lease/terminal cause");
            Require(!native.IsActive, "sink abort failure stranded native lease");
            RequireEqual(1, native.AbortCount, "native abort must be attempted exactly once");
            native.AbortFailure = null;
            Require(adapter.BeginSimEveryTick(ref dt) is SimulationTickStart.Execute,
                "adapter cleanup did not permit next restored native lease");
        }
    }

    private static InvalidOperationException Failure(string detail)
        => new("native simulation lease cleanup contract violation: " + detail);

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }

    private static void RequireEqual<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw Failure(label + $": expected={expected}; actual={actual}");
    }

    private sealed class ThrowingCompletionSink : ISimulationLoopSink
    {
        private readonly Exception _completionFailure;
        private long _tick;
        internal Exception? AbortFailure { get; set; }
        internal SimulationTickLease? AbortedLease { get; private set; }
        internal Exception? AbortedBecause { get; private set; }

        internal ThrowingCompletionSink(Exception completionFailure)
        {
            _completionFailure = completionFailure;
        }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            var lease = new SimulationTickLease(
                new CanonicalEpochGeneration(1),
                _tick++,
                lastExecutedSequence: 0,
                new CanonicalNativeStepPlan(1, 0.016f));
            return new SimulationTickStart.Execute(lease);
        }

        public void Complete(SimulationTickLease lease)
            => throw _completionFailure;

        public void Abort(SimulationTickLease lease, Exception error)
        {
            AbortedLease = lease;
            AbortedBecause = error;
            if (AbortFailure != null) throw AbortFailure;
        }
    }

    private sealed class LeaseTrackingNativeState
        : ICanonicalNativeSimulationStatePort
    {
        private SimulationTickLease? _active;
        public bool IsActive => _active != null;
        public int AbortCount { get; private set; }
        internal Exception? AbortFailure { get; set; }
        public bool HasCompletedNativeStepPlan => false;
        public string ContributorId => "test.native";
        public IReadOnlyStateHashContributor SimStepContributor => this;
        public IReadOnlyList<IReadOnlyStateHashContributor> SplitContributors
            => Array.Empty<IReadOnlyStateHashContributor>();
        public IReadOnlyList<IReadOnlyStateHashContributor> ObservationContributors
            => Array.Empty<IReadOnlyStateHashContributor>();

        public NativeSimulationInvocation CreateInvocation()
            => new NativeSimulationInvocation.OrdinaryNativeCall();

        public void BeginExecution(
            SimulationTickLease lease,
            ref float deltaTime)
        {
            if (_active != null)
                throw Failure("native state already has an active lease");
            _active = lease;
        }

        public void CompleteExecution(SimulationTickLease lease)
            => Release(lease);

        public void AbortExecution(SimulationTickLease lease)
        {
            Release(lease);
            AbortCount++;
            if (AbortFailure != null) throw AbortFailure;
        }

        private void Release(SimulationTickLease lease)
        {
            if (!ReferenceEquals(_active, lease))
                throw Failure("native state lease identity changed");
            _active = null;
        }

        public void Arm(CanonicalNativeStepPlan plan)
            => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public CanonicalNativeStepPlan AbandonArmedPlanForWorldLoad()
            => throw new NotSupportedException();
        public CanonicalNativeSimulationState Capture()
            => throw new NotSupportedException();
        public void Restore(CanonicalNativeSimulationState state)
            => throw new NotSupportedException();
        public NativeSimulationState CaptureNativeSimulationState()
            => throw new NotSupportedException();
        public void ValidateNativeSimulationState(NativeSimulationState state)
            => throw new NotSupportedException();
        public void RestoreNativeSimulationState(NativeSimulationState state)
            => throw new NotSupportedException();
        public ImmutablePayload CaptureCanonicalState()
            => new(new byte[] { 1 });
    }

    private sealed class TestCompletionException : Exception
    {
        internal TestCompletionException(string message) : base(message)
        {
        }
    }
}
