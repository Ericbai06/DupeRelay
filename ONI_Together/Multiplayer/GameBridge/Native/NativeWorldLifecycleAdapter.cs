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
            NativeWorldLifecycleAdapter adapter = Installed();
            Diagnostics.ProductionLog.Log(
                "[live-layout] world spawned with "
                + NativeLiveBucketGraphSettling.CountRegistrations()
                + " live sim registrations.");
            Debug.Log("[U8-probe] GameOnSpawnPostfix entered.");
            NativeWorldLoadCompletion completion =
                adapter._operations.CompleteNativeSpawn();
            if (completion == null)
            {
                Debug.Log("[U8-probe] GameOnSpawnPostfix unclaimed completion.");
                if (adapter._completions
                    is IUnclaimedWorldLoadCompletionSink unclaimed)
                    unclaimed.OnUnclaimedWorldSpawned();
                return;
            }
            if (HostGenesisOriginRoles.IsHostGenesisOrigin(
                    completion.Capability.Role))
            {
                // The host arms here and seals on a later frame, by which time
                // the bucket graph has long finished registering.
                adapter._tickFacts.Arm(completion);
                adapter._completions.OnWorldSpawned(completion);
                return;
            }
            // A joiner restores deterministic state inside OnWorldSpawned, and
            // that restore reads the live bucket graph, which is still filling
            // on this frame. Wait for it to settle first -- see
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
