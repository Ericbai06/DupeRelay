using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59WorldLifecycleAdapter
    {
        private static U59WorldLifecycleAdapter _installed;

        private readonly U59WorldLoadOperationSlot _operations;
        private readonly INativeWorldLoadCompletionSink _completions;
        private readonly U59PreGenerationNativeTickFactsSource _tickFacts;

        public U59WorldLifecycleAdapter(
            U59WorldLoadOperationSlot operations,
            INativeWorldLoadCompletionSink completions,
            U59PreGenerationNativeTickFactsSource tickFacts)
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
                    "A different U59 world lifecycle adapter is already installed.");
            _installed = this;
        }

        internal void Uninstall()
        {
            if (_installed == null)
                return;
            if (!ReferenceEquals(_installed, this))
                throw new InvalidOperationException(
                    "U59 world lifecycle adapter does not own the installed callback state.");
            _installed = null;
        }

        internal static void LoadFromWorldGenPrefix(
            out U59WorldLoadOperationAttachment __state)
            => __state = Installed()._operations.AttachNativeLoad(
                NativeWorldLoadKind.GeneratedWorld);

        internal static void LoadFromWorldGenPostfix(
            U59WorldLoadOperationAttachment __state,
            bool __result)
            => Installed().RecordLoadResult(__state, __result);

        internal static Exception LoadFromWorldGenFinalizer(
            Exception __exception,
            U59WorldLoadOperationAttachment __state)
            => Installed().RecordLoadException(__state, __exception);

        internal static void LoadReaderPrefix(
            out U59WorldLoadOperationAttachment __state)
            => __state = Installed()._operations.AttachNativeLoad(
                NativeWorldLoadKind.SnapshotArtifact);

        internal static void LoadReaderPostfix(
            U59WorldLoadOperationAttachment __state,
            bool __result)
            => Installed().RecordLoadResult(__state, __result);

        internal static Exception LoadReaderFinalizer(
            Exception __exception,
            U59WorldLoadOperationAttachment __state)
            => Installed().RecordLoadException(__state, __exception);

        public static void GameOnSpawnPostfix()
        {
            U59WorldLifecycleAdapter adapter = Installed();
            NativeWorldLoadCompletion completion =
                adapter._operations.CompleteNativeSpawn();
            if (completion == null) return;
            if (completion.Capability.Role == WorldLoadLifecycleRole.HostBootstrap)
            {
                adapter._tickFacts.Arm(completion);
            }
            adapter._completions.OnWorldSpawned(completion);
        }

        private void RecordLoadResult(
            U59WorldLoadOperationAttachment attachment,
            bool succeeded)
        {
            if (attachment == null)
                return;
            _operations.RecordLoadResult(attachment, succeeded);
        }

        private Exception RecordLoadException(
            U59WorldLoadOperationAttachment attachment,
            Exception exception)
        {
            if (attachment == null || exception == null) return exception;
            _operations.TryAbandonNativeLoad(attachment, exception);
            return exception;
        }

        private static U59WorldLifecycleAdapter Installed()
            => _installed ?? throw new InvalidOperationException(
                "U59 world lifecycle adapter is not installed.");
    }
}
