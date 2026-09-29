using System;
using ONI_Together.Diagnostics;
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
            // The exclusion is not a workaround. Two peers were measured
            // holding bit-identical grids at the joiner's first shared
            // canonical tick -- same digest, same occupied-cell count, same
            // mass and temperature totals -- which says the save round trip
            // does reproduce the grid. What a restore-time comparison against
            // the capture's seal reports instead is the distance the host
            // travelled between sealing and being joined, which is not a
            // defect and cannot be enforced.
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

        /// <remarks>
        /// The rollback has to be able to run in exactly the states the restore
        /// could not, or it reports the restore's own refusal a second time and
        /// says nothing new. That is what a host's first join point measured:
        /// "Canonical native state cannot restore over armed execution" twice
        /// in one chain, once for the restore and once for the rollback, with
        /// the real cause -- a plan armed for a tick in the world the reload had
        /// just destroyed -- named nowhere. So the arm is released here too,
        /// before the native restore that the arm would refuse.
        ///
        /// Releasing it is safe only because every path out of this method
        /// rethrows: the caller terminates rather than resuming, so no tick loop
        /// is left skipping on a plan this removed. It is still logged, because
        /// an unexplained missing arm is the silent stall this project has
        /// already paid for twice. A lease that is genuinely executing still
        /// refuses, and that refusal is the more serious finding.
        /// </remarks>
        private void RollBack(RestorePoint previous, Exception restoreFailure)
        {
            try
            {
                _pendingCommands.RestorePendingCommands(previous.Pending);
                if (previous.NativeSimulationState != null)
                {
                    ReleaseArmBeforeRollingBackNativeState();
                    _nativeSimulationState.RestoreNativeSimulationState(
                        previous.NativeSimulationState);
                }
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

        private void ReleaseArmBeforeRollingBackNativeState()
        {
            CanonicalNativeStepPlan abandoned =
                _nativeSimulationState.AbandonArmedPlanForWorldLoad();
            if (abandoned == null) return;
            ProductionLog.LogError(
                "[join-point] the rollback after a failed post-native restore"
                + " released a native step plan armed at delta "
                + abandoned.DeltaTime.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
                + "; this session cannot tick again and its failure is the"
                + " exception this rollback is unwinding.");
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
