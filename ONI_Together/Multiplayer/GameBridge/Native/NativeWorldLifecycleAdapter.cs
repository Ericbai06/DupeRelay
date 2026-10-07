using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Integration.Runtime;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeWorldLifecycleAdapter
    {
        private static NativeWorldLifecycleAdapter _installed;

        private readonly NativeWorldLoadOperationSlot _operations;
        private readonly INativeWorldLoadCompletionSink _completions;
        private readonly NativePreGenerationNativeTickFactsSource _tickFacts;

        public NativeWorldLifecycleAdapter(
            NativeWorldLoadOperationSlot operations,
            INativeWorldLoadCompletionSink completions,
            NativePreGenerationNativeTickFactsSource tickFacts)
        {
            _operations = operations ?? throw new ArgumentNullException(nameof(operations));
            _completions = completions
                ?? throw new ArgumentNullException(nameof(completions));
            _tickFacts = tickFacts ?? throw new ArgumentNullException(nameof(tickFacts));
        }

        public void Install()
        {
            if (_installed != null && !ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "A different Native world lifecycle adapter is already installed.");
            _installed = this;
        }

        internal void Uninstall()
        {
            if (_installed == null)
                return;
            if (!ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "Native world lifecycle adapter does not own the installed callback state.");
            _installed = null;
        }

        internal static void LoadFromWorldGenPrefix(
            out NativeWorldLoadOperationAttachment __state)
            => __state = Installed()._operations.AttachNativeLoad(
                NativeWorldLoadKind.GeneratedWorld);

        internal static void LoadFromWorldGenPostfix(
            NativeWorldLoadOperationAttachment __state,
            bool __result)
            => Installed().RecordLoadResult(__state, __result);

        internal static Exception LoadFromWorldGenFinalizer(
            Exception __exception,
            NativeWorldLoadOperationAttachment __state)
            => Installed().RecordLoadException(__state, __exception);

        internal static void LoadReaderPrefix(
            out NativeWorldLoadOperationAttachment __state)
        {
            __state = Installed()._operations.AttachNativeLoad(
                NativeWorldLoadKind.SnapshotArtifact);
            // The player can open a colony before creating a room. Its saved
            // component must survive that first load too: preparing only the
            // later canonical reload is too late after snapshot capture has
            // already saved the anonymous objects. This carries components,
            // never creates an identity. Claimed loads retain their authority's
            // existing, pre-load prefab preparation.
            if (__state == null)
                new NativeRestoreIdentityPrefabPort().CarryEveryIdentityThroughNativeLoad();
        }

        internal static void LoadReaderPostfix(
            NativeWorldLoadOperationAttachment __state,
            bool __result)
            => Installed().RecordLoadResult(__state, __result);

        internal static Exception LoadReaderFinalizer(
            Exception __exception,
            NativeWorldLoadOperationAttachment __state)
            => Installed().RecordLoadException(__state, __exception);

        public static void GameOnSpawnPostfix()
        {
            // The new world is up, so the grid is readable again. Reset rather
            // than Exit: the window is only ever open for the load that just
            // landed, and a leaked depth would mute ambience permanently.
            NativeWorldReloadWindow.Reset();
            // The canonical probe batch keeps a potential list and a scratch
            // pad sized from the world that produced them, so a new world must
            // not inherit them. Every world spawn passes here -- a host's
            // reload and a joiner's load alike -- which is the boundary the
            // navigation plan requires this to happen on.
            Simulation.CanonicalPathProbeScheduler.Reset();
            Simulation.CanonicalBrainOrder.Reset();
            // Only a diagnostic budget: an eruption drops hundreds of debris
            // objects through the gravity loop in one tick, so an entity with
            // no id is reported at most eight times per world.
            Simulation.CanonicalFallSpeedKey.Reset();
            // Both hold session-scoped facts in process-wide statics, which is
            // this repository's recurring defect, so both give them back on the
            // one boundary every world spawn passes. The draw buffer matters
            // because a generation's pre-execution seal is taken before that
            // generation's first tick and would otherwise carry the previous
            // world's windows; the bracket depth matters only if a torn install
            // ever left one behind.
            Simulation.CanonicalRandomWindowObservation.Reset();
            Simulation.CanonicalPresentationDrawBracket.Reset();
            // The draw counter for the same reason as the window buffer: a
            // partial window left by an abandoned load would be handed to the
            // next world's first sub-step and counted there.
            Simulation.CanonicalDrawCount.Reset();
            // Only a diagnostic budget, like the fall-speed key's: a world load
            // materialises every critter with an id that has not been
            // deserialized yet, so this stands down for all of them and says so
            // eight times per world.
            Simulation.CanonicalSearchTimerOffset.Reset();
            // Whoever asked for this world, the process now has one. Recorded
            // here rather than on the unclaimed branch alone, because a world
            // loaded *by* a session is just as loaded as one the player opened,
            // and the next session's host precondition reads this.
            Integration.Bootstrap.MultiplayerRuntimeBootstrap.MarkWorldLoaded();
            NativeWorldLifecycleAdapter adapter = Installed();
            // Taken before anything settles, so a later mismatch at the
            // restore boundary can be attributed. If this already differs from
            // the digest the snapshot sealed, the save the joiner loaded never
            // carried the sealed grid and the two were captured at different
            // instants; if it matches here and differs at restore, the drift
            // happens in between.
            // Read, never sealed from. Game.OnSpawn is not the same instant on
            // the two peers: the host's grid digest here is a constant across
            // runs, because a host reload reaches this point before the native
            // readback has filled Grid.Mass and its neighbours, while a joiner
            // arrives here with the loaded grid already in place. Kept because
            // it is what proved the joiner stops drifting -- its spawn and
            // restore digests now agree every run.
            Diagnostics.ProductionLog.Log(
                "[spawn-grid] world grid at spawn: "
                + BitConverter.ToString(
                    new NativeGridWorldSnapshotStatePort().GridDigest.ToArray())
                    .Replace("-", string.Empty));
            Diagnostics.ProductionLog.Log(
                "[live-layout] world spawned with "
                + NativeLiveBucketGraphSettling.CountRegistrations()
                + " live sim registrations.");
            Diagnostics.ProductionLog.Debug("[native-world-load] Game.OnSpawn entered.");
            NativeWorldLoadCompletion completion =
                adapter._operations.CompleteNativeSpawn();
            if (completion == null)
            {
                Diagnostics.ProductionLog.Debug(
                    "[native-world-load] Game.OnSpawn has an unclaimed completion.");
                if (adapter._completions
                    is IUnclaimedWorldLoadCompletionSink unclaimed)
                    unclaimed.OnUnclaimedWorldSpawned();
                return;
            }
            SessionLoadingProgress.SetStage(SessionLoadingStage.SettlingWorld);
            // Purpose, not role. HostCanonicalReload is the genesis role and a
            // mid-session join point reuses it deliberately -- see
            // NativeWorldLoadPurpose for why diverting on the role instead
            // leaves the host in HostLoading for good. What actually differs is
            // that these are once-per-session facts: Arm requires the Unarmed
            // state, and the frame it seals calls SeedCompletedPlan, which
            // throws whenever a plan already exists. Mid-session one always
            // does, and the throw latches Terminal through Commit.
            if (completion.Request.Purpose == NativeWorldLoadPurpose.JoinPoint)
            {
                Diagnostics.ProductionLog.Log(
                    "[join-point] world reloaded mid-session; the genesis tick"
                    + " facts stay sealed and this spawn arms nothing.");
            }
            else if (HostGenesisOriginRoles.IsHostGenesisOrigin(
                    completion.Capability.Role))
            {
                // Arming is a fact about this spawn and belongs on this frame.
                // The completion itself waits for the graph exactly as a
                // joiner's does: the host seals its canonical layout inside
                // OnWorldSpawned, and that seal has to describe the same moment
                // in a world's life that a joiner will compare against -- the
                // graph as it stands once this save has finished loading and
                // before any simulation has advanced. Sealing later, at the
                // genesis tick, described a world that had already run: every
                // differing entry between the two sides was a transient state
                // machine (FlopStates 8 vs 4, InhaleStates 6 vs 3, SweepStates
                // 3 vs 0) that had come or gone as creatures acted.
                adapter._tickFacts.Arm(completion);
            }
            // Both roles read the live bucket graph inside OnWorldSpawned, and
            // it is still filling on this frame -- see
            // NativeLiveBucketGraphSettling for the measurement.
            Game game = Game.Instance;
            if (game == null)
            {
                Diagnostics.ProductionLog.LogWarning(
                    "[native-world-load] no Game instance to defer the client"
                    + " continuation on; restoring on the spawn frame.");
                SessionLoadingProgress.SetStage(SessionLoadingStage.RestoringState);
                NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(completion);
                adapter._completions.OnWorldSpawned(completion);
                return;
            }
            // From here the published progress describes this wait and not a
            // previous join's, which would otherwise read as "already settled"
            // for the first frames of this one.
            NativeLiveBucketGraphSettling.ForgetProgress();
            Diagnostics.ProductionLog.Log(
                "[native-world-load] deferring the client restore until the"
                + " live bucket graph settles (first reading "
                + NativeLiveBucketGraphSettling.CountRegistrations() + ").");
            game.StartCoroutine(
                ContinueWhenBucketGraphSettles(adapter, completion));
        }

        /// <summary>
        /// How often a wait that has not finished says so.
        /// </summary>
        /// <remarks>
        /// The measured settle is five to seven frames, so a heartbeat every
        /// fifteen is silent on every healthy join and speaks on exactly the
        /// ones that are not. Silence here is what made a joiner that was
        /// working for five seconds and a joiner that was gone look the same
        /// in the evidence.
        /// </remarks>
        private const int SettleHeartbeatFrames = 15;

        private static System.Collections.IEnumerator
            ContinueWhenBucketGraphSettles(
                NativeWorldLifecycleAdapter adapter,
                NativeWorldLoadCompletion completion)
        {
            var watch = new NativeLiveBucketGraphSettling.Watch();
            int announced = 0;
            while (true)
            {
                while (!watch.Sample())
                {
                    if (watch.Frames - announced >= SettleHeartbeatFrames)
                    {
                        announced = watch.Frames;
                        Diagnostics.ProductionLog.Log(
                            "[native-world-load] still waiting for the live bucket"
                            + " graph: " + NativeLiveBucketGraphSettling.Progress
                            + ".");
                    }
                    yield return null;
                }
                // Let the UI paint before the synchronous restore, then check
                // the graph again: a registration on that extra frame must
                // return us to settling instead of restoring a stale layout.
                SessionLoadingProgress.SetStage(SessionLoadingStage.RestoringState);
                yield return null;
                if (watch.Sample()) break;
                SessionLoadingProgress.SetStage(SessionLoadingStage.SettlingWorld);
            }
            // Always one terminal line, on both exits. The wait may not end
            // without saying which way it ended: a restore that continues
            // anyway and a restore that never continues are the same silence
            // to anyone reading the log, and that ambiguity has already cost
            // this project one wrong root cause.
            if (watch.DeadlineExpired)
                Diagnostics.ProductionLog.LogWarning(
                    "[native-world-load] the live bucket graph never settled: "
                    + NativeLiveBucketGraphSettling.Progress
                    + ". Continuing the client restore anyway, so the layout"
                    + " identity check reports the real difference rather than"
                    + " this join hanging.");
            else
                Diagnostics.ProductionLog.Log(
                    "[native-world-load] live bucket graph settled at "
                    + watch.LastCount + " registrations after " + watch.Frames
                    + " frames; continuing the client restore.");
            // Before the restore continues, because after it the failure is a
            // seal digest and this is the sentence that explains it.
            NativeLifecyclePatchAdapter.ReportEntitiesTheWorldDidNotHandBack();
            var restoreWatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                NativeLifecyclePatchAdapter.PrepareHostGenesisMinionIdentities(completion);
                adapter._completions.OnWorldSpawned(completion);
            }
            finally
            {
                Diagnostics.ProductionLog.Log("[session-loading] restore-and-validation elapsedMs="
                    + restoreWatch.ElapsedMilliseconds);
            }
        }

        private void RecordLoadResult(
            NativeWorldLoadOperationAttachment attachment,
            bool succeeded)
        {
            if (attachment == null)
                return;
            _operations.RecordLoadResult(attachment, succeeded);
        }

        private Exception RecordLoadException(
            NativeWorldLoadOperationAttachment attachment,
            Exception exception)
        {
            if (attachment == null || exception == null) return exception;
            _operations.TryAbandonNativeLoad(attachment, exception);
            return exception;
        }

        private static NativeWorldLifecycleAdapter Installed()
            => _installed ?? throw new InvalidOperationException(
                "Native world lifecycle adapter is not installed.");
    }
}
