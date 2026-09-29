using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Transport
{
    public interface IAuthorityOutboxReservation : IDisposable
    {
        void CommitResponsibilityWithoutCallbacksOrFailure();
    }

    public interface IAuthorityTransportOutbox
    {
        bool TryReserveNonReentrant(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityOutboxReservation reservation);
    }

    public interface IAuthenticatedAuthorityTransportRegistry
    {
        bool TryResolve(
            AuthenticatedAuthorityTransportRequest request,
            out IAuthorityTransportOutbox outbox);
    }

    public interface IAuthorityDispatchHandoffDispatcher
    {
        void Dispatch(AuthorityDispatchHandoff handoff);
    }

    public interface IAuthorityDeliveryReceiptSource
    {
        IReadOnlyList<AuthorityDeliveryReceipt> CaptureDeliveryReceipts();
    }

    public enum AuthorityDeliveryStatus
    {
        Published = 1,
        BindingStale = 2,
        PayloadRejected = 3,
        SendRejected = 4,
        HandoffMissing = 5,
        TerminalInvalidated = 6,
        CarrierClosed = 7
    }

    public sealed class AuthorityDeliveryCorrelation
        : IEquatable<AuthorityDeliveryCorrelation>
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ImmutableDigest PayloadDigest { get; }
        public string Value { get; }

        public AuthorityDeliveryCorrelation(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ImmutableDigest payloadDigest)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (Peer.Equals(LogicalPeerId.HostSystem))
                throw new ArgumentException(
                    "Authority delivery correlations target remote peers only.",
                    nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            PayloadDigest = payloadDigest
                ?? throw new ArgumentNullException(nameof(payloadDigest));
            Value = peer.Value + "\n"
                + binding.ConnectionId + "\n"
                + binding.BindingId + "\n"
                + binding.ConnectionGeneration.Value.ToString(
                    System.Globalization.CultureInfo.InvariantCulture) + "\n"
                + binding.AuthenticatedSenderId + "\n"
                + leaseRevision.Value.ToString(
                    System.Globalization.CultureInfo.InvariantCulture) + "\n"
                + payloadDigest.ToHex();
        }

        public bool Equals(AuthorityDeliveryCorrelation other)
            => other != null
                && Peer.Equals(other.Peer)
                && Binding.Equals(other.Binding)
                && LeaseRevision == other.LeaseRevision
                && PayloadDigest.Equals(other.PayloadDigest);

        public override bool Equals(object obj)
            => Equals(obj as AuthorityDeliveryCorrelation);

        public override int GetHashCode()
            => StringComparer.Ordinal.GetHashCode(Value);
    }

    public sealed class AuthorityDeliveryReceipt
    {
        public long AttemptOrdinal { get; }
        public AuthorityDeliveryCorrelation Correlation { get; }
        public ConnectionGeneration ExpectedConnectionGeneration
            => Correlation.Binding.ConnectionGeneration;
        public ConnectionGeneration? ObservedConnectionGeneration { get; }
        public AuthorityDeliveryStatus Status { get; }
        public string Detail { get; }

        internal AuthorityDeliveryReceipt(
            long attemptOrdinal,
            AuthorityDeliveryCorrelation correlation,
            ConnectionGeneration? observedConnectionGeneration,
            AuthorityDeliveryStatus status,
            string detail)
        {
            if (attemptOrdinal <= 0)
                throw new ArgumentOutOfRangeException(nameof(attemptOrdinal));
            AttemptOrdinal = attemptOrdinal;
            Correlation = correlation
                ?? throw new ArgumentNullException(nameof(correlation));
            ObservedConnectionGeneration = observedConnectionGeneration;
            if (!Enum.IsDefined(typeof(AuthorityDeliveryStatus), status))
                throw new ArgumentOutOfRangeException(nameof(status));
            Status = status;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class AuthorityEgressLeaseClaim
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }

        public AuthorityEgressLeaseClaim(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (Peer.Equals(LogicalPeerId.HostSystem))
                throw new ArgumentException(
                    "Authority egress accepts remote peer leases only.",
                    nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
        }
    }

    public sealed class AuthenticatedAuthorityTransportRequest
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ImmutablePayload CanonicalMessage { get; }

        public AuthenticatedAuthorityTransportRequest(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ImmutablePayload canonicalMessage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (Peer.Equals(LogicalPeerId.HostSystem))
                throw new ArgumentException(
                    "Authority transport requests target remote peers only.",
                    nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            if (canonicalMessage == null || canonicalMessage.Length == 0)
                throw new ArgumentException(
                    "Canonical authority message bytes are required.",
                    nameof(canonicalMessage));
            LeaseRevision = leaseRevision;
            CanonicalMessage = new ImmutablePayload(canonicalMessage.ToArray());
        }
    }

    public sealed class AuthorityTerminalFence
    {
        private volatile bool _isTripped;
        public bool IsTripped => _isTripped;
        internal void Trip() => _isTripped = true;
    }
}
