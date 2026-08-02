using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class NetworkP13SessionTransportDirectory
        : IP13NativeCarrierRegistry,
          IP13AuthenticatedTransportDirectory,
          IP13AdmissionConnectionPromotion,
          IP13AuthenticatedHostPeerPublisher
    {
        private readonly object _gate = new object();
        private readonly Dictionary<ulong, P13NativeTransportCarrier> _peerCarriers
            = new Dictionary<ulong, P13NativeTransportCarrier>();
        private readonly Dictionary<ulong, P13AuthenticatedTransportConnection> _peers
            = new Dictionary<ulong, P13AuthenticatedTransportConnection>();
        private P13NativeTransportCarrier _clientHostCarrier;
        private P13AuthenticatedTransportConnection _clientHost;
        private IP13NativeTransportSender _publisher;

        internal void BindPublisher(IP13NativeTransportSender publisher)
        {
            if (publisher == null) throw new ArgumentNullException(nameof(publisher));
            lock (_gate)
            {
                if (_publisher != null)
                    throw new InvalidOperationException(
                        "P13 authenticated host peer publisher is already bound.");
                _publisher = publisher;
            }
        }

        public P13AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            P13AuthenticatedTransportConnection expectedConnection,
            P13WirePayload payload,
            out P13AuthenticatedTransportConnection observedConnection)
        {
            lock (_gate)
            {
                observedConnection = null;
                if (!TryResolveMatchingHostPeer(
                        peer,
                        binding,
                        out P13AuthenticatedTransportConnection current)
                    || !ReferenceEquals(current, expectedConnection))
                    return P13AuthenticatedHostPeerPublicationResult.BindingStale;
                observedConnection = current;
                if (!TryGetMatchingPeerCarrier(
                        current,
                        out P13NativeTransportCarrier carrier))
                    return P13AuthenticatedHostPeerPublicationResult.BindingStale;
                if (_publisher == null || payload == null)
                    return P13AuthenticatedHostPeerPublicationResult.SendRejected;
                try
                {
                    return _publisher.TrySend(carrier, payload)
                        ? P13AuthenticatedHostPeerPublicationResult.Published
                        : P13AuthenticatedHostPeerPublicationResult.SendRejected;
                }
                catch
                {
                    return P13AuthenticatedHostPeerPublicationResult.SendRejected;
                }
            }
        }

        public bool TryRegisterCarrier(P13NativeTransportCarrier carrier)
        {
            if (carrier == null) return false;
            lock (_gate)
            {
                if (carrier.Identity.SenderIsHost)
                    return RegisterClientHostCarrier(carrier);
                return RegisterHostPeerCarrier(carrier);
            }
        }

        public bool TryRemoveCarrier(TrustedTransportIdentity identity)
        {
            if (identity == null) return false;
            lock (_gate)
            {
                if (identity.SenderIsHost)
                    return RemoveClientHostCarrier(identity);
                return RemoveHostPeerCarrier(identity);
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _peerCarriers.Clear();
                _peers.Clear();
                _clientHostCarrier = null;
                _clientHost = null;
            }
        }

        public bool TryResolveClientHostCarrier(
            out P13NativeTransportCarrier carrier)
        {
            lock (_gate)
            {
                carrier = _clientHostCarrier;
                return carrier != null;
            }
        }

        public bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out P13NativeTransportCarrier carrier)
        {
            carrier = null;
            if (source == null || source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!_peerCarriers.TryGetValue(
                        source.AuthenticatedSenderId,
                        out P13NativeTransportCarrier current)
                    || !Matches(source, current.Identity))
                {
                    return false;
                }
                carrier = current;
                return true;
            }
        }

        public bool TryPromoteAcceptedClientHost(
            P13TrustedTransportBinding host,
            P13ClientAdmission admission)
        {
            if (host == null || admission == null || !host.Source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!Matches(host.Source, _clientHostCarrier?.Identity)
                    || !ReferenceEquals(host.Connection, _clientHostCarrier.Connection)
                    || !admission.LeaseBinding.Equals(
                        P13LeaseBinding.FromTrustedConnection(host.Connection)))
                {
                    return false;
                }
                return BindClientHost(new P13AuthenticatedTransportConnection(
                    host.Source, host.Connection, _clientHostCarrier.Connection));
            }
        }

        public bool TryPromoteAcceptedHostPeer(
            P13TrustedTransportBinding peer,
            P13ClientAdmission admission)
        {
            if (peer == null || admission == null || peer.Source.SenderIsHost
                || !string.Equals(
                    admission.Peer.Value,
                    peer.Source.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                return false;
            }
            lock (_gate)
            {
                if (!TryGetMatchingPeerCarrier(peer, out P13NativeTransportCarrier carrier)
                    || !admission.LeaseBinding.Equals(
                        P13LeaseBinding.FromTrustedConnection(peer.Connection)))
                {
                    return false;
                }
                return BindHostPeer(new P13AuthenticatedTransportConnection(
                    peer.Source, peer.Connection, carrier.Connection));
            }
        }

        public bool InvalidateAccepted(TrustedTransportIdentity identity)
        {
            if (identity == null) return false;
            lock (_gate)
            {
                if (identity.SenderIsHost)
                {
                    if (!Matches(identity, _clientHost?.Identity)) return false;
                    _clientHost = null;
                    return true;
                }
                if (!_peers.TryGetValue(
                        identity.AuthenticatedSenderId,
                        out P13AuthenticatedTransportConnection peer)
                    || !Matches(identity, peer.Identity))
                {
                    return false;
                }
                _peers.Remove(identity.AuthenticatedSenderId);
                return true;
            }
        }

        public bool TryResolveClientHost(
            out P13AuthenticatedTransportConnection host)
        {
            lock (_gate)
            {
                host = _clientHost;
                return host != null;
            }
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out P13AuthenticatedTransportConnection peer)
        {
            peer = null;
            if (source == null || source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!_peers.TryGetValue(
                        source.AuthenticatedSenderId,
                        out P13AuthenticatedTransportConnection current)
                    || !Matches(source, current.Identity))
                {
                    return false;
                }
                peer = current;
                return true;
            }
        }

        public bool TryResolveHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            out P13AuthenticatedTransportConnection connection)
        {
            connection = null;
            if (!TryParsePeer(peer, out ulong peerId) || binding == null)
                return false;
            lock (_gate)
            {
                if (!TryResolveMatchingHostPeer(peer, binding, out connection))
                {
                    return false;
                }
                return true;
            }
        }

        public bool TryResolveHostPeer(
            AuthorityPeerTarget target,
            out P13AuthenticatedTransportConnection connection)
        {
            connection = null;
            if (target == null) return false;
            lock (_gate)
            {
                if (!_peers.TryGetValue(
                        target.PeerId,
                        out P13AuthenticatedTransportConnection current)
                    || current.Binding.ConnectionGeneration.Value
                        != target.ConnectionGeneration)
                {
                    return false;
                }
                connection = current;
                return true;
            }
        }

        private bool RegisterClientHostCarrier(P13NativeTransportCarrier candidate)
        {
            if (!CanReplaceCarrier(candidate, _clientHostCarrier))
                return false;
            if (_clientHost != null
                && _clientHost.Identity.ConnectionGeneration
                    <= candidate.Identity.ConnectionGeneration)
            {
                _clientHost = null;
            }
            _clientHostCarrier = candidate;
            return true;
        }

        private bool RegisterHostPeerCarrier(P13NativeTransportCarrier candidate)
        {
            _peerCarriers.TryGetValue(
                candidate.Identity.AuthenticatedSenderId,
                out P13NativeTransportCarrier current);
            if (!CanReplaceCarrier(candidate, current))
                return false;
            if (_peers.TryGetValue(
                    candidate.Identity.AuthenticatedSenderId,
                    out P13AuthenticatedTransportConnection authenticated)
                && authenticated.Identity.ConnectionGeneration
                    <= candidate.Identity.ConnectionGeneration)
            {
                _peers.Remove(candidate.Identity.AuthenticatedSenderId);
            }
            _peerCarriers[candidate.Identity.AuthenticatedSenderId] = candidate;
            return true;
        }

        private bool RemoveClientHostCarrier(TrustedTransportIdentity identity)
        {
            if (!Matches(identity, _clientHostCarrier?.Identity))
                return false;
            _clientHostCarrier = null;
            if (Matches(identity, _clientHost?.Identity))
                _clientHost = null;
            return true;
        }

        private bool RemoveHostPeerCarrier(TrustedTransportIdentity identity)
        {
            if (!_peerCarriers.TryGetValue(
                    identity.AuthenticatedSenderId,
                    out P13NativeTransportCarrier carrier)
                || !Matches(identity, carrier.Identity))
            {
                return false;
            }
            _peerCarriers.Remove(identity.AuthenticatedSenderId);
            if (_peers.TryGetValue(
                    identity.AuthenticatedSenderId,
                    out P13AuthenticatedTransportConnection authenticated)
                && Matches(identity, authenticated.Identity))
            {
                _peers.Remove(identity.AuthenticatedSenderId);
            }
            return true;
        }

        private bool TryGetMatchingPeerCarrier(
            P13TrustedTransportBinding peer,
            out P13NativeTransportCarrier carrier)
        {
            carrier = null;
            return _peerCarriers.TryGetValue(
                peer.Source.AuthenticatedSenderId,
                out carrier)
                && Matches(peer.Source, carrier.Identity)
                && peer.Connection.Equals(CreateBinding(peer.Source));
        }

        private bool TryResolveMatchingHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            out P13AuthenticatedTransportConnection current)
        {
            current = null;
            return TryParsePeer(peer, out ulong peerId)
                && binding != null
                && _peers.TryGetValue(
                    peerId,
                    out current)
                && current.Binding.Equals(binding)
                && string.Equals(
                    binding.AuthenticatedSenderId,
                    peer.Value,
                    StringComparison.Ordinal);
        }

        private bool TryGetMatchingPeerCarrier(
            P13AuthenticatedTransportConnection current,
            out P13NativeTransportCarrier carrier)
        {
            carrier = null;
            return current != null
                && _peerCarriers.TryGetValue(
                    current.Identity.AuthenticatedSenderId,
                    out carrier)
                && Matches(current.Identity, carrier.Identity)
                && ReferenceEquals(current.Connection, carrier.Connection);
        }

        private bool BindClientHost(P13AuthenticatedTransportConnection candidate)
        {
            if (!CanReplaceAuthenticated(candidate, _clientHost))
                return false;
            _clientHost = candidate;
            return true;
        }

        private bool BindHostPeer(P13AuthenticatedTransportConnection candidate)
        {
            _peers.TryGetValue(
                candidate.Identity.AuthenticatedSenderId,
                out P13AuthenticatedTransportConnection current);
            if (!CanReplaceAuthenticated(candidate, current))
                return false;
            _peers[candidate.Identity.AuthenticatedSenderId] = candidate;
            return true;
        }

        private static bool CanReplaceCarrier(
            P13NativeTransportCarrier candidate,
            P13NativeTransportCarrier current)
        {
            if (current == null) return true;
            int generation = candidate.Identity.ConnectionGeneration.CompareTo(
                current.Identity.ConnectionGeneration);
            return generation > 0 || (generation == 0
                && ReferenceEquals(candidate.Connection, current.Connection)
                && Matches(candidate.Identity, current.Identity));
        }

        private static bool CanReplaceAuthenticated(
            P13AuthenticatedTransportConnection candidate,
            P13AuthenticatedTransportConnection current)
        {
            if (current == null) return true;
            int generation = candidate.Identity.ConnectionGeneration.CompareTo(
                current.Identity.ConnectionGeneration);
            return generation > 0 || (generation == 0
                && ReferenceEquals(candidate.Connection, current.Connection)
                && Matches(candidate.Identity, current.Identity));
        }

        private static bool TryParsePeer(LogicalPeerId peer, out ulong peerId)
        {
            peerId = 0;
            return peer != null && ulong.TryParse(
                peer.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out peerId);
        }

        internal static ConnectionBinding CreateBinding(
            TrustedTransportIdentity source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            string id = source.AuthenticatedSenderId.ToString(
                CultureInfo.InvariantCulture);
            return new ConnectionBinding(
                "transport:" + id,
                "generation:" + source.ConnectionGeneration.ToString(
                    CultureInfo.InvariantCulture),
                new ConnectionGeneration(source.ConnectionGeneration),
                id);
        }

        private static bool Matches(
            TrustedTransportIdentity left,
            TrustedTransportIdentity right)
        {
            return left != null
                && right != null
                && left.AuthenticatedSenderId == right.AuthenticatedSenderId
                && left.SenderIsHost == right.SenderIsHost
                && left.ConnectionGeneration == right.ConnectionGeneration
                && left.SessionEpoch == right.SessionEpoch;
        }
    }

    public sealed class NetworkP13TrustedTransportBindingResolver
        : ONI_Together.Multiplayer.Integration.Transport
            .IP13TrustedTransportBindingResolver,
          ONI_Together.Multiplayer.Host.Joining
            .IP13TrustedTransportBindingResolver
    {
        private readonly IP13NativeCarrierDirectory _carriers;

        public NetworkP13TrustedTransportBindingResolver(
            IP13NativeCarrierDirectory carriers)
        {
            _carriers = carriers
                ?? throw new ArgumentNullException(nameof(carriers));
        }

        public bool TryResolveClientHost(
            TrustedTransportIdentity source,
            out P13TrustedTransportBinding binding)
        {
            binding = null;
            if (source == null || !source.SenderIsHost
                || !_carriers.TryResolveClientHostCarrier(
                    out P13NativeTransportCarrier carrier)
                || !Matches(source, carrier.Identity))
            {
                return false;
            }
            binding = new P13TrustedTransportBinding(
                source, NetworkP13SessionTransportDirectory.CreateBinding(source));
            return true;
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out P13TrustedTransportBinding binding)
        {
            binding = null;
            if (!_carriers.TryResolveHostPeerCarrier(
                    source, out P13NativeTransportCarrier carrier)
                || !Matches(source, carrier.Identity))
            {
                return false;
            }
            binding = new P13TrustedTransportBinding(
                source, NetworkP13SessionTransportDirectory.CreateBinding(source));
            return true;
        }

        bool ONI_Together.Multiplayer.Host.Joining
            .IP13TrustedTransportBindingResolver.TryResolve(
                TrustedTransportIdentity transport,
                out ConnectionBinding binding)
        {
            binding = null;
            return TryResolveHostPeer(transport, out P13TrustedTransportBinding trusted)
                && (binding = trusted.Connection) != null;
        }

        private static bool Matches(
            TrustedTransportIdentity left,
            TrustedTransportIdentity right)
        {
            return left != null
                && right != null
                && left.AuthenticatedSenderId == right.AuthenticatedSenderId
                && left.SenderIsHost == right.SenderIsHost
                && left.ConnectionGeneration == right.ConnectionGeneration
                && left.SessionEpoch == right.SessionEpoch;
        }
    }
}
