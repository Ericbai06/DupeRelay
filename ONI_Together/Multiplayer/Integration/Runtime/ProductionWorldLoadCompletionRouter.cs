using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal interface IHostWorldLoadCompletionObserver
    {
        void OnHostWorldSpawned(NativeWorldLoadCompletion completion);
    }

    internal interface IUnclaimedWorldLoadCompletionObserver
    {
        void OnUnclaimedWorldSpawned();
    }

    internal sealed class ProductionWorldLoadCompletionRouter
        : INativeWorldLoadCompletionSink,
          IUnclaimedWorldLoadCompletionSink
    {
        private readonly object _gate = new object();
        private readonly INativeWorldLoadCompletionSink _processSink;
        private CanonicalEpochGeneration _activeGeneration;
        private ClientWorldLoadFence _clientFence;
        private IHostWorldLoadCompletionObserver _hostObserver;
        private IUnclaimedWorldLoadCompletionObserver _unclaimedObserver;

        internal ProductionWorldLoadCompletionRouter(
            INativeWorldLoadCompletionSink processSink)
        {
            _processSink = processSink
                ?? throw new ArgumentNullException(nameof(processSink));
        }

        internal void BindClient(
            CanonicalEpochGeneration generation,
            ClientWorldLoadFence fence)
        {
            if (fence == null) throw new ArgumentNullException(nameof(fence));
            lock (_gate)
            {
                if (_clientFence != null)
                    throw new InvalidOperationException(
                        "A client world-load completion generation is already bound.");
                // No high-water mark across sessions: a canonical generation
                // belongs to the host session that issued it, so a joiner that
                // has already hosted three of its own is handed generation 1 by
                // somebody else's fresh host, and that is not a regression. The
                // check above is the whole exclusivity rule -- one bound fence
                // at a time -- and it is session-scoped, which this was not.
                _activeGeneration = generation;
                _clientFence = fence;
            }
        }

        internal void ClearClientExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_clientFence == null || _activeGeneration != generation)
                    throw new InvalidOperationException(
                        "Only the exact client world-load generation may clear.");
                _activeGeneration = default;
                _clientFence = null;
            }
        }

        internal void BindHostObserver(IHostWorldLoadCompletionObserver observer)
        {
            if (observer == null) throw new ArgumentNullException(nameof(observer));
            lock (_gate)
            {
                if (_hostObserver != null)
                    throw new InvalidOperationException(
                        "Host world-load completion observer is already bound.");
                _hostObserver = observer;
            }
        }

        internal void BindUnclaimedWorldObserver(
            IUnclaimedWorldLoadCompletionObserver observer)
        {
            if (observer == null) throw new ArgumentNullException(nameof(observer));
            lock (_gate)
            {
                if (_unclaimedObserver != null)
                    throw new InvalidOperationException(
                        "Unclaimed world-load observer is already bound.");
                _unclaimedObserver = observer;
            }
        }

        void IUnclaimedWorldLoadCompletionSink.OnUnclaimedWorldSpawned()
        {
            IUnclaimedWorldLoadCompletionObserver observer;
            lock (_gate) observer = _unclaimedObserver;
            observer?.OnUnclaimedWorldSpawned();
        }

        public void OnWorldSpawned(NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            if (completion.Capability.Role != WorldLoadLifecycleRole.ClientSnapshot)
            {
                _processSink.OnWorldSpawned(completion);
                IHostWorldLoadCompletionObserver observer;
                lock (_gate) observer = _hostObserver;
                observer?.OnHostWorldSpawned(completion);
                return;
            }
            CaptureClientFence().OnWorldSpawned(completion);
        }

        private ClientWorldLoadFence CaptureClientFence()
        {
            lock (_gate)
                return _clientFence ?? throw new InvalidOperationException(
                    "Client snapshot completion has no exact generation fence.");
        }
    }
}
