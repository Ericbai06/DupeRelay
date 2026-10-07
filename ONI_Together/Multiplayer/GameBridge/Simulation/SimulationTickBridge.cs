using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public sealed class SimulationTickLease
    {
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long LastExecutedSequence { get; }
        public CanonicalNativeStepPlan NativeStepPlan { get; }

        public SimulationTickLease(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long lastExecutedSequence,
            CanonicalNativeStepPlan nativeStepPlan)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            LastExecutedSequence = lastExecutedSequence;
            NativeStepPlan = nativeStepPlan
                ?? throw new ArgumentNullException(nameof(nativeStepPlan));
        }
    }

    public abstract class NativeSimulationInvocation
    {
        private NativeSimulationInvocation() { }

        public sealed class OrdinaryNativeCall : NativeSimulationInvocation { }

        public sealed class ArmedCanonicalPlan : NativeSimulationInvocation
        {
            public CanonicalNativeStepPlan Plan { get; }

            public ArmedCanonicalPlan(CanonicalNativeStepPlan plan)
            {
                Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            }
        }
    }

    public abstract class SimulationTickStart
    {
        private SimulationTickStart() { }

        public sealed class PassThrough : SimulationTickStart { }

        public sealed class Skip : SimulationTickStart { }

        public sealed class Execute : SimulationTickStart
        {
            public SimulationTickLease Lease { get; }

            public Execute(SimulationTickLease lease)
            {
                Lease = lease ?? throw new ArgumentNullException(nameof(lease));
            }
        }
    }

    public interface ISimulationLoopSink
    {
        SimulationTickStart Begin(NativeSimulationInvocation invocation);
        void Complete(SimulationTickLease lease);
        void Abort(SimulationTickLease lease, Exception error);
    }

    internal interface INativeExecutionCompletionPort
    {
        void CompleteNativeExecution(SimulationTickLease lease);
    }

    public interface ICanonicalNativeStepPlanPort
    {
        void Arm(CanonicalNativeStepPlan plan);
        void Clear();
    }

    public interface ICanonicalNativeSimulationExecutionPort
    {
        void ExecuteArmedCanonicalPlan(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan);
    }

    public interface ICanonicalNativeSimulationStatePort :
        ICanonicalNativeStepPlanPort,
        ICanonicalNativeSimulationSnapshotPort
    {
        NativeSimulationInvocation CreateInvocation();
        void BeginExecution(SimulationTickLease lease, ref float deltaTime);
        void CompleteExecution(SimulationTickLease lease);
        void AbortExecution(SimulationTickLease lease);
        CanonicalNativeSimulationState Capture();
        void Restore(CanonicalNativeSimulationState state);
    }

    public sealed class CanonicalNativeSimulationState
    {
        public float SimDeltaTime { get; }
        public int SimSubTick { get; }
        public bool HasFirstSimTickRun { get; }
        public bool GameplayPaused { get; }
        public CanonicalNativeStepPlan CurrentPlan { get; }
        public ImmutablePayload StateMachineBucketCursors { get; }

        public CanonicalNativeSimulationState(
            float simDeltaTime,
            int simSubTick,
            bool hasFirstSimTickRun,
            CanonicalNativeStepPlan currentPlan,
            ImmutablePayload stateMachineBucketCursors,
            bool gameplayPaused = false)
        {
            if (float.IsNaN(simDeltaTime) || float.IsInfinity(simDeltaTime)
                || simDeltaTime < 0f)
                throw new ArgumentOutOfRangeException(nameof(simDeltaTime));
            if (simSubTick < 0)
                throw new ArgumentOutOfRangeException(nameof(simSubTick));
            SimDeltaTime = simDeltaTime;
            SimSubTick = simSubTick;
            HasFirstSimTickRun = hasFirstSimTickRun;
            GameplayPaused = gameplayPaused;
            CurrentPlan = currentPlan
                ?? throw new ArgumentNullException(nameof(currentPlan));
            StateMachineBucketCursors = stateMachineBucketCursors == null
                ? throw new ArgumentNullException(nameof(stateMachineBucketCursors))
                : new ImmutablePayload(stateMachineBucketCursors.ToArray());
        }
    }

    public sealed class SimulationTickState
    {
        public long CurrentTick { get; }
        public long ConfirmedTick { get; }

        public SimulationTickState(
            long currentTick,
            long confirmedTick)
        {
            if (currentTick < 0)
                throw new ArgumentOutOfRangeException(nameof(currentTick));
            if (confirmedTick < 0 || confirmedTick > currentTick)
                throw new ArgumentOutOfRangeException(nameof(confirmedTick));
            CurrentTick = currentTick;
            ConfirmedTick = confirmedTick;
        }
    }

    public sealed class SimulationTickBridge
    {
        private SimulationTickState _state;

        public SimulationTickBridge(SimulationTickState initialState)
        {
            _state = initialState ?? throw new ArgumentNullException(nameof(initialState));
        }

        public SimulationTickState Capture() => _state;

        public void ExecuteNextTick()
        {
            if (_state.CurrentTick == long.MaxValue)
                throw new OverflowException("Simulation tick is exhausted.");
            long next = _state.CurrentTick + 1;
            _state = new SimulationTickState(
                next,
                _state.ConfirmedTick);
        }

        public void Confirm(long confirmedTick)
        {
            if (confirmedTick < _state.ConfirmedTick || confirmedTick > _state.CurrentTick)
                throw new ArgumentOutOfRangeException(nameof(confirmedTick));
            _state = new SimulationTickState(
                _state.CurrentTick,
                confirmedTick);
        }

        public void Restore(SimulationTickState state)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }
    }
}
