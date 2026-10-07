using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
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
    public enum CanonicalWireIngressResult
    {
        Applied = 1,
        Rejected = 2,
        Terminal = 3
    }

    public interface ICanonicalWireIngress
    {
        CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);
    }

    public sealed class CanonicalWireIngressSlot
        : ICanonicalWireIngress
    {
        private readonly object _gate = new object();
        private ISessionControlIngress _sessionControl;
        private ICanonicalWireIngress _root;

        public void BindSessionControl(ISessionControlIngress sessionControl)
        {
            if (sessionControl == null)
                throw new ArgumentNullException(nameof(sessionControl));
            lock (_gate)
            {
                if (_sessionControl != null)
                    throw new InvalidOperationException(
                        "The  session-control ingress is already bound.");
                _sessionControl = sessionControl;
            }
        }

        public void BindRoot(ICanonicalWireIngress root)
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
                        "The  canonical root ingress is already bound.");
                _root = root;
            }
        }

        public CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return CanonicalWireIngressResult.Rejected;

            ISessionControlIngress sessionControl;
            ICanonicalWireIngress root;
            lock (_gate)
            {
                sessionControl = _sessionControl;
                root = _root;
            }
            if (sessionControl == null)
                return CanonicalWireIngressResult.Terminal;

            SessionControlIngressStatus status =
                sessionControl.TryReceive(canonicalBytes, source);
            switch (status)
            {
                case SessionControlIngressStatus.Applied:
                    return CanonicalWireIngressResult.Applied;
                case SessionControlIngressStatus.Rejected:
                    return CanonicalWireIngressResult.Rejected;
                case SessionControlIngressStatus.Terminal:
                    return CanonicalWireIngressResult.Terminal;
                case SessionControlIngressStatus.Not:
                    return root?.Receive(canonicalBytes, source)
                        ?? CanonicalWireIngressResult.Terminal;
                default:
                    return CanonicalWireIngressResult.Terminal;
            }
        }
    }

    public interface ISessionDispatchTerminationPort
    {
        void TerminateDispatch();
    }

    public interface ISessionTerminationPort
    {
        void TerminateSession();
    }

    public interface IProcessSessionControl
    {
        TransportPumpOutcome TryPump();
    }

    public sealed class SessionTerminationSlot
    {
        private readonly object _gate = new object();
        private ISessionTerminationPort _target;

        public void Bind(ISessionTerminationPort target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            lock (_gate)
            {
                if (_target != null)
                    throw new InvalidOperationException(
                        "The sole  session termination target is already bound.");
                _target = target;
            }
        }

        internal void TerminateSession()
        {
            ISessionTerminationPort target;
            lock (_gate) target = _target;
            if (target == null)
                throw new InvalidOperationException(
                    "The  session termination target is not bound.");
            target.TerminateSession();
        }
    }

    public sealed class SessionControlSlot
        : IProcessSessionControl,
          ISessionControlIngress
    {
        private readonly object _gate = new object();
        // ProductionSessionControl does not override equality, so this is
        // identity, which is exactly the scope of the guard.
        private readonly HashSet<ProductionSessionControl> _consumedControls
            = new HashSet<ProductionSessionControl>();
        private ProductionSessionControl _active;
        private ISessionControlIngress _preGeneration;

        internal void BindPreGeneration(ISessionControlIngress ingress)
        {
            if (ingress == null) throw new ArgumentNullException(nameof(ingress));
            lock (_gate)
            {
                if (_preGeneration != null)
                    throw new InvalidOperationException(
                        "A  pre-generation ingress is already bound.");
                _preGeneration = ingress;
            }
        }

        internal void ReleasePreGeneration(ISessionControlIngress ingress)
        {
            if (ingress == null) throw new ArgumentNullException(nameof(ingress));
            lock (_gate)
            {
                if (!ReferenceEquals(_preGeneration, ingress))
                    throw new InvalidOperationException(
                        "Only the exact pre-generation ingress may release.");
                _preGeneration = null;
            }
        }

        public void InstallForGeneration(ProductionSessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "A  generation control is already installed.");
                // What must never happen twice is one control object; the
                // canonical generation behind it recurs by design. A player who
                // rejoins the host session they just left arrives on the same
                // generation -- the host's has not moved -- and a set that
                // remembered every generation ever installed refused that for
                // the life of the process. AttachOwner is the real one-shot: it
                // refuses a control whose ownership is already consumed.
                if (_consumedControls.Contains(control))
                    throw new InvalidOperationException(
                        "A consumed  generation control cannot be installed again.");
                control.AttachOwner(this);
                _consumedControls.Add(control);
                _active = control;
            }
        }

        public TransportPumpOutcome TryPump()
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            return control == null
                ? TransportPumpOutcome.Unbound
                : control.TryPump();
        }

        public SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            ProductionSessionControl control;
            ISessionControlIngress preGeneration;
            lock (_gate)
            {
                control = _active;
                preGeneration = _preGeneration;
            }
            if (control != null)
                return control.Ingress.TryReceive(canonicalBytes, source);
            if (preGeneration != null)
                return preGeneration.TryReceive(canonicalBytes, source);
            return SessionControlIngressStatus.Terminal;
        }

        public bool TryStartHello(ClientHello hello)
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            return control != null && control.Ingress.TryStartHello(hello);
        }

        /// <summary>
        /// Silent when no generation is active: a client that is not in a
        /// session has no pace worth reporting.
        /// </summary>
        public void PumpClientProgress(
            int pendingTickCount,
            long frameTimeMicroseconds)
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            control?.Ingress.PumpClientProgress(
                pendingTickCount, frameTimeMicroseconds);
        }

        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            return control != null
                && control.Ingress.InvalidateClient(connectionGeneration);
        }

        public void TerminateClient()
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            control?.Ingress.TerminateClient();
        }

        /// <summary>
        /// False when no generation is active: there is no authority to have
        /// refused anything and no peer to answer.
        /// </summary>
        public bool TryReportProposalRefusal(
            TrustedTransportIdentity submitter,
            AuthorityProposalRefusal refusal)
        {
            ProductionSessionControl control;
            lock (_gate) control = _active;
            return control != null
                && control.Ingress.TryReportProposalRefusal(submitter, refusal);
        }

        internal void ReleaseExact(
            ProductionSessionControl control,
            ProductionSessionControl exactControl)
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
                        "Only the exact active  generation control may terminate.");
                }
                _active = null;
            }
        }
    }

    internal sealed class GenerationControlComponents
    {
        internal AuthenticatedControlBootstrap Bootstrap { get; set; }
        internal NetworkSessionTransportDirectory Connections { get; set; }
        internal SessionTransportLifecycle TransportLifecycle { get; set; }
        internal NativeTransportActivationPort TransportActivation { get; set; }
        internal NetworkTrustedTransportBindingResolver BindingResolver { get; set; }
        internal SessionAdmissionPorts HostAdmissionPorts { get; set; }
        internal HostSessionAdmissionSlot HostAdmissions { get; set; }
        internal AuthenticatedClientSessionProjectionSlot ClientProjections { get; set; }
        internal ClientTailBuffer ClientTailBuffer { get; set; }
        internal IClientSessionRuntimeFactory ClientRuntimeFactory { get; set; }
        internal NetworkSessionHandshakeTransportPort ClientHandshakeTransport { get; set; }
        internal NetworkHostSessionControlTransportPort HostAdmissionTransport { get; set; }
        internal ClientHandshakeDriver ClientHandshake { get; set; }
        internal SessionControlIngress Ingress { get; set; }
        internal ClientSessionActivationSlot ClientActivation { get; set; }
        internal IGenerationNativeStepPlanPort NativeStepPlans { get; set; }
    }

    public sealed class ProductionSessionControl
    {
        private readonly object _gate = new object();
        private readonly ISessionDispatchTerminationPort _dispatch;
        private readonly SessionTerminationSlot _termination;
        private SessionControlSlot _owner;
        private bool _terminal;
        private bool _clientActivationOwned;
        private bool _clientActivationCloseIssued;

        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public AuthenticatedControlBootstrap Bootstrap { get; }
        public IAuthenticatedTransportDirectory AuthenticatedTransportDirectory
            => Bootstrap.AuthenticatedTransportDirectory;
        public IAuthenticatedHostPeerPublisher AuthenticatedHostPeerPublisher
            => Bootstrap.AuthenticatedHostPeerPublisher;
        public IAuthorityAdmissionMaterialIssuer AdmissionMaterialIssuer
            => HostAdmissionPorts.Issuer;
        internal NetworkSessionTransportDirectory Connections { get; }
        internal SessionTransportLifecycle TransportLifecycle { get; }
        internal NativeTransportActivationPort TransportActivation { get; }
        internal NetworkTrustedTransportBindingResolver BindingResolver { get; }
        public SessionAdmissionPorts HostAdmissionPorts { get; }
        public HostSessionAdmissionSlot HostAdmissions { get; }
        public AuthenticatedClientSessionProjectionSlot ClientProjections { get; }
        public ClientTailBuffer ClientTailBuffer { get; }
        public IClientSessionRuntimeFactory ClientRuntimeFactory { get; }
        public NetworkSessionHandshakeTransportPort ClientHandshakeTransport { get; }
        public NetworkHostSessionControlTransportPort HostAdmissionTransport { get; }
        public ClientHandshakeDriver ClientHandshake { get; }
        public SessionControlIngress Ingress { get; }
        internal ClientSessionActivationSlot ClientActivation { get; }
        internal IGenerationNativeStepPlanPort NativeStepPlans { get; }

        internal ProductionSessionControl(
            CanonicalGenerationInputs generation,
            SessionTerminationSlot termination,
            GenerationControlComponents components)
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
                    "generation control components must belong to one bootstrap.",
                    nameof(components));
            }
        }

        public NativeTransportActivationResult TryActivateHost(
            INativeHostTransportConfiguration configuration)
        {
            RequireInstalledAndLive();
            if (configuration == null)
            {
                Terminate();
                return NativeTransportActivationResult.StartRejected;
            }
            NativeTransportActivationResult result =
                TransportActivation.TryActivateHost(configuration);
            if (result != NativeTransportActivationResult.Started)
                Terminate();
            return result;
        }

        public NativeTransportActivationResult TryActivateClient(
            ClientSessionActivationRequest request)
        {
            RequireInstalledAndLive();
            if (request == null)
            {
                Terminate();
                return NativeTransportActivationResult.StartRejected;
            }
            lock (_gate) _clientActivationOwned = true;
            NativeTransportActivationResult result;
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
            if (result != NativeTransportActivationResult.Started
                || !ClientActivation.TryArm(request))
            {
                Terminate();
                return result == NativeTransportActivationResult.Started
                    ? NativeTransportActivationResult.StartRejected
                    : result;
            }
            return result;
        }

        internal TransportPumpOutcome TryPump()
        {
            RequireInstalledAndLive();
            try
            {
                TransportPumpOutcome outcome = TransportLifecycle.TryPump();
                if (outcome.Result == TransportPumpResult.Unbound)
                    return outcome;
                if (outcome.Result == TransportPumpResult.Faulted)
                {
                    // The transport already named the first cause. Terminate may
                    // fail on the way down, but it must not overwrite that cause.
                    ReportTransportFault(outcome);
                    TerminateAfterFault(outcome);
                    return outcome;
                }
                if (outcome.Result == TransportPumpResult.Pumped)
                {
                    if (Ingress.PumpDeferredHellos() == SessionControlIngressStatus.Terminal)
                    {
                        var deferredFault = TransportPumpOutcome.Faulted(
                            TransportFaultCause.NativeIngressTerminal);
                        ReportTransportFault(deferredFault);
                        TerminateAfterFault(deferredFault);
                        return deferredFault;
                    }
                    if (AdvanceClientAfterPump()) return outcome;
                }
                TerminateAfterFault(null);
                return TransportPumpOutcome.Faulted(
                    TransportFaultCause.ClientAdvanceRejectedAfterPump);
            }
            catch (Exception error)
            {
                TerminateAfterFault(null);
                return TransportPumpOutcome.Faulted(
                    TransportFaultCause.ClientActivationAdvanceThrew,
                    error);
            }
        }

        // A transport fault is the first cause and the only one worth reporting.
        // Terminate can fail while unwinding it; that failure is logged next to
        // the fault instead of replacing it.
        private void TerminateAfterFault(TransportPumpOutcome firstCause)
        {
            try
            {
                Terminate();
            }
            catch (Exception termination)
            {
                ProductionLog.LogError(
                    "Generation termination failed while unwinding a transport fault"
                    + (firstCause == null
                        ? string.Empty
                        : " (" + firstCause.FaultCause + ")")
                    + ": " + termination);
            }
        }

        private static void ReportTransportFault(TransportPumpOutcome outcome)
            => ProductionLog.LogError(
                "Native transport fault: " + outcome.FaultCause
                + (outcome.Inner == null
                    ? " (no inner exception)"
                    : ": " + outcome.Inner)
                + (outcome.NativeFault == null
                    ? string.Empty
                    : " | native: " + outcome.NativeFault));

        internal void Terminate()
        {
            SessionControlSlot owner;
            lock (_gate)
            {
                if (_terminal) return;
                _terminal = true;
                owner = _owner;
            }
            Exception failure = null;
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
                        "An uninstalled  generation control cannot terminate.");
                _termination.TerminateSession();
            }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null)
                throw new InvalidOperationException(
                    "generation termination failed closed.", failure);
        }

        internal void AttachOwner(SessionControlSlot owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            lock (_gate)
            {
                if (_owner != null || _terminal)
                    throw new InvalidOperationException(
                        "generation control ownership is already consumed.");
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
                        "Only an exact uninstalled  control may roll back.");
                _terminal = true;
            }
            TryCloseClientActivation(ref failure);
            try { _dispatch.TerminateDispatch(); }
            catch (Exception exception) { failure ??= exception; }
            try { Bootstrap.ReleaseGeneration(CanonicalGeneration, this); }
            catch (Exception exception) { failure ??= exception; }
            try
            {
            }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null)
            {
                throw new InvalidOperationException(
                    "Uninstalled  generation control rollback failed closed.",
                    failure);
            }
        }

        internal void Release(SessionControlSlot owner)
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
                    "generation control release failed closed.", failure);
        }


        private bool AdvanceClientAfterPump()
        {
            lock (_gate)
            {
                if (!_clientActivationOwned) return true;
            }
            ClientSessionActivationAdvanceResult result = ClientActivation.Advance();
            bool activationReady = result is ClientSessionActivationAdvanceResult.Started
                or ClientSessionActivationAdvanceResult.AlreadyStarted
                or ClientSessionActivationAdvanceResult.AwaitingHostCarrier;
            if (!activationReady)
                return false;
            return activationReady;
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
                        "generation control is not installed and live.");
            }
        }
    }
}
