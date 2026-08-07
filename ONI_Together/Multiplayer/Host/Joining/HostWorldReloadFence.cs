using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostWorldReloadFence
    {
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadCapability _capability;
        private HostCanonicalReloadCompletion _completion;

        public WorldLoadLifecycleState State => _lifecycle.State;
        public WorldLoadCapability Capability => _capability;

        public HostWorldReloadFence(WorldLoadLifecycleStateMachine lifecycle)
        {
            _lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        public WorldLoadTransitionResult Begin(
            SnapshotGeneration snapshotGeneration)
        {
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            WorldLoadTransitionResult result = _lifecycle.TryBegin(
                WorldLoadLifecycleRole.HostCanonicalReload,
                snapshotGeneration);
            if (result.Succeeded)
                _capability = result.Capability;
            return result;
        }

        public WorldLoadTransitionResult MarkWorldLoaded()
            => _lifecycle.TryMarkWorldLoaded(
                RequireCapability(), generatedWorld: false);

        public WorldLoadTransitionResult BeginContinuation()
            => _lifecycle.TryBeginContinuation(RequireCapability());

        public WorldLoadTransitionResult AdvanceToReloadQuorum()
            => _lifecycle.TryAdvanceCanonicalContinuation(
                RequireCapability());

        public WorldLoadTransitionResult AdvanceToTailReplay()
            => _lifecycle.TryAdvanceTailReplay(RequireCapability());

        public HostCanonicalReloadCompletion CompleteCanonicalReload()
        {
            if (_completion != null) return _completion;
            WorldLoadTransitionResult result =
                _lifecycle.TryCompleteCanonicalReload(RequireCapability());
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    "Host canonical reload could not complete: " + result.Failure);
            _completion = new HostCanonicalReloadCompletion(
                this, RequireCapability());
            return _completion;
        }

        public WorldLoadTransitionResult Fail(string detail)
            => _lifecycle.TryFail(RequireCapability(), detail);

        private WorldLoadCapability RequireCapability()
            => _capability ?? throw new InvalidOperationException(
                "Host canonical reload has not begun.");

        internal void ConsumeCompletion(HostCanonicalReloadCompletion completion)
        {
            if (!ReferenceEquals(_completion, completion))
                throw new InvalidOperationException(
                    "Host canonical reload completion is stale or belongs to another fence.");
            WorldLoadLifecycleState state = _lifecycle.State;
            if (state.Phase != WorldLoadLifecyclePhase.Completed
                || state.Role != WorldLoadLifecycleRole.HostCanonicalReload
                || state.Capability == null
                || !ReferenceEquals(state.Capability, completion.Capability))
            {
                throw new InvalidOperationException(
                    "Host canonical reload completion is not the exact completed operation.");
            }
        }
    }

    public sealed class HostCanonicalReloadCompletion
        : IHostWorldLoadCompletion
    {
        private readonly object _gate = new object();
        private readonly HostWorldReloadFence _owner;
        private bool _consumed;

        internal WorldLoadCapability Capability { get; }
        public WorldLoadLifecycleRole Role => Capability.Role;
        public WorldLoadOperationGeneration OperationGeneration
            => Capability.OperationGeneration;

        internal HostCanonicalReloadCompletion(
            HostWorldReloadFence owner,
            WorldLoadCapability capability)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Capability = capability
                ?? throw new ArgumentNullException(nameof(capability));
            if (Capability.Role != WorldLoadLifecycleRole.HostCanonicalReload
                || !Capability.SnapshotGeneration.HasValue)
            {
                throw new ArgumentException(
                    "Host canonical reload completion requires a snapshot-bound capability.",
                    nameof(capability));
            }
        }

        public bool IsSameOperationAs(WorldLoadCapability nativeCapability)
            => nativeCapability != null && ReferenceEquals(Capability, nativeCapability);

        public void ConsumeForGenesis()
        {
            lock (_gate)
            {
                if (_consumed)
                    throw new InvalidOperationException(
                        "Host canonical reload completion was already consumed by a genesis bind.");
                _owner.ConsumeCompletion(this);
                _consumed = true;
            }
        }
    }
}
