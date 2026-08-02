using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed partial class ProductionAuthorityRuntimePorts
    {
        private const int DeliveryReceiptCapacity = 256;
        private readonly List<AuthorityDeliveryReceipt> _deliveryReceipts =
            new List<AuthorityDeliveryReceipt>(DeliveryReceiptCapacity);
        private long _nextDeliveryAttemptOrdinal;

        public IReadOnlyList<AuthorityDeliveryReceipt> CaptureDeliveryReceipts()
        {
            lock (_gate)
                return _deliveryReceipts.ToArray();
        }

        private AuthorityDeliveryReceipt RecordDeliveryLocked(
            AuthorityDeliveryCorrelation correlation,
            ConnectionGeneration? observedGeneration,
            AuthorityDeliveryStatus status,
            string detail)
        {
            if (correlation == null)
                throw new ArgumentNullException(nameof(correlation));
            long ordinal = checked(++_nextDeliveryAttemptOrdinal);
            var receipt = new AuthorityDeliveryReceipt(
                ordinal,
                correlation,
                observedGeneration,
                status,
                detail);
            if (_deliveryReceipts.Count == DeliveryReceiptCapacity)
                _deliveryReceipts.RemoveAt(0);
            _deliveryReceipts.Add(receipt);
            return receipt;
        }

        private static AuthorityDeliveryCorrelation CorrelationOf(
            AuthenticatedAuthorityTransportRequest request)
            => new AuthorityDeliveryCorrelation(
                request.Peer,
                request.Binding,
                request.LeaseRevision,
                request.CanonicalMessage.Digest);

        private static ConnectionGeneration? ObservedGenerationOf(
            P13AuthenticatedTransportConnection connection)
            => connection == null
                ? (ConnectionGeneration?)null
                : new ConnectionGeneration(connection.Identity.ConnectionGeneration);

        private void InvalidatePendingDeliveriesLocked(string detail)
        {
            foreach (DispatchReservation reservation in _committed.Values)
            {
                RecordDeliveryLocked(
                    CorrelationOf(reservation.Input.Request),
                    ObservedGenerationOf(reservation.Input.Connection),
                    AuthorityDeliveryStatus.TerminalInvalidated,
                    detail);
            }
        }
    }
}
