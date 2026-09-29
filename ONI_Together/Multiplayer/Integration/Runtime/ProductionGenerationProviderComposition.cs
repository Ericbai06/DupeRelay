using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Genesis;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Modules.World;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal static class ProductionGenerationProviderComposition
    {
        internal static void Compose(
            ProductionPreRootComposition preRoot,
            ProductionGenerationOwnerBundle owners)
        {
            if (preRoot == null) throw new ArgumentNullException(nameof(preRoot));
            if (owners == null) throw new ArgumentNullException(nameof(owners));
            owners.RequireOwnerOf(preRoot);

            ProductionGenerationRootCompositionResult evidenceResult =
                ProductionGenerationRootComposition.Compose(
                    new ProductionGenerationRootEvidence(
                        preRoot.Identities,
                        preRoot.Protocol,
                        preRoot.Generation));
            if (!evidenceResult.CanBindAtomically)
                throw new ProductionGenerationRootCompositionException(evidenceResult);

            // Construction-proven providers are gated by building them from their
            // exact owners. ProductionGenerationProviderInputs fails closed per
            // provider id, so an absent owner surfaces as the same typed blocker the
            // evidence gate reports instead of terminating a boot no pre-gate can
            // evaluate.
            ProviderGraph graph;
            try
            {
                graph = ProviderGraph.Create(preRoot, owners);
            }
            catch (ArgumentNullException exception)
                when (ProductionGenerationProviderRequirements.TryResolve(
                    exception.ParamName, out _))
            {
                throw new ProductionGenerationRootCompositionException(
                    ProductionGenerationRootComposition.FromAbsentProvider(
                        exception.ParamName),
                    exception);
            }
            ProductionGenerationAssemblyProviderBinding binding =
                new ProductionGenerationProviderComposer(
                        preRoot.Generation,
                        owners.HostSession,
                        owners.HostReloadFence)
                    .Compose(graph.Inputs);
            owners.BindSessionLifecycle(binding.Lifecycle);
            preRoot.Protocol.NativeRuntime
                .BindPreGenerationNativeTickActivationPump(binding.Lifecycle);
        }

        private sealed class ProviderGraph
        {
            internal ProductionGenerationProviderInputs Inputs { get; }

            private ProviderGraph(ProductionGenerationProviderInputs inputs)
                => Inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));

            internal static ProviderGraph Create(
                ProductionPreRootComposition preRoot,
                ProductionGenerationOwnerBundle owners)
            {
                FrozenBootstrapPolicy policy = preRoot.Protocol.Policy;
                ClientSessionCapacities clientCapacities =
                    policy.ClientSessionCapacities.Capacities;
                var hostSimulator = new TypedHostSimulatorPort(
                    preRoot.Protocol.Catalogs.Executions,
                    new TypedHostSimulatorDependencies(
                        preRoot.Identities.Mutations,
                        owners.Random,
                        preRoot.Protocol.NativeRuntime.NativeSimulationState,
                        owners.Lifecycles,
                        preRoot.Protocol.NativeRuntime.ActiveWorlds,
                        owners.PendingCommands));
                AuthorityCodecSet authorityCodecs = CreateAuthorityCodecs(
                    preRoot, policy);
                var transferVerifier = new CanonicalSnapshotTransferVerifier();
                var admissionFacts = new HostGenerationAdmissionFactsSlot();
                var issuer = new HostAuthorityAdmissionMaterialIssuer(
                    admissionFacts,
                    transferVerifier,
                    owners.HostLifecycle);
                SealedArtifactTransferHandoff clientSnapshotTarget = preRoot.Generation
                    .Artifacts.CreateTransferHandoff();
                GenerationDependencies generation = CreateGenerationDependencies(
                    preRoot,
                    owners,
                    policy,
                    clientCapacities,
                    issuer);
                var originFacts = new FreshHostGenesisOriginFactsSource(
                    new FreshHostGenesisRuntimeSources(
                        hostSimulator,
                        owners.Random,
                        preRoot.Protocol.NativeRuntime.PreGenerationNativeTickFacts),
                    new FreshHostGenesisProductionIdentity(
                        preRoot.Protocol.BuildFacts,
                        preRoot.Protocol.Catalogs),
                    owners.CanonicalGenerationAllocator,
                    owners.SnapshotGenerations);
                var simulationFactory = CreateSimulationFactory(
                    preRoot,
                    owners,
                    hostSimulator,
                    authorityCodecs,
                    originFacts);
                var genesis = new FreshHostGenesisBootstrapExecutor(
                    new FreshHostGenesisExecutionPorts(
                        preRoot.Protocol.ControlExecution,
                        new FreshHostGenesisArtifactPorts(
                            new FreshHostGenesisArtifactPort(
                                new InitialArtifactCapturePort(
                                    owners.InitialCapture)),
                            issuer,
                            new ProductionFreshHostGenerationEntropySource())));
                var commandPlanes = new ProductionGenerationCommandPlaneFactory(
                    new ProductionGenerationCommandPlaneDependencies(
                        new ProductionCommandPlaneDependencies(
                            SchedulerVersion,
                            policy.Determinism.RandomAlgorithmVersion),
                        preRoot.Protocol.Codecs,
                        preRoot.Protocol.Catalogs.Executions,
                        preRoot.Protocol.Catalogs.Proposals,
                        preRoot.Protocol.Catalogs.Planners,
                        owners.HostSession,
                        hostSimulator,
                        owners.WorldActivation,
                        new ProductionHostNativeCommandPlanner(
                            owners.Lifecycles.CreateIdentityReservationPort(),
                            owners.PendingCommands),
                        owners.HostLifecycle,
                        preRoot.Protocol.BuildFacts.GameBuildId,
                        preRoot.Protocol.ControlExecution),
                    preRoot.Generation.SessionSimulationLoop);
                var publication = new ProductionGenerationPublicationPort(
                    owners.Artifacts,
                    owners.GenerationTransport,
                    owners.LocalAuthority,
                    owners.HostLifecycle,
                    admissionFacts,
                    owners.HostSession,
                    owners.HostPublication,
                    owners.ClientWorldBinding);
                var clientActivation =
                    new ProductionClientSnapshotActivationFactory(
                        preRoot.Protocol.NativeRuntime,
                        owners.Lifecycles,
                        preRoot.Protocol.Catalogs.Executions,
                        preRoot.Protocol.Catalogs.Proposals,
                        preRoot.Identities.WorldLoadCompletions,
                        owners.WorldLoadLifecycle);
                var clientPreload = new AuthenticatedClientPreloadSource(
                    owners.SessionControlFactory,
                    new AuthenticatedControlBootstrapInputs(
                        owners.CanonicalWireIngress,
                        clientCapacities,
                        admissionFacts,
                        issuer,
                        issuer,
                        clientSnapshotTarget),
                    owners.Artifacts,
                    preRoot.Generation.Control);
                return new ProviderGraph(new ProductionGenerationProviderInputs(
                    simulationFactory,
                    owners.SessionControlFactory,
                    commandPlanes,
                    publication,
                    genesis,
                    preRoot.Protocol.NativeLayout,
                    originFacts,
                    preRoot.Identities.WorldEvents,
                    new FreshHostControlInputsFactory(generation),
                    clientPreload,
                    new ClientControlInputsSource(generation),
                    clientActivation,
                    new ProductionClientHelloSource(
                        ProtocolCompatibility.Current,
                        preRoot.Protocol.BuildFacts.GameBuildId,
                        preRoot.Protocol.Policy.ProposalRegistryFingerprint,
                        preRoot.Protocol.Policy.ExecutionRegistryFingerprint,
                        preRoot.Protocol.Policy.Manifest)));
            }

            private const int SchedulerVersion = 1;

            private static ProductionGenerationSimulationFactory
                CreateSimulationFactory(
                    ProductionPreRootComposition preRoot,
                    ProductionGenerationOwnerBundle owners,
                    TypedHostSimulatorPort hostSimulator,
                    AuthorityCodecSet authorityCodecs,
                    IFreshHostGenerationRandomStateSource randomState)
            {
                var deterministic =
                    new ProductionGenerationDeterministicStateBindingFactory(
                        new ProductionGenerationCanonicalDeterministicStateFactory(
                            new ProductionGenerationCanonicalStateDependencies(
                                owners.Lifecycles,
                                preRoot.Protocol.SemanticSeals,
                                owners.PendingCommands)),
                        owners.State);
                return new ProductionGenerationSimulationFactory(
                    new ProductionGenerationSimulationDependencies(
                        new GenerationSimulationStateSources(
                            preRoot.Protocol.NativeRuntime,
                            preRoot.Protocol.Catalogs,
                            deterministic,
                            owners.Random),
                        new FreshGenerationSimulationSources(
                            randomState,
                            new ProductionFreshGenesisNativeStepPlanSource(),
                            new FreshGenesisTickPorts(
                                preRoot.Protocol.Catalogs.Executions,
                                authorityCodecs,
                                hostSimulator,
                                preRoot.Protocol.NativeRuntime,
                                hostSimulator))));
            }

            private static GenerationDependencies CreateGenerationDependencies(
                ProductionPreRootComposition preRoot,
                ProductionGenerationOwnerBundle owners,
                FrozenBootstrapPolicy policy,
                ClientSessionCapacities clientCapacities,
                HostAuthorityAdmissionMaterialIssuer issuer)
                => new GenerationDependencies(
                    new HostGenerationInputs(
                        policy.Manifest,
                        policy.SessionCapacities,
                        new HostGenerationPorts(issuer, issuer)),
                    new ClientGenerationInputs(
                        new ClientSessionCatalogs(
                            preRoot.Protocol.Catalogs.Executions,
                            preRoot.Protocol.Catalogs.Proposals,
                            new ClientAuthorityCodecSet(
                                preRoot.Protocol.Codecs.Command,
                                new ClientAuthorityTickCodecs(
                                    preRoot.Protocol.Codecs.TickStart,
                                    preRoot.Protocol.Codecs.TickCompletion),
                                preRoot.Protocol.Codecs.AuthorityEnvelope),
                            preRoot.Protocol.Codecs.ReadyCommitted),
                        owners.ClientPorts,
                        clientCapacities),
                    new GenerationBoundaryInputs(
                        owners.CanonicalWireIngress,
                        owners.WorldDispatch));

            private static AuthorityCodecSet CreateAuthorityCodecs(
                ProductionPreRootComposition preRoot,
                FrozenBootstrapPolicy policy)
                => new AuthorityCodecSet(
                    preRoot.Protocol.Codecs.Command,
                    new AuthorityTickCodecSet(
                        preRoot.Protocol.Codecs.TickStart,
                        preRoot.Protocol.Codecs.TickCompletion,
                        new HostDeterminismVersions(
                            SchedulerVersion,
                            policy.Determinism.RandomAlgorithmVersion)),
                    preRoot.Protocol.Codecs.AuthorityEnvelope);
        }

        private sealed class InitialArtifactCapturePort
            : IInitialHostArtifactCapturePort
        {
            private readonly SealedArtifactCaptureHandoff _capture;

            internal InitialArtifactCapturePort(
                SealedArtifactCaptureHandoff capture)
                => _capture = capture
                    ?? throw new ArgumentNullException(nameof(capture));

            public SealedCanonicalArtifact CaptureAndPublishInitialArtifact(
                CanonicalSnapshotCaptureRequest request,
                SnapshotGeneration snapshotGeneration)
                => _capture.CaptureAndPublish(request, snapshotGeneration);
        }
    }
}
