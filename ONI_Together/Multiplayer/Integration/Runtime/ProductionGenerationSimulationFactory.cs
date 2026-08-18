using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public interface IFreshGenesisNativeStepPlanSource
    {
        CanonicalNativeStepPlan Create(
            FreshHostGenesisOrigin origin,
            PreGenerationNativeTickFacts facts);
    }

    public interface IFreshHostGenerationRandomStateSource
    {
        ImmutablePayload Capture(FreshHostGenesisOrigin origin);
    }

    public sealed class GenerationCanonicalStateInputs
    {
        public SimulationTickBridge TickBridge { get; }
        public ISessionRandomStatePort RandomState { get; }
        public ICanonicalNativeSimulationStatePort NativeSimulationState { get; }

        public GenerationCanonicalStateInputs(
            SimulationTickBridge tickBridge,
            ISessionRandomStatePort randomState,
            ICanonicalNativeSimulationStatePort nativeSimulationState)
        {
            TickBridge = tickBridge ?? throw new ArgumentNullException(nameof(tickBridge));
            RandomState = randomState
                ?? throw new ArgumentNullException(nameof(randomState));
            NativeSimulationState = nativeSimulationState
                ?? throw new ArgumentNullException(nameof(nativeSimulationState));
        }
    }

    public sealed class ProductionGenerationCanonicalStateDependencies
    {
        internal LifecycleRegistry Lifecycles { get; }
        internal ISemanticSnapshotSealSource SemanticSeals { get; }
        internal IPendingCommandSnapshotPort PendingCommands { get; }

        public ProductionGenerationCanonicalStateDependencies(
            LifecycleRegistry lifecycles,
            ISemanticSnapshotSealSource semanticSeals,
            IPendingCommandSnapshotPort pendingCommands)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            SemanticSeals = semanticSeals
                ?? throw new ArgumentNullException(nameof(semanticSeals));
            PendingCommands = pendingCommands
                ?? throw new ArgumentNullException(nameof(pendingCommands));
        }
    }

    public sealed class ProductionGenerationCanonicalDeterministicStateFactory
        : IGenerationCanonicalDeterministicStateFactory
    {
        private readonly ProductionGenerationCanonicalStateDependencies _dependencies;

        public ProductionGenerationCanonicalDeterministicStateFactory(
            ProductionGenerationCanonicalStateDependencies dependencies)
            => _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));

        public ICanonicalDeterministicStatePort CreateFreshHost(
            FreshHostGenesisOrigin origin,
            GenerationCanonicalStateInputs inputs)
            => Create(inputs);

        public ICanonicalDeterministicStatePort CreateClient(
            ClientSnapshotAssemblyMaterial material,
            GenerationCanonicalStateInputs inputs)
            => Create(inputs);

        /// <summary>
        /// This factory keeps nothing between generations, so there is nothing
        /// to release. The slot that wraps it is the one that does.
        /// </summary>
        public void ReleaseExact(CanonicalEpochGeneration generation)
        {
        }

        private ICanonicalDeterministicStatePort Create(
            GenerationCanonicalStateInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            return new CanonicalDeterministicStatePort(
                inputs.TickBridge,
                inputs.NativeSimulationState,
                inputs.RandomState,
                _dependencies.Lifecycles,
                _dependencies.SemanticSeals,
                _dependencies.PendingCommands);
        }
    }

    public interface IGenerationCanonicalDeterministicStateFactory
    {
        ICanonicalDeterministicStatePort CreateFreshHost(
            FreshHostGenesisOrigin origin,
            GenerationCanonicalStateInputs inputs);

        ICanonicalDeterministicStatePort CreateClient(
            ClientSnapshotAssemblyMaterial material,
            GenerationCanonicalStateInputs inputs);

        /// <summary>
        /// Gives the deterministic state of a finished generation back.
        /// </summary>
        /// <remarks>
        /// Without this the process-level slot behind this factory held the
        /// state of every generation that had ever run, and the only thing that
        /// released it was the next Bind superseding it. That is state whose
        /// lifetime is the session, kept in a place whose lifetime is the
        /// process, which is how a stale generation number outlived the session
        /// that issued it.
        /// </remarks>
        void ReleaseExact(CanonicalEpochGeneration generation);
    }

    public sealed class ProductionGenerationSimulationDependencies
    {
        internal GenerationSimulationStateSources State { get; }
        internal FreshGenerationSimulationSources Fresh { get; }

        public ProductionGenerationSimulationDependencies(
            GenerationSimulationStateSources state,
            FreshGenerationSimulationSources fresh)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            Fresh = fresh ?? throw new ArgumentNullException(nameof(fresh));
        }
    }

    public sealed class GenerationSimulationStateSources
    {
        internal IProductionNativeRuntime NativeRuntime { get; }
        internal FrozenProductionCommandCatalog Catalogs { get; }
        internal ISessionRandomStatePort RandomState { get; }
        internal IGenerationCanonicalDeterministicStateFactory DeterministicStates
            { get; }

        public GenerationSimulationStateSources(
            IProductionNativeRuntime nativeRuntime,
            FrozenProductionCommandCatalog catalogs,
            IGenerationCanonicalDeterministicStateFactory deterministicStates,
            ISessionRandomStatePort randomState)
        {
            NativeRuntime = nativeRuntime
                ?? throw new ArgumentNullException(nameof(nativeRuntime));
            Catalogs = catalogs ?? throw new ArgumentNullException(nameof(catalogs));
            DeterministicStates = deterministicStates
                ?? throw new ArgumentNullException(nameof(deterministicStates));
            RandomState = randomState
                ?? throw new ArgumentNullException(nameof(randomState));
        }
    }

    public sealed class FreshGenerationSimulationSources
    {
        internal IFreshHostGenerationRandomStateSource Random { get; }
        internal IFreshGenesisNativeStepPlanSource Plans { get; }
        internal FreshGenesisTickPorts TickPorts { get; }

        public FreshGenerationSimulationSources(
            IFreshHostGenerationRandomStateSource random,
            IFreshGenesisNativeStepPlanSource plans,
            FreshGenesisTickPorts tickPorts)
        {
            Random = random ?? throw new ArgumentNullException(nameof(random));
            Plans = plans ?? throw new ArgumentNullException(nameof(plans));
            TickPorts = tickPorts ?? throw new ArgumentNullException(nameof(tickPorts));
        }
    }

    public sealed class VerifiedClientGenerationMaterial
    {
        public ClientSessionStart AuthenticatedStart { get; }
        public CanonicalSnapshot Snapshot { get; }
        public SnapshotGeneration SnapshotGeneration { get; }

        public VerifiedClientGenerationMaterial(
            ClientSessionStart authenticatedStart)
        {
            AuthenticatedStart = authenticatedStart
                ?? throw new ArgumentNullException(nameof(authenticatedStart));
            Snapshot = AuthenticatedStart.Epoch.Snapshot;
            SnapshotGeneration = AuthenticatedStart.Epoch.SnapshotGeneration;
            if (Snapshot.Manifest.ProtocolVersion != ProtocolCompatibility.Current)
                throw new ArgumentException(
                    "Verified client generation material requires Protocol 13.",
                    nameof(authenticatedStart));
        }

        public CanonicalEpochGeneration CanonicalGeneration
            => Snapshot.Manifest.PrefixAnchor.CanonicalGeneration;
    }

    public sealed class ClientSnapshotAssemblyMaterial
    {
        public AuthenticatedClientSessionPreload Preload { get; }
        public CanonicalSnapshot Snapshot => Preload.Snapshot;
        public SnapshotGeneration SnapshotGeneration
            => Preload.SnapshotGeneration;
        public CanonicalEpochGeneration CanonicalGeneration
            => Preload.CanonicalGeneration;

        public ClientSnapshotAssemblyMaterial(
            AuthenticatedClientSessionPreload preload)
        {
            Preload = preload
                ?? throw new ArgumentNullException(nameof(preload));
            if (Preload.Snapshot.Manifest.ProtocolVersion
                != ProtocolCompatibility.Current)
            {
                throw new ArgumentException(
                    "Client snapshot assembly requires Protocol 13.",
                    nameof(preload));
            }
        }
    }

    public sealed class GenerationSimulationServices
    {
        public SimulationTickBridge TickBridge { get; }
        public ISessionRandomStatePort RandomState { get; }
        public ICanonicalDeterministicStatePort DeterministicState { get; }
        public ICanonicalNativeSimulationStatePort NativeSimulationState { get; }
        public IGenerationNativeStepPlanPort NativeStepPlans { get; }

        internal GenerationSimulationServices(
            GenerationCanonicalStateInputs canonical,
            ICanonicalDeterministicStatePort deterministic,
            IGenerationNativeStepPlanPort nativePlans)
        {
            if (canonical == null)
                throw new ArgumentNullException(nameof(canonical));
            TickBridge = canonical.TickBridge;
            RandomState = canonical.RandomState;
            DeterministicState = deterministic
                ?? throw new ArgumentNullException(nameof(deterministic));
            NativeSimulationState = canonical.NativeSimulationState;
            NativeStepPlans = nativePlans
                ?? throw new ArgumentNullException(nameof(nativePlans));
        }
    }

    public sealed class ProductionGenerationSimulationFactory
    {
        private readonly ProductionGenerationSimulationDependencies _dependencies;

        public ProductionGenerationSimulationFactory(
            ProductionGenerationSimulationDependencies dependencies)
            => _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));

        /// <summary>
        /// Releases the deterministic state a finished generation bound.
        /// </summary>
        public void ReleaseDeterministicState(CanonicalEpochGeneration generation)
            => _dependencies.State.DeterministicStates.ReleaseExact(generation);

        public GenerationSimulationAggregateOwner CreateFreshOwner(
            FreshHostGenesisOrigin origin,
            PreGenerationNativeTickFacts facts)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (facts == null) throw new ArgumentNullException(nameof(facts));
            RequireFreshFacts(origin, facts);
            RequireCatalogs(origin.ProposalFingerprint, origin.ExecutionFingerprint);
            CanonicalNativeStepPlan plan = _dependencies.Fresh.Plans.Create(
                origin, facts)
                ?? throw new InvalidOperationException(
                    "Fresh genesis native-plan source returned no exact plan.");
            GenerationConstruction construction = CreateFreshState(
                origin,
                new GenerationInitialState(
                    origin.CanonicalGeneration,
                    new SimulationTickState(
                    checked(origin.CutTick - 1),
                        checked(origin.CutTick - 1)),
                    _dependencies.Fresh.Random.Capture(origin)));
            return CreateFreshOwner(origin, plan, construction);
        }

        private GenerationSimulationAggregateOwner CreateFreshOwner(
            FreshHostGenesisOrigin origin,
            CanonicalNativeStepPlan plan,
            GenerationConstruction construction)
        {
            GenerationSimulationAggregateOwner owner = null;
            try
            {
                var loop = new GenerationRoleSimulationLoopSlot(
                    origin.CanonicalGeneration, origin, plan);
                var driver = new GenerationSimulationDriver(
                    origin.CanonicalGeneration,
                    new GenerationSimulationExecutionPorts(
                        loop,
                        construction.NativePlans,
                        construction.Services.TickBridge));
                owner = GenerationSimulationAggregateOwner.CreateFresh(
                    origin,
                    new GenerationSimulationParts(
                        driver,
                        construction.Services,
                        new GenerationSimulationBindings(
                            construction.NativePlans, loop)),
                    new FreshGenerationSimulationBindings(
                        plan,
                        _dependencies.Fresh.TickPorts));
                construction.NativePlans.Arm(origin.CanonicalGeneration, plan);
                return owner;
            }
            catch
            {
                if (owner == null) construction.RollBackUnowned();
                else owner.Dispose();
                throw;
            }
        }

        private static void RequireFreshFacts(
            FreshHostGenesisOrigin origin,
            PreGenerationNativeTickFacts facts)
        {
            if (!ReferenceEquals(facts.WorldCompletion, origin.NativeCompletion)
                || facts.CanonicalGeneration != origin.CanonicalGeneration
                || facts.CutTick != origin.CutTick)
            {
                throw new InvalidOperationException(
                    "Pre-generation native tick facts do not belong to the exact fresh origin.");
            }
        }

        public GenerationSimulationAggregateOwner CreateClientOwner(
            ClientSnapshotAssemblyMaterial material)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            RequireCatalogs(
                material.Snapshot.Manifest.ProposalRegistryFingerprint,
                material.Snapshot.Manifest.RegistryFingerprint);
            SchedulerSnapshot scheduler = SimulationSnapshotCodec.DecodeScheduler(
                material.Snapshot.DeterministicState.SchedulerState);
            GenerationConstruction construction = CreateClientState(
                material,
                new GenerationInitialState(
                    material.CanonicalGeneration,
                    scheduler.TickState,
                    material.Snapshot.DeterministicState.RandomState));
            try
            {
                var loop = new GenerationRoleSimulationLoopSlot(
                    material.CanonicalGeneration, null, null);
                var driver = new GenerationSimulationDriver(
                    material.CanonicalGeneration,
                    new GenerationSimulationExecutionPorts(
                        loop,
                        construction.NativePlans,
                        construction.Services.TickBridge));
                return GenerationSimulationAggregateOwner.CreateClient(
                    material.CanonicalGeneration,
                    new GenerationSimulationParts(
                        driver,
                        construction.Services,
                        new GenerationSimulationBindings(
                            construction.NativePlans, loop)));
            }
            catch
            {
                construction.RollBackUnowned();
                throw;
            }
        }

        private GenerationConstruction CreateFreshState(
            FreshHostGenesisOrigin origin,
            GenerationInitialState initial)
            => CreateState(
                initial,
                true,
                inputs => _dependencies.State.DeterministicStates.CreateFreshHost(
                    origin, inputs));

        private GenerationConstruction CreateClientState(
            ClientSnapshotAssemblyMaterial material,
            GenerationInitialState initial)
            => CreateState(
                initial,
                false,
                inputs => _dependencies.State.DeterministicStates.CreateClient(
                    material, inputs));

        private GenerationConstruction CreateState(
            GenerationInitialState initial,
            bool retainPlanAfterExecution,
            Func<GenerationCanonicalStateInputs, ICanonicalDeterministicStatePort>
                createDeterministic)
        {
            if (initial == null) throw new ArgumentNullException(nameof(initial));
            ISessionRandomStatePort random = _dependencies.State.RandomState;
            random.RestoreCanonicalSnapshotState(
                initial.RandomState ?? throw new InvalidOperationException(
                    "Generation random state source returned no canonical state."));
            GenerationNativeStepPlanState nativePlans = null;
            try
            {
                nativePlans = new GenerationNativeStepPlanState(
                    initial.Generation,
                    _dependencies.State.NativeRuntime.NativeStepPlans,
                    retainPlanAfterExecution);
                ICanonicalNativeSimulationStatePort nativeState =
                    _dependencies.State.NativeRuntime.NativeSimulationState;
                var ticks = new SimulationTickBridge(initial.TickState);
                var canonicalInputs = new GenerationCanonicalStateInputs(
                    ticks, random, nativeState);
                ICanonicalDeterministicStatePort deterministic =
                    createDeterministic(canonicalInputs)
                    ?? throw new InvalidOperationException(
                        "Generation deterministic-state factory returned no state port.");
                return new GenerationConstruction(
                    nativePlans, canonicalInputs, deterministic);
            }
            catch
            {
                try { nativePlans?.Clear(); }
                finally { random.ResetSessionBinding(); }
                throw;
            }
        }

        private void RequireCatalogs(
            ProposalRegistryFingerprint proposals,
            SyncRegistryFingerprint executions)
        {
            if (!proposals.Equals(_dependencies.State.Catalogs.Proposals.Fingerprint)
                || !executions.Equals(_dependencies.State.Catalogs.Executions.Fingerprint))
            {
                throw new InvalidOperationException(
                    "Generation material does not match the frozen production catalogs.");
            }
        }
    }

    internal sealed class GenerationInitialState
    {
        internal CanonicalEpochGeneration Generation { get; }
        internal SimulationTickState TickState { get; }
        internal ImmutablePayload RandomState { get; }

        internal GenerationInitialState(
            CanonicalEpochGeneration generation,
            SimulationTickState tickState,
            ImmutablePayload randomState)
        {
            Generation = generation.Value > 0
                ? generation
                : throw new ArgumentOutOfRangeException(nameof(generation));
            TickState = tickState ?? throw new ArgumentNullException(nameof(tickState));
            RandomState = randomState ?? throw new ArgumentNullException(nameof(randomState));
        }
    }

    internal sealed class GenerationConstruction
    {
        private bool _released;

        internal GenerationNativeStepPlanState NativePlans { get; }
        internal GenerationSimulationServices Services { get; }

        internal GenerationConstruction(
            GenerationNativeStepPlanState nativePlans,
            GenerationCanonicalStateInputs canonical,
            ICanonicalDeterministicStatePort deterministic)
        {
            NativePlans = nativePlans;
            Services = new GenerationSimulationServices(
                canonical,
                deterministic,
                nativePlans);
        }

        internal void RollBackUnowned()
        {
            if (_released)
                throw new InvalidOperationException(
                    "Generation construction was already released.");
            try { NativePlans.Clear(); }
            finally { Services.RandomState.ResetSessionBinding(); }
            _released = true;
        }
    }
}
