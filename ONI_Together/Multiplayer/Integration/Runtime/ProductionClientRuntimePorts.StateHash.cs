using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionClientStateHashPortFactory
        : IClientStateHashPortFactory
    {
        private readonly StateHashCollector _collector;

        public ProductionClientStateHashPortFactory(
            StateHashCollector collector)
        {
            _collector = collector
                ?? throw new ArgumentNullException(nameof(collector));
            _collector.ConfigurePhysicalGridRetention(1, serveAuthorityRequests: false);
        }

        public IClientStateHashPort Create(ClientEpochBinding binding)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            return new EpochBoundStateHashPort(
                binding,
                _collector);
        }

        private sealed class EpochBoundStateHashPort
            : IClientStateHashPort
        {
            private readonly ClientEpochBinding _binding;
            private readonly StateHashCollector _collector;

            internal EpochBoundStateHashPort(
                ClientEpochBinding binding,
                StateHashCollector collector)
            {
                _binding = binding
                    ?? throw new ArgumentNullException(nameof(binding));
                _collector = collector
                    ?? throw new ArgumentNullException(nameof(collector));
            }

            public ClientStateHashResult Compute(
                CanonicalEpochGeneration canonicalGeneration,
                long tick,
                long lastExecutedSequence)
            {
                if (canonicalGeneration != _binding.CanonicalGeneration)
                    return ClientStateHashResult.Failure(
                        "State hash request does not match the bound client epoch.");
                if (tick < 0 || lastExecutedSequence < 0)
                    return ClientStateHashResult.Failure(
                        "State hash request has an invalid simulation frontier.");
                return ClientStateHashResult.Success(
                    _collector
                        .Collect(
                            canonicalGeneration,
                            tick,
                            lastExecutedSequence,
                            // A client seals once per tick, after it has
                            // applied that tick, so it can only ever be
                            // comparing post-execution state with the host.
                            GameBridge.Simulation.StateHashSealPhase
                                .PostExecution)
                        .CombinedDigest);
            }
        }
    }
}
