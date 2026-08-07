using System;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class ProductionCommandPlaneDependencies
    {
        public int SchedulerVersion { get; }
        public int RandomAlgorithmVersion { get; }

        public ProductionCommandPlaneDependencies(
            int schedulerVersion,
            int randomAlgorithmVersion)
        {
            if (schedulerVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schedulerVersion));
            if (randomAlgorithmVersion <= 0) throw new ArgumentOutOfRangeException(nameof(randomAlgorithmVersion));
            SchedulerVersion = schedulerVersion;
            RandomAlgorithmVersion = randomAlgorithmVersion;
        }
    }

    public sealed class ProductionCommandPlaneFactory : IMultiplayerCommandPlaneFactory
    {
        private readonly ProductionCommandPlaneDependencies _dependencies;
        private readonly IProductionPresentationPort _presentation;
        private readonly ProductionAuthorityRuntimePorts _authority;
        private readonly IHostAuthorityLifecycleBindingProjection _lifecycleBindings;
        private readonly ClientSessionSlot _clientSlot;

        public ProductionCommandPlaneFactory(
            ProductionCommandPlaneDependencies dependencies,
            ProductionAuthorityRuntimePorts authority,
            IProductionPresentationPort presentation,
            IHostAuthorityLifecycleBindingProjection lifecycleBindings,
            ClientSessionSlot clientSlot)
        {
            _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
            _authority = authority ?? throw new ArgumentNullException(nameof(authority));
            _presentation = presentation
                ?? throw new ArgumentNullException(nameof(presentation));
            _lifecycleBindings = lifecycleBindings
                ?? throw new ArgumentNullException(nameof(lifecycleBindings));
            _clientSlot = clientSlot ?? throw new ArgumentNullException(nameof(clientSlot));
        }

        public MultiplayerCommandPlanes Create(
            ProductionProtocolCodecs codecs,
            SyncRegistry registry,
            ProposalRegistry proposals,
            HostCommandPlannerRegistry planners,
            HostAuthoritySessionSlot hostSession,
            TypedHostSimulatorPort hostSimulator,
            HostWorldActivationPortSlot worldActivation,
            IHostNativeCapturePlanner nativeCapturePlanner,
            SessionAdmissionPorts sessionAdmission,
            IClientSessionRuntimeFactory clientRuntimeFactory,
            string gameBuildId)
        {
            if (codecs == null) throw new ArgumentNullException(nameof(codecs));
            var hostConfiguration = new HostAuthorityConfiguration(
                ONI_Together.Multiplayer.Common.Protocol.ProtocolCompatibility.Current,
                gameBuildId,
                proposals,
                registry,
                new AuthorityCodecSet(
                    codecs.Command,
                    new AuthorityTickCodecSet(
                        codecs.TickStart,
                        codecs.TickCompletion,
                        new HostDeterminismVersions(
                            _dependencies.SchedulerVersion,
                            _dependencies.RandomAlgorithmVersion)),
                    codecs.AuthorityEnvelope));
            var hostPorts = new HostAuthorityPorts(
                new HostAdmissionPorts(
                    _authority,
                    _authority,
                    planners,
                    nativeCapturePlanner
                        ?? throw new ArgumentNullException(nameof(nativeCapturePlanner)),
                    hostSession
                        ?? throw new ArgumentNullException(nameof(hostSession)),
                    sessionAdmission
                        ?? throw new ArgumentNullException(nameof(sessionAdmission))),
                new HostPublicationPorts(
                    _authority,
                    _authority,
                    _authority,
                    codecs.ReadyPrepared,
                    codecs.ReadyCommitted,
                    _authority),
                new HostSimulationPorts(
                    hostSimulator,
                    hostSimulator,
                    hostSimulator.ZeroCommandTickRandom,
                    worldActivation),
                _lifecycleBindings);
            var hostSessions = new HostAuthoritySessionFactory(
                hostConfiguration,
                hostPorts);
            return new MultiplayerCommandPlanes(
                hostSession,
                hostSessions,
                _clientSlot,
                _clientSlot,
                _clientSlot,
                _clientSlot,
                clientRuntimeFactory
                    ?? throw new ArgumentNullException(nameof(clientRuntimeFactory)),
                _presentation);
        }
    }
}
