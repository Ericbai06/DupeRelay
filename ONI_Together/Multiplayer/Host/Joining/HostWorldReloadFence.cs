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
            if (!result.Succeeded)
                return result;
            _capability = result.Capability;
            // A completion belongs to the capability it completed. Carrying the
            // previous reload's completion into this one is what stopped a
            // second host in one process: CompleteCanonicalReload handed back
            // the first reload's object, its OperationGeneration no longer
            // matched the world that had just spawned, and the activation was
            // refused as "not exact" -- so nothing was ever armed for the
            // genesis pump and the host sat in HostLoading for good.
            _completion = null;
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
            WorldLoadCapability capability = RequireCapability();
            // Memoised per capability, not per fence: the same reload may ask
            // twice, a later one must never be answered with an earlier one's
            // completion.
            if (_completion != null
                && ReferenceEquals(_completion.Capability, capability))
                return _completion;
            WorldLoadTransitionResult result =
                _lifecycle.TryCompleteCanonicalReload(capability);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    "Host canonical reload could not complete: " + result.Failure);
            _completion = new HostCanonicalReloadCompletion(this, capability);
            return _completion;
        }

        public WorldLoadTransitionResult Fail(string detail)
            => _lifecycle.TryFail(RequireCapability(), detail);

        /// <summary>
        /// Hands the shared world-load lifecycle back to Idle once the session
        /// that owned this reload has been torn down. Returns the failure
        /// detail, or an empty string when there is nothing left to release.
        /// </summary>
        /// <remarks>
        /// This fence had no reset at all, so the lifecycle stayed Completed
        /// for the life of the process: stopping a session freed the session
        /// itself, and the next host was still refused with "a world-load
        /// operation must be reset to Idle before another can begin". One host
        /// per launch, whatever the player did in between.
        /// </remarks>
        public string ResetAfterTeardown()
        {
            WorldLoadCapability capability = _capability;
            if (capability == null) return string.Empty;
            WorldLoadTransitionResult result = _lifecycle.TryReset(
                capability, transportTeardownComplete: true);
            // Dropped either way. The shared lifecycle is routinely already back
            // at Idle by the time a teardown gets here -- the world unload
            // resets it -- and TryReset then answers "No world-load operation
            // is active". Keeping the capability on that answer left the fence
            // still holding a finished operation, and the next host asked it to
            // complete a reload it had no business completing.
            _capability = null;
            _completion = null;
            return result.Succeeded ? string.Empty : result.Failure;
        }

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
