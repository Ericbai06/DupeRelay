using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public interface ITrustedProposalIdentityResolver
    {
        bool TryResolve(
            TrustedTransportIdentity source,
            out TrustedProposalIdentity identity);
    }

    public interface ILocalProposalIdentitySource
    {
        TrustedProposalIdentity Capture();
    }

    public interface ITrustedAuthorityBindingResolver
    {
        bool TryResolve(
            TrustedTransportIdentity source,
            CanonicalAuthorityEnvelope envelope,
            out AuthorityReceiveBinding binding);

        bool TryResolveReady(
            TrustedTransportIdentity source,
            out AuthorityReceiveBinding binding);
    }

    public interface IClientRuntimeStatusSource
    {
        ClientRuntimeStatus ReadStatus();

        /// <summary>
        /// This client's last applied tick receipt, or null when unbound.
        /// </summary>
        AppliedSimulationReceipt ReadAppliedReceipt();

        /// <summary>
        /// How far this client's receive cursor has advanced, or null.
        /// </summary>
        JournalPrefixCommitment ReadReceivedCommitment();

        /// <summary>
        /// Fills the native plan slot for the next tick this client owes.
        /// </summary>
        void ArmNextPendingTick();

        /// <summary>
        /// Ticks handed to this client but not yet applied, or -1 when there is
        /// no bound client to ask.
        /// </summary>
        int ReadPendingTickCount();

        /// <summary>
        /// Milliseconds since an authority frame last landed, or null when none
        /// has in this session.
        /// </summary>
        /// <remarks>
        /// Counts contact, not backlog. <see cref="ReadPendingTickCount"/> is
        /// derived from frames that arrived, so a client receiving nothing
        /// reads zero pending and looks healthy -- this is the field that
        /// separates "caught up" from "cut off".
        /// </remarks>
        long? ReadMillisecondsSinceAuthorityFrame();
    }

    public sealed class MultiplayerCommandPlanes
    {
        public HostAuthoritySessionSlot Host { get; }
        public IHostAuthoritySessionFactory HostSessions { get; }
        public IClientCommandPlane Client { get; }
        public ISimulationLoopSink ClientSimulation { get; }
        public IClientSessionBoundary ClientSessions { get; }
        public IClientRuntimeStatusSource ClientStatus { get; }
        public IClientSessionRuntimeFactory ClientRuntimeFactory { get; }

        public MultiplayerCommandPlanes(
            HostAuthoritySessionSlot host,
            IHostAuthoritySessionFactory hostSessions,
            IClientCommandPlane client,
            ISimulationLoopSink clientSimulation,
            IClientSessionBoundary clientSessions,
            IClientRuntimeStatusSource clientStatus,
            IClientSessionRuntimeFactory clientRuntimeFactory)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            HostSessions = hostSessions
                ?? throw new ArgumentNullException(nameof(hostSessions));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            ClientSimulation = clientSimulation
                ?? throw new ArgumentNullException(nameof(clientSimulation));
            ClientSessions = clientSessions
                ?? throw new ArgumentNullException(nameof(clientSessions));
            ClientStatus = clientStatus
                ?? throw new ArgumentNullException(nameof(clientStatus));
            ClientRuntimeFactory = clientRuntimeFactory
                ?? throw new ArgumentNullException(nameof(clientRuntimeFactory));
        }
    }

    public interface IMultiplayerCommandPlaneFactory
    {
        MultiplayerCommandPlanes Create(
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
            string gameBuildId);
    }

    public sealed class ProductionProtocolCodecs
    {
        public CommandCodec Command { get; }
        public TickStartFrameCodec TickStart { get; }
        public TickCompletionFrameCodec TickCompletion { get; }
        public AuthorityFrameEnvelopeCodec AuthorityEnvelope { get; }
        public ClientIntentEnvelopeCodec ClientIntentEnvelope { get; }
        public ReadyPreparedMessageCodec ReadyPrepared { get; }
        public ReadyPreparedAckCodec ReadyPreparedAck { get; }
        public ReadyCommittedMessageCodec ReadyCommitted { get; }

        internal ProductionProtocolCodecs(
            CommandCodec command,
            TickStartFrameCodec tickStart,
            TickCompletionFrameCodec tickCompletion,
            AuthorityFrameEnvelopeCodec authorityEnvelope,
            ClientIntentEnvelopeCodec clientIntentEnvelope,
            ReadyPreparedMessageCodec readyPrepared,
            ReadyPreparedAckCodec readyPreparedAck,
            ReadyCommittedMessageCodec readyCommitted)
        {
            ReadyPreparedAck = readyPreparedAck
                ?? throw new ArgumentNullException(nameof(readyPreparedAck));
            Command = command ?? throw new ArgumentNullException(nameof(command));
            TickStart = tickStart ?? throw new ArgumentNullException(nameof(tickStart));
            TickCompletion = tickCompletion
                ?? throw new ArgumentNullException(nameof(tickCompletion));
            AuthorityEnvelope = authorityEnvelope
                ?? throw new ArgumentNullException(nameof(authorityEnvelope));
            ClientIntentEnvelope = clientIntentEnvelope
                ?? throw new ArgumentNullException(nameof(clientIntentEnvelope));
            ReadyPrepared = readyPrepared
                ?? throw new ArgumentNullException(nameof(readyPrepared));
            ReadyCommitted = readyCommitted
                ?? throw new ArgumentNullException(nameof(readyCommitted));
        }
    }

    public sealed class BootstrapBoundaries
    {
        public ITrustedProposalIdentityResolver ProposalIdentities { get; }
        public ITrustedAuthorityBindingResolver AuthorityBindings { get; }
        public ILocalProposalIdentitySource LocalProposalIdentity { get; }

        public BootstrapBoundaries(
            IAuthenticatedTransportDirectory connections,
            LocalAuthorityIdentitySlot localAuthority)
        {
            if (connections == null)
                throw new ArgumentNullException(nameof(connections));
            if (localAuthority == null)
                throw new ArgumentNullException(nameof(localAuthority));
            var proposalIdentities = new NetworkProposalIdentityResolver(
                connections,
                localAuthority);
            ProposalIdentities = proposalIdentities;
            LocalProposalIdentity = proposalIdentities;
            AuthorityBindings = new NetworkAuthorityBindingResolver(connections);
        }
    }

    public sealed class BootstrapTransport
    {
        public IAuthorityTransportPort AuthorityPort { get; }
        public IClientProposalTransportPort ClientProposalPort { get; }
        public IClientReadyTransportPort ClientReadyPort { get; }

        public BootstrapTransport(
            IAuthenticatedTransportDirectory connections,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            if (connections == null)
                throw new ArgumentNullException(nameof(connections));
            if (carriers == null)
                throw new ArgumentNullException(nameof(carriers));
            if (sender == null)
                throw new ArgumentNullException(nameof(sender));
            AuthorityPort = new NetworkAuthorityTransportPort(
                connections,
                carriers,
                sender);
            ClientProposalPort = new NetworkClientProposalTransportPort(
                connections,
                carriers,
                sender);
            ClientReadyPort = new NetworkClientReadyTransportPort(
                connections,
                carriers,
                sender);
        }
    }

    public sealed class MultiplayerBootstrapConfiguration
    {
        private readonly ProductionProcessTopology _topology;

        internal MultiplayerBootstrapConfiguration(
            ProductionProcessTopology topology)
        {
            _topology = topology
                ?? throw new ArgumentNullException(nameof(topology));
        }

        internal MultiplayerPersistentRoot Install()
            => _topology.Install();

        internal void Teardown()
            => _topology.Teardown();
    }
}
