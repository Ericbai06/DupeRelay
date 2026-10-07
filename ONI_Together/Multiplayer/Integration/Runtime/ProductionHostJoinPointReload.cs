using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// The host's own half of a canonical join point: it reloads the artifact
    /// it just published, by the joiner's procedure, on the joiner's bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Maximum symmetry is the whole point, not a preference. The two residues
    /// this mechanism exists to remove are both artifacts of one asymmetry --
    /// the host reached tick T by simulating into it and the joiner reached
    /// tick T by loading it -- so every step the two peers do differently is a
    /// place for that asymmetry to survive. The grids matched precisely because
    /// both peers loaded; dwell differs precisely because only one did.
    /// </para>
    /// <para>
    /// So this uses <see cref="CanonicalSnapshotRestorePort"/>, the same port
    /// ProductionClientSnapshotLoaderFactory builds for a joiner, over the same
    /// <see cref="ProductionLifecycleSnapshotRestorePort"/> -- not the narrower
    /// ICanonicalPostNativeDeterministicRestorePort, which would leave the
    /// lifecycle registry as the one thing the two peers still did differently.
    /// </para>
    /// <para>
    /// The deterministic restore is not optional and not merely symmetric.
    /// native.cursor-index/-framecount/-time.v7 read the live
    /// StateMachineUpdater bucket groups, and Game.OnDestroy -> DestroyInstances
    /// -> StateMachineUpdater.Instance.Clear() zeroes every one of them on every
    /// scene swap; native.sim-step.v6 reads Game's own sim-step scalars, and the
    /// Game those belonged to is gone. A host that reloads and does not restore
    /// them resumes on zeros while the joiner resumes on the sealed values, so
    /// the first tick after the join point diverges by construction -- which is
    /// worse than taking no join point at all.
    /// </para>
    /// <para>
    /// Every failure here is a returned reason, never a hang. A join point is
    /// an optimisation over an admission that already works, and the session
    /// this runs inside is frozen while it runs: silence is the one outcome
    /// this project has already paid for twice.
    /// </para>
    /// </remarks>
    internal sealed class ProductionHostJoinPointReload
    {
        private readonly object _gate = new object();
        private readonly LifecycleRegistry _lifecycles;
        private readonly IHostLifecycleRegistryOriginPort _origin;
        private readonly INativeWorldLoadPort _worldLoads;
        private readonly HostWorldReloadFence _fence;
        private readonly ILocalWorldResumePort _resume;
        private readonly ICanonicalNativeSimulationStatePort _nativeSimulation;

        private CanonicalSnapshotRestorePort _restore;
        private CanonicalSnapshot _snapshot;
        private SnapshotGeneration _snapshotGeneration;
        private int _entriesBefore;
        private CanonicalNativeStepPlan _releasedPlan;

        internal ProductionHostJoinPointReload(
            LifecycleRegistry lifecycles,
            IHostLifecycleRegistryOriginPort origin,
            INativeWorldLoadPort worldLoads,
            HostWorldReloadFence fence,
            ILocalWorldResumePort resume,
            ICanonicalNativeSimulationStatePort nativeSimulation)
        {
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _origin = origin ?? throw new ArgumentNullException(nameof(origin));
            _worldLoads = worldLoads
                ?? throw new ArgumentNullException(nameof(worldLoads));
            _fence = fence ?? throw new ArgumentNullException(nameof(fence));
            _resume = resume ?? throw new ArgumentNullException(nameof(resume));
            _nativeSimulation = nativeSimulation
                ?? throw new ArgumentNullException(nameof(nativeSimulation));
        }

        /// <summary>
        /// Whether a host join-point reload is between its load and its spawn.
        /// </summary>
        internal bool InFlight
        {
            get { lock (_gate) return _restore != null; }
        }

        /// <summary>
        /// Begins the host's reload of the artifact the join point names.
        /// Returns an empty string on success and the reason otherwise.
        /// </summary>
        internal string TryBegin(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration,
            ICanonicalDeterministicStatePort deterministicState)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (deterministicState == null)
                throw new ArgumentNullException(nameof(deterministicState));
            lock (_gate)
            {
                if (_restore != null)
                    return Refuse(
                        "a host join-point reload is already awaiting its world"
                        + " spawn");
                if (deterministicState is not CanonicalDeterministicStatePort
                    canonical)
                    return Refuse(
                        "the running generation does not hold the canonical"
                        + " deterministic state port, so the host cannot run"
                        + " the joiner's restore over these bytes");
                // Genesis leaves a completed capability. Later join points
                // already recycle theirs in CompleteAfterWorldSpawned. Only
                // recycle an operation this fence still owns; Begin below
                // continues to reject any non-Idle shared lifecycle.
                if (_fence.Capability != null)
                {
                    string recycled = _fence.CompleteAndResetForNextReload();
                    if (recycled.Length != 0)
                        return Refuse(
                            "the host world reload fence could not be recycled: "
                            + recycled);
                }
                WorldLoadTransitionResult begun =
                    _fence.Begin(snapshotGeneration);
                if (!begun.Succeeded)
                    return Refuse(
                        "the host world reload fence refused to begin: "
                        + begun.Failure);

                // Captured before the release and held for the failure paths
                // below. The restore port's own rollback cannot serve here:
                // ProductionLifecycleSnapshotRestorePort captures what it will
                // roll back to inside PrepareBeforeNativeLoad, which runs after
                // this release, so rolling back would restore the emptied
                // registry rather than the running colony's. A refused reload
                // has to leave the host exactly as it found it -- the armed
                // native plan included, which is why the re-arm hangs off Clear
                // rather than off the success path.
                LifecycleRegistrySnapshot before = _lifecycles.CaptureSnapshot();
                _entriesBefore = before.Entries.Count;
                ReleaseForReload();

                var port = new CanonicalSnapshotRestorePort(
                    _worldLoads,
                    new ProductionLifecycleSnapshotRestorePort(
                        _lifecycles,
                        canonical.CreatePostNativeRestorePort(),
                        new NativeRestoreIdentityPrefabPort()));
                _restore = port;
                _snapshot = snapshot;
                _snapshotGeneration = snapshotGeneration;
                ProductionLog.Log(
                    "[join-point] the host is reloading its own world from"
                    + " snapshot generation " + snapshotGeneration.Value
                    + " digest " + snapshot.Manifest.NativeSaveDigest.ToHex()
                    + "; " + _entriesBefore
                    + " lifecycle entries were released for it.");
                try
                {
                    NativeWorldLoadResult loaded = port.LoadNative(
                        snapshot,
                        snapshotGeneration,
                        _fence.Capability,
                        NativeWorldLoadPurpose.JoinPoint);
                    if (loaded == null || !loaded.Succeeded)
                    {
                        Abandon(before);
                        return Refuse(
                            "the host's native world load was refused: "
                            + (loaded?.FailureDetail ?? "no result"));
                    }
                }
                catch (Exception error)
                {
                    Abandon(before);
                    return Refuse(
                        "the host's native world load threw: "
                        + error.GetType().Name + ": " + error.Message);
                }
                ProductionLog.Log(
                    "[join-point] the host's native world load was handed to"
                    + " the loading overlay; awaiting Game.OnSpawn.");
                return string.Empty;
            }
        }

        /// <summary>
        /// Finishes the host's reload once its world has spawned. Returns an
        /// empty string on success and the reason otherwise.
        /// </summary>
        /// <remarks>
        /// NativeLifecyclePatchAdapter.ReportEntitiesTheWorldDidNotHandBack has
        /// already run by here -- NativeWorldLifecycleAdapter calls it for every
        /// completion, immediately before handing the completion on, and it is
        /// the one place that can name an entry the world failed to return. The
        /// count check below is the same question asked as an assertion rather
        /// than as a report, because restoring the host's own registry over
        /// itself is the one step of this procedure that no joiner performs and
        /// therefore the one nobody has evidence about.
        /// </remarks>
        internal string CompleteAfterWorldSpawned(
            NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            lock (_gate)
            {
                if (_restore == null)
                    return Refuse(
                        "a world spawned for a host join-point reload that was"
                        + " never begun");
                if (completion.Request.Purpose != NativeWorldLoadPurpose.JoinPoint)
                    return Refuse(
                        "the completion that arrived is a "
                        + completion.Request.Purpose
                        + " load rather than this join point's");
                if (_fence.Capability == null
                    || !_fence.Capability.Equals(completion.Capability))
                    return Refuse(
                        "the completion that arrived is not the exact operation"
                        + " this reload fence owns");
                try
                {
                    RequireApplied(_fence.MarkWorldLoaded(), "mark world loaded");
                    RequireApplied(_fence.BeginContinuation(), "begin continuation");
                    RequireApplied(_fence.AdvanceToReloadQuorum(), "reload quorum");
                    RequireApplied(_fence.AdvanceToTailReplay(), "tail replay");
                    _fence.CompleteCanonicalReload();
                    // The cursor rings, the sim-step scalars, the random
                    // streams, the semantic seals and the pending commands, all
                    // from the same bytes the joiner restores them from. Without
                    // this the host's first tick after the join point is taken
                    // on a scheduler the scene swap zeroed.
                    _restore.RestoreDeterministicState(_snapshot, completion);
                }
                catch (Exception error)
                {
                    Clear();
                    return Refuse(
                        "the host's post-load restore failed: "
                        + error.GetType().Name + ": " + error.Message);
                }
                int after = _lifecycles.CaptureSnapshot().Entries.Count;
                if (after != _entriesBefore)
                    ProductionLog.LogError(
                        "[join-point] the host's lifecycle registry held "
                        + _entriesBefore + " entries before its reload and "
                        + after + " after it, so restoring the host's own"
                        + " registry over itself is not idempotent and the two"
                        + " peers no longer describe the same colony.");
                else
                    ProductionLog.Log(
                        "[join-point] the host's reload returned all "
                        + after + " lifecycle entries; its deterministic state"
                        + " is restored from the artifact every peer loaded.");
                Clear();
                // ONI ends every world spawn paused, exactly as it does at
                // genesis and on a joiner. Nothing else presses play.
                _resume.ResumeAfterWorldLoad();
                SessionLoadingProgress.SetStage(SessionLoadingStage.Complete);
                // So the next join point in this session can begin: TryBegin
                // refuses anything but Idle, and this is the only path back.
                string recycled = _fence.CompleteAndResetForNextReload();
                if (recycled.Length != 0)
                    ProductionLog.LogError(
                        "[join-point] the host reload fence could not be"
                        + " recycled after the join point: " + recycled
                        + "; this session can take no further join point.");
                return string.Empty;
            }
        }

        /// <summary>
        /// Abandons an in-flight reload, so a refused join point does not leave
        /// the fence owning an operation nothing will complete.
        /// </summary>
        internal void AbandonInFlight(string detail)
        {
            lock (_gate)
            {
                if (_restore == null) return;
                _restore.AbandonPendingForRecovery();
                Clear();
                _fence.Fail(detail);
            }
        }

        /// <summary>
        /// Puts back what a refused reload took, so the session it interrupted
        /// carries on describing the same colony.
        /// </summary>
        private void Abandon(LifecycleRegistrySnapshot before)
        {
            Clear();
            try
            {
                _lifecycles.RestoreSnapshot(before);
            }
            catch (Exception error)
            {
                ProductionLog.LogError(
                    "[join-point] the host's lifecycle registry could not be"
                    + " put back after a refused reload: " + error.Message
                    + ". This session no longer describes its own colony.");
            }
        }

        /// <summary>
        /// Everything the reload has to take from the running session, released
        /// as one step so the two halves cannot drift apart.
        /// </summary>
        /// <remarks>
        /// Both halves are the same fact stated twice: the world this session
        /// is running on is about to be destroyed, so anything that names a
        /// piece of it has to let go first.
        ///
        /// The registry entries go because the reload is about to hand every
        /// one of them back and a kept entry would be a duplicate the snapshot
        /// authority refuses. The armed native step plan goes because the
        /// deterministic restore that follows the load refuses outright over an
        /// armed plan, and because that plan is armed against a Game the swap
        /// destroys. A joiner needs neither release -- it has an empty registry
        /// and has never armed -- which is exactly why nothing here existed
        /// until a host reloaded its own world for the first time.
        /// </remarks>
        private void ReleaseForReload()
        {
            _origin.ResetBeforeHostJoinPointReload();
            _releasedPlan = _nativeSimulation.AbandonArmedPlanForWorldLoad();
            ProductionLog.Log(
                "[join-point] released the "
                + (_releasedPlan == null
                    ? "world's native step arm (none was armed)"
                    : "native step plan armed for the next tick")
                + "; the deterministic restore after the load refuses over an"
                + " armed plan and this host re-arms the same plan when the"
                + " reload settles.");
        }

        /// <remarks>
        /// The one path back for every outcome -- the reload completed, the
        /// load was refused, the post-load restore threw, the join point was
        /// abandoned. Re-arming here rather than on the success path alone is
        /// the whole point: a host left with no armed plan does not fail, it
        /// returns Skip from every tick and stops in silence.
        ///
        /// The plan object is the same one the generation still holds in its
        /// own arm, so arming it again restores exactly the state the release
        /// took and the generation never sees a change.
        /// </remarks>
        private void Clear()
        {
            _restore = null;
            _snapshot = null;
            _snapshotGeneration = default;
            RearmAfterReload();
        }

        private void RearmAfterReload()
        {
            CanonicalNativeStepPlan plan = _releasedPlan;
            _releasedPlan = null;
            if (plan == null) return;
            try
            {
                _nativeSimulation.Arm(plan);
            }
            catch (Exception error)
            {
                ProductionLog.LogError(
                    "[join-point] the native step plan released for this"
                    + " host's reload could not be armed again: "
                    + error.GetType().Name + ": " + error.Message
                    + ". This host will skip every tick from here rather than"
                    + " execute one, so the session is over.");
            }
        }

        private static void RequireApplied(
            WorldLoadTransitionResult result, string step)
        {
            if (result == null || !result.Succeeded)
                throw new InvalidOperationException(
                    "the host join-point reload could not " + step + ": "
                    + (result?.Failure ?? "no result"));
        }

        private static string Refuse(string detail)
        {
            SessionLoadingProgress.SetStage(SessionLoadingStage.Failed);
            // ProductionLog.LogError routes to PLib's warning channel, so it
            // cannot arm the Klei crash dialog. UnityEngine.Debug.LogError
            // would, and would quit the game at the next scene load.
            ProductionLog.LogError("[join-point] " + detail);
            return detail;
        }
    }
}
