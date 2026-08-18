using System.Collections.Generic;
using System;
using ONI_Together.Diagnostics;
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
                // No high-water mark, and no ordering rule at all. A canonical
                // generation numbers the *host session's* epochs, not this
                // process's: a launch that hosted three generations of its own
                // and then joins somebody else's fresh host is handed generation
                // 1 again, and there is nothing wrong with that. The rule this
                // replaces read the number as if one counter spanned every
                // session a launch ever took part in, and refused that join
                // outright -- unrecoverably, because nothing but a restart could
                // lower a mark that only ever rose. What is genuinely exclusive
                // is the *bound* generation, which the supersede below and
                // ClearExact enforce, and which a teardown gives back.
                if (_state != null)
                {
                    ProductionLog.Log(
                        "[generation-state] superseding the unreleased state of"
                        + " generation " + _activeGeneration.Value
                        + " with generation " + generation.Value + ".");
                    _state = null;
                    _clientHashes = null;
                    _activeGeneration = default;
                }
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
            }
        }

        /// <summary>
        /// Releases the slot at the end of the generation that holds it.
        /// </summary>
        /// <remarks>
        /// Tolerant of an already-empty slot on purpose: teardown runs on both
        /// the ordinary path and every rollback path, and a generation that
        /// failed before it bound its deterministic state has nothing here to
        /// release. Refusing that would turn one failure into two.
        /// </remarks>
        internal void ClearExact(CanonicalEpochGeneration generation)
        {
            lock (_gate)
            {
                if (_state == null && _activeGeneration == default)
                    return;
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

        public void ReleaseExact(CanonicalEpochGeneration generation)
            => _slot.ClearExact(generation);
    }
}
