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
                adapter._tickFacts.Arm(completion);
            }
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
