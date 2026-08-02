using System;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed class NetworkP13SessionHandshakeTransportPort
        : IP13SessionHandshakeTransportPort
    {
        private readonly P13ClientHelloCodec _helloCodec;
        private readonly P13ClientReconnectCodec _reconnectCodec;
        private readonly IP13NativeCarrierDirectory _carriers;
        private readonly IP13NativeTransportSender _sender;

        public NetworkP13SessionHandshakeTransportPort(
            P13ClientHelloCodec helloCodec,
            P13ClientReconnectCodec reconnectCodec,
            IP13NativeCarrierDirectory carriers,
            IP13NativeTransportSender sender)
        {
            _helloCodec = helloCodec ?? throw new ArgumentNullException(nameof(helloCodec));
            _reconnectCodec = reconnectCodec
                ?? throw new ArgumentNullException(nameof(reconnectCodec));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySendHello(ImmutablePayload canonicalHelloBytes)
        {
            return canonicalHelloBytes != null
                && _helloCodec.TryDecode(canonicalHelloBytes, out _, out _)
                && TrySendToClientHost(canonicalHelloBytes);
        }

        public bool TrySendReconnect(ImmutablePayload canonicalReconnectBytes)
        {
            return canonicalReconnectBytes != null
                && _reconnectCodec.TryDecode(canonicalReconnectBytes, out _, out _)
                && TrySendToClientHost(canonicalReconnectBytes);
        }

        private bool TrySendToClientHost(ImmutablePayload canonicalBytes)
        {
            return _carriers.TryResolveClientHostCarrier(
                    out P13NativeTransportCarrier host)
                && P13WirePayload.TryCreate(
                    P13WirePayloadCategory.SessionControl,
                    canonicalBytes,
                    out P13WirePayload payload)
                && _sender.TrySend(host, payload);
        }
    }

    public sealed class NetworkP13HostSessionControlTransportPort
        : IP13HostSessionControlTransportPort
    {
        private readonly P13ClientAdmissionCodec _admissionCodec;
        private readonly IP13NativeCarrierDirectory _carriers;
        private readonly IP13NativeTransportSender _sender;

        public NetworkP13HostSessionControlTransportPort(
            P13ClientAdmissionCodec admissionCodec,
            IP13NativeCarrierDirectory carriers,
            IP13NativeTransportSender sender)
        {
            _admissionCodec = admissionCodec
                ?? throw new ArgumentNullException(nameof(admissionCodec));
            _carriers = carriers ?? throw new ArgumentNullException(nameof(carriers));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        public bool TrySendAdmission(
            P13TrustedTransportBinding peer,
            ImmutablePayload canonicalAdmissionBytes)
        {
            if (peer == null || canonicalAdmissionBytes == null
                || !_admissionCodec.TryDecode(
                    canonicalAdmissionBytes,
                    out P13ClientAdmission admission,
                    out _)
                || !string.Equals(
                    admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal)
                || !admission.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(peer.Connection))
                || !_carriers.TryResolveHostPeerCarrier(
                    peer.Source,
                    out P13NativeTransportCarrier carrier)
                || !P13WirePayload.TryCreate(
                    P13WirePayloadCategory.SessionControl,
                    canonicalAdmissionBytes,
                    out P13WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload);
        }
    }

    public sealed class NetworkAuthorityTransportPort : IAuthorityTransportPort
    {
        private readonly IP13AuthenticatedTransportDirectory _connections;
        private readonly IP13NativeCarrierDirectory _carriers;
        private readonly IP13NativeTransportSender _sender;

        public NetworkAuthorityTransportPort(
            IP13AuthenticatedTransportDirectory connections,
            IP13NativeCarrierDirectory carriers,
            IP13NativeTransportSender sender)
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
                    target, out P13AuthenticatedTransportConnection peer)
                || !P13AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(
                    _carriers, peer, out P13NativeTransportCarrier carrier)
                || !P13WirePayload.TryCreate(
                    P13WirePayloadCategory.Authority,
                    new ImmutablePayload(canonicalEnvelopeBytes),
                    out P13WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload);
        }
    }

    public sealed class NetworkClientProposalTransportPort : IClientProposalTransportPort
    {
        private readonly IP13AuthenticatedTransportDirectory _connections;
        private readonly IP13NativeCarrierDirectory _carriers;
        private readonly IP13NativeTransportSender _sender;

        public NetworkClientProposalTransportPort(
            IP13AuthenticatedTransportDirectory connections,
            IP13NativeCarrierDirectory carriers,
            IP13NativeTransportSender sender)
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
                    out P13AuthenticatedTransportConnection host)
                || !P13AuthenticatedCarrierResolver.TryResolveClientHostCarrier(
                    _carriers, host, out P13NativeTransportCarrier carrier)
                || !P13WirePayload.TryCreate(
                    P13WirePayloadCategory.ClientIntent,
                    canonicalEnvelopeBytes,
                    out P13WirePayload payload))
            {
                return false;
            }
            return _sender.TrySend(carrier, payload);
        }
    }

    internal static class P13AuthenticatedCarrierResolver
    {
        internal static bool TryResolveClientHostCarrier(
            IP13NativeCarrierDirectory carriers,
            P13AuthenticatedTransportConnection connection,
            out P13NativeTransportCarrier carrier)
        {
            carrier = null;
            return carriers != null
                && connection != null
                && connection.Identity.SenderIsHost
                && carriers.TryResolveClientHostCarrier(out carrier)
                && Matches(connection, carrier);
        }

        internal static bool TryResolveHostPeerCarrier(
            IP13NativeCarrierDirectory carriers,
            P13AuthenticatedTransportConnection connection,
            out P13NativeTransportCarrier carrier)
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
            P13AuthenticatedTransportConnection connection,
            P13NativeTransportCarrier carrier)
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
