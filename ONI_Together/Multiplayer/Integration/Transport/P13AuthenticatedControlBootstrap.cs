using System;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed partial class P13AuthenticatedControlBootstrap
    {
        private readonly object _gate = new object();
        private readonly P13AuthenticatedControlBootstrapInputs _inputs;
        private P13AuthenticatedControlBootstrapState _state;
        private CanonicalEpochGeneration? _generation;
        private IP13GenerationNativeStepPlanPort _nativeStepPlans;

        public P13ControlBootstrapIncarnation Incarnation { get; }
        public CanonicalEpochGeneration? CanonicalGeneration
        {
            get { lock (_gate) return _generation; }
        }

        public IP13AuthenticatedTransportDirectory AuthenticatedTransportDirectory
            => Connections;

        public IP13AuthenticatedHostPeerPublisher AuthenticatedHostPeerPublisher
            => Connections;

        public NetworkP13TrustedTransportBindingResolver TrustedBindings { get; }
        public AuthenticatedClientSessionProjectionSlot ClientProjections { get; }
        public P13HostSessionAdmissionSlot HostAdmissions { get; }
        public P13ClientTailBuffer ClientTailBuffer { get; }

        internal NetworkP13SessionTransportDirectory Connections { get; }
        internal P13SessionTransportLifecycle TransportLifecycle { get; }
        internal P13NativeTransportActivationPort TransportActivation { get; }
        internal NetworkP13SessionHandshakeTransportPort ClientHandshakeTransport { get; }
        internal NetworkP13HostSessionControlTransportPort HostAdmissionTransport { get; }
        internal P13ClientHandshakeDriver ClientHandshake { get; }
        internal P13SessionControlIngress Ingress { get; }
        internal P13ClientSessionActivationSlot ClientActivation { get; }

        internal P13AuthenticatedControlBootstrap(
            P13AuthenticatedControlBootstrapInputs inputs,
            IP13NativeTransportFactory nativeTransports)
        {
            _inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            if (nativeTransports == null)
                throw new ArgumentNullException(nameof(nativeTransports));
            Incarnation = new P13ControlBootstrapIncarnation(Guid.NewGuid());
            Connections = new NetworkP13SessionTransportDirectory();
            TransportLifecycle = new P13SessionTransportLifecycle(Connections);
            Connections.BindPublisher(TransportLifecycle);
            var nativeIngress = new P13NativeIngress(inputs.WireIngress);
            TransportActivation = new P13NativeTransportActivationPort(
                TransportLifecycle, nativeIngress, nativeTransports);
            TrustedBindings = new NetworkP13TrustedTransportBindingResolver(
                Connections);
            var helloCodec = new P13ClientHelloCodec(
                P13SessionControlProtocol.CurrentSchemaVersion,
                P13SessionControlProtocol.MaximumMessageBytes);
            var admissionCodec = new P13ClientAdmissionCodec(
                P13SessionControlProtocol.CurrentSchemaVersion,
                P13SessionControlProtocol.MaximumMessageBytes);
            var reconnectCodec = new P13ClientReconnectCodec(
                P13SessionControlProtocol.CurrentSchemaVersion,
                P13SessionControlProtocol.MaximumMessageBytes);
            ClientHandshakeTransport = new NetworkP13SessionHandshakeTransportPort(
                helloCodec, reconnectCodec, Connections, TransportLifecycle);
            HostAdmissionTransport = new NetworkP13HostSessionControlTransportPort(
                admissionCodec, Connections, TransportLifecycle);
            ClientProjections = new AuthenticatedClientSessionProjectionSlot();
            HostAdmissions = new P13HostSessionAdmissionSlot();
            ClientTailBuffer = new P13ClientTailBuffer(
                inputs.ClientCapacities.JournalFrames);
            ClientHandshake = new P13ClientHandshakeDriver(
                helloCodec,
                reconnectCodec,
                ClientHandshakeTransport,
                TrustedBindings,
                Connections,
                new P13AuthenticatedClientSessionProjectionMaterializer(
                    inputs.ClientCapacities),
                ClientProjections);
            Ingress = new P13SessionControlIngress(
                new P13SessionControlCodecs(
                    helloCodec, admissionCodec, reconnectCodec),
                new P13HostControlIngressPorts(
                    TrustedBindings, Connections, HostAdmissions),
                new P13ControlTransportDrivers(
                    HostAdmissionTransport, ClientHandshake));
            ClientActivation = new P13ClientSessionActivationSlot(
                Connections, Ingress);
            _state = P13AuthenticatedControlBootstrapState.Prepared;
        }

        public P13NativeTransportActivationResult TryActivateHost(
            IP13NativeHostTransportConfiguration configuration)
        {
            RequirePreGenerationTransportPhase();
            return TransportActivation.TryActivateHost(configuration);
        }

        public P13NativeTransportActivationResult TryActivateClient(
            P13ClientSessionActivationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            RequirePreGenerationTransportPhase();
            P13NativeTransportActivationResult result =
                TransportActivation.TryActivateClient(request.NativeConfiguration);
            if (result != P13NativeTransportActivationResult.Started
                || !ClientActivation.TryArm(request))
            {
                TerminateAttempt();
                return result == P13NativeTransportActivationResult.Started
                    ? P13NativeTransportActivationResult.StartRejected
                    : result;
            }
            return result;
        }

        public P13TransportPumpResult TryPump()
        {
            RequirePreGenerationTransportPhase();
            P13TransportPumpResult result = TransportLifecycle.TryPump();
            if (result != P13TransportPumpResult.Pumped)
                return result;
            P13ClientSessionActivationAdvanceResult activation =
                ClientActivation.Advance();
            return activation == P13ClientSessionActivationAdvanceResult.Terminal
                ? P13TransportPumpResult.Faulted
                : result;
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
                if (_state == P13AuthenticatedControlBootstrapState.Terminal)
                    return;
                if (_state == P13AuthenticatedControlBootstrapState.GenerationActive)
                {
                    throw new InvalidOperationException(
                        "An active P13 generation must release through its exact control.");
                }
                preparedGeneration = _generation;
                _state = P13AuthenticatedControlBootstrapState.Terminal;
            }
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
                if (_state == P13AuthenticatedControlBootstrapState.Terminal)
                    throw new InvalidOperationException(
                        "The P13 authenticated control bootstrap is terminal.");
            }
        }

        private void RequirePreGenerationTransportPhase()
        {
            lock (_gate)
            {
                if (_state is P13AuthenticatedControlBootstrapState.GenerationActive
                    or P13AuthenticatedControlBootstrapState.Terminal)
                {
                    throw new InvalidOperationException(
                        "Bootstrap transport setup is closed after generation activation.");
                }
            }
        }
    }
}
