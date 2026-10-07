using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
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
        private readonly ClientJournalBacklogSlot _backlog;
        private readonly SnapshotTransferCodec _codec = new SnapshotTransferCodec();
        private SnapshotTransferEnvelope _pending;
        private TrustedTransportIdentity _pendingSource;

        public ClientSnapshotTransferIngress(
            AuthenticatedClientSessionProjectionSlot projections,
            ITrustedTransportBindingResolver bindings,
            ISnapshotTransferVerifier transfers,
            SealedArtifactTransferHandoff target,
            ClientJournalBacklogSlot backlog)
        {
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            _transfers = transfers
                ?? throw new ArgumentNullException(nameof(transfers));
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _backlog = backlog ?? throw new ArgumentNullException(nameof(backlog));
        }

        public SessionControlIngressStatus TryReceiveSnapshot(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null || !source.SenderIsHost)
                return SessionControlIngressStatus.Rejected;
            SessionLoadingProgress.SetStage(SessionLoadingStage.VerifyingSnapshot);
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
            // Connection generations are allocated per side: the host's composite
            // carrier hands one to its loopback lane before the LAN peer, so the
            // admission is minted under generation 2 while the client's own host
            // binding sits at 1. Comparing the two leases across the wire can
            // therefore never match, and it is not the check that matters here.
            // What binds this transfer to this admission is proved below --
            // TransferId, TransferDigest and IsExactTransfer -- and the sender
            // was already required to be the host in TryReceiveSnapshot. The
            // admission's own lease was validated against the trusted host when
            // the projection bound it.
            bool captured = _projections.TryCapture(
                out AuthenticatedClientSessionProjection projection)
                && projection != null;
            bool resolved = _bindings.TryResolveClientHost(
                _pendingSource, out TrustedTransportBinding host)
                && host != null;
            if (!captured || !resolved)
            {
                // Name the condition that held it back. "Retained" alone cannot
                // distinguish an admission that has not landed yet from a
                // transfer that arrived on no registered host carrier.
                ProductionLog.Log(
                    "[snapshot-transfer] the transfer is retained: projection="
                    + captured + " hostBinding=" + resolved + " source="
                    + (_pendingSource == null
                        ? "<none>"
                        : "sender=" + _pendingSource.AuthenticatedSenderId
                            + " gen=" + _pendingSource.ConnectionGeneration
                            + " epoch=" + _pendingSource.SessionEpoch)
                    + ".");
                return SessionControlIngressStatus.Applied;
            }
            SnapshotTransferIdentity transfer = projection.Admission.SnapshotTransfer;
            bool idMatches = string.Equals(_pending.TransferId, transfer.TransferId,
                StringComparison.Ordinal);
            bool digestMatches = _pending.TransferDigest.Equals(transfer.TransferDigest);
            bool exact = _transfers.IsExactTransfer(_pending.Snapshot, transfer);
            if (!idMatches || !digestMatches || !exact)
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the transfer does not match the admission"
                    + " it arrived under: id=" + idMatches
                    + " digest=" + digestMatches + " exact=" + exact
                    + " transferId=" + _pending.TransferId + " vs "
                    + transfer.TransferId
                    + " | " + DescribeExactness(_pending.Snapshot, transfer) + ".");
                ClearPendingLocked();
                return SessionControlIngressStatus.Terminal;
            }
            try
            {
                // Retained before the snapshot is published: publishing releases
                // the world load, and the backlog has to be waiting by the time
                // tail replay binds at the end of it.
                _backlog.Publish(_pending.JournalBacklog);
                _target.PublishTransferred(
                    _pending.Snapshot, transfer.Manifest.SnapshotGeneration);
                ProductionLog.Log(
                    "[snapshot-transfer] the world snapshot was published from the"
                    + " host transfer with " + _pending.JournalBacklog.Count
                    + " journal backlog frame(s) retained for tail replay.");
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

        /// <summary>
        /// IsExactTransfer answers with one bool over eight manifest comparisons.
        /// When a transfer is refused, which of the eight disagreed is the whole
        /// question, so they are spelled out here.
        /// </summary>
        private static string DescribeExactness(
            CanonicalSnapshot snapshot, SnapshotTransferIdentity transfer)
        {
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            SnapshotManifestIdentity identity = transfer.Manifest;
            return "snapshotId=" + string.Equals(identity.SnapshotId,
                    manifest.SnapshotId, StringComparison.Ordinal)
                + " buildId=" + string.Equals(identity.GameBuildId,
                    manifest.GameBuildId, StringComparison.Ordinal)
                + " canonicalGen=" + (identity.CanonicalGeneration
                    == manifest.PrefixAnchor.CanonicalGeneration)
                + " prefixAnchor=" + identity.PrefixAnchor.Equals(manifest.PrefixAnchor)
                + " proposalFp=" + identity.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                + " executionFp=" + identity.ExecutionRegistryFingerprint.Equals(
                    manifest.RegistryFingerprint)
                + " | hostManifestDigest=" + identity.ManifestDigest.ToHex()
                + " gen=" + transfer.Manifest.SnapshotGeneration.Value
                + " protocolVersion=" + manifest.ProtocolVersion
                + " nativeSave=" + manifest.NativeSaveDigest.ToHex()
                + " scheduler=" + manifest.SchedulerStateDigest.ToHex()
                + " random=" + manifest.RandomStateDigest.ToHex()
                + " entities=" + manifest.EntityAllocatorStateDigest.ToHex()
                + " lifecycle=" + manifest.LifecycleStateDigest.ToHex()
                + " seals=" + manifest.SemanticSealsDigest.ToHex()
                + " pending=" + manifest.PendingCommandsDigest.ToHex();
        }

        private void ClearPendingLocked()
        {
            _pending = null;
            _pendingSource = null;
        }
    }
}
