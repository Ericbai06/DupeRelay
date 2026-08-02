using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    public sealed class CanonicalDeterministicStatePort
        : ICanonicalDeterministicStatePort
    {
        private readonly SimulationTickBridge _ticks;
        private readonly ICanonicalNativeSimulationSnapshotPort _nativeSimulationState;
        private readonly ISessionRandomStatePort _random;
        private readonly LifecycleRegistry _lifecycles;
        private readonly ISemanticSnapshotSealSource _semanticSeals;
        private readonly IPendingCommandSnapshotPort _pendingCommands;

        public CanonicalDeterministicStatePort(
            SimulationTickBridge ticks,
            ICanonicalNativeSimulationSnapshotPort nativeSimulationState,
            ISessionRandomStatePort random,
            LifecycleRegistry lifecycles,
            ISemanticSnapshotSealSource semanticSeals,
            IPendingCommandSnapshotPort pendingCommands)
        {
            _ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
            _nativeSimulationState = nativeSimulationState
                ?? throw new ArgumentNullException(nameof(nativeSimulationState));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _semanticSeals = semanticSeals
                ?? throw new ArgumentNullException(nameof(semanticSeals));
            _pendingCommands = pendingCommands
                ?? throw new ArgumentNullException(nameof(pendingCommands));
        }

        public CanonicalDeterministicSnapshotState Capture()
        {
            LifecycleRegistrySnapshot lifecycle = _lifecycles.CaptureSnapshot();
            return new CanonicalDeterministicSnapshotState(
                SimulationSnapshotCodec.EncodeScheduler(_ticks.Capture()),
                _random.CaptureCanonicalSnapshotState(),
                EntitySnapshotCodec.EncodeAllocator(lifecycle.Allocator),
                EntitySnapshotCodec.EncodeLifecycle(lifecycle),
                CaptureNativeSimulationState(),
                RequireSection(
                    _semanticSeals.CaptureSemanticSeals(), "semantic seals"),
                RequireSection(
                    _pendingCommands.CapturePendingCommands(),
                    "pending commands"));
        }

        public CanonicalSnapshotStateObservation Observe()
            => new(Capture());

        public ICanonicalPostNativeDeterministicRestorePort
            CreatePostNativeRestorePort()
            => new CanonicalPostNativeDeterministicRestorePort(
                _ticks,
                _nativeSimulationState,
                _random,
                _semanticSeals,
                _pendingCommands);

        public void Restore(CanonicalDeterministicSnapshotState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            DecodedRestoreState decoded = DecodeAndValidate(state);
            RestorePoint previous = CaptureRestorePoint();
            try
            {
                Apply(state, decoded);
            }
            catch (Exception restoreFailure)
            {
                RollBack(previous, restoreFailure);
                throw;
            }
        }

        private DecodedRestoreState DecodeAndValidate(
            CanonicalDeterministicSnapshotState state)
        {
            SchedulerSnapshot scheduler = SimulationSnapshotCodec
                .DecodeScheduler(state.SchedulerState);
            SimulationSnapshotCodec.DecodeRandom(state.RandomState);
            EntityIdAllocatorSnapshot allocator =
                EntitySnapshotCodec.DecodeAllocator(state.EntityAllocatorState);
            LifecycleRegistrySnapshot lifecycle =
                EntitySnapshotCodec.DecodeLifecycle(state.LifecycleState, allocator);
            _nativeSimulationState.ValidateNativeSimulationState(
                state.NativeSimulationState);
            _pendingCommands.ValidatePendingCommands(state.PendingCommands);
            return new DecodedRestoreState(
                scheduler, lifecycle, state.NativeSimulationState);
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
                _lifecycles.CaptureSnapshot(),
                RequireSection(
                    _pendingCommands.CapturePendingCommands(),
                    "pending commands"));
        }

        private void Apply(
            CanonicalDeterministicSnapshotState state,
            DecodedRestoreState decoded)
        {
            _ticks.Restore(decoded.Scheduler.TickState);
            _random.RestoreCanonicalSnapshotState(state.RandomState);
            _lifecycles.RestoreSnapshot(decoded.Lifecycle);
            _nativeSimulationState.RestoreNativeSimulationState(
                decoded.NativeSimulationState);
            _pendingCommands.RestorePendingCommands(state.PendingCommands);
        }

        private void RollBack(RestorePoint previous, Exception restoreFailure)
        {
            try
            {
                _pendingCommands.RestorePendingCommands(previous.Pending);
                _nativeSimulationState.RestoreNativeSimulationState(
                    previous.NativeSimulationState);
                _lifecycles.RestoreSnapshot(previous.Lifecycle);
                RestorePreviousRandom(previous.Random);
                _ticks.Restore(previous.Tick);
            }
            catch (Exception rollbackFailure)
            {
                throw new AggregateException(
                    "Deterministic snapshot restore and rollback both failed.",
                    restoreFailure, rollbackFailure);
            }
        }

        private NativeSimulationState CaptureNativeSimulationState()
            => _nativeSimulationState.CaptureNativeSimulationState()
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
                    "Canonical snapshot " + section + " source returned no bytes.")
                : payload;

        private sealed class RestorePoint
        {
            internal SimulationTickState Tick { get; }
            internal NativeSimulationState NativeSimulationState { get; }
            internal ImmutablePayload Random { get; }
            internal LifecycleRegistrySnapshot Lifecycle { get; }
            internal ImmutablePayload Pending { get; }

            internal RestorePoint(
                SimulationTickState tick,
                NativeSimulationState nativeSimulationState,
                ImmutablePayload random,
                LifecycleRegistrySnapshot lifecycle,
                ImmutablePayload pending)
            {
                Tick = tick;
                NativeSimulationState = nativeSimulationState;
                Random = random;
                Lifecycle = lifecycle;
                Pending = pending;
            }
        }

        private sealed class DecodedRestoreState
        {
            internal SchedulerSnapshot Scheduler { get; }
            internal LifecycleRegistrySnapshot Lifecycle { get; }
            internal NativeSimulationState NativeSimulationState { get; }

            internal DecodedRestoreState(
                SchedulerSnapshot scheduler,
                LifecycleRegistrySnapshot lifecycle,
                NativeSimulationState nativeSimulationState)
            {
                Scheduler = scheduler;
                Lifecycle = lifecycle;
                NativeSimulationState = nativeSimulationState;
            }
        }
    }
}
