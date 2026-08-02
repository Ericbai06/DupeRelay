using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum P13SessionControlIngressStatus
    {
        NotP13 = 1,
        Applied = 2,
        Rejected = 3,
        Terminal = 4
    }

    public interface IP13SessionControlIngress
    {
        P13SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source);

        bool TryStartHello(P13ClientHello hello);
        bool TryStartReconnect(P13ClientReconnect reconnect);
        bool InvalidateClient(ConnectionGeneration connectionGeneration);
        void TerminateClient();
    }

    public sealed class P13SessionControlCodecs
    {
        internal P13ClientHelloCodec Hello { get; }
        internal P13ClientAdmissionCodec Admission { get; }
        internal P13ClientReconnectCodec Reconnect { get; }

        public P13SessionControlCodecs(
            P13ClientHelloCodec hello,
            P13ClientAdmissionCodec admission,
            P13ClientReconnectCodec reconnect)
        {
            Hello = hello ?? throw new ArgumentNullException(nameof(hello));
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Reconnect = reconnect ?? throw new ArgumentNullException(nameof(reconnect));
        }
    }

    public sealed class P13HostControlIngressPorts
    {
        internal IP13TrustedTransportBindingResolver Bindings { get; }
        internal IP13AdmissionConnectionPromotion Promotions { get; }
        internal IP13HostSessionAdmissionPort Admissions { get; }

        public P13HostControlIngressPorts(
            IP13TrustedTransportBindingResolver bindings,
            IP13AdmissionConnectionPromotion promotions,
            IP13HostSessionAdmissionPort admissions)
        {
            Bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            Promotions = promotions
                ?? throw new ArgumentNullException(nameof(promotions));
            Admissions = admissions
                ?? throw new ArgumentNullException(nameof(admissions));
        }
    }

    public sealed class P13ControlTransportDrivers
    {
        internal IP13HostSessionControlTransportPort Host { get; }
        internal P13ClientHandshakeDriver Client { get; }

        public P13ControlTransportDrivers(
            IP13HostSessionControlTransportPort host,
            P13ClientHandshakeDriver client)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Client = client ?? throw new ArgumentNullException(nameof(client));
        }
    }

    public sealed class P13SessionControlIngress : IP13SessionControlIngress
    {
        private const int P13SessionControlMagic = 0x53503331;
        private readonly P13ClientHelloCodec _helloCodec;
        private readonly P13ClientAdmissionCodec _admissionCodec;
        private readonly P13ClientReconnectCodec _reconnectCodec;
        private readonly IP13TrustedTransportBindingResolver _bindings;
        private readonly IP13AdmissionConnectionPromotion _promotions;
        private readonly IP13HostSessionAdmissionPort _hostAdmissions;
        private readonly IP13HostSessionControlTransportPort _hostTransport;
        private readonly P13ClientHandshakeDriver _client;

        public P13SessionControlIngress(
            P13SessionControlCodecs codecs,
            P13HostControlIngressPorts host,
            P13ControlTransportDrivers drivers)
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
            _hostTransport = drivers.Host;
            _client = drivers.Client;
        }

        public P13SessionControlIngressStatus TryReceive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
        {
            if (canonicalBytes == null || source == null)
                return P13SessionControlIngressStatus.Rejected;
            if (!HasP13Magic(canonicalBytes))
                return P13SessionControlIngressStatus.NotP13;
            if (_helloCodec.TryDecode(canonicalBytes, out P13ClientHello hello, out _))
                return HandleHello(hello, source);
            if (_admissionCodec.TryDecode(
                    canonicalBytes, out P13ClientAdmission admission, out _))
                return Map(_client.TryAcceptAdmission(admission, source));
            if (_reconnectCodec.TryDecode(
                    canonicalBytes, out P13ClientReconnect reconnect, out _))
                return HandleReconnect(reconnect, source);
            return P13SessionControlIngressStatus.Terminal;
        }

        public bool TryStartHello(P13ClientHello hello)
            => _client.TryStartHello(hello);

        public bool TryStartReconnect(P13ClientReconnect reconnect)
            => _client.TryStartReconnect(reconnect);

        public bool InvalidateClient(ConnectionGeneration connectionGeneration)
            => _client.Invalidate(connectionGeneration);

        public void TerminateClient() => _client.Terminate();

        private P13SessionControlIngressStatus HandleHello(
            P13ClientHello hello,
            TrustedTransportIdentity source)
        {
            if (source.SenderIsHost
                || !_bindings.TryResolveHostPeer(source, out P13TrustedTransportBinding peer)
                || peer == null)
                return P13SessionControlIngressStatus.Rejected;
            try
            {
                return PublishAdmission(_hostAdmissions.AdmitHello(hello, peer), peer);
            }
            catch (ArgumentException)
            {
                return P13SessionControlIngressStatus.Terminal;
            }
            catch (InvalidOperationException)
            {
                return P13SessionControlIngressStatus.Terminal;
            }
        }

        private P13SessionControlIngressStatus HandleReconnect(
            P13ClientReconnect reconnect,
            TrustedTransportIdentity source)
        {
            if (source.SenderIsHost
                || !_bindings.TryResolveHostPeer(source, out P13TrustedTransportBinding peer)
                || peer == null)
                return P13SessionControlIngressStatus.Rejected;
            try
            {
                return PublishAdmission(_hostAdmissions.AdmitReconnect(reconnect, peer), peer);
            }
            catch (ArgumentException)
            {
                return P13SessionControlIngressStatus.Terminal;
            }
            catch (InvalidOperationException)
            {
                return P13SessionControlIngressStatus.Terminal;
            }
        }

        private P13SessionControlIngressStatus PublishAdmission(
            P13HostAdmissionResult result,
            P13TrustedTransportBinding peer)
        {
            if (result == null)
                return P13SessionControlIngressStatus.Terminal;
            if (result.Disposition == P13SessionAdmissionDisposition.Rejected)
                return P13SessionControlIngressStatus.Rejected;
            if (result.Disposition != P13SessionAdmissionDisposition.Accepted
                || result.Admission == null
                || !string.Equals(
                    result.Admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal)
                || !result.Admission.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(peer.Connection)))
                return P13SessionControlIngressStatus.Terminal;
            try
            {
                ImmutablePayload encoded = _admissionCodec.Encode(result.Admission);
                if (!_hostTransport.TrySendAdmission(peer, encoded)
                    || !_promotions.TryPromoteAcceptedHostPeer(
                        peer, result.Admission))
                {
                    return P13SessionControlIngressStatus.Terminal;
                }
                return P13SessionControlIngressStatus.Applied;
            }
            catch (ArgumentException)
            {
                return P13SessionControlIngressStatus.Terminal;
            }
        }

        private static bool HasP13Magic(ImmutablePayload canonicalBytes)
        {
            if (canonicalBytes.Length < sizeof(int))
                return false;
            byte[] bytes = canonicalBytes.ToArray();
            return BitConverter.ToInt32(bytes, 0) == P13SessionControlMagic;
        }

        private static P13SessionControlIngressStatus Map(
            P13ClientHandshakeDisposition disposition)
        {
            return disposition switch
            {
                P13ClientHandshakeDisposition.Applied =>
                    P13SessionControlIngressStatus.Applied,
                P13ClientHandshakeDisposition.Rejected =>
                    P13SessionControlIngressStatus.Rejected,
                _ => P13SessionControlIngressStatus.Terminal
            };
        }
    }
}
