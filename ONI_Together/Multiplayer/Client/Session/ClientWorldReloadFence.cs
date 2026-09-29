using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client.Session
{
    public interface IClientWorldReloadContinuation
    {
        void ContinueAfterWorldReloaded(NativeWorldLoadCompletion completion);
    }

    /// <summary>
    /// A client's half of a canonical join point: the mid-session reload of the
    /// artifact the host cut at the join-point tick.
    /// </summary>
    /// <remarks>
    /// <see cref="WorldLoadLifecycleRole.ClientCanonicalReload"/> was fully
    /// plumbed and had zero producers. RequiresSnapshot, RejectsGeneratedWorld,
    /// RequiresTeardown and ConsumesTailReplay all already list it;
    /// TryAdvanceCanonicalContinuation has a ready Continuing to
    /// AwaitingTailReplay branch for it; and TryCompleteCanonicalReload already
    /// accepts it. Every one of those branches was unreachable. This class is
    /// the producer, and nothing else about the role changed.
    ///
    /// Deliberately not a second entry point on <see cref="ClientWorldLoadFence"/>:
    /// that one owns the cold join and its capability must not be swapped out
    /// from under an in-flight snapshot load. Two fences over one shared
    /// lifecycle state machine is the same arrangement the host already has
    /// between its bootstrap and reload fences.
    /// </remarks>
    public sealed class ClientWorldReloadFence : INativeWorldLoadCompletionSink
    {
        private readonly object _gate = new object();
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadCapability _capability;
        private IClientWorldReloadContinuation _continuation;
        private bool _completionObserved;

        public WorldLoadLifecycleState State => _lifecycle.State;
        public WorldLoadCapability Capability
        {
            get { lock (_gate) return _capability; }
        }

        public ClientWorldReloadFence(WorldLoadLifecycleStateMachine lifecycle)
        {
            _lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        public WorldLoadTransitionResult BeginCanonicalReload(
            SnapshotGeneration snapshotGeneration,
            IClientWorldReloadContinuation continuation)
        {
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (continuation == null)
                throw new ArgumentNullException(nameof(continuation));
            lock (_gate)
            {
                WorldLoadTransitionResult result = _lifecycle.TryBegin(
                    WorldLoadLifecycleRole.ClientCanonicalReload,
                    snapshotGeneration);
                if (result.Succeeded)
                {
                    _capability = result.Capability;
                    _continuation = continuation;
                    _completionObserved = false;
                }
                return Report("BeginCanonicalReload", result);
            }
        }

        public WorldLoadTransitionResult AdvanceToTailReplay()
            => Report("AdvanceToTailReplay",
                _lifecycle.TryAdvanceCanonicalContinuation(RequireCapability()));

        public WorldLoadTransitionResult CompleteCanonicalReload()
            => Report("CompleteCanonicalReload",
                _lifecycle.TryCompleteCanonicalReload(RequireCapability()));

        public WorldLoadTransitionResult Fail(string detail)
        {
            WorldLoadTransitionResult result =
                _lifecycle.TryFail(RequireCapability(), detail);
            ProductionLog.LogError(
                "[client-reload] the client world reload failed: " + detail
                + "; " + Describe(result.State));
            return result;
        }

        /// <summary>
        /// Returns a finished client reload to Idle so the same session can
        /// take another join point.
        /// </summary>
        /// <remarks>
        /// The client fence had no reset at all, which is the defect recorded
        /// on WorldLoadLifecycleStateMachine: a client's completed load left the
        /// shared machine Completed for the life of the process and the next
        /// join was refused, one join per launch. A reload fence with no reset
        /// reproduces that defect per reload instead of per session, so this is
        /// not optional plumbing.
        ///
        /// Like the host's recycle and unlike ResetAfterTeardown, an
        /// already-Idle machine is a refusal rather than a success: nobody else
        /// owns this capability, so finding it gone means something reset a
        /// fence this session still holds.
        /// </remarks>
        public string CompleteAndResetForNextReload()
        {
            lock (_gate)
            {
                WorldLoadCapability capability = _capability;
                if (capability == null)
                    return Refuse("the fence holds no capability to reset");
                WorldLoadLifecycleState state = _lifecycle.State;
                if (state.Phase != WorldLoadLifecyclePhase.Completed
                    || state.Role != WorldLoadLifecycleRole.ClientCanonicalReload)
                    return Refuse(
                        "a client reload may only be recycled from Completed/"
                        + "ClientCanonicalReload, and this one is "
                        + state.Phase + "/" + state.Role);
                WorldLoadTransitionResult result = _lifecycle.TryReset(
                    capability, transportTeardownComplete: true);
                if (!result.Succeeded) return Refuse(result.Failure);
                _capability = null;
                _continuation = null;
                _completionObserved = false;
                ProductionLog.Log(
                    "[client-reload] the client world reload was recycled; the"
                    + " session may take another join point.");
                return string.Empty;
            }
        }

        public void OnWorldSpawned(NativeWorldLoadCompletion completion)
        {
            IClientWorldReloadContinuation continuation;
            WorldLoadCapability capability;
            lock (_gate)
            {
                if (completion == null
                    || _capability == null
                    || !completion.Capability.Equals(_capability)
                    || _completionObserved)
                {
                    string detail =
                        "Native world spawn does not match the active client"
                        + " canonical reload; " + Describe(_lifecycle.State);
                    ProductionLog.LogError("[client-reload] " + detail);
                    throw new InvalidOperationException(detail);
                }
                capability = _capability;
                RequireApplied(Report("MarkWorldLoaded",
                    _lifecycle.TryMarkWorldLoaded(capability, generatedWorld: false)));
                RequireApplied(Report("BeginContinuation",
                    _lifecycle.TryBeginContinuation(capability)));
                _completionObserved = true;
                continuation = _continuation
                    ?? throw new InvalidOperationException(
                        "Client canonical reload continuation is not bound.");
            }
            try
            {
                continuation.ContinueAfterWorldReloaded(completion);
            }
            catch
            {
                _lifecycle.TryFail(
                    capability, "Client canonical reload continuation failed.");
                throw;
            }
        }

        private static void RequireApplied(WorldLoadTransitionResult result)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException(result.Failure);
        }

        private WorldLoadCapability RequireCapability()
        {
            lock (_gate)
                return _capability ?? throw new InvalidOperationException(
                    "Client canonical reload has not begun.");
        }

        private static string Refuse(string detail)
        {
            ProductionLog.LogError(
                "[client-reload] refused to recycle the client world reload: "
                + detail);
            return detail;
        }

        /// <summary>
        /// Names every phase this fence moves through, successfully or not.
        /// </summary>
        /// <remarks>
        /// The refusal a second join point of one session would hit is already
        /// explicit -- "A world-load operation must be reset to Idle before
        /// another can begin" -- and was previously never printed anywhere, so
        /// the symptom was a client that simply stopped. It says why now.
        /// </remarks>
        private static WorldLoadTransitionResult Report(
            string transition,
            WorldLoadTransitionResult result)
        {
            if (result.Succeeded)
                ProductionLog.Log(
                    "[client-reload] " + transition + " -> " + Describe(result.State));
            else
                ProductionLog.LogError(
                    "[client-reload] " + transition + " refused: "
                    + result.Failure + "; " + Describe(result.State));
            return result;
        }

        private static string Describe(WorldLoadLifecycleState state)
            => "phase=" + state.Phase + " role=" + state.Role;
    }
}
