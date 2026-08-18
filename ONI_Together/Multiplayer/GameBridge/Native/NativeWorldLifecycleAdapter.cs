using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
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
            => __state = Installed()._operations.AttachNativeLoad(
                NativeWorldLoadKind.SnapshotArtifact);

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
            // Whoever asked for this world, the process now has one. Recorded
            // here rather than on the unclaimed branch alone, because a world
            // loaded *by* a session is just as loaded as one the player opened,
            // and the next session's host precondition reads this.
            Integration.Bootstrap.MultiplayerRuntimeBootstrap.MarkWorldLoaded();
            NativeWorldLifecycleAdapter adapter = Installed();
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
            if (HostGenesisOriginRoles.IsHostGenesisOrigin(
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
                adapter._completions.OnWorldSpawned(completion);
                return;
            }
            Diagnostics.ProductionLog.Log(
                "[native-world-load] deferring the client restore until the"
                + " live bucket graph settles (first reading "
                + NativeLiveBucketGraphSettling.CountRegistrations() + ").");
            game.StartCoroutine(
                ContinueWhenBucketGraphSettles(adapter, completion));
        }

        private static System.Collections.IEnumerator
            ContinueWhenBucketGraphSettles(
                NativeWorldLifecycleAdapter adapter,
                NativeWorldLoadCompletion completion)
        {
            var watch = new NativeLiveBucketGraphSettling.Watch();
            while (!watch.Sample())
                yield return null;
            Diagnostics.ProductionLog.Log(
                "[native-world-load] live bucket graph settled at "
                + watch.LastCount + " registrations after " + watch.Frames
                + " frames" + (watch.BudgetExhausted
                    ? " (frame budget exhausted)" : string.Empty)
                + "; continuing the client restore.");
            // Before the restore continues, because after it the failure is a
            // seal digest and this is the sentence that explains it.
            NativeLifecyclePatchAdapter.ReportEntitiesTheWorldDidNotHandBack();
            adapter._completions.OnWorldSpawned(completion);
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
