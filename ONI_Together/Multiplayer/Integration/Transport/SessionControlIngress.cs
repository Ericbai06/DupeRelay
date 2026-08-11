using System;
using System.Globalization;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum SessionControlIngressStatus
    {
        Not = 1,
        Applied = 2,
        Rejected = 3,
        Terminal = 4
    }

    public interface ISessionControlIngress
    {
        SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);

        bool TryStartHello(ClientHello hello);
        bool TryStartReconnect(ClientReconnect reconnect);
        bool InvalidateClient(ConnectionGeneration connectionGeneration);
        void TerminateClient();
    }

    public sealed class SessionControlCodecs
    {
        internal ClientHelloCodec Hello { get; }
        internal ClientAdmissionCodec Admission { get; }
        internal ClientReconnectCodec Reconnect { get; }

        public SessionControlCodecs(
            ClientHelloCodec hello,
            ClientAdmissionCodec admission,
            ClientReconnectCodec reconnect)
        {
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Reconnect = reconnect ?? throw new ArgumentNullException(nameof(reconnect));
        }
    }

    public sealed class HostControlIngressPorts
    {
        internal ITrustedTransportBindingResolver Bindings { get; }
        internal IAdmissionConnectionPromotion Promotions { get; }
        internal IHostSessionAdmissionPort Admissions { get; }
        internal IHostSnapshotTransferTransportPort SnapshotTransfer { get; }

        public HostControlIngressPorts(
            ITrustedTransportBindingResolver bindings,
            IAdmissionConnectionPromotion promotions,
            IHostSessionAdmissionPort admissions,
            IHostSnapshotTransferTransportPort snapshotTransfer)
        {
            Bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            Promotions = promotions
                ?? throw new ArgumentNullException(nameof(promotions));
            Admissions = admissions
                ?? throw new ArgumentNullException(nameof(admissions));
            SnapshotTransfer = snapshotTransfer
                ?? throw new ArgumentNullException(nameof(snapshotTransfer));
        }
    }

    public sealed class ControlTransportDrivers
    {
        internal IHostSessionControlTransportPort Host { get; }
        internal ClientHandshakeDriver Client { get; }
        internal IClientSnapshotTransferIngress ClientSnapshotTransfer { get; }

        public ControlTransportDrivers(
            IHostSessionControlTransportPort host,
            ClientHandshakeDriver client,
            IClientSnapshotTransferIngress clientSnapshotTransfer)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
            ClientSnapshotTransfer = clientSnapshotTransfer
                ?? throw new ArgumentNullException(nameof(clientSnapshotTransfer));
        }
    }

    public sealed class SessionControlIngress : ISessionControlIngress
    {
        private const int SessionControlMagic = 0x53503331;
        private readonly ClientHelloCodec _helloCodec;
        private readonly ClientAdmissionCodec _admissionCodec;
        private readonly ClientReconnectCodec _reconnectCodec;
        private readonly ITrustedTransportBindingResolver _bindings;
        private readonly IAdmissionConnectionPromotion _promotions;
        private readonly IHostSessionAdmissionPort _hostAdmissions;
        private readonly IHostSessionControlTransportPort _hostTransport;
        private readonly IHostSnapshotTransferTransportPort _hostSnapshotTransfer;
        private readonly ClientHandshakeDriver _client;
        private readonly IClientSnapshotTransferIngress _clientSnapshotTransfer;

        public SessionControlIngress(
            SessionControlCodecs codecs,
            HostControlIngressPorts host,
            ControlTransportDrivers drivers)
        {
            if (codecs == null) throw new ArgumentNullException(nameof(codecs));
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (drivers == null) throw new ArgumentNullException(nameof(drivers));
            _helloCodec = codecs.Hello;
            _admissionCodec = codecs.Admission;
            _reconnectCodec = codecs.Reconnect;
            _bindings = host.Bindings;
            _promotions = host.Promotions;
            _hostAdmissions = host.Admissions;
            _hostSnapshotTransfer = host.SnapshotTransfer;
            _hostTransport = drivers.Host;
            _client = drivers.Client;
            _clientSnapshotTransfer = drivers.ClientSnapshotTransfer;
        }

        public SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return SessionControlIngressStatus.Rejected;
            if (SnapshotTransferCodec.HasMagic(canonicalBytes))
                return _clientSnapshotTransfer.TryReceiveSnapshot(
                    canonicalBytes, source);
            if (!HasMagic(canonicalBytes))
                return SessionControlIngressStatus.Not;
            if (_helloCodec.TryDecode(canonicalBytes, out ClientHello hello, out _))
                return HandleHello(hello, source);
            if (_admissionCodec.TryDecode(
                    canonicalBytes, out ClientAdmission admission, out _))
            {
                SessionControlIngressStatus admitted =
                    Map(_client.TryAcceptAdmission(admission, source));
                if (admitted != SessionControlIngressStatus.Applied)
                {
                    ProductionLog.LogWarning(
                        "[session-control] admission was not applied: " + admitted
                        + " from " + Describe(source));
                    return admitted;
                }
                // The transfer may already have reassembled while this admission
                // was still in flight.
                return _clientSnapshotTransfer.TryFlushPending();
            }
            if (_reconnectCodec.TryDecode(
                    canonicalBytes, out ClientReconnect reconnect, out _))
                return HandleReconnect(reconnect, source);
            ProductionLog.LogWarning(
                "[session-control] a framed message carried the session control"
                + " magic but matched no codec, from " + Describe(source));
            return SessionControlIngressStatus.Terminal;
        }

        private static string Describe(TrustedTransportIdentity source)
            => source == null
                ? "<no identity>"
                : "sender=" + source.AuthenticatedSenderId
                    + " senderIsHost=" + source.SenderIsHost
                    + " connectionGeneration=" + source.ConnectionGeneration
                    + " sessionEpoch=" + source.SessionEpoch;

        public bool TryStartHello(ClientHello hello)
            => _client.TryStartHello(hello);

        public bool TryStartReconnect(ClientReconnect reconnect)
            => _client.TryStartReconnect(reconnect);

        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
            => _client.Invalidate(connectionGeneration);

        public void TerminateClient() => _client.Terminate();

        private SessionControlIngressStatus HandleHello(
            ClientHello hello,
            TrustedTransportIdentity source)
        {
            if (source.SenderIsHost)
            {
                ProductionLog.LogWarning(
                    "[session-control] hello rejected: the sender is marked as the"
                    + " host, " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            if (!_bindings.TryResolveHostPeer(source, out TrustedTransportBinding peer)
                || peer == null)
            {
                ProductionLog.LogWarning(
                    "[session-control] hello rejected: no host peer binding resolves"
                    + " for " + Describe(source));
                return SessionControlIngressStatus.Rejected;
            }
            try
            {
                // Before admitting, not after: every piece of admission material
                // is derived from the served snapshot, so the re-cut has to have
                // landed by the time the material is minted.
                if (!_hostAdmissions.TryRefreshSnapshotForAdmission())
                {
                    ProductionLog.LogWarning(
                        "[session-control] hello rejected: the served world could"
                        + " not be re-cut onto the host's current state for "
                        + Describe(source));
                    return SessionControlIngressStatus.Rejected;
                }
                SessionControlIngressStatus published =
                    PublishAdmission(_hostAdmissions.AdmitHello(hello, peer), peer);
                ProductionLog.Log(
                    "[session-control] hello admitted: " + published
                    + " for " + Describe(source));
                return published;
            }
            catch (ArgumentException error)
            {
                ProductionLog.LogError(
                    "[session-control] hello admission threw for "
                    + Describe(source) + ": " + error);
                return SessionControlIngressStatus.Terminal;
            }
            catch (InvalidOperationException error)
            {
                ProductionLog.LogError(
                    "[session-control] hello admission threw for "
                    + Describe(source) + ": " + error);
                return SessionControlIngressStatus.Terminal;
            }
        }

        private SessionControlIngressStatus HandleReconnect(
            ClientReconnect reconnect,
            TrustedTransportIdentity source)
        {
            if (source.SenderIsHost
                || !_bindings.TryResolveHostPeer(source, out TrustedTransportBinding peer)
                || peer == null)
                return SessionControlIngressStatus.Rejected;
            try
            {
                return PublishAdmission(_hostAdmissions.AdmitReconnect(reconnect, peer), peer);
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

        private SessionControlIngressStatus PublishAdmission(
            HostAdmissionResult result,
            TrustedTransportBinding peer)
        {
            if (result == null)
                return SessionControlIngressStatus.Terminal;
            if (result.Disposition == SessionAdmissionDisposition.Rejected)
            {
                // The refusal reason only exists here. Dropping it leaves a
                // refused joiner with nothing to diagnose from either side.
                ProductionLog.LogWarning(
                    "[session-control] admission rejected for "
                    + Describe(peer.Source) + ": " + result.Detail);
                return SessionControlIngressStatus.Rejected;
            }
            if (result.Disposition != SessionAdmissionDisposition.Accepted
                || result.Admission == null
                || !string.Equals(
                    result.Admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal)
                || !result.Admission.LeaseBinding.Equals(
                    LeaseBinding.FromTrustedConnection(peer.Connection)))
                return SessionControlIngressStatus.Terminal;
            try
            {
                ImmutablePayload encoded = _admissionCodec.Encode(result.Admission);
                if (!_hostTransport.TrySendAdmission(peer, encoded)
                    || !_promotions.TryPromoteAcceptedHostPeer(
                        peer, result.Admission))
                {
                    return SessionControlIngressStatus.Terminal;
                }
                // A snapshot the host cannot hand over refuses that one joiner.
                // Terminating here would take the whole live session down with
                // it -- every other peer included -- for one peer's transfer.
                if (!_hostSnapshotTransfer.TrySendSnapshot(peer, result.Admission))
                {
                    ProductionLog.LogWarning(
                        "[session-control] admission refused: the world snapshot"
                        + " could not be handed to " + Describe(peer.Source) + ".");
                    return SessionControlIngressStatus.Rejected;
                }
                // Opens the Ready handoff so its commit token is already in
                // flight while the joiner loads. Nothing else opens it, and
                // without it the joiner covers its tail and then waits on a
                // ReadyCommitted the host was never asked to produce.
                //
                // A refusal here is reported and not fatal. HostReadyHandoffService
                // validates the proof against the host's own execution receipt,
                // and the two cannot currently agree: it requires the proof's
                // journal commitment to equal both the journal head and the
                // receipt's required commitment, while a completed tick leaves
                // the head on its TickCompletion and the receipt on its
                // TickStart. Until that is reconciled the joiner parks with its
                // tail covered instead of taking the host down with it.
                if (!_hostAdmissions.TryPrepareReady(result.Admission))
                    ProductionLog.LogWarning(
                        "[session-control] the Ready handoff could not be"
                        + " prepared for " + Describe(peer.Source)
                        + "; this joiner will not reach gameplay.");
                return SessionControlIngressStatus.Applied;
            }
            catch (ArgumentException)
            {
                return SessionControlIngressStatus.Terminal;
            }
        }

        private static bool HasMagic(ImmutablePayload canonicalBytes)
            => canonicalBytes.StartsWith(unchecked((uint)SessionControlMagic));

        private static SessionControlIngressStatus Map(
            ClientHandshakeDisposition disposition)
        {
            return disposition switch
            {
                ClientHandshakeDisposition.Applied =>
                    SessionControlIngressStatus.Applied,
                ClientHandshakeDisposition.Rejected =>
                    SessionControlIngressStatus.Rejected,
                _ => SessionControlIngressStatus.Terminal
            };
        }
    }
}
