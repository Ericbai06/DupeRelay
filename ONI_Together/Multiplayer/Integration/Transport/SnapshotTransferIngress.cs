using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public interface IClientSnapshotTransferIngress
    {
        SessionControlIngressStatus TryReceiveSnapshot(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);

        SessionControlIngressStatus TryFlushPending();
    }

    public sealed class ClientSnapshotTransferIngress
        : IClientSnapshotTransferIngress
    {
        private readonly object _gate = new object();
        private readonly AuthenticatedClientSessionProjectionSlot _projections;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly ISnapshotTransferVerifier _transfers;
        private readonly SealedArtifactTransferHandoff _target;
        private readonly SnapshotTransferCodec _codec = new SnapshotTransferCodec();
        private SnapshotTransferEnvelope _pending;
        private TrustedTransportIdentity _pendingSource;

        public ClientSnapshotTransferIngress(
            AuthenticatedClientSessionProjectionSlot projections,
            ITrustedTransportBindingResolver bindings,
            ISnapshotTransferVerifier transfers,
            SealedArtifactTransferHandoff target)
        {
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            _transfers = transfers
                ?? throw new ArgumentNullException(nameof(transfers));
            _target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public SessionControlIngressStatus TryReceiveSnapshot(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null || !source.SenderIsHost)
                return SessionControlIngressStatus.Rejected;
            if (!_codec.TryDecode(canonicalBytes,
                    out SnapshotTransferEnvelope envelope, out string failure))
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the transfer did not decode: " + failure);
                return SessionControlIngressStatus.Terminal;
            }
            lock (_gate)
            {
                _pending = envelope;
                _pendingSource = source;
                return TryPublishPendingLocked();
            }
        }

        // Riptide's reliable delivery is unordered, so a transfer can reassemble
        // before the admission that authorises it has installed. The reassembly
        // is one shot -- the frame codec will not rebuild a message it has
        // already completed -- so the envelope is retained and republished once
        // the projection lands rather than dropped on the floor.
        public SessionControlIngressStatus TryFlushPending()
        {
            lock (_gate)
            {
                return _pending == null
                    ? SessionControlIngressStatus.Applied
                    : TryPublishPendingLocked();
            }
        }

        private SessionControlIngressStatus TryPublishPendingLocked()
        {
            if (!_projections.TryCapture(
                    out AuthenticatedClientSessionProjection projection)
                || projection == null
                || !_bindings.TryResolveClientHost(_pendingSource,
                    out TrustedTransportBinding host)
                || host == null
                || !host.LeaseBinding.Equals(projection.Admission.LeaseBinding))
            {
                ProductionLog.Log(
                    "[snapshot-transfer] the transfer is retained until its"
                    + " admission installs.");
                return SessionControlIngressStatus.Applied;
            }
            SnapshotTransferIdentity transfer = projection.Admission.SnapshotTransfer;
            if (!string.Equals(_pending.TransferId, transfer.TransferId,
                    StringComparison.Ordinal)
                || !_pending.TransferDigest.Equals(transfer.TransferDigest)
                || !_transfers.IsExactTransfer(_pending.Snapshot, transfer))
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the transfer does not match the admission"
                    + " it arrived under.");
                ClearPendingLocked();
                return SessionControlIngressStatus.Terminal;
            }
            try
            {
                _target.PublishTransferred(
                    _pending.Snapshot, transfer.Manifest.SnapshotGeneration);
                ProductionLog.Log(
                    "[snapshot-transfer] the world snapshot was published from the"
                    + " host transfer.");
                ClearPendingLocked();
                return SessionControlIngressStatus.Applied;
            }
            catch (Exception error) when (
                error is ArgumentException || error is InvalidOperationException)
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the transfer could not be published: "
                    + error.Message);
                ClearPendingLocked();
                return SessionControlIngressStatus.Terminal;
            }
        }

        private void ClearPendingLocked()
        {
            _pending = null;
            _pendingSource = null;
        }
    }
}
