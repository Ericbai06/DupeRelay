using System;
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
    }

    public sealed class ClientSnapshotTransferIngress
        : IClientSnapshotTransferIngress
    {
        private readonly AuthenticatedClientSessionProjectionSlot _projections;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly ISnapshotTransferVerifier _transfers;
        private readonly SealedArtifactTransferHandoff _target;
        private readonly SnapshotTransferCodec _codec = new SnapshotTransferCodec();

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
            if (!_projections.TryCapture(
                    out AuthenticatedClientSessionProjection projection)
                || projection == null
                || !_bindings.TryResolveClientHost(source,
                    out TrustedTransportBinding host)
                || host == null
                || !host.LeaseBinding.Equals(projection.Admission.LeaseBinding))
                return SessionControlIngressStatus.Rejected;
            if (!_codec.TryDecode(canonicalBytes,
                    out SnapshotTransferEnvelope envelope, out _))
                return SessionControlIngressStatus.Terminal;
            SnapshotTransferIdentity SnapshotTransfer =
                projection.Admission.SnapshotTransfer;
            if (!string.Equals(envelope.TransferId, SnapshotTransfer.TransferId,
                    StringComparison.Ordinal)
                || !envelope.TransferDigest.Equals(SnapshotTransfer.TransferDigest)
                || !_transfers.IsExactTransfer(envelope.Snapshot, SnapshotTransfer))
                return SessionControlIngressStatus.Terminal;
            try
            {
                _target.PublishTransferred(
                    envelope.Snapshot, SnapshotTransfer.Manifest.SnapshotGeneration);
                return SessionControlIngressStatus.Applied;
            }
            catch (ArgumentException)
            {
                return SessionControlIngressStatus.Terminal;
            }
            catch (InvalidOperationException)
            {
                return SessionControlIngressStatus.Terminal;
            }
        }
    }
}
