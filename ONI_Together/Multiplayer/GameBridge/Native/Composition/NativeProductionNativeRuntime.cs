using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Social;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.Composition;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal sealed class NativeProductionNativeRuntime : IProductionNativeRuntime
    {
        private readonly object _gate = new();
        private readonly NativeProductionBoundary _boundary;
        private readonly NativeMutationGate _mutationGate;
        private readonly ToolHarmonyIngressBindings _toolIngress;
        private readonly WorldHarmonyIngressBindings _worldIngress;
        private readonly SocialHarmonyIngressBindings _socialIngress;
        private readonly HarmonyExecutionPermitIssuer _permitIssuer;
        private readonly IProductionNativeIncubationIngressPolicy
            _incubationIngressPolicy;
        private readonly IProductionNativeSpawnIngressPolicy _nativeSpawnIngressPolicy;
        private readonly IProductionNativeProposalIngressPolicy _proposalIngressPolicy;
        private readonly LifecycleRegistry _lifecycles;
        private readonly DestructionCoordinator _destruction;
        private readonly NativeWorldProposalTargetCapturePort _targetCapture;
        private readonly NativeLayoutRuntime _nativeLayout;
        private bool _proposalIngressBound;
        private bool _installed;
        private NativeSimulationLoopAdapter _simulation;

        public ProductionRegistrationSourceBundle RegistrationSources { get; }
        public SyncPatchRegistry PatchRegistry { get; }
        public INativeWorldLoadPort WorldLoads => _boundary.WorldLoads;
        public IOriginalWorldLoadPort OriginalWorldLoads
            => _boundary.OriginalWorldLoads;
        public IFreshHostNativeWorldLoadPort FreshHostWorldLoads
            => _boundary.FreshHostWorldLoads;
        public IFreshHostCanonicalRandomSource FreshHostCanonicalRandom { get; }
        public ISnapshotArtifactPort SnapshotArtifacts { get; }
        public ISaveArtifactCatalogPort SaveArtifactCatalog { get; }
        public ICanonicalNativeSaveObservationSource NativeSaveObservations { get; }
        public IActiveSimulationWorldSource ActiveWorlds { get; }
        public IReadOnlyWorldSnapshotStatePort SnapshotState { get; }
        public IIncubationPendingLifecyclePort PendingIncubations { get; }
        public IProductionPresentationPort Presentation { get; }
        public ICanonicalNativeStepPlanPort NativeStepPlans { get; }
        public ICanonicalNativeSimulationStatePort NativeSimulationState { get; }
        public IPreGenerationNativeTickFactsSource PreGenerationNativeTickFacts
            => _boundary.PreGenerationTicks;

        internal NativeProductionNativeRuntime(ProductionNativeRuntimeInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            _lifecycles = inputs.Lifecycles;
            _mutationGate = inputs.MutationGate;
            _incubationIngressPolicy = inputs.NativeIncubationIngressPolicy;
            _nativeSpawnIngressPolicy = inputs.NativeSpawnIngressPolicy;
            _proposalIngressPolicy = inputs.ProposalIngressPolicy;
            _boundary = NativeProductionBoundary.Create(
                inputs.Harmony,
                new NativeProductionBoundaryDependencies(
                    inputs.Lifecycles,
                    inputs.LifecycleObservations,
                    inputs.WorldLoadCompletions,
                    inputs.NativeObservations));

            NativeHarmonyTargetCatalog catalog = _boundary.Prepare();
            _nativeLayout = new NativeLayoutRuntime();
            _boundary.BindPreGenerationCompletedPlan(
                _nativeLayout.Simulation.SeedCompletedPlan);
            _toolIngress =
                Composition.NativeProductionIngressCatalog.BindTools(catalog);
            _worldIngress = NativeWorldIngressCatalog.Bind(catalog);
            _socialIngress =
                Composition.NativeProductionIngressCatalog.BindSocial(catalog);
            PatchRegistry = NativeSyncPatchRegistryFactory.Create(
                _toolIngress,
                _socialIngress,
                _worldIngress);
            _permitIssuer = catalog.CreatePermitIssuer(_mutationGate);
            _targetCapture = new NativeWorldProposalTargetCapturePort(
                _boundary.NativeTargets);

            _destruction = new DestructionCoordinator(
                inputs.Lifecycles,
                new NativeDestructionNativeAdapter(_boundary.NativeTargets),
                _mutationGate);
            var entities = new NativeEntityMaterializationComposition(
                inputs.Lifecycles,
                _boundary.NativeTargets,
                _mutationGate,
                _permitIssuer,
                _worldIngress,
                _destruction);
            var socialTargets = new NativeSocialTargetPort(
                inputs.Lifecycles, _boundary.NativeTargets);
            var schedules = new NativeScheduleNativePort(
                _boundary.NativeTargets, _permitIssuer, _socialIngress);
            var policies = new NativePolicyNativePorts(
                _boundary.NativeTargets, _permitIssuer, _socialIngress);
            var socialProposals = new SocialProposalCatalog();

            var worldSources = new Composition.NativeWorldRegistrationDependencies(entities);
            var toolSources = new Composition.NativeToolsRegistrationDependencies(
                entities, _toolIngress);
            var socialExecutions = new SocialExecutionCatalog(
                schedules, socialTargets, _mutationGate);
            var policyExecutions = new PolicyExecutionCatalog(
                socialTargets,
                policies,
                policies,
                policies,
                _mutationGate);
            RegistrationSources = new ProductionRegistrationSourceBundle(
                new IProductionProposalRegistrationSource[]
                {
                    new Composition.NativeWorldProposalRegistrationSource(),
                    new Composition.NativeToolsProposalRegistrationSource(),
                    new Composition.NativeSocialProposalRegistrationSource(socialProposals),
                    new Composition.NativePolicyProposalRegistrationSource(socialProposals)
                },
                new IProductionExecutionRegistrationSource[]
                {
                    new Composition.NativeEntityLifecycleExecutionSource(
                        entities.EntityLifecycles),
                    new Composition.NativeWorldExecutionRegistrationSource(worldSources),
                    new Composition.NativeToolsExecutionRegistrationSource(toolSources),
                    new Composition.NativeSocialExecutionRegistrationSource(socialExecutions),
                    new Composition.NativePolicyExecutionRegistrationSource(policyExecutions)
                },
                new IProductionPlannerRegistrationSource[]
                {
                    new Composition.NativeWorldPlannerRegistrationSource(worldSources),
                    new Composition.NativeToolsPlannerRegistrationSource(toolSources),
                    new Composition.NativeSocialPlannerRegistrationSource(inputs.PolicyRevisions),
                    new Composition.NativePolicyPlannerRegistrationSource(inputs.PolicyRevisions)
                });

            PendingIncubations = new IncubationPendingLifecyclePort();
            FreshHostCanonicalRandom = new NativeFreshHostCanonicalRandomSource();
            var snapshots = new NativeSnapshotArtifactAdapter();
            SnapshotArtifacts = snapshots;
            SaveArtifactCatalog = snapshots;
            NativeSaveObservations = snapshots;
            ActiveWorlds = new NativeActiveSimulationWorldSource();
            SnapshotState = new NativeGridWorldSnapshotStatePort();
            Presentation = new NativeProductionPresentationPort(_mutationGate);
            NativeCanonicalSimulationStatePort nativeSimulationState =
                _nativeLayout.Simulation;
            NativeStepPlans = nativeSimulationState;
            NativeSimulationState = nativeSimulationState;
        }

        public ISemanticSnapshotSealSource CreateSemanticSnapshotSealSource(
            ProductionSemanticSnapshotRuntimeInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (!inputs.PatchRegistry.Fingerprint.Equals(PatchRegistry.Fingerprint))
                throw new InvalidOperationException(
                    "Semantic snapshot patch registry does not match the frozen Native registry.");
            return new ProductionSemanticSnapshotSealSource(
                new ProductionSemanticSnapshotContributors(
                    SnapshotState,
                    new LifecycleStateHashContributor(_lifecycles),
                    new RegistryFingerprintSnapshotContributor(
                        inputs.Executions,
                        inputs.Proposals,
                        inputs.PatchRegistry,
                        inputs.PlannerRegistryFingerprint),
                    NativeSimulationState,
                    PendingIncubations));
        }

        public void BindPreGenerationNativeTickActivationPump(
            IPreGenerationNativeTickActivationPump activationPump)
            => _boundary.PreGenerationTicks.BindActivationPump(
                activationPump
                    ?? throw new ArgumentNullException(nameof(activationPump)));

        public void BindProposalIngress(
            ProposalRegistry proposals,
            IProductionNativeProposalSink proposalSink)
        {
            if (proposals == null) throw new ArgumentNullException(nameof(proposals));
            if (proposalSink == null) throw new ArgumentNullException(nameof(proposalSink));
            lock (_gate)
            {
                if (_installed)
                    throw new InvalidOperationException(
                        "Proposal ingress must bind before the Native runtime installs.");
                if (_proposalIngressBound)
                    throw new InvalidOperationException(
                        "Native proposal ingress is already bound.");
                var bridge = new HarmonySyncBridge(
                    proposals,
                    PatchRegistry,
                    _permitIssuer,
                    new ProposalSinkAdapter(proposalSink),
                    _proposalIngressPolicy);
                _boundary.BindProposalIngress(
                    bridge,
                    _toolIngress,
                    _worldIngress,
                    _socialIngress);
                _boundary.BindNativeObservationIngress(
                    bridge,
                    _worldIngress,
                    _incubationIngressPolicy,
                    _nativeSpawnIngressPolicy);
                _proposalIngressBound = true;
            }
        }

        public void Install(ISimulationLoopSink simulationLoop)
        {
            if (simulationLoop == null)
                throw new ArgumentNullException(nameof(simulationLoop));
            lock (_gate)
            {
                if (_installed)
                    throw new InvalidOperationException(
                        "Native production runtime is already installed.");
                if (!_proposalIngressBound)
                    throw new InvalidOperationException(
                        "Native proposal and native-observation ingress must bind before install.");
                NativeWorldProposalTargetCapture.Install(_targetCapture);
                try
                {
                    var simulation = new NativeSimulationLoopAdapter(
                        simulationLoop,
                        NativeSimulationState);
                    _boundary.Install(simulation);
                    _simulation = simulation;
                    _installed = true;
                }
                catch
                {
                    NativeWorldProposalTargetCapture.Uninstall(_targetCapture);
                    _boundary.Teardown();
                    throw;
                }
            }
        }

        public void ExecuteArmedCanonicalPlan(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan)
        {
            NativeSimulationLoopAdapter simulation;
            lock (_gate)
            {
                if (!_installed || _simulation == null)
                    throw new InvalidOperationException(
                        "Native production runtime is not installed.");
                simulation = _simulation;
            }
            simulation.ExecuteArmedCanonicalInvocation(
                generation,
                plan ?? throw new ArgumentNullException(nameof(plan)));
        }

        public void Teardown()
        {
            lock (_gate)
            {
                if (!_installed)
                    return;
                try
                {
                    _boundary.Teardown();
                }
                finally
                {
                    NativeWorldProposalTargetCapture.Uninstall(_targetCapture);
                    _simulation = null;
                    _installed = false;
                }
            }
        }

        private sealed class ProposalSinkAdapter : INativeProposalSink
        {
            private readonly IProductionNativeProposalSink _sink;

            internal ProposalSinkAdapter(IProductionNativeProposalSink sink)
                => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

            public void Submit(
                IProposalRegistration registration,
                NativeProposal proposal)
                => _sink.Submit(
                    registration ?? throw new ArgumentNullException(nameof(registration)),
                    new ProductionNativeProposal(
                        proposal?.ProposalId
                            ?? throw new ArgumentNullException(nameof(proposal)),
                        proposal.CausalKey,
                        proposal.Payload));
        }
    }
}
