using System;
using ONI_Together.Diagnostics;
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
            Report("Begin", result);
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
            => Report("MarkWorldLoaded", _lifecycle.TryMarkWorldLoaded(
                RequireCapability(), generatedWorld: false));

        public WorldLoadTransitionResult BeginContinuation()
            => Report("BeginContinuation",
                _lifecycle.TryBeginContinuation(RequireCapability()));

        public WorldLoadTransitionResult AdvanceToReloadQuorum()
            => Report("AdvanceToReloadQuorum",
                _lifecycle.TryAdvanceCanonicalContinuation(RequireCapability()));

        public WorldLoadTransitionResult AdvanceToTailReplay()
            => Report("AdvanceToTailReplay",
                _lifecycle.TryAdvanceTailReplay(RequireCapability()));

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
        {
            WorldLoadTransitionResult result =
                _lifecycle.TryFail(RequireCapability(), detail);
            ProductionLog.LogError(
                "[reload-fence] the host world reload failed: " + detail
                + "; " + Describe(result));
            return result;
        }

        /// <summary>
        /// Returns a finished host reload to Idle so the same session can take
        /// another one, which is what a mid-session join point needs.
        /// </summary>
        /// <remarks>
        /// <see cref="WorldLoadLifecycleStateMachine.TryBegin"/> refuses unless
        /// the phase is Idle, and every path back to Idle before this one was
        /// teardown-scoped: this fence's <see cref="ResetAfterTeardown"/>,
        /// HostBootstrapWorldLoadFence.Reset (whose BeginHostBootstrap has no
        /// callers) and ResetTerminalAfterSessionTeardown from
        /// WorldLoadDispatchGate.ResetSession. So a session could reload its
        /// world exactly once.
        ///
        /// Deliberately without ResetAfterTeardown's "already Idle is success"
        /// leniency. There, the world unload routinely gets to Idle first and
        /// the benign answer had to stop crying wolf. Here, already-Idle means
        /// somebody else reset a fence this session still owns, which is a real
        /// defect and must say so.
        /// </remarks>
        public string CompleteAndResetForNextReload()
        {
            WorldLoadCapability capability = _capability;
            if (capability == null)
                return Refuse("the fence holds no capability to reset");
            WorldLoadLifecycleState state = _lifecycle.State;
            if (state.Phase != WorldLoadLifecyclePhase.Completed
                || state.Role != WorldLoadLifecycleRole.HostCanonicalReload)
                return Refuse(
                    "a reload may only be recycled from Completed/"
                    + "HostCanonicalReload, and this one is "
                    + state.Phase + "/" + state.Role);
            WorldLoadTransitionResult result = _lifecycle.TryReset(
                capability, transportTeardownComplete: true);
            if (!result.Succeeded) return Refuse(result.Failure);
            // Dropped for the same reason ResetAfterTeardown drops them: a
            // fence still holding a finished operation answers the next reload
            // with the previous one's completion.
            _capability = null;
            _completion = null;
            ProductionLog.Log(
                "[reload-fence] the host world reload was recycled; the session"
                + " may take another.");
            return string.Empty;
        }

        private string Refuse(string detail)
        {
            ProductionLog.LogError(
                "[reload-fence] refused to recycle the host world reload: "
                + detail);
            return detail;
        }

        /// <summary>
        /// Names every phase this fence moves through, successfully or not.
        /// </summary>
        /// <remarks>
        /// This project has put a host into a permanent HostLoading twice, and
        /// both times the symptom was silence: the fence logged no transition,
        /// so there was no way to tell which phase it stopped in without a rig
        /// cycle. One line per transition is the whole diagnosis.
        /// </remarks>
        private static WorldLoadTransitionResult Report(
            string transition,
            WorldLoadTransitionResult result)
        {
            if (result.Succeeded)
                ProductionLog.Log(
                    "[reload-fence] " + transition + " -> " + Describe(result));
            else
                ProductionLog.LogError(
                    "[reload-fence] " + transition + " refused: "
                    + result.Failure + "; " + Describe(result));
            return result;
        }

        private static string Describe(WorldLoadTransitionResult result)
            => "phase=" + result.State.Phase + " role=" + result.State.Role;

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
            // Already Idle is success, not failure. The shared lifecycle is
            // routinely back at Idle by the time a teardown gets here -- the
            // world unload resets it -- and TryReset then answers "No
            // world-load operation is active", which this reported as "The host
            // world-load fence did not return to Idle". Every host terminate
            // therefore logged a warning announcing a problem whose own detail
            // clause said the condition was fine, 4 of 4 during acceptance.
            // Alarm fatigue on that line is exactly what would hide a fence
            // that really was stuck, so the benign answer is now silent and
            // every other failure -- not terminal, still owns transport, stale
            // capability -- still speaks.
            bool alreadyIdle =
                _lifecycle.State.Phase == WorldLoadLifecyclePhase.Idle;
            WorldLoadTransitionResult result = _lifecycle.TryReset(
                capability, transportTeardownComplete: true);
            // Dropped either way: keeping the capability on the benign answer
            // left the fence still holding a finished operation, and the next
            // host asked it to complete a reload it had no business completing.
            _capability = null;
            _completion = null;
            return result.Succeeded || alreadyIdle
                ? string.Empty
                : result.Failure;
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
