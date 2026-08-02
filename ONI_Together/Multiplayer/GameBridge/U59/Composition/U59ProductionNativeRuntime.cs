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
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
using ONI_Together.Multiplayer.GameBridge.U59.Social;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.U59.Composition;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    internal sealed class U59ProductionNativeRuntime : IProductionNativeRuntime
    {
        private readonly object _gate = new();
        private readonly U59ProductionBoundary _boundary;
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
        private readonly U59WorldProposalTargetCapturePort _targetCapture;
        private readonly U59NativeLayoutRuntime _nativeLayout;
        private bool _proposalIngressBound;
        private bool _installed;
        private U59SimulationLoopAdapter _simulation;

        public ProductionRegistrationSourceBundle RegistrationSources { get; }
        public SyncPatchRegistry PatchRegistry { get; }
        public INativeWorldLoadPort WorldLoads => _boundary.WorldLoads;
        public IFreshHostNativeWorldLoadPort FreshHostWorldLoads
            => _boundary.FreshHostWorldLoads;
        public IFreshHostCanonicalRandomSource FreshHostCanonicalRandom { get; }
        public ISnapshotArtifactPort SnapshotArtifacts { get; }
        public ICanonicalNativeSaveObservationSource NativeSaveObservations { get; }
        public IActiveSimulationWorldSource ActiveWorlds { get; }
        public IReadOnlyWorldSnapshotStatePort SnapshotState { get; }
        public IIncubationPendingLifecyclePort PendingIncubations { get; }
        public IProductionPresentationPort Presentation { get; }
        public ICanonicalNativeStepPlanPort NativeStepPlans { get; }
        public ICanonicalNativeSimulationStatePort NativeSimulationState { get; }
        public IPreGenerationNativeTickFactsSource PreGenerationNativeTickFacts
            => _boundary.PreGenerationTicks;

        internal U59ProductionNativeRuntime(ProductionNativeRuntimeInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            _lifecycles = inputs.Lifecycles;
            _mutationGate = inputs.MutationGate;
            _incubationIngressPolicy = inputs.NativeIncubationIngressPolicy;
            _nativeSpawnIngressPolicy = inputs.NativeSpawnIngressPolicy;
            _proposalIngressPolicy = inputs.ProposalIngressPolicy;
            _boundary = U59ProductionBoundary.Create(
                inputs.Harmony,
                new U59ProductionBoundaryDependencies(
                    inputs.Lifecycles,
                    inputs.LifecycleObservations,
                    inputs.WorldLoadCompletions,
                    inputs.NativeObservations));

            U59HarmonyTargetCatalog catalog = _boundary.Prepare();
            _nativeLayout = new U59NativeLayoutRuntime(catalog);
            _toolIngress =
                Composition.U59ProductionIngressCatalog.BindTools(catalog);
            _worldIngress = U59WorldIngressCatalog.Bind(catalog);
            _socialIngress =
                Composition.U59ProductionIngressCatalog.BindSocial(catalog);
            PatchRegistry = U59SyncPatchRegistryFactory.Create(
                _toolIngress,
                _socialIngress,
                _worldIngress);
            _permitIssuer = catalog.CreatePermitIssuer(_mutationGate);
            _targetCapture = new U59WorldProposalTargetCapturePort(
                _boundary.NativeTargets);

            _destruction = new DestructionCoordinator(
                inputs.Lifecycles,
                new U59DestructionNativeAdapter(_boundary.NativeTargets),
                _mutationGate);
            var entities = new U59EntityMaterializationComposition(
                inputs.Lifecycles,
                _boundary.NativeTargets,
                _mutationGate,
                _permitIssuer,
                _worldIngress,
                _destruction);
            var socialTargets = new U59SocialTargetPort(
                inputs.Lifecycles, _boundary.NativeTargets);
            var schedules = new U59ScheduleNativePort(
                _boundary.NativeTargets, _permitIssuer, _socialIngress);
            var policies = new U59PolicyNativePorts(
                _boundary.NativeTargets, _permitIssuer, _socialIngress);
            var socialProposals = new SocialProposalCatalog();

            var worldSources = new Composition.U59WorldRegistrationDependencies(entities);
            var toolSources = new Composition.U59ToolsRegistrationDependencies(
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
                    new Composition.U59WorldProposalRegistrationSource(),
                    new Composition.U59ToolsProposalRegistrationSource(),
                    new Composition.U59SocialProposalRegistrationSource(socialProposals),
                    new Composition.U59PolicyProposalRegistrationSource(socialProposals)
                },
                new IProductionExecutionRegistrationSource[]
                {
                    new Composition.U59EntityLifecycleExecutionSource(
                        entities.EntityLifecycles),
                    new Composition.U59WorldExecutionRegistrationSource(worldSources),
                    new Composition.U59ToolsExecutionRegistrationSource(toolSources),
                    new Composition.U59SocialExecutionRegistrationSource(socialExecutions),
                    new Composition.U59PolicyExecutionRegistrationSource(policyExecutions)
                },
                new IProductionPlannerRegistrationSource[]
                {
                    new Composition.U59WorldPlannerRegistrationSource(worldSources),
                    new Composition.U59ToolsPlannerRegistrationSource(toolSources),
                    new Composition.U59SocialPlannerRegistrationSource(inputs.PolicyRevisions),
                    new Composition.U59PolicyPlannerRegistrationSource(inputs.PolicyRevisions)
                });

            PendingIncubations = new IncubationPendingLifecyclePort();
            FreshHostCanonicalRandom = new U59FreshHostCanonicalRandomSource();
            var snapshots = new U59SnapshotArtifactAdapter();
            SnapshotArtifacts = snapshots;
            NativeSaveObservations = snapshots;
            ActiveWorlds = new U59ActiveSimulationWorldSource();
            SnapshotState = new U59GridWorldSnapshotStatePort();
            Presentation = new U59ProductionPresentationPort(_mutationGate);
            U59CanonicalSimulationStatePort nativeSimulationState =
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
                    "Semantic snapshot patch registry does not match the frozen U59 registry.");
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
                        "Proposal ingress must bind before the U59 runtime installs.");
                if (_proposalIngressBound)
                    throw new InvalidOperationException(
                        "U59 proposal ingress is already bound.");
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
                        "U59 production runtime is already installed.");
                if (!_proposalIngressBound)
                    throw new InvalidOperationException(
                        "U59 proposal and native-observation ingress must bind before install.");
                U59WorldProposalTargetCapture.Install(_targetCapture);
                try
                {
                    var simulation = new U59SimulationLoopAdapter(
                        simulationLoop,
                        NativeSimulationState);
                    _nativeLayout.BeginCollection();
                    _boundary.Install(simulation, _nativeLayout.Ingress);
                    _simulation = simulation;
                    _installed = true;
                }
                catch
                {
                    U59WorldProposalTargetCapture.Uninstall(_targetCapture);
                    _boundary.Teardown();
                    throw;
                }
            }
        }

        public void ExecuteArmedCanonicalPlan(
            CanonicalEpochGeneration generation,
            CanonicalNativeStepPlan plan)
        {
            U59SimulationLoopAdapter simulation;
            lock (_gate)
            {
                if (!_installed || _simulation == null)
                    throw new InvalidOperationException(
                        "U59 production runtime is not installed.");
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
                    U59WorldProposalTargetCapture.Uninstall(_targetCapture);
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
