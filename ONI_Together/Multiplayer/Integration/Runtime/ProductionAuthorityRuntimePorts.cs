using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed partial class ProductionAuthorityRuntimePorts :
        ITrustedProposalValidator,
        IReconnectCredentialAuthority,
        IAuthenticatedAuthorityTransportRegistry,
        IAuthorityTransportOutbox,
        IAuthorityDispatchHandoffDispatcher,
        IAuthorityDeliveryReceiptSource,
        IReadyCommitTokenIssuer,
        IHostAuthorityTerminalPort
    {
        private readonly object _gate = new object();
        private readonly IP13AuthenticatedTransportDirectory _connections;
        private readonly IP13AuthenticatedHostPeerPublisher _publisher;
        private readonly IP13AuthorityAdmissionMaterialIssuer _issuer;
        private readonly HashSet<string> _reserved =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DispatchReservation> _committed =
            new Dictionary<string, DispatchReservation>(StringComparer.Ordinal);
        private bool _terminal;

        public ProductionAuthorityRuntimePorts(
            IP13AuthenticatedTransportDirectory connections,
            IP13AuthenticatedHostPeerPublisher publisher,
            IP13AuthorityAdmissionMaterialIssuer issuer)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _publisher = publisher
                ?? throw new ArgumentNullException(nameof(publisher));
            _issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
        }

        public bool TryReserveRotation(
            ReconnectCredentialRotationRequest request,
            out IReconnectCredentialRotationReservation reservation)
        {
            lock (_gate)
            {
                if (_terminal)
                {
                    reservation = null;
                    return false;
                }
                return _issuer.TryReserveRotation(request, out reservation);
            }
        }

        public ReadyCommitToken Issue(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision)
        {
            lock (_gate)
            {
                if (_terminal)
                    throw new InvalidOperationException(
                        "Terminal authority cannot issue a Ready commit token.");
                return _issuer.Issue(proof, revision)
                    ?? throw new InvalidOperationException(
                        "P13 authority issuer returned no Ready commit token.");
            }
        }

        public bool TryResolve(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityTransportOutbox outbox)
        {
            outbox = null;
            if (request == null)
                return false;
            lock (_gate)
            {
                if (_terminal || !TryResolveCurrent(request, out _))
                    return false;
                outbox = this;
                return true;
            }
        }

        public bool TryReserveNonReentrant(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityOutboxReservation reservation)
        {
            reservation = null;
            if (request == null)
                return false;
            lock (_gate)
            {
                if (_terminal
                    || !TryResolveCurrent(request, out P13AuthenticatedTransportConnection current))
                    return false;
                string key = DispatchKey(request);
                if (!_reserved.Add(key) || _committed.ContainsKey(key))
                    return false;
                reservation = new DispatchReservation(
                    this,
                    key,
                    new ProductionAuthorityDispatchInput(request, current));
                return true;
            }
        }

        public void Dispatch(AuthorityDispatchHandoff handoff)
        {
            if (handoff == null)
                throw new ArgumentNullException(nameof(handoff));
            foreach (AuthorityEgressLeaseClaim claim
                in handoff.Request.FrozenRemoteLiveLeases)
            {
                var request = new AuthenticatedAuthorityTransportRequest(
                    claim.Peer,
                    claim.Binding,
                    claim.LeaseRevision,
                    handoff.Request.CanonicalMessage);
                AuthorityDeliveryReceipt receipt = DispatchCommitted(request);
                if (receipt.Status != AuthorityDeliveryStatus.Published)
                {
                    throw new InvalidOperationException(
                        "Authority dispatch publication was not accepted: "
                        + receipt.Status + ".");
                }
            }
        }

        public void TeardownTerminalGeneration(
            HostAuthorityLifecycleBinding binding,
            HostAuthorityFailureCode failure)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            TripTerminal();
        }

        public void TeardownClosedGeneration(HostAuthorityLifecycleBinding binding)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            TripTerminal();
        }

        internal void TeardownUnpublishedGeneration()
            => TripTerminal();

        public CommandRejection Validate(
            TrustedProposalIngress ingress,
            IProposalRegistration registration,
            HostPlanningSnapshot authority)
        {
            if (!ValidAdmissionInput(ingress, registration, authority))
                return Reject("Proposal admission input is incomplete or unauthenticated.");
            return registration.AuthorityPolicy == AuthorityPolicy.HostOnly
                && ingress.Identity.SourcePeer.Equals(LogicalPeerId.HostSystem)
                    ? null
                    : Reject("Remote proposal Ready ownership requires the host lease ledger.");
        }

        public CommandRejection ValidatePlannedCommand(
            TrustedProposalIngress ingress,
            IProposalRegistration proposalRegistration,
            ISyncRegistration executionRegistration,
            PreparedCommand command,
            HostPlanningSnapshot authority)
        {
            if (executionRegistration == null || command == null
                || !ValidAdmissionInput(ingress, proposalRegistration, authority)
                || proposalRegistration.Scope != executionRegistration.Scope
                || command.Target.Scope != executionRegistration.Scope
                || proposalRegistration.AuthorityPolicy
                    != executionRegistration.AuthorityPolicy)
            {
                return new CommandRejection(
                    CommandRejectionCode.RegistrationMismatch,
                    "Proposal and planned command authority contracts differ.");
            }
            return Validate(ingress, proposalRegistration, authority);
        }

        private bool ValidAdmissionInput(
            TrustedProposalIngress ingress,
            IProposalRegistration registration,
            HostPlanningSnapshot authority)
        {
            if (ingress?.Identity?.SourcePeer == null
                || ingress.Identity.Binding == null
                || registration == null
                || authority == null
                || authority.IsTerminal)
                return false;
            lock (_gate)
            {
                if (_terminal)
                    return false;
                if (ingress.Identity.SourcePeer.Equals(LogicalPeerId.HostSystem))
                    return true;
                return _connections.TryResolveHostPeer(
                    ingress.Identity.SourcePeer,
                    ingress.Identity.Binding,
                    out _);
            }
        }

        private static CommandRejection Reject(string detail)
            => new CommandRejection(CommandRejectionCode.Unauthorized, detail);

        private bool TryResolveCurrent(
            AuthenticatedAuthorityTransportRequest request,
            out P13AuthenticatedTransportConnection connection)
            => _connections.TryResolveHostPeer(
                request.Peer,
                request.Binding,
                out connection);

        private static string DispatchKey(
            AuthenticatedAuthorityTransportRequest request)
            => new AuthorityDeliveryCorrelation(
                request.Peer,
                request.Binding,
                request.LeaseRevision,
                request.CanonicalMessage.Digest).Value;

        private void TripTerminal()
        {
            lock (_gate)
            {
                _terminal = true;
                InvalidatePendingDeliveriesLocked(
                    "Terminal authority invalidated the committed dispatch handoff.");
                _reserved.Clear();
                _committed.Clear();
            }
        }
    }
}
