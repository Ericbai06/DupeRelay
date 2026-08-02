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
            string gameBuildId)
        {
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
        : IP13GenerationCommandPlaneFactory
    {
        private readonly ProductionGenerationCommandPlaneDependencies _dependencies;

        public ProductionGenerationCommandPlaneFactory(
            ProductionGenerationCommandPlaneDependencies dependencies)
            => _dependencies = dependencies
                ?? throw new ArgumentNullException(nameof(dependencies));

        public P13GenerationCommandPlane Create(
            P13AuthenticatedControlBootstrap bootstrap,
            P13CanonicalGenerationInputs inputs,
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
            P13SessionAdmissionPorts p13Admissions = CreateP13Admissions(
                bootstrap, inputs);
            IHostAuthoritySessionFactory host = CreateHostFactory(
                authority, p13Admissions);
            var client = new ClientSessionRuntimeFactory(
                inputs.ClientCatalogs,
                inputs.ClientPorts,
                bootstrap.ClientTailBuffer,
                simulation.NativePlans);
            var factories = new P13GenerationSessionFactories(
                generation,
                new P13GenerationSessionFactoryPorts(
                    host,
                    client,
                    simulation.RoleLoop));
            HostAuthorityGenerationReservation hostReservation =
                _dependencies.HostSession.PrepareGeneration(
                    generation,
                    bootstrap.HostAdmissions);
            return new P13GenerationCommandPlane(
                generation,
                bootstrap,
                new P13GenerationCommandPlaneParts(
                    hostReservation,
                    authority,
                    new P13GenerationCommandPlaneBindings(
                        p13Admissions,
                        factories,
                        simulation.NativePlans)));
        }

        private P13SessionAdmissionPorts CreateP13Admissions(
            P13AuthenticatedControlBootstrap bootstrap,
            P13CanonicalGenerationInputs inputs)
            => new P13SessionAdmissionPorts(
                inputs.FrozenManifest,
                inputs.SessionCapacities,
                bootstrap.TrustedBindings,
                inputs.HostIssuer,
                inputs.SnapshotTransfers);

        private IHostAuthoritySessionFactory CreateHostFactory(
            ProductionAuthorityRuntimePorts authority,
            P13SessionAdmissionPorts p13Admissions)
        {
            HostAuthorityConfiguration configuration = CreateHostConfiguration();
            HostAuthorityPorts ports = CreateHostPorts(authority, p13Admissions);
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
            P13SessionAdmissionPorts p13Admissions)
            => new HostAuthorityPorts(
                new HostAdmissionPorts(
                    authority,
                    authority,
                    _dependencies.Planners,
                    _dependencies.NativeCapturePlanner,
                    _dependencies.HostSession,
                    p13Admissions),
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
