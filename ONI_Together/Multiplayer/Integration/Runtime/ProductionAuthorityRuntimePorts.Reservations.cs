using System;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed partial class ProductionAuthorityRuntimePorts
    {
        private sealed class DispatchReservation : IAuthorityOutboxReservation
        {
            private ProductionAuthorityRuntimePorts _owner;

            internal string Key { get; }
            internal ProductionAuthorityDispatchInput Input { get; }

            internal DispatchReservation(
                ProductionAuthorityRuntimePorts owner,
                string key,
                ProductionAuthorityDispatchInput input)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                Key = string.IsNullOrEmpty(key)
                    ? throw new ArgumentException(
                        "Authority dispatch reservation key is required.", nameof(key))
                    : key;
                Input = input ?? throw new ArgumentNullException(nameof(input));
            }

            public void CommitResponsibilityWithoutCallbacksOrFailure()
            {
                ProductionAuthorityRuntimePorts owner = _owner
                    ?? throw new InvalidOperationException(
                        "Authority dispatch reservation is inactive.");
                owner.CommitResponsibility(this);
                _owner = null;
            }

            public void Dispose()
            {
                ProductionAuthorityRuntimePorts owner = _owner;
                if (owner == null)
                    return;
                _owner = null;
                owner.ReleaseReservation(Key);
            }
        }

        private void CommitResponsibility(DispatchReservation reservation)
        {
            lock (_gate)
            {
                if (_terminal
                    || !_reserved.Remove(reservation.Key)
                    || _committed.ContainsKey(reservation.Key))
                {
                    throw new InvalidOperationException(
                        "Authority dispatch reservation is stale.");
                }
                _committed.Add(reservation.Key, reservation);
            }
        }

        private void ReleaseReservation(string key)
        {
            lock (_gate)
                _reserved.Remove(key);
        }

        private AuthorityDeliveryReceipt DispatchCommitted(
            AuthenticatedAuthorityTransportRequest request)
        {
            lock (_gate)
            {
                string key = DispatchKey(request);
                AuthorityDeliveryCorrelation correlation = CorrelationOf(request);
                if (_terminal)
                    return RecordDeliveryLocked(
                        correlation,
                        null,
                        AuthorityDeliveryStatus.TerminalInvalidated,
                        "Terminal authority rejected the authority dispatch handoff.");
                if (!_committed.TryGetValue(key, out DispatchReservation reservation)
                    || !reservation.Input.Request.Peer.Equals(request.Peer)
                    || !reservation.Input.Request.Binding.Equals(request.Binding)
                    || reservation.Input.Request.LeaseRevision
                        != request.LeaseRevision
                    || !reservation.Input.Request.CanonicalMessage.Equals(
                        request.CanonicalMessage))
                {
                    return RecordDeliveryLocked(
                        correlation,
                        null,
                        AuthorityDeliveryStatus.HandoffMissing,
                        "Authority dispatch handoff has no exact committed reservation.");
                }
                return PublishCommittedLocked(
                    key, reservation, request, correlation);
            }
        }

        private AuthorityDeliveryReceipt PublishCommittedLocked(
            string key,
            DispatchReservation reservation,
            AuthenticatedAuthorityTransportRequest request,
            AuthorityDeliveryCorrelation correlation)
        {
            // Derived, not assumed. This egress carries the Ready handoff as
            // well as authority frames, and declaring everything Authority made
            // the native framing reject the Ready messages outright.
            if (!NativeIngress.TryDeriveWireCategory(
                    request.CanonicalMessage,
                    out WirePayloadCategory category)
                || !WirePayload.TryCreate(
                    category,
                    request.CanonicalMessage,
                    out WirePayload payload))
                return RecordDeliveryLocked(
                    correlation,
                    null,
                    AuthorityDeliveryStatus.PayloadRejected,
                    "Committed authority message could not become a  wire payload.");
            AuthenticatedHostPeerPublicationResult result =
                _publisher.TryPublishHostPeer(
                    request.Peer,
                    request.Binding,
                    reservation.Input.Connection,
                    payload,
                    out AuthenticatedTransportConnection observed);
            ConnectionGeneration? observedGeneration = ObservedGenerationOf(observed);
            if (result == AuthenticatedHostPeerPublicationResult.BindingStale)
            {
                // This exact committed connection no longer owns a receiver.
                // A replacement joins from the journal through a new binding;
                // never transfer the old reservation to that connection.
                _committed.Remove(key);
                return RecordDeliveryLocked(
                    correlation,
                    observedGeneration,
                    AuthorityDeliveryStatus.BindingStale,
                    "Committed  authority transport binding is no longer current.");
            }
            if (result == AuthenticatedHostPeerPublicationResult.CarrierClosed)
            {
                _committed.Remove(key);
                return RecordDeliveryLocked(
                    correlation,
                    observedGeneration,
                    AuthorityDeliveryStatus.CarrierClosed,
                    "Committed authority transport connection has closed.");
            }
            if (result == AuthenticatedHostPeerPublicationResult.SendRejected)
                return RecordDeliveryLocked(
                    correlation,
                    observedGeneration,
                    AuthorityDeliveryStatus.SendRejected,
                    "Committed  authority transport publication failed.");
            if (result != AuthenticatedHostPeerPublicationResult.Published)
                throw new InvalidOperationException(
                    "Unknown  authenticated host peer publication result.");
            _committed.Remove(key);
            return RecordDeliveryLocked(
                correlation,
                observedGeneration,
                AuthorityDeliveryStatus.Published,
                "Committed  authority transport publication succeeded.");
        }
    }
}
