using System;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed partial class AuthenticatedControlBootstrap
    {
        private readonly object _gate = new object();
        private readonly AuthenticatedControlBootstrapInputs _inputs;
        private AuthenticatedControlBootstrapState _state;
        private CanonicalEpochGeneration? _generation;
        private IGenerationNativeStepPlanPort _nativeStepPlans;

        private LobbySessionPassword _lobbyPassword;

        public ControlBootstrapIncarnation Incarnation { get; }
        public CanonicalEpochGeneration? CanonicalGeneration
        {
            get { lock (_gate) return _generation; }
        }

        /// <summary>
        /// The lobby password the session using this bootstrap stated, or null
        /// until one has.
        /// </summary>
        /// <remarks>
        /// Null is not a lobby without a password -- that is
        /// <see cref="LobbySessionPassword.Open"/>, a real value. Null means no
        /// session has stated one, and the admission ports refuse to be built
        /// from it, so a path that reaches generation assembly without arming
        /// fails there instead of hosting an open lobby by accident.
        /// </remarks>
        public LobbySessionPassword LobbyPassword
        {
            get { lock (_gate) return _lobbyPassword; }
        }

        /// <summary>
        /// States the lobby password for the session about to use this
        /// bootstrap.
        /// </summary>
        /// <remarks>
        /// Overwriting rather than one-shot, and deliberately so: this object
        /// outlives one session -- the preload source hands the same
        /// incarnation back until it is released -- so a one-shot would either
        /// refuse the second session in a process or leak the first session's
        /// password into it. Both session entry points state theirs before
        /// anything can be admitted, which is what makes overwrite the safe
        /// direction: the value is always written by the session that is about
        /// to use it, and never has to be remembered to be cleared.
        /// </remarks>
        public void ArmLobbyPassword(LobbySessionPassword lobbyPassword)
        {
            if (lobbyPassword == null)
                throw new ArgumentNullException(nameof(lobbyPassword));
            lock (_gate) _lobbyPassword = lobbyPassword;
        }

        public IAuthenticatedTransportDirectory AuthenticatedTransportDirectory
            => Connections;

        public IAuthenticatedHostPeerPublisher AuthenticatedHostPeerPublisher
            => Connections;

        public NetworkTrustedTransportBindingResolver TrustedBindings { get; }
        public AuthenticatedClientSessionProjectionSlot ClientProjections { get; }
        public HostSessionAdmissionSlot HostAdmissions { get; }
        public ClientTailBuffer ClientTailBuffer { get; }
        public ClientJournalBacklogSlot ClientJournalBacklog { get; }

        internal NetworkSessionTransportDirectory Connections { get; }
        internal SessionTransportLifecycle TransportLifecycle { get; }
        internal NativeTransportActivationPort TransportActivation { get; }
        internal NetworkSessionHandshakeTransportPort ClientHandshakeTransport { get; }
        internal NetworkHostSessionControlTransportPort HostAdmissionTransport { get; }
        internal NetworkHostSnapshotTransferTransportPort HostSnapshotTransferTransport { get; }
        internal ClientHandshakeDriver ClientHandshake { get; }
        internal SessionControlIngress Ingress { get; }
        internal ClientSessionActivationSlot ClientActivation { get; }

        internal AuthenticatedControlBootstrap(
            AuthenticatedControlBootstrapInputs inputs,
            INativeTransportFactory nativeTransports)
        {
            _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            if (nativeTransports == null)
                throw new ArgumentNullException(nameof(nativeTransports));
            Incarnation = new ControlBootstrapIncarnation(Guid.NewGuid());
            Connections = new NetworkSessionTransportDirectory();
            TransportLifecycle = new SessionTransportLifecycle(Connections);
            Connections.BindPublisher(TransportLifecycle);
            var nativeIngress = new NativeIngress(inputs.WireIngress);
            TransportActivation = new NativeTransportActivationPort(
                TransportLifecycle, nativeIngress, nativeTransports);
            TrustedBindings = new NetworkTrustedTransportBindingResolver(
                Connections);
            GridCorrection = new PhysicalGridCorrectionRuntime(Connections, TransportLifecycle, TrustedBindings);
            var helloCodec = new ClientHelloCodec(
                SessionControlProtocol.CurrentSchemaVersion,
                SessionControlProtocol.MaximumMessageBytes);
            var admissionCodec = new ClientAdmissionCodec(
                SessionControlProtocol.CurrentSchemaVersion,
                SessionControlProtocol.MaximumMessageBytes);
            ClientHandshakeTransport = new NetworkSessionHandshakeTransportPort(
                helloCodec, Connections, TransportLifecycle);
            HostAdmissionTransport = new NetworkHostSessionControlTransportPort(
                admissionCodec, Connections, TransportLifecycle);
            ClientProjections = new AuthenticatedClientSessionProjectionSlot();
            HostAdmissions = new HostSessionAdmissionSlot();
            // Every transport's disconnect reaches the carrier registry; this
            // is what carries it the rest of the way to the host authority, so
            // a peer that leaves stops holding a lease and stops pacing ticks.
            Connections.BindPeerDepartures(HostAdmissions);
            HostAdmissions.BindSnapshotSources(
                inputs.HostGenerationFacts,
                inputs.SnapshotTransferIdentities);
            ClientTailBuffer = new ClientTailBuffer(
                inputs.ClientCapacities.JournalFrames);
            ClientJournalBacklog = new ClientJournalBacklogSlot();
            ClientHandshake = new ClientHandshakeDriver(
                helloCodec,
                ClientHandshakeTransport,
                TrustedBindings,
                Connections,
                new AuthenticatedClientSessionProjectionMaterializer(
                    inputs.ClientCapacities),
                ClientProjections);
            HostSnapshotTransferTransport = new NetworkHostSnapshotTransferTransportPort(
                inputs.HostGenerationFacts,
                inputs.SnapshotTransfers,
                HostAdmissions,
                Connections,
                TransportLifecycle);
            // The host's issuer pins a transfer by ReferenceEquals against the
            // instance it minted, which is right for the host and impossible for
            // a joiner: the client never issued one, and its copy is a fresh
            // object decoded off the wire. A client verifies the same identity by
            // value instead.
            var clientSnapshotTransfer = new ClientSnapshotTransferIngress(
                ClientProjections,
                TrustedBindings,
                new Host.Joining.CanonicalSnapshotTransferVerifier(),
                inputs.ClientSnapshotTarget,
                ClientJournalBacklog);
            Ingress = new SessionControlIngress(
                new SessionControlCodecs(helloCodec, admissionCodec),
                new HostControlIngressPorts(
                    TrustedBindings, Connections, HostAdmissions,
                    HostSnapshotTransferTransport),
                new ControlTransportDrivers(
                    HostAdmissionTransport, ClientHandshake,
                    clientSnapshotTransfer));
            ClientActivation = new ClientSessionActivationSlot(
                Connections, Ingress);
            _state = AuthenticatedControlBootstrapState.Prepared;
        }

        internal PhysicalGridCorrectionRuntime GridCorrection { get; }

        public NativeTransportActivationResult TryActivateHost(
            INativeHostTransportConfiguration configuration)
        {
            RequirePreGenerationTransportPhase();
            return TransportActivation.TryActivateHost(configuration);
        }

        public NativeTransportActivationResult TryActivateClient(
            ClientSessionActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            RequirePreGenerationTransportPhase();
            NativeTransportActivationResult result =
                TransportActivation.TryActivateClient(request.NativeConfiguration);
            if (result != NativeTransportActivationResult.Started
                || !ClientActivation.TryArm(request))
            {
                TerminateAttempt();
                return result == NativeTransportActivationResult.Started
                    ? NativeTransportActivationResult.StartRejected
                    : result;
            }
            return result;
        }

        /// <summary>
        /// Whether the handshake still has anything to pump. Once a generation
        /// activates the bootstrap's transport setup is closed, so a driver that
        /// keeps pumping is asking a finished handshake to make progress.
        /// </summary>
        public bool IsPreGenerationTransportPhase
        {
            get
            {
                lock (_gate)
                {
                    return _state is not (
                        AuthenticatedControlBootstrapState.GenerationActive
                        or AuthenticatedControlBootstrapState.Terminal);
                }
            }
        }

        /// <summary>
        /// Polls the transport without advancing the handshake, which stays
        /// valid once the generation is active.
        /// </summary>
        /// <remarks>
        /// A joiner's world is paused after its spawn, and once the generation
        /// activates the only other pump runs from the simulation tick -- which
        /// a paused world never reaches. Its socket therefore went unpolled at
        /// exactly the point the host was sending it ReadyCommitted and the
        /// authority frames after it.
        /// </remarks>
        public TransportPumpOutcome TryPumpTransportOnly()
        {
            lock (_gate)
            {
                if (_state == AuthenticatedControlBootstrapState.Terminal)
                    return TransportPumpOutcome.Unbound;
            }
            return TransportLifecycle.TryPump();
        }

        public TransportPumpOutcome TryPump()
        {
            RequirePreGenerationTransportPhase();
            TransportPumpOutcome outcome = TransportLifecycle.TryPump();
            if (outcome.Result != TransportPumpResult.Pumped)
                return outcome;
            if (Ingress.PumpDeferredHellos() == SessionControlIngressStatus.Terminal)
                return TransportPumpOutcome.Faulted(TransportFaultCause.NativeIngressTerminal);
            ClientSessionActivationAdvanceResult activation;
            try
            {
                activation = ClientActivation.Advance();
            }
            catch (Exception error)
            {
                return TransportPumpOutcome.Faulted(
                    TransportFaultCause.ClientActivationAdvanceThrew,
                    error);
            }
            return activation == ClientSessionActivationAdvanceResult.Terminal
                ? TransportPumpOutcome.Faulted(
                    TransportFaultCause.ClientActivationTerminal)
                : outcome;
        }

        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
        {
            RequireLive();
            return Ingress.InvalidateClient(connectionGeneration);
        }

        public void TerminateAttempt()
        {
            CanonicalEpochGeneration? preparedGeneration;
            lock (_gate)
            {
                if (_state == AuthenticatedControlBootstrapState.Terminal)
                    return;
                if (_state == AuthenticatedControlBootstrapState.GenerationActive)
                {
                    throw new InvalidOperationException(
                        "An active  generation must release through its exact control.");
                }
                preparedGeneration = _generation;
                _state = AuthenticatedControlBootstrapState.Terminal;
            }
            GridCorrection.RetireGeneration();
            if (preparedGeneration.HasValue)
                HostAdmissions.ReleaseGeneration(preparedGeneration.Value);
            ClientActivation.Terminate();
            ClientProjections.Terminate();
            TransportLifecycle.TryStop();
        }

        private void RequireLive()
        {
            lock (_gate)
            {
                if (_state == AuthenticatedControlBootstrapState.Terminal)
                    throw new InvalidOperationException(
                        "The  authenticated control bootstrap is terminal.");
            }
        }

        private void RequirePreGenerationTransportPhase()
        {
            lock (_gate)
            {
                if (_state is AuthenticatedControlBootstrapState.GenerationActive
                    or AuthenticatedControlBootstrapState.Terminal)
                {
                    throw new InvalidOperationException(
                        "Bootstrap transport setup is closed after generation activation.");
                }
            }
        }
    }
}
