using System;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostWorldReloadFence
    {
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadCapability _capability;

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
            if (result.Succeeded)
                _capability = result.Capability;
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

        public WorldLoadTransitionResult CompleteCanonicalReload()
            => _lifecycle.TryCompleteCanonicalReload(
                RequireCapability());

        public WorldLoadTransitionResult Fail(string detail)
            => _lifecycle.TryFail(RequireCapability(), detail);

        private WorldLoadCapability RequireCapability()
            => _capability ?? throw new InvalidOperationException(
                "Host canonical reload has not begun.");
    }
}
