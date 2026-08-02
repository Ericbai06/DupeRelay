using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client.Session
{
    public interface IClientWorldLoadContinuation
    {
        void ContinueAfterWorldSpawned(NativeWorldLoadCompletion completion);
    }

    public sealed class ClientWorldLoadFence : INativeWorldLoadCompletionSink
    {
        private readonly object _gate = new object();
        private readonly WorldLoadLifecycleStateMachine _lifecycle;
        private WorldLoadCapability _capability;
        private IClientWorldLoadContinuation _continuation;
        private bool _completionObserved;

        public WorldLoadLifecycleState State => _lifecycle.State;
        public WorldLoadCapability Capability => _capability;

        public ClientWorldLoadFence(WorldLoadLifecycleStateMachine lifecycle)
        {
            _lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
        }

        public WorldLoadTransitionResult BeginSnapshot(
            SnapshotGeneration snapshotGeneration,
            IClientWorldLoadContinuation continuation)
        {
            if (continuation == null)
                throw new ArgumentNullException(nameof(continuation));
            lock (_gate)
            {
                WorldLoadTransitionResult result = _lifecycle.TryBegin(
                    WorldLoadLifecycleRole.ClientSnapshot,
                    snapshotGeneration);
                if (result.Succeeded)
                {
                    _capability = result.Capability;
                    _continuation = continuation;
                    _completionObserved = false;
                }
                return result;
            }
        }

        public WorldLoadTransitionResult BeginExistingWorld(
            SnapshotGeneration snapshotGeneration)
        {
            lock (_gate)
            {
                WorldLoadTransitionResult begin = _lifecycle.TryBegin(
                    WorldLoadLifecycleRole.ClientSnapshot,
                    snapshotGeneration);
                if (!begin.Succeeded)
                    return begin;
                _capability = begin.Capability;
                _continuation = null;
                _completionObserved = false;
                WorldLoadTransitionResult loaded = _lifecycle.TryMarkWorldLoaded(
                    _capability,
                    generatedWorld: false);
                if (!loaded.Succeeded)
                    return loaded;
                return _lifecycle.TryBeginContinuation(_capability);
            }
        }

        public WorldLoadTransitionResult AdvanceToTailReplay()
            => _lifecycle.TryAdvanceTailReplay(RequireCapability());

        public WorldLoadTransitionResult CompleteTailReplay()
            => _lifecycle.TryCompleteTailReplay(
                RequireCapability());

        public WorldLoadTransitionResult Fail(string detail)
            => _lifecycle.TryFail(RequireCapability(), detail);

        public void OnWorldSpawned(NativeWorldLoadCompletion completion)
        {
            IClientWorldLoadContinuation continuation;
            lock (_gate)
            {
                if (completion == null
                    || _capability == null
                    || !completion.Capability.Equals(_capability)
                    || _completionObserved)
                {
                    throw new InvalidOperationException(
                        "Native world spawn does not match the active client snapshot load.");
                }
                WorldLoadTransitionResult loaded =
                    _lifecycle.TryMarkWorldLoaded(
                        _capability,
                        generatedWorld: false);
                if (!loaded.Succeeded)
                    throw new InvalidOperationException(loaded.Failure);
                WorldLoadTransitionResult continuationStarted =
                    _lifecycle.TryBeginContinuation(_capability);
                if (!continuationStarted.Succeeded)
                    throw new InvalidOperationException(
                        continuationStarted.Failure);
                _completionObserved = true;
                continuation = _continuation
                    ?? throw new InvalidOperationException(
                        "Client snapshot continuation is not bound.");
            }
            try
            {
                continuation.ContinueAfterWorldSpawned(completion);
            }
            catch
            {
                _lifecycle.TryFail(_capability, "Client snapshot continuation failed.");
                throw;
            }
        }

        private WorldLoadCapability RequireCapability()
            => _capability ?? throw new InvalidOperationException(
                "Client canonical reload has not begun.");
    }
}
