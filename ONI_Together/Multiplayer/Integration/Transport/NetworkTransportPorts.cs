using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class NetworkSessionHandshakeTransportPort
        : ISessionHandshakeTransportPort
    {
        private readonly ClientHelloCodec _helloCodec;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;

        public NetworkSessionHandshakeTransportPort(
            ClientHelloCodec helloCodec,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _helloCodec = helloCodec ?? throw new ArgumentNullException(nameof(helloCodec));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySendHello(ImmutablePayload canonicalHelloBytes)
        {
            return canonicalHelloBytes != null
                && _helloCodec.TryDecode(canonicalHelloBytes, out _, out _)
                && TrySendToClientHost(canonicalHelloBytes);
        }

        /// <summary>
        /// Tells the host how far behind this client is.
        /// </summary>
        /// <remarks>
        /// Unlike the handshake messages this is pure advice, sent repeatedly
        /// and safe to lose: a dropped report costs one interval of pacing
        /// accuracy, so the caller ignores the result rather than treating a
        /// missing carrier as a fault.
        /// </remarks>
        public bool TrySendProgress(ImmutablePayload canonicalProgressBytes)
        {
            return canonicalProgressBytes != null
                && TrySendToClientHost(canonicalProgressBytes);
        }

        private bool TrySendToClientHost(ImmutablePayload canonicalBytes)
        {
            return _carriers.TryResolveClientHostCarrier(
                    out NativeTransportCarrier host)
                && WirePayload.TryCreate(
                    WirePayloadCategory.SessionControl,
                    canonicalBytes,
                    out WirePayload payload)
                && _sender.TrySend(host, payload) == NativeTransportSendResult.Published;
        }
    }

    public sealed class NetworkHostSessionControlTransportPort
        : IHostSessionControlTransportPort
    {
        private readonly ClientAdmissionCodec _admissionCodec;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;

        public NetworkHostSessionControlTransportPort(
            ClientAdmissionCodec admissionCodec,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _admissionCodec = admissionCodec
                ?? throw new ArgumentNullException(nameof(admissionCodec));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySendAdmission(
            TrustedTransportBinding peer,
            ImmutablePayload canonicalAdmissionBytes)
        {
            if (peer == null || canonicalAdmissionBytes == null
                || !_admissionCodec.TryDecode(
                    canonicalAdmissionBytes,
                    out ClientAdmission admission,
                    out _)
                || !string.Equals(
                    admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal)
                || !admission.LeaseBinding.Equals(peer.LeaseBinding)
                || !_carriers.TryResolveHostPeerCarrier(
                    peer.Source,
                    out NativeTransportCarrier carrier)
                || !WirePayload.TryCreate(
                    WirePayloadCategory.SessionControl,
                    canonicalAdmissionBytes,
                    out WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
        }

        public bool TrySendRefusal(
            TrustedTransportBinding peer,
            ImmutablePayload canonicalRefusalBytes)
        {
            if (peer == null || canonicalRefusalBytes == null
                || !_carriers.TryResolveHostPeerCarrier(
                    peer.Source,
                    out NativeTransportCarrier carrier)
                || !WirePayload.TryCreate(
                    WirePayloadCategory.SessionControl,
                    canonicalRefusalBytes,
                    out WirePayload refusal))
            {
                return false;
            }
            return _sender.TrySend(carrier, refusal) == NativeTransportSendResult.Published;
        }
    }

    public interface IHostSnapshotTransferTransportPort
    {
        bool TrySendSnapshot(
            TrustedTransportBinding peer,
            ClientAdmission admission);
    }

    public sealed class NetworkHostSnapshotTransferTransportPort
        : IHostSnapshotTransferTransportPort
    {
        private readonly IHostGenerationAdmissionFactsSource _facts;
        private readonly ISnapshotTransferVerifier _transfers;
        private readonly IHostJournalBacklogSource _backlog;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;
        private readonly SnapshotTransferCodec _codec = new SnapshotTransferCodec();

        public NetworkHostSnapshotTransferTransportPort(
            IHostGenerationAdmissionFactsSource facts,
            ISnapshotTransferVerifier transfers,
            IHostJournalBacklogSource backlog,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _facts = facts ?? throw new ArgumentNullException(nameof(facts));
            _transfers = transfers
                ?? throw new ArgumentNullException(nameof(transfers));
            _backlog = backlog ?? throw new ArgumentNullException(nameof(backlog));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySendSnapshot(
            TrustedTransportBinding peer,
            ClientAdmission admission)
        {
            if (peer == null || admission == null
                || !_facts.TryRead(
                    admission.CanonicalGeneration,
                    out HostGenerationAdmissionFacts facts)
                || facts.PublishedArtifact == null
                || !ReferenceEquals(facts.SnapshotTransfer, admission.SnapshotTransfer)
                || !facts.PublishedArtifact.IsCurrent()
                || !_transfers.IsExactTransfer(
                    facts.PublishedArtifact.Snapshot, admission.SnapshotTransfer)
                || !_carriers.TryResolveHostPeerCarrier(
                    peer.Source, out NativeTransportCarrier carrier))
                return false;
            // The snapshot freezes the world at its prefix anchor; the journal
            // has moved on since. Both travel together because the joiner cannot
            // route a loose authority frame until its session runtime exists,
            // which is minutes away on the far side of the world load.
            if (!_backlog.TryReadBacklogAfterAnchor(
                    facts.PublishedArtifact.Snapshot.Manifest.PrefixAnchor,
                    out IReadOnlyList<ImmutablePayload> backlog))
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the journal backlog behind the snapshot"
                    + " anchor could not be read, so the joiner could never reach"
                    + " the host's head.");
                return false;
            }
            WirePayload payload;
            try
            {
                payload = new WirePayload(
                    WirePayloadCategory.SnapshotTransfer,
                    _codec.Encode(
                        admission.SnapshotTransfer,
                        facts.PublishedArtifact.Snapshot,
                        backlog));
                ProductionLog.Log(
                    "[snapshot-transfer] sending the world snapshot with "
                    + backlog.Count + " journal backlog frame(s) after anchor"
                    + " frame " + facts.PublishedArtifact.Snapshot.Manifest
                        .PrefixAnchor.PrefixCommitment.FrameOrdinal + ".");
            }
            // A world larger than the transfer limit is a refusal, not a fault.
            // Both codecs report an oversized snapshot by throwing, and this
            // runs inside the inbound hello dispatch, so an escaping exception
            // would surface as an opaque native pump fault.
            catch (ArgumentException error)
            {
                ProductionLog.LogWarning(
                    "[snapshot-transfer] the world snapshot could not be encoded"
                    + " for transfer: " + error.Message);
                return false;
            }
            return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
        }
    }

    public sealed class NetworkAuthorityTransportPort : IAuthorityTransportPort
    {
        private readonly IAuthenticatedTransportDirectory _connections;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;

        public NetworkAuthorityTransportPort(
            IAuthenticatedTransportDirectory connections,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySend(AuthorityPeerTarget target, byte[] canonicalEnvelopeBytes)
        {
            if (target == null || canonicalEnvelopeBytes == null
                || canonicalEnvelopeBytes.Length == 0
                || !_connections.TryResolveHostPeer(
                    target, out AuthenticatedTransportConnection peer)
                || !AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(
                    _carriers, peer, out NativeTransportCarrier carrier)
                || !WirePayload.TryCreate(
                    WirePayloadCategory.Authority,
                    new ImmutablePayload(canonicalEnvelopeBytes),
                    out WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
        }
    }

    public sealed class NetworkClientProposalTransportPort : IClientProposalTransportPort
    {
        private readonly IAuthenticatedTransportDirectory _connections;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;

        public NetworkClientProposalTransportPort(
            IAuthenticatedTransportDirectory connections,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySend(ImmutablePayload canonicalEnvelopeBytes)
        {
            if (canonicalEnvelopeBytes == null
                || !_connections.TryResolveClientHost(
                    out AuthenticatedTransportConnection host)
                || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(
                    _carriers, host, out NativeTransportCarrier carrier)
                || !WirePayload.TryCreate(
                    WirePayloadCategory.ClientIntent,
                    canonicalEnvelopeBytes,
                    out WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
        }
    }

    public sealed class NetworkClientReadyTransportPort : IClientReadyTransportPort
    {
        private readonly IAuthenticatedTransportDirectory _connections;
        private readonly INativeCarrierDirectory _carriers;
        private readonly INativeTransportSender _sender;

        public NetworkClientReadyTransportPort(
            IAuthenticatedTransportDirectory connections,
            INativeCarrierDirectory carriers,
            INativeTransportSender sender)
        {
            _connections = connections
                ?? throw new ArgumentNullException(nameof(connections));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySend(ImmutablePayload canonicalMessageBytes)
        {
            if (canonicalMessageBytes == null
                || !_connections.TryResolveClientHost(
                    out AuthenticatedTransportConnection host)
                || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(
                    _carriers, host, out NativeTransportCarrier carrier)
                || !WirePayload.TryCreate(
                    WirePayloadCategory.Ready,
                    canonicalMessageBytes,
                    out WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
        }
    }

    internal static class AuthenticatedCarrierResolver
    {
        internal static bool TryResolveClientHostCarrier(
            INativeCarrierDirectory carriers,
            AuthenticatedTransportConnection connection,
            out NativeTransportCarrier carrier)
        {
            carrier = null;
            return carriers != null
                && connection != null
                && connection.Identity.SenderIsHost
                && carriers.TryResolveClientHostCarrier(out carrier)
                && Matches(connection, carrier);
        }

        internal static bool TryResolveHostPeerCarrier(
            INativeCarrierDirectory carriers,
            AuthenticatedTransportConnection connection,
            out NativeTransportCarrier carrier)
        {
            carrier = null;
            return carriers != null
                && connection != null
                && !connection.Identity.SenderIsHost
                && carriers.TryResolveHostPeerCarrier(
                    connection.Identity, out carrier)
                && Matches(connection, carrier);
        }

        private static bool Matches(
            AuthenticatedTransportConnection connection,
            NativeTransportCarrier carrier)
        {
            TrustedTransportIdentity expected = connection?.Identity;
            TrustedTransportIdentity actual = carrier?.Identity;
            return expected != null
                && actual != null
                && ReferenceEquals(connection.Connection, carrier.Connection)
                && expected.AuthenticatedSenderId == actual.AuthenticatedSenderId
                && expected.SenderIsHost == actual.SenderIsHost
                && expected.ConnectionGeneration == actual.ConnectionGeneration
                && expected.SessionEpoch == actual.SessionEpoch;
        }
    }
}
