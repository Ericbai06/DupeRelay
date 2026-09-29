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
        IAuthenticatedAuthorityTransportRegistry,
        IAuthorityTransportOutbox,
        IAuthorityDispatchHandoffDispatcher,
        IAuthorityDeliveryReceiptSource,
        IReadyCommitTokenIssuer,
        IHostAuthorityTerminalPort
    {
        private readonly object _gate = new object();
        private readonly IAuthenticatedTransportDirectory _connections;
        private readonly IAuthenticatedHostPeerPublisher _publisher;
        private readonly IAuthorityAdmissionMaterialIssuer _issuer;
        private readonly HashSet<string> _reserved =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DispatchReservation> _committed =
            new Dictionary<string, DispatchReservation>(StringComparer.Ordinal);
        private bool _terminal;

        public ProductionAuthorityRuntimePorts(
            IAuthenticatedTransportDirectory connections,
            IAuthenticatedHostPeerPublisher publisher,
            IAuthorityAdmissionMaterialIssuer issuer)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _publisher = publisher
                ?? throw new ArgumentNullException(nameof(publisher));
            _issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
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
                        "authority issuer returned no Ready commit token.");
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
                    || !TryResolveCurrent(request, out AuthenticatedTransportConnection current))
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
                if (receipt.Status != AuthorityDeliveryStatus.Published
                    && receipt.Status != AuthorityDeliveryStatus.BindingStale
                    && receipt.Status != AuthorityDeliveryStatus.CarrierClosed)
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
            // Every player action -- dig, build, cancel, priority, the whole
            // tool set -- registers as AnyReadyPeer. The old rule admitted a
            // proposal only when it was HostOnly *and* came from the host, so
            // it refused all of them, from the host as well as from a client:
            // no player action of any kind could reach the authority. The peer
            // itself is already authenticated above, which is what
            // ValidAdmissionInput resolves a live host-peer connection for.
            if (registration.AuthorityPolicy == AuthorityPolicy.AnyReadyPeer)
                return null;
            // Everything else -- today that is ControlPlane -- stays host-only.
            return ingress.Identity.SourcePeer.Equals(LogicalPeerId.HostSystem)
                ? null
                : Reject(
                    "A " + registration.AuthorityPolicy
                    + " proposal cannot come from a remote peer.");
        }

        public CommandRejection ValidatePlannedCommand(
            TrustedProposalIngress ingress,
            IProposalRegistration proposalRegistration,
            ISyncRegistration executionRegistration,
            PreparedCommand command,
            HostPlanningSnapshot authority)
        {
            // Four independent contracts collapsed into one sentence, and this
            // is the sentence a player sees when their build or dig is refused.
            // It has to say which one, or the only way to tell them apart is to
            // rebuild the mod with a print statement in it.
            string mismatch = DescribePlannedCommandMismatch(
                ingress, proposalRegistration, executionRegistration, command,
                authority);
            if (mismatch != null)
            {
                return new CommandRejection(
                    CommandRejectionCode.RegistrationMismatch,
                    "Proposal and planned command authority contracts differ: "
                    + mismatch);
            }
            return Validate(ingress, proposalRegistration, authority);
        }

        /// <summary>
        /// The first contract the planned command breaks, or null when it
        /// breaks none.
        /// </summary>
        private string DescribePlannedCommandMismatch(
            TrustedProposalIngress ingress,
            IProposalRegistration proposalRegistration,
            ISyncRegistration executionRegistration,
            PreparedCommand command,
            HostPlanningSnapshot authority)
        {
            if (executionRegistration == null)
                return "the planned command has no execution registration";
            if (command == null)
                return "the proposal planned no command";
            if (!ValidAdmissionInput(ingress, proposalRegistration, authority))
                return "proposal admission input is incomplete or unauthenticated";
            // A proposal's scope describes what the player selected; an
            // execution registration's scope describes what one command
            // targets. They are not the same thing and are not required to
            // agree: the registry itself pairs the CellRange build proposal
            // (you drag a rectangle) with the Building build commit (each
            // command raises one building). Requiring equality here refused
            // every build in the game -- the registry's own declaration could
            // never have been satisfied. What actually binds a proposal to its
            // outputs is AllowedOutputRegistrations, checked by the admission
            // service; what binds a command to its execution is the target
            // scope, checked immediately below.
            if (command.Target.Scope != executionRegistration.Scope)
                return "target scope " + command.Target.Scope
                    + " does not match execution scope "
                    + executionRegistration.Scope;
            if (proposalRegistration.AuthorityPolicy
                != executionRegistration.AuthorityPolicy)
                return "proposal policy " + proposalRegistration.AuthorityPolicy
                    + " does not match execution policy "
                    + executionRegistration.AuthorityPolicy;
            return null;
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
            out AuthenticatedTransportConnection connection)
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
