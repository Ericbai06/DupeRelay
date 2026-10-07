using System;
using System.Collections.Generic;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Transport
{
    public sealed class AuthorityEgressRequest
    {
        private readonly AuthorityEgressLeaseClaim[] _frozenRemoteLiveLeases;

        public ImmutablePayload CanonicalMessage { get; }
        public IReadOnlyList<AuthorityEgressLeaseClaim> FrozenRemoteLiveLeases
            => Array.AsReadOnly(_frozenRemoteLiveLeases);

        public AuthorityEgressRequest(
            ImmutablePayload canonicalMessage,
            IEnumerable<AuthorityEgressLeaseClaim> frozenRemoteLiveLeases)
        {
            if (canonicalMessage == null || canonicalMessage.Length == 0)
                throw new ArgumentException(
                    "Canonical authority message bytes are required.",
                    nameof(canonicalMessage));
            if (frozenRemoteLiveLeases == null)
                throw new ArgumentNullException(nameof(frozenRemoteLiveLeases));
            // ImmutablePayload owns its bytes and never returns its backing
            // buffer. Sharing it keeps the same frozen message without another
            // copy and SHA-256 at each egress handoff.
            CanonicalMessage = canonicalMessage;
            _frozenRemoteLiveLeases = CopyClaims(frozenRemoteLiveLeases);
        }

        private static AuthorityEgressLeaseClaim[] CopyClaims(
            IEnumerable<AuthorityEgressLeaseClaim> claims)
        {
            var copies = new List<AuthorityEgressLeaseClaim>();
            var peers = new HashSet<LogicalPeerId>();
            foreach (AuthorityEgressLeaseClaim claim in claims)
            {
                if (claim == null || !peers.Add(claim.Peer))
                    throw new ArgumentException(
                        "Frozen remote live lease claims must be non-null and unique.",
                        nameof(claims));
                copies.Add(new AuthorityEgressLeaseClaim(
                    claim.Peer,
                    claim.Binding,
                    claim.LeaseRevision));
            }
            return copies.ToArray();
        }
    }

    public sealed class AuthorityDispatchHandoff
    {
        public AuthorityEgressRequest Request { get; }

        internal AuthorityDispatchHandoff(AuthorityEgressRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            Request = new AuthorityEgressRequest(
                request.CanonicalMessage,
                request.FrozenRemoteLiveLeases);
        }
    }

    internal sealed class PreparedAuthorityEgress : IDisposable
    {
        private bool _responsibilityCommitted;

        internal AuthorityEgressRequest Request { get; }
        internal IReadOnlyList<IAuthorityOutboxReservation> Reservations { get; }

        internal PreparedAuthorityEgress(
            AuthorityEgressRequest request,
            IReadOnlyList<IAuthorityOutboxReservation> reservations)
        {
            Request = request ?? throw new ArgumentNullException(nameof(request));
            Reservations = reservations
                ?? throw new ArgumentNullException(nameof(reservations));
        }

        internal void MarkResponsibilityCommitted()
        {
            if (_responsibilityCommitted)
                throw new InvalidOperationException(
                    "Authority egress responsibility is already committed.");
            _responsibilityCommitted = true;
        }

        public void Dispose()
        {
            foreach (IAuthorityOutboxReservation reservation in Reservations)
                reservation.Dispose();
        }
    }

    internal sealed class AuthorityEgressTransaction
    {
        private readonly AuthorityTransactionGate _transactionGate;
        private readonly IAuthenticatedAuthorityTransportRegistry _registry;
        private readonly AuthorityTerminalFence _terminalFence;

        internal AuthorityEgressTransaction(
            AuthorityTransactionGate transactionGate,
            IAuthenticatedAuthorityTransportRegistry registry,
            AuthorityTerminalFence terminalFence)
        {
            _transactionGate = transactionGate
                ?? throw new ArgumentNullException(nameof(transactionGate));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _terminalFence = terminalFence
                ?? throw new ArgumentNullException(nameof(terminalFence));
        }

        internal PreparedAuthorityEgress Reserve(AuthorityEgressRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var reservations = new List<IAuthorityOutboxReservation>();
            var retainedLeases = new List<AuthorityEgressLeaseClaim>();
            try
            {
                foreach (AuthorityEgressLeaseClaim lease in request.FrozenRemoteLiveLeases)
                {
                    var transportRequest = new AuthenticatedAuthorityTransportRequest(
                        lease.Peer,
                        lease.Binding,
                        lease.LeaseRevision,
                        request.CanonicalMessage);
                    if (!_registry.TryResolve(transportRequest,
                            out IAuthorityTransportOutbox outbox)
                        || outbox == null)
                        continue;
                    if (!outbox.TryReserveNonReentrant(
                            transportRequest,
                            out IAuthorityOutboxReservation reservation)
                        || reservation == null)
                    {
                        if (!_registry.TryResolve(transportRequest, out outbox)
                            || outbox == null)
                            continue;
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.BindingConflict,
                            "A current remote live authority transport outbox rejected reservation.");
                    }
                    reservations.Add(reservation);
                    retainedLeases.Add(lease);
                }
                return new PreparedAuthorityEgress(
                    new AuthorityEgressRequest(
                        request.CanonicalMessage,
                        retainedLeases),
                    reservations.AsReadOnly());
            }
            catch
            {
                foreach (IAuthorityOutboxReservation reservation in reservations)
                    reservation.Dispose();
                throw;
            }
        }

        internal AuthorityDispatchHandoff CommitResponsibilityUnderGate(
            PreparedAuthorityEgress prepared)
        {
            if (prepared == null) throw new ArgumentNullException(nameof(prepared));
            if (!Monitor.IsEntered(_transactionGate.SyncRoot))
                throw new InvalidOperationException(
                    "Authority egress responsibility must commit under the authority transaction gate.");
            try
            {
                foreach (IAuthorityOutboxReservation reservation in prepared.Reservations)
                    reservation.CommitResponsibilityWithoutCallbacksOrFailure();
                prepared.MarkResponsibilityCommitted();
                return new AuthorityDispatchHandoff(prepared.Request);
            }
            catch (Exception exception)
            {
                _terminalFence.Trip();
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.QueueRejected,
                    "Committed authority egress responsibility could not be transferred: "
                    + exception.Message,
                    exception);
            }
        }
    }
}
