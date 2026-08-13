using System.Collections.Generic;
using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionGenerationStateSlot :
        ICanonicalDeterministicStatePort,
        IClientStateHashPortFactory
    {
        private readonly object _gate = new object();
        private readonly LifecycleRegistry _lifecycles;
        private readonly IReadOnlyStateHashContributor _pendingCommands;
        private CanonicalEpochGeneration _activeGeneration;
        private CanonicalEpochGeneration _lastGeneration;
        private ICanonicalDeterministicStatePort _state;
        private ProductionClientStateHashPortFactory _clientHashes;

        internal ProductionGenerationStateSlot(
            LifecycleRegistry lifecycles,
            IReadOnlyStateHashContributor pendingCommands)
        {
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
            _pendingCommands = pendingCommands
                ?? throw new ArgumentNullException(nameof(pendingCommands));
        }

        internal void Bind(
            CanonicalEpochGeneration generation,
            ICanonicalDeterministicStatePort state,
            GenerationCanonicalStateInputs inputs)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            lock (_gate)
            {
                if (_state != null)
                    throw new InvalidOperationException(
                        "A generation deterministic state is already bound.");
                if (generation.Value <= _lastGeneration.Value)
                    throw new InvalidOperationException(
                        "Deterministic-state generations must increase monotonically.");
                var contributors = new List<IReadOnlyStateHashContributor>
                {
                    inputs.RandomState,
                    inputs.NativeSimulationState,
                    new LifecycleStateHashContributor(_lifecycles),
                    _pendingCommands
                };
                contributors.AddRange(
                    inputs.NativeSimulationState.SplitContributors);
                var collector = new StateHashCollector(
                    contributors,
                    inputs.NativeSimulationState.ObservationContributors);
                _state = state;
                _clientHashes = new ProductionClientStateHashPortFactory(collector);
                _activeGeneration = generation;
                _lastGeneration = generation;
            }
        }

        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_state == null || _activeGeneration != generation)
                    throw new InvalidOperationException(
                        "Only the exact active deterministic generation may clear.");
                _state = null;
                _clientHashes = null;
                _activeGeneration = default;
            }
        }

        public CanonicalDeterministicSnapshotState Capture()
        {
            lock (_gate) return RequireState().Capture();
        }

        public void Restore(CanonicalDeterministicSnapshotState state)
        {
            lock (_gate)
                RequireState().Restore(
                    state ?? throw new ArgumentNullException(nameof(state)));
        }

        public CanonicalSnapshotStateObservation Observe()
        {
            lock (_gate) return RequireState().Observe();
        }

        public IClientStateHashPort Create(ClientEpochBinding binding)
        {
            lock (_gate)
            {
                if (binding == null) throw new ArgumentNullException(nameof(binding));
                if (_state == null
                    || binding.CanonicalGeneration != _activeGeneration)
                {
                    throw new InvalidOperationException(
                        "Client state hash requires the exact active generation.");
                }
                return (_clientHashes ?? throw new InvalidOperationException(
                    "Client state-hash factory is not bound.")).Create(binding);
            }
        }

        private ICanonicalDeterministicStatePort RequireState()
            => _state ?? throw new InvalidOperationException(
                "No generation deterministic state is bound.");
    }

    internal sealed class ProductionGenerationDeterministicStateBindingFactory
        : IGenerationCanonicalDeterministicStateFactory
    {
        private readonly IGenerationCanonicalDeterministicStateFactory _inner;
        private readonly ProductionGenerationStateSlot _slot;

        internal ProductionGenerationDeterministicStateBindingFactory(
            IGenerationCanonicalDeterministicStateFactory inner,
            ProductionGenerationStateSlot slot)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        }

        public ICanonicalDeterministicStatePort CreateFreshHost(
            FreshHostGenesisOrigin origin,
            GenerationCanonicalStateInputs inputs)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            ICanonicalDeterministicStatePort state =
                _inner.CreateFreshHost(origin, inputs)
                ?? throw new InvalidOperationException(
                    "Fresh deterministic-state factory returned no state.");
            _slot.Bind(origin.CanonicalGeneration, state, inputs);
            return state;
        }

        public ICanonicalDeterministicStatePort CreateClient(
            ClientSnapshotAssemblyMaterial material,
            GenerationCanonicalStateInputs inputs)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            ICanonicalDeterministicStatePort state =
                _inner.CreateClient(material, inputs)
                ?? throw new InvalidOperationException(
                    "Client deterministic-state factory returned no state.");
            _slot.Bind(material.CanonicalGeneration, state, inputs);
            return state;
        }
    }
}
