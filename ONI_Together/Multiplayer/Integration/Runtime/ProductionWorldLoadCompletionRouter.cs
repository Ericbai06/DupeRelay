using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionWorldLoadCompletionRouter
        : INativeWorldLoadCompletionSink
    {
        private readonly object _gate = new object();
        private readonly INativeWorldLoadCompletionSink _processSink;
        private CanonicalEpochGeneration _activeGeneration;
        private CanonicalEpochGeneration _lastGeneration;
        private ClientWorldLoadFence _clientFence;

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
                if (generation.Value <= _lastGeneration.Value)
                    throw new InvalidOperationException(
                        "Client world-load generations must increase monotonically.");
                _activeGeneration = generation;
                _lastGeneration = generation;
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

        public void OnWorldSpawned(NativeWorldLoadCompletion completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            if (completion.Capability.Role != WorldLoadLifecycleRole.ClientSnapshot)
            {
                _processSink.OnWorldSpawned(completion);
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
