using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostBootstrapWorldLoadFence
    {
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadCapability _capability;
        private HostBootstrapWorldLoadCompletion _completion;

        public WorldLoadLifecycleState State => _lifecycle.State;
        public WorldLoadCapability Capability => _capability;

        public HostBootstrapWorldLoadFence(
            WorldLoadLifecycleStateMachine lifecycle)
        {
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        public WorldLoadTransitionResult BeginHostBootstrap()
        {
            WorldLoadTransitionResult result = _lifecycle.TryBegin(
                WorldLoadLifecycleRole.HostBootstrap,
                snapshotGeneration: null);
            if (result.Succeeded)
            {
                _capability = result.Capability;
                _completion = null;
            }
            return result;
        }

        public WorldLoadTransitionResult MarkWorldLoaded(bool generatedWorld)
            => _lifecycle.TryMarkWorldLoaded(
                RequireCapability(),
                generatedWorld);

        public WorldLoadTransitionResult BeginContinuation()
            => _lifecycle.TryBeginContinuation(RequireCapability());

        public HostBootstrapWorldLoadCompletion CompleteBootstrap()
        {
            if (_completion != null) return _completion;
            WorldLoadTransitionResult result = _lifecycle.TryCompleteContinuation(
                RequireCapability());
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    "Host bootstrap world-load continuation could not complete: "
                    + result.Failure);
            _completion = new HostBootstrapWorldLoadCompletion(
                this,
                RequireCapability());
            return _completion;
        }

        public WorldLoadTransitionResult Fail(string detail)
            => _lifecycle.TryFail(RequireCapability(), detail);

        public WorldLoadTransitionResult Reset(bool transportTeardownComplete)
        {
            WorldLoadTransitionResult result = _lifecycle.TryReset(
                RequireCapability(),
                transportTeardownComplete);
            if (result.Succeeded)
            {
                _capability = null;
                _completion = null;
            }
            return result;
        }

        private WorldLoadCapability RequireCapability()
            => _capability ?? throw new InvalidOperationException(
                "Host bootstrap world load has not begun.");

        internal void ConsumeCompletion(
            HostBootstrapWorldLoadCompletion completion)
        {
            if (!ReferenceEquals(_completion, completion))
                throw new InvalidOperationException(
                    "Host bootstrap completion is stale or belongs to another fence.");
            WorldLoadLifecycleState state = _lifecycle.State;
            if (state.Phase != WorldLoadLifecyclePhase.Completed
                || state.Role != WorldLoadLifecycleRole.HostBootstrap
                || state.Capability == null
                || !state.Capability.Equals(completion.Capability))
            {
                throw new InvalidOperationException(
                    "Host bootstrap completion is no longer the exact completed operation.");
            }
        }

    }

    public sealed class HostBootstrapWorldLoadCompletion
        : IHostWorldLoadCompletion
    {
        private readonly object _gate = new object();
        private readonly HostBootstrapWorldLoadFence _owner;
        private bool _consumed;

        internal WorldLoadCapability Capability { get; }
        public WorldLoadLifecycleRole Role => Capability.Role;
        public WorldLoadOperationGeneration OperationGeneration
            => Capability.OperationGeneration;

        internal HostBootstrapWorldLoadCompletion(
            HostBootstrapWorldLoadFence owner,
            WorldLoadCapability capability)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Capability = capability ?? throw new ArgumentNullException(nameof(capability));
            if (Capability.Role != WorldLoadLifecycleRole.HostBootstrap)
                throw new ArgumentException(
                    "Host bootstrap completion requires the host-bootstrap capability.",
                    nameof(capability));
        }

        public bool IsSameOperationAs(WorldLoadCapability nativeCapability)
            => nativeCapability != null && ReferenceEquals(Capability, nativeCapability);

        public void ConsumeForGenesis()
        {
            lock (_gate)
            {
                if (_consumed)
                    throw new InvalidOperationException(
                    "Host bootstrap completion was already consumed by a genesis bind.");
                _owner.ConsumeCompletion(this);
                _consumed = true;
            }
        }
    }
}
