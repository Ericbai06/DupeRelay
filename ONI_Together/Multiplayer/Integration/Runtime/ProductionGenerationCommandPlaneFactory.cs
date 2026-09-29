using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionGenerationCommandPlaneDependencies
    {
        internal ProductionCommandPlaneDependencies Versions { get; }
        internal ProductionProtocolCodecs Codecs { get; }
        internal SyncRegistry ExecutionRegistry { get; }
        internal ProposalRegistry ProposalRegistry { get; }
        internal HostCommandPlannerRegistry Planners { get; }
        internal HostAuthoritySessionSlot HostSession { get; }
        internal TypedHostSimulatorPort HostSimulator { get; }
        internal HostWorldActivationPortSlot WorldActivation { get; }
        internal IHostNativeCapturePlanner NativeCapturePlanner { get; }
        internal IHostAuthorityLifecycleBindingProjection LifecycleBindings { get; }
        internal string GameBuildId { get; }
        internal CanonicalControlExecutionSlot ControlExecution { get; }

        public ProductionGenerationCommandPlaneDependencies(
            ProductionCommandPlaneDependencies versions,
            ProductionProtocolCodecs codecs,
            SyncRegistry executionRegistry,
            ProposalRegistry proposalRegistry,
            HostCommandPlannerRegistry planners,
            HostAuthoritySessionSlot hostSession,
            TypedHostSimulatorPort hostSimulator,
            HostWorldActivationPortSlot worldActivation,
            IHostNativeCapturePlanner nativeCapturePlanner,
            IHostAuthorityLifecycleBindingProjection lifecycleBindings,
            string gameBuildId,
            CanonicalControlExecutionSlot controlExecution)
        {
            ControlExecution = controlExecution
                ?? throw new ArgumentNullException(nameof(controlExecution));
            Versions = versions ?? throw new ArgumentNullException(nameof(versions));
            Codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
            ExecutionRegistry = executionRegistry
                ?? throw new ArgumentNullException(nameof(executionRegistry));
            ProposalRegistry = proposalRegistry
                ?? throw new ArgumentNullException(nameof(proposalRegistry));
            Planners = planners ?? throw new ArgumentNullException(nameof(planners));
            HostSession = hostSession
                ?? throw new ArgumentNullException(nameof(hostSession));
            HostSimulator = hostSimulator
                ?? throw new ArgumentNullException(nameof(hostSimulator));
            WorldActivation = worldActivation
                ?? throw new ArgumentNullException(nameof(worldActivation));
            NativeCapturePlanner = nativeCapturePlanner
                ?? throw new ArgumentNullException(nameof(nativeCapturePlanner));
            LifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
            GameBuildId = string.IsNullOrWhiteSpace(gameBuildId)
                ? throw new ArgumentException(
                    "Exact game build id is required.", nameof(gameBuildId))
                : gameBuildId;
        }
    }

    internal sealed class ProductionGenerationCommandPlaneFactory
        : IGenerationCommandPlaneFactory
    {
        private readonly ProductionGenerationCommandPlaneDependencies _dependencies;
        private readonly GenerationSessionSimulationLoopSlot _sessionSimulationLoop;

        public ProductionGenerationCommandPlaneFactory(
            ProductionGenerationCommandPlaneDependencies dependencies,
            GenerationSessionSimulationLoopSlot sessionSimulationLoop)
        {
            _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));
            _sessionSimulationLoop = sessionSimulationLoop
                ?? throw new ArgumentNullException(nameof(sessionSimulationLoop));
        }

        public GenerationCommandPlane Create(
            AuthenticatedControlBootstrap bootstrap,
            CanonicalGenerationInputs inputs,
            GenerationSimulationAggregate simulation)
        {
            if (bootstrap == null)
                throw new ArgumentNullException(nameof(bootstrap));
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (simulation == null) throw new ArgumentNullException(nameof(simulation));
            CanonicalEpochGeneration generation = inputs.CanonicalGeneration;
            if (bootstrap.CanonicalGeneration != generation
                || simulation.CanonicalGeneration != generation)
            {
                throw new ArgumentException(
                    "Bootstrap, canonical inputs and simulation must share one generation.");
            }

            var authority = new ProductionAuthorityRuntimePorts(
                bootstrap.AuthenticatedTransportDirectory,
                bootstrap.AuthenticatedHostPeerPublisher,
                inputs.HostIssuer);
            SessionAdmissionPorts sessionAdmissions = CreateAdmissions(
                bootstrap, inputs);
            IHostAuthoritySessionFactory host = CreateHostFactory(
                authority, sessionAdmissions);
            var client = new ClientSessionRuntimeFactory(
                inputs.ClientCatalogs,
                inputs.ClientPorts,
                bootstrap.ClientTailBuffer,
                bootstrap.ClientJournalBacklog,
                simulation.NativePlans,
                _dependencies.ControlExecution);
            var factories = new GenerationSessionFactories(
                generation,
                new GenerationSessionFactoryPorts(
                    host,
                    client,
                    _sessionSimulationLoop));
            HostAuthorityGenerationReservation hostReservation =
                _dependencies.HostSession.PrepareGeneration(
                    generation,
                    bootstrap.HostAdmissions);
            return new GenerationCommandPlane(
                generation,
                bootstrap,
                new GenerationCommandPlaneParts(
                    hostReservation,
                    authority,
                    new GenerationCommandPlaneBindings(
                        sessionAdmissions,
                        factories,
                        simulation.NativePlans)));
        }

        private SessionAdmissionPorts CreateAdmissions(
            AuthenticatedControlBootstrap bootstrap,
            CanonicalGenerationInputs inputs)
            => new SessionAdmissionPorts(
                inputs.FrozenManifest,
                inputs.SessionCapacities,
                bootstrap.TrustedBindings,
                inputs.HostIssuer,
                inputs.SnapshotTransfers,
                // From the bootstrap, because that is the only object on this
                // path that belongs to one session: the frozen policy the rest
                // of these inputs come from is process-lived, and a password
                // read from there would be whatever the last session set.
                bootstrap.LobbyPassword);

        private IHostAuthoritySessionFactory CreateHostFactory(
            ProductionAuthorityRuntimePorts authority,
            SessionAdmissionPorts sessionAdmissions)
        {
            HostAuthorityConfiguration configuration = CreateHostConfiguration();
            HostAuthorityPorts ports = CreateHostPorts(authority, sessionAdmissions);
            return new HostAuthoritySessionFactory(configuration, ports);
        }

        private HostAuthorityConfiguration CreateHostConfiguration()
            => new HostAuthorityConfiguration(
                ProtocolCompatibility.Current,
                _dependencies.GameBuildId,
                _dependencies.ProposalRegistry,
                _dependencies.ExecutionRegistry,
                new AuthorityCodecSet(
                    _dependencies.Codecs.Command,
                    new AuthorityTickCodecSet(
                        _dependencies.Codecs.TickStart,
                        _dependencies.Codecs.TickCompletion,
                        new HostDeterminismVersions(
                            _dependencies.Versions.SchedulerVersion,
                            _dependencies.Versions.RandomAlgorithmVersion)),
                    _dependencies.Codecs.AuthorityEnvelope));

        private HostAuthorityPorts CreateHostPorts(
            ProductionAuthorityRuntimePorts authority,
            SessionAdmissionPorts sessionAdmissions)
            => new HostAuthorityPorts(
                new HostAdmissionPorts(
                    authority,
                    _dependencies.Planners,
                    _dependencies.NativeCapturePlanner,
                    _dependencies.HostSession,
                    sessionAdmissions),
                new HostPublicationPorts(
                    authority,
                    authority,
                    authority,
                    _dependencies.Codecs.ReadyPrepared,
                    _dependencies.Codecs.ReadyCommitted,
                    authority),
                new HostSimulationPorts(
                    _dependencies.HostSimulator,
                    _dependencies.HostSimulator,
                    _dependencies.HostSimulator.ZeroCommandTickRandom,
                    _dependencies.WorldActivation),
                _dependencies.LifecycleBindings);
    }
}
