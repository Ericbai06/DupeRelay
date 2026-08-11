using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class CanonicalPostNativeDeterministicRestorePort
        : ICanonicalPostNativeDeterministicRestorePort
    {
        private readonly SimulationTickBridge _ticks;
        private readonly ICanonicalNativeSimulationSnapshotPort _nativeSimulationState;
        private readonly ISessionRandomStatePort _random;
        private readonly ISemanticSnapshotSealSource _semanticSeals;
        private readonly IPendingCommandSnapshotPort _pendingCommands;

        public CanonicalPostNativeDeterministicRestorePort(
            SimulationTickBridge ticks,
            ICanonicalNativeSimulationSnapshotPort nativeSimulationState,
            ISessionRandomStatePort random,
            ISemanticSnapshotSealSource semanticSeals,
            IPendingCommandSnapshotPort pendingCommands)
        {
            _ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
            _nativeSimulationState = nativeSimulationState
                ?? throw new ArgumentNullException(nameof(nativeSimulationState));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _semanticSeals = semanticSeals
                ?? throw new ArgumentNullException(nameof(semanticSeals));
            _pendingCommands = pendingCommands
                ?? throw new ArgumentNullException(nameof(pendingCommands));
        }

        public void RestoreWithoutLifecycleAfterNativeLoad(
            CanonicalDeterministicSnapshotState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            SchedulerSnapshot scheduler = DecodeAndValidate(state);
            RestorePoint previous = CaptureRestorePoint();
            try
            {
                Restore(state, scheduler);
                RequireSemanticSeals(state.SemanticSeals);
            }
            catch (Exception restoreFailure)
            {
                RollBack(previous, restoreFailure);
                throw;
            }
        }

        private SchedulerSnapshot DecodeAndValidate(
            CanonicalDeterministicSnapshotState state)
        {
            SchedulerSnapshot scheduler = SimulationSnapshotCodec.DecodeScheduler(
                state.SchedulerState);
            SimulationSnapshotCodec.DecodeRandom(state.RandomState);
            _nativeSimulationState.ValidateNativeSimulationState(
                state.NativeSimulationState);
            _pendingCommands.ValidatePendingCommands(state.PendingCommands);
            RequireSection(state.SemanticSeals, "semantic seals");
            return scheduler;
        }

        private RestorePoint CaptureRestorePoint()
        {
            ImmutablePayload previousRandom = _random.IsBound
                ? _random.CaptureCanonicalSnapshotState()
                : null;
            return new RestorePoint(
                _ticks.Capture(),
                CaptureNativeSimulationState(),
                previousRandom,
                RequireSection(
                    _pendingCommands.CapturePendingCommands(),
                    "pending commands"));
        }

        private void Restore(
            CanonicalDeterministicSnapshotState state,
            SchedulerSnapshot scheduler)
        {
            _ticks.Restore(scheduler.TickState);
            _random.RestoreCanonicalSnapshotState(state.RandomState);
            _nativeSimulationState.RestoreNativeSimulationState(
                state.NativeSimulationState);
            _pendingCommands.RestorePendingCommands(state.PendingCommands);
        }

        private void RequireSemanticSeals(ImmutablePayload expected)
        {
            ImmutablePayload observed = RequireSection(
                _semanticSeals.CaptureSemanticSeals(), "semantic seals");
            // Every contributor the restore actually writes must be reproduced
            // exactly. The world grid is not one of them -- the save load
            // restores it, its bytes are already covered by the snapshot's
            // NativeSaveDigest, and it drifts during the frames a joiner waits
            // for the bucket graph to settle, which made this pass on one run
            // and fail on the next with no code change in between.
            if (!ProductionSemanticSnapshotSealSource
                    .SealsMatchOnRestoredContributors(expected, observed))
            {
                throw new InvalidOperationException(
                    "Post-native deterministic restore did not reproduce semantic"
                    + " seals: "
                    + ProductionSemanticSnapshotSealSource.DescribeSealDifference(
                        expected, observed));
            }
        }

        private void RollBack(RestorePoint previous, Exception restoreFailure)
        {
            try
            {
                _pendingCommands.RestorePendingCommands(previous.Pending);
                if (previous.NativeSimulationState != null)
                    _nativeSimulationState.RestoreNativeSimulationState(
                        previous.NativeSimulationState);
                RestorePreviousRandom(previous.Random);
                _ticks.Restore(previous.Tick);
            }
            catch (Exception rollbackFailure)
            {
                throw new AggregateException(
                    "Post-native deterministic restore and rollback both failed.",
                    restoreFailure,
                    rollbackFailure);
            }
        }

        // A rollback point preserves what the restore is about to overwrite. A
        // joiner's world has never executed a native step, so there is no
        // completed step plan and nothing to preserve -- demanding one here
        // failed every join with "Canonical native state has no completed
        // current plan". Absent is a legitimate previous state, the same way an
        // unbound random stream already is.
        private NativeSimulationState CaptureNativeSimulationState()
            => !_nativeSimulationState.HasCompletedNativeStepPlan
                ? null
                : _nativeSimulationState.CaptureNativeSimulationState()
                    ?? throw new InvalidOperationException(
                        "Native simulation state source returned no state.");

        private void RestorePreviousRandom(ImmutablePayload previousRandom)
        {
            if (previousRandom == null)
                _random.ResetSessionBinding();
            else
                _random.RestoreCanonicalSnapshotState(previousRandom);
        }

        private static ImmutablePayload RequireSection(
            ImmutablePayload payload,
            string section)
            => payload == null || payload.Length == 0
                ? throw new InvalidOperationException(
                    "Canonical snapshot " + section + "source returned no bytes.")
                : payload;

        private sealed class RestorePoint
        {
            internal SimulationTickState Tick { get; }
            internal NativeSimulationState NativeSimulationState { get; }
            internal ImmutablePayload Random { get; }
            internal ImmutablePayload Pending { get; }

            internal RestorePoint(
                SimulationTickState tick,
                NativeSimulationState nativeSimulationState,
                ImmutablePayload random,
                ImmutablePayload pending)
            {
                Tick = tick;
                NativeSimulationState = nativeSimulationState;
                Random = random;
                Pending = pending;
            }
        }
    }
}
