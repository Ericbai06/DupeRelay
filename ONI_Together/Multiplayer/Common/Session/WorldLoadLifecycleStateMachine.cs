using System;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class WorldLoadLifecycleStateMachine
    {
        private readonly object _gate = new object();
        private long _nextOperationGeneration;
        private WorldLoadLifecycleState _state = WorldLoadLifecycleState.Idle;

        public WorldLoadLifecycleState State
        {
            get { lock (_gate) return _state; }
        }

        public WorldLoadTransitionResult TryBegin(
            WorldLoadLifecycleRole role,
            SnapshotGeneration? snapshotGeneration)
        {
            lock (_gate)
            {
                string validationFailure = ValidateAdmission(role, snapshotGeneration);
                if (validationFailure.Length != 0)
                    return Failed(validationFailure);
                if (_state.Phase != WorldLoadLifecyclePhase.Idle)
                    return Failed(
                        "A world-load operation must be reset to Idle before another can begin.");
                if (_nextOperationGeneration == long.MaxValue)
                    return Failed("World-load operation generations are exhausted.");

                var operation = new WorldLoadOperationGeneration(NextGeneration());
                var capability = new WorldLoadCapability(
                    operation, role, snapshotGeneration);
                _state = new WorldLoadLifecycleState(
                    capability, WorldLoadLifecyclePhase.Loading,
                    new WorldLoadLifecycleStateValues(
                        generatedWorld: false,
                        requiresTeardown: false,
                        failureReason: string.Empty));
                return Applied();
            }
        }

        public WorldLoadTransitionResult TryMarkWorldLoaded(
            WorldLoadCapability capability,
            bool generatedWorld)
        {
            lock (_gate)
            {
                string mismatch = MatchFailure(
                    capability, WorldLoadLifecyclePhase.Loading);
                if (mismatch.Length != 0) return Failed(mismatch);
                if (generatedWorld && RejectsGeneratedWorld(capability.Role))
                    return FailActive(capability, "Canonical loads cannot use a generated world.");
                _state = _state.WithGeneratedWorld(
                    WorldLoadLifecyclePhase.AwaitingWorldSpawn,
                    generatedWorld);
                return Applied();
            }
        }

        public WorldLoadTransitionResult TryBeginContinuation(
            WorldLoadCapability capability)
            => MoveExact(
                capability,
                WorldLoadLifecyclePhase.AwaitingWorldSpawn,
                WorldLoadLifecyclePhase.Continuing);

        public WorldLoadTransitionResult TryCompleteContinuation(
            WorldLoadCapability capability)
        {
            if (capability == null)
                return FailedThreadSafe("A capability is required.");
            if (capability.Role != WorldLoadLifecycleRole.Standalone
                && capability.Role != WorldLoadLifecycleRole.HostBootstrap)
            {
                return FailedThreadSafe(
                    "Snapshot operations cannot bypass ordered tail or quorum continuation.");
            }
            return MoveExact(
                capability,
                WorldLoadLifecyclePhase.Continuing,
                WorldLoadLifecyclePhase.Completed);
        }

        public WorldLoadTransitionResult TryAdvanceCanonicalContinuation(
            WorldLoadCapability capability)
        {
            if (capability == null) return FailedThreadSafe("A capability is required.");
            WorldLoadLifecyclePhase next;
            if (capability.Role == WorldLoadLifecycleRole.HostCanonicalReload)
                next = WorldLoadLifecyclePhase.AwaitingReloadQuorum;
            else if (capability.Role == WorldLoadLifecycleRole.ClientCanonicalReload)
                next = WorldLoadLifecyclePhase.AwaitingTailReplay;
            else
                return FailedThreadSafe("The capability is not for a canonical reload.");
            return MoveExact(
                capability, WorldLoadLifecyclePhase.Continuing, next);
        }

        public WorldLoadTransitionResult TryAdvanceTailReplay(
            WorldLoadCapability capability)
        {
            if (capability == null) return FailedThreadSafe("A capability is required.");
            WorldLoadLifecyclePhase expected;
            if (capability.Role == WorldLoadLifecycleRole.HostCanonicalReload)
                expected = WorldLoadLifecyclePhase.AwaitingReloadQuorum;
            else if (capability.Role == WorldLoadLifecycleRole.ClientSnapshot)
                expected = WorldLoadLifecyclePhase.Continuing;
            else
                return FailedThreadSafe("The capability cannot enter ordered tail replay.");
            return MoveExact(
                capability, expected, WorldLoadLifecyclePhase.AwaitingTailReplay);
        }

        public WorldLoadTransitionResult TryCompleteTailReplay(
            WorldLoadCapability capability)
        {
            if (capability == null) return FailedThreadSafe("A capability is required.");
            if (!ConsumesTailReplay(capability.Role))
                return FailedThreadSafe("The capability is not awaiting final Ready.");
            return MoveExact(
                capability,
                WorldLoadLifecyclePhase.AwaitingTailReplay,
                WorldLoadLifecyclePhase.Completed);
        }

        public WorldLoadTransitionResult TryCompleteCanonicalReload(
            WorldLoadCapability capability)
        {
            if (capability == null) return FailedThreadSafe("A capability is required.");
            if (capability.Role != WorldLoadLifecycleRole.HostCanonicalReload
                && capability.Role != WorldLoadLifecycleRole.ClientCanonicalReload)
                return FailedThreadSafe("The capability is not awaiting canonical completion.");
            return MoveExact(
                capability,
                WorldLoadLifecyclePhase.AwaitingTailReplay,
                WorldLoadLifecyclePhase.Completed);
        }

        public WorldLoadTransitionResult TryFail(
            WorldLoadCapability capability,
            string reason)
        {
            lock (_gate)
            {
                string mismatch = CapabilityFailure(capability);
                if (mismatch.Length != 0) return Failed(mismatch);
                if (_state.Phase == WorldLoadLifecyclePhase.Failed)
                    return Applied();
                if (!_state.IsActive)
                    return Failed("The world-load operation is not active.");
                return FailActive(capability, reason);
            }
        }

        public WorldLoadTransitionResult TryReset(
            WorldLoadCapability capability,
            bool transportTeardownComplete)
        {
            lock (_gate)
            {
                string mismatch = CapabilityFailure(capability);
                if (mismatch.Length != 0) return Failed(mismatch);
                if (_state.Phase != WorldLoadLifecyclePhase.Completed
                    && _state.Phase != WorldLoadLifecyclePhase.Failed)
                    return Failed("The world-load operation is not terminal.");
                if (_state.RequiresTeardown && !transportTeardownComplete)
                    return Failed("The world-load operation still owns transport.");
                _state = WorldLoadLifecycleState.Idle;
                return Applied();
            }
        }

        /// <summary>
        /// Returns a finished operation to Idle when its session is torn down
        /// and the fence that owned its capability is already gone.
        /// </summary>
        /// <remarks>
        /// <see cref="TryReset"/> needs the capability, which only the owning
        /// fence holds. The host fence grew a ResetAfterTeardown for exactly
        /// this; the client fence never did and is discarded with its session,
        /// so a client's completed load left this machine Completed for the
        /// life of the process and the next join was refused with "a world-load
        /// operation must be reset to Idle before another can begin" -- one join
        /// per launch. Only reaches a terminal operation, so it cannot abandon
        /// one that is still running.
        /// </remarks>
        public WorldLoadTransitionResult ResetTerminalAfterSessionTeardown()
        {
            lock (_gate)
            {
                if (_state.Phase != WorldLoadLifecyclePhase.Completed
                    && _state.Phase != WorldLoadLifecyclePhase.Failed)
                    return Failed("The world-load operation is not terminal.");
                _state = WorldLoadLifecycleState.Idle;
                return Applied();
            }
        }

        public bool Matches(WorldLoadLifecycleMatch expected)
        {
            if (expected == null) throw new ArgumentNullException(nameof(expected));
            lock (_gate)
                return MatchFailure(expected.Capability, expected.Phase).Length == 0;
        }

        private WorldLoadTransitionResult MoveExact(
            WorldLoadCapability capability,
            WorldLoadLifecyclePhase expected,
            WorldLoadLifecyclePhase next)
        {
            lock (_gate)
            {
                string mismatch = MatchFailure(capability, expected);
                if (mismatch.Length != 0) return Failed(mismatch);
                _state = _state.WithPhase(next);
                return Applied();
            }
        }

        private WorldLoadTransitionResult FailActive(
            WorldLoadCapability capability,
            string reason)
        {
            string normalized = string.IsNullOrWhiteSpace(reason)
                ? "world load failed"
                : reason.Trim();
            bool requiresTeardown = RequiresTeardown(capability.Role);
            _state = _state.WithFailure(
                WorldLoadLifecyclePhase.Failed,
                requiresTeardown,
                normalized);
            return Applied();
        }

        private string MatchFailure(
            WorldLoadCapability capability,
            WorldLoadLifecyclePhase expected)
        {
            string capabilityFailure = CapabilityFailure(capability);
            if (capabilityFailure.Length != 0) return capabilityFailure;
            return _state.Phase == expected
                ? string.Empty
                : "The world-load phase does not match the transition.";
        }

        private string CapabilityFailure(WorldLoadCapability capability)
        {
            if (capability == null) return "A capability is required.";
            if (_state.Capability == null) return "No world-load operation is active.";
            return _state.Capability.Equals(capability)
                ? string.Empty
                : "The world-load capability is stale or does not match.";
        }

        private WorldLoadTransitionResult FailedThreadSafe(string failure)
        {
            lock (_gate) return Failed(failure);
        }

        private WorldLoadTransitionResult Applied()
            => new WorldLoadTransitionResult(true, _state, string.Empty);
        private WorldLoadTransitionResult Failed(string failure)
            => new WorldLoadTransitionResult(false, _state, failure);

        private long NextGeneration()
        {
            _nextOperationGeneration = checked(_nextOperationGeneration + 1);
            return _nextOperationGeneration;
        }

        private static string ValidateAdmission(
            WorldLoadLifecycleRole role,
            SnapshotGeneration? snapshotGeneration)
        {
            if (!Enum.IsDefined(typeof(WorldLoadLifecycleRole), role)
                || role == WorldLoadLifecycleRole.None)
                return "A world-load role is required.";
            bool snapshotRequired = RequiresSnapshot(role);
            if (snapshotRequired != snapshotGeneration.HasValue)
                return snapshotRequired
                    ? "The world-load role requires a positive snapshot generation."
                    : "The world-load role must not carry a snapshot generation.";
            return string.Empty;
        }

        private static bool RequiresSnapshot(WorldLoadLifecycleRole role)
            => role == WorldLoadLifecycleRole.ClientSnapshot
                || role == WorldLoadLifecycleRole.ClientCanonicalReload
                || role == WorldLoadLifecycleRole.HostCanonicalReload;
        private static bool RejectsGeneratedWorld(WorldLoadLifecycleRole role)
            => RequiresSnapshot(role);
        private static bool RequiresTeardown(WorldLoadLifecycleRole role)
            => RequiresSnapshot(role);
        private static bool ConsumesTailReplay(WorldLoadLifecycleRole role)
            => role == WorldLoadLifecycleRole.ClientSnapshot
                || role == WorldLoadLifecycleRole.ClientCanonicalReload
                || role == WorldLoadLifecycleRole.HostCanonicalReload;
    }
}
