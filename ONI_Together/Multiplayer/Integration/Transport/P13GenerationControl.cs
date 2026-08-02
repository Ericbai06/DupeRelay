using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum P13CanonicalWireIngressResult
    {
        Applied = 1,
        Rejected = 2,
        Terminal = 3
    }

    public interface IP13CanonicalWireIngress
    {
        P13CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);
    }

    public sealed class P13CanonicalWireIngressSlot
        : IP13CanonicalWireIngress
    {
        private readonly object _gate = new object();
        private IP13SessionControlIngress _sessionControl;
        private IP13CanonicalWireIngress _root;

        public void BindSessionControl(IP13SessionControlIngress sessionControl)
        {
            if (sessionControl == null)
                throw new ArgumentNullException(nameof(sessionControl));
            lock (_gate)
            {
                if (_sessionControl != null)
                    throw new InvalidOperationException(
                        "The P13 session-control ingress is already bound.");
                _sessionControl = sessionControl;
            }
        }

        public void BindRoot(IP13CanonicalWireIngress root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (ReferenceEquals(this, root))
                throw new ArgumentException(
                    "The canonical wire root cannot be the ingress slot itself.",
                    nameof(root));
            lock (_gate)
            {
                if (_root != null)
                    throw new InvalidOperationException(
                        "The P13 canonical root ingress is already bound.");
                _root = root;
            }
        }

        public P13CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return P13CanonicalWireIngressResult.Rejected;

            IP13SessionControlIngress sessionControl;
            IP13CanonicalWireIngress root;
            lock (_gate)
            {
                sessionControl = _sessionControl;
                root = _root;
            }
            if (sessionControl == null)
                return P13CanonicalWireIngressResult.Terminal;

            P13SessionControlIngressStatus status =
                sessionControl.TryReceive(canonicalBytes, source);
            switch (status)
            {
                case P13SessionControlIngressStatus.Applied:
                    return P13CanonicalWireIngressResult.Applied;
                case P13SessionControlIngressStatus.Rejected:
                    return P13CanonicalWireIngressResult.Rejected;
                case P13SessionControlIngressStatus.Terminal:
                    return P13CanonicalWireIngressResult.Terminal;
                case P13SessionControlIngressStatus.NotP13:
                    return root?.Receive(canonicalBytes, source)
                        ?? P13CanonicalWireIngressResult.Terminal;
                default:
                    return P13CanonicalWireIngressResult.Terminal;
            }
        }
    }

    public interface IP13SessionDispatchTerminationPort
    {
        void TerminateDispatch();
    }

    public interface IP13SessionTerminationPort
    {
        void TerminateP13Session();
    }

    public interface IP13ProcessSessionControl
    {
        P13TransportPumpResult TryPump();
    }

    public sealed class P13SessionTerminationSlot
    {
        private readonly object _gate = new object();
        private IP13SessionTerminationPort _target;

        public void Bind(IP13SessionTerminationPort target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            lock (_gate)
            {
                if (_target != null)
                    throw new InvalidOperationException(
                        "The sole P13 session termination target is already bound.");
                _target = target;
            }
        }

        internal void TerminateP13Session()
        {
            IP13SessionTerminationPort target;
            lock (_gate) target = _target;
            if (target == null)
                throw new InvalidOperationException(
                    "The P13 session termination target is not bound.");
            target.TerminateP13Session();
        }
    }

    public sealed class P13SessionControlSlot
        : IP13ProcessSessionControl,
          IP13SessionControlIngress
    {
        private readonly object _gate = new object();
        private readonly HashSet<CanonicalEpochGeneration> _consumedGenerations
            = new HashSet<CanonicalEpochGeneration>();
        private ProductionP13SessionControl _active;

        public void InstallForGeneration(ProductionP13SessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "A P13 generation control is already installed.");
                if (_consumedGenerations.Contains(control.CanonicalGeneration))
                    throw new InvalidOperationException(
                        "A consumed P13 canonical generation cannot be installed again.");
                control.AttachOwner(this);
                _consumedGenerations.Add(control.CanonicalGeneration);
                _active = control;
            }
        }

        public P13TransportPumpResult TryPump()
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            return control == null
                ? P13TransportPumpResult.Unbound
                : control.TryPump();
        }

        public P13SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            return control == null
                ? P13SessionControlIngressStatus.Terminal
                : control.Ingress.TryReceive(canonicalBytes, source);
        }

        public bool TryStartHello(P13ClientHello hello)
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            return control != null && control.Ingress.TryStartHello(hello);
        }

        public bool TryStartReconnect(P13ClientReconnect reconnect)
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            return control != null && control.Ingress.TryStartReconnect(reconnect);
        }

        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            return control != null
                && control.Ingress.InvalidateClient(connectionGeneration);
        }

        public void TerminateClient()
        {
            ProductionP13SessionControl control;
            lock (_gate) control = _active;
            control?.Ingress.TerminateClient();
        }

        internal void ReleaseExact(
            ProductionP13SessionControl control,
            ProductionP13SessionControl exactControl)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            if (!ReferenceEquals(control, exactControl))
                throw new InvalidOperationException(
                    "Control release requires one exact generation reference.");
            lock (_gate)
            {
                if (!ReferenceEquals(_active, control)
                    || _active.CanonicalGeneration != control.CanonicalGeneration)
                {
                    throw new InvalidOperationException(
                        "Only the exact active P13 generation control may terminate.");
                }
                _active = null;
            }
        }
    }

    internal sealed class P13GenerationControlComponents
    {
        internal P13AuthenticatedControlBootstrap Bootstrap { get; set; }
        internal NetworkP13SessionTransportDirectory Connections { get; set; }
        internal P13SessionTransportLifecycle TransportLifecycle { get; set; }
        internal P13NativeTransportActivationPort TransportActivation { get; set; }
        internal NetworkP13TrustedTransportBindingResolver BindingResolver { get; set; }
        internal P13SessionAdmissionPorts HostAdmissionPorts { get; set; }
        internal P13HostSessionAdmissionSlot HostAdmissions { get; set; }
        internal AuthenticatedClientSessionProjectionSlot ClientProjections { get; set; }
        internal P13ClientTailBuffer ClientTailBuffer { get; set; }
        internal IClientSessionRuntimeFactory ClientRuntimeFactory { get; set; }
        internal NetworkP13SessionHandshakeTransportPort ClientHandshakeTransport { get; set; }
        internal NetworkP13HostSessionControlTransportPort HostAdmissionTransport { get; set; }
        internal P13ClientHandshakeDriver ClientHandshake { get; set; }
        internal P13SessionControlIngress Ingress { get; set; }
        internal P13ClientSessionActivationSlot ClientActivation { get; set; }
        internal ProductionClientReconnectActivationSlot ReconnectActivation { get; set; }
        internal IClientReconnectActivation ReconnectActivationInstance { get; set; }
        internal IP13GenerationNativeStepPlanPort NativeStepPlans { get; set; }
    }

    public sealed class ProductionP13SessionControl
    {
        private readonly object _gate = new object();
        private readonly IP13SessionDispatchTerminationPort _dispatch;
        private readonly P13SessionTerminationSlot _termination;
        private P13SessionControlSlot _owner;
        private bool _terminal;
        private bool _clientActivationOwned;
        private bool _clientActivationCloseIssued;
        private readonly ProductionClientReconnectActivationSlot _reconnectActivation;
        private readonly IClientReconnectActivation _reconnectActivationInstance;

        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public P13AuthenticatedControlBootstrap Bootstrap { get; }
        public IP13AuthenticatedTransportDirectory AuthenticatedTransportDirectory
            => Bootstrap.AuthenticatedTransportDirectory;
        public IP13AuthenticatedHostPeerPublisher AuthenticatedHostPeerPublisher
            => Bootstrap.AuthenticatedHostPeerPublisher;
        public IP13AuthorityAdmissionMaterialIssuer AdmissionMaterialIssuer
            => HostAdmissionPorts.Issuer;
        internal NetworkP13SessionTransportDirectory Connections { get; }
        internal P13SessionTransportLifecycle TransportLifecycle { get; }
        internal P13NativeTransportActivationPort TransportActivation { get; }
        internal NetworkP13TrustedTransportBindingResolver BindingResolver { get; }
        public P13SessionAdmissionPorts HostAdmissionPorts { get; }
        public P13HostSessionAdmissionSlot HostAdmissions { get; }
        public AuthenticatedClientSessionProjectionSlot ClientProjections { get; }
        public P13ClientTailBuffer ClientTailBuffer { get; }
        public IClientSessionRuntimeFactory ClientRuntimeFactory { get; }
        public NetworkP13SessionHandshakeTransportPort ClientHandshakeTransport { get; }
        public NetworkP13HostSessionControlTransportPort HostAdmissionTransport { get; }
        public P13ClientHandshakeDriver ClientHandshake { get; }
        public P13SessionControlIngress Ingress { get; }
        internal P13ClientSessionActivationSlot ClientActivation { get; }
        internal IClientReconnectActivation ReconnectActivation { get; }
        internal IP13GenerationNativeStepPlanPort NativeStepPlans { get; }

        internal ProductionP13SessionControl(
            P13CanonicalGenerationInputs generation,
            P13SessionTerminationSlot termination,
            P13GenerationControlComponents components)
        {
            if (generation == null) throw new ArgumentNullException(nameof(generation));
            CanonicalGeneration = generation.CanonicalGeneration;
            _dispatch = generation.DispatchTermination;
            _termination = termination ?? throw new ArgumentNullException(nameof(termination));
            if (components == null) throw new ArgumentNullException(nameof(components));
            Bootstrap = components.Bootstrap
                ?? throw new ArgumentNullException(nameof(components.Bootstrap));
            Connections = components.Connections;
            TransportLifecycle = components.TransportLifecycle;
            TransportActivation = components.TransportActivation;
            BindingResolver = components.BindingResolver;
            HostAdmissionPorts = components.HostAdmissionPorts;
            HostAdmissions = components.HostAdmissions;
            ClientProjections = components.ClientProjections;
            ClientTailBuffer = components.ClientTailBuffer;
            ClientRuntimeFactory = components.ClientRuntimeFactory;
            ClientHandshakeTransport = components.ClientHandshakeTransport;
            HostAdmissionTransport = components.HostAdmissionTransport;
            ClientHandshake = components.ClientHandshake;
            Ingress = components.Ingress;
            ClientActivation = components.ClientActivation;
            _reconnectActivation = components.ReconnectActivation
                ?? throw new ArgumentNullException(nameof(components.ReconnectActivation));
            _reconnectActivationInstance = components.ReconnectActivationInstance
                ?? throw new ArgumentNullException(
                    nameof(components.ReconnectActivationInstance));
            ReconnectActivation = _reconnectActivation;
            NativeStepPlans = components.NativeStepPlans
                ?? throw new ArgumentNullException(nameof(components.NativeStepPlans));
            if (!ReferenceEquals(Connections, Bootstrap.Connections)
                || !ReferenceEquals(TransportLifecycle, Bootstrap.TransportLifecycle)
                || !ReferenceEquals(TransportActivation, Bootstrap.TransportActivation)
                || !ReferenceEquals(BindingResolver, Bootstrap.TrustedBindings)
                || !ReferenceEquals(HostAdmissions, Bootstrap.HostAdmissions)
                || !ReferenceEquals(ClientProjections, Bootstrap.ClientProjections)
                || !ReferenceEquals(ClientTailBuffer, Bootstrap.ClientTailBuffer)
                || !ReferenceEquals(Ingress, Bootstrap.Ingress))
            {
                throw new ArgumentException(
                    "P13 generation control components must belong to one bootstrap.",
                    nameof(components));
            }
        }

        public P13NativeTransportActivationResult TryActivateHost(
            IP13NativeHostTransportConfiguration configuration)
        {
            RequireInstalledAndLive();
            if (configuration == null)
            {
                Terminate();
                return P13NativeTransportActivationResult.StartRejected;
            }
            P13NativeTransportActivationResult result =
                TransportActivation.TryActivateHost(configuration);
            if (result != P13NativeTransportActivationResult.Started)
                Terminate();
            return result;
        }

        public P13NativeTransportActivationResult TryActivateClient(
            P13ClientSessionActivationRequest request)
        {
            RequireInstalledAndLive();
            if (request == null)
            {
                Terminate();
                return P13NativeTransportActivationResult.StartRejected;
            }
            lock (_gate) _clientActivationOwned = true;
            P13NativeTransportActivationResult result;
            try
            {
                result = TransportActivation.TryActivateClient(
                    request.NativeConfiguration);
            }
            catch (Exception)
            {
                Terminate();
                throw;
            }
            if (result != P13NativeTransportActivationResult.Started
                || !ClientActivation.TryArm(request))
            {
                Terminate();
                return result == P13NativeTransportActivationResult.Started
                    ? P13NativeTransportActivationResult.StartRejected
                    : result;
            }
            return result;
        }

        internal P13TransportPumpResult TryPump()
        {
            RequireInstalledAndLive();
            try
            {
                P13TransportPumpResult result = TransportLifecycle.TryPump();
                if (result == P13TransportPumpResult.Pumped && AdvanceClientAfterPump())
                    return result;
                if (result == P13TransportPumpResult.Unbound)
                    return result;
            }
            catch (Exception)
            {
                Terminate();
                return P13TransportPumpResult.Faulted;
            }
            Terminate();
            return P13TransportPumpResult.Faulted;
        }

        internal void Terminate()
        {
            P13SessionControlSlot owner;
            lock (_gate)
            {
                if (_terminal) return;
                _terminal = true;
                owner = _owner;
            }
            Exception failure = null;
            try { _reconnectActivationInstance.Close(); }
            catch (Exception exception) { failure ??= exception; }
            TryCloseClientActivation(ref failure);
            try { _dispatch.TerminateDispatch(); }
            catch (Exception exception) { failure ??= exception; }
            try
            {
                Bootstrap.ReleaseGeneration(CanonicalGeneration, this);
            }
            catch (Exception exception) { failure ??= exception; }
            try
            {
                if (owner == null)
                    throw new InvalidOperationException(
                        "An uninstalled P13 generation control cannot terminate.");
                _termination.TerminateP13Session();
            }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null)
                throw new InvalidOperationException(
                    "P13 generation termination failed closed.", failure);
        }

        internal void AttachOwner(P13SessionControlSlot owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            lock (_gate)
            {
                if (_owner != null || _terminal)
                    throw new InvalidOperationException(
                        "P13 generation control ownership is already consumed.");
                _owner = owner;
            }
        }

        internal void ReleaseUninstalled()
        {
            Exception failure = null;
            lock (_gate)
            {
                if (_owner != null || _terminal)
                    throw new InvalidOperationException(
                        "Only an exact uninstalled P13 control may roll back.");
                _terminal = true;
            }
            try { _reconnectActivationInstance.Close(); }
            catch (Exception exception) { failure ??= exception; }
            TryCloseClientActivation(ref failure);
            try { _dispatch.TerminateDispatch(); }
            catch (Exception exception) { failure ??= exception; }
            try { Bootstrap.ReleaseGeneration(CanonicalGeneration, this); }
            catch (Exception exception) { failure ??= exception; }
            try
            {
                _reconnectActivation.ClearExact(_reconnectActivationInstance);
            }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null)
            {
                throw new InvalidOperationException(
                    "Uninstalled P13 generation control rollback failed closed.",
                    failure);
            }
        }

        internal void Release(P13SessionControlSlot owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            Exception failure = null;
            lock (_gate)
            {
                if (!ReferenceEquals(_owner, owner))
                    throw new InvalidOperationException(
                        "Only the exact control owner may release this generation.");
                _terminal = true;
            }
            try { _reconnectActivationInstance.Close(); }
            catch (Exception exception) { failure ??= exception; }
            TryCloseClientActivation(ref failure);
            try { _dispatch.TerminateDispatch(); }
            catch (Exception exception) { failure ??= exception; }
            try
            {
                Bootstrap.ReleaseGeneration(CanonicalGeneration, this);
            }
            catch (Exception exception) { failure ??= exception; }
            bool ownerReleased = false;
            try
            {
                owner.ReleaseExact(this, this);
                ownerReleased = true;
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
            if (ownerReleased)
            {
                try
                {
                    _reconnectActivation.ClearExact(_reconnectActivationInstance);
                }
                catch (Exception exception)
                {
                    failure ??= exception;
                }
                finally
                {
                    lock (_gate) _owner = null;
                }
            }
            if (failure != null)
                throw new InvalidOperationException(
                    "P13 generation control release failed closed.", failure);
        }


        private bool AdvanceClientAfterPump()
        {
            lock (_gate)
            {
                if (!_clientActivationOwned) return true;
            }
            P13ClientSessionActivationAdvanceResult result = ClientActivation.Advance();
            bool activationReady = result is P13ClientSessionActivationAdvanceResult.Started
                or P13ClientSessionActivationAdvanceResult.AlreadyStarted
                or P13ClientSessionActivationAdvanceResult.AwaitingHostCarrier;
            if (!activationReady)
                return false;
            return ReconnectActivation.TryActivate() || activationReady;
        }

        private void TryCloseClientActivation(ref Exception failure)
        {
            bool close;
            lock (_gate)
            {
                close = _clientActivationOwned && !_clientActivationCloseIssued;
                if (close) _clientActivationCloseIssued = true;
            }
            if (!close) return;
            try { ClientActivation.Terminate(); }
            catch (Exception exception) { failure ??= exception; }
        }

        private void RequireInstalledAndLive()
        {
            lock (_gate)
            {
                if (_owner == null || _terminal)
                    throw new InvalidOperationException(
                        "P13 generation control is not installed and live.");
            }
        }
    }
}
