using System;
using System.Collections.Generic;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public sealed class NetworkSessionTransportDirectory
        : INativeCarrierRegistry,
          IAuthenticatedTransportDirectory,
          IAdmissionConnectionPromotion,
          IAuthenticatedHostPeerPublisher
    {
        private readonly object _gate = new object();
        private readonly Dictionary<ulong, NativeTransportCarrier> _peerCarriers
            = new Dictionary<ulong, NativeTransportCarrier>();
        private readonly Dictionary<ulong, AuthenticatedTransportConnection> _peers
            = new Dictionary<ulong, AuthenticatedTransportConnection>();
        private NativeTransportCarrier _clientHostCarrier;
        private AuthenticatedTransportConnection _clientHost;
        private INativeTransportSender _publisher;
        private IHostPeerDepartureObserver _departures;

        internal void BindPublisher(INativeTransportSender publisher)
        {
            if (publisher == null) throw new ArgumentNullException(nameof(publisher));
            lock (_gate)
            {
                if (_publisher != null)
                    throw new InvalidOperationException(
                        "authenticated host peer publisher is already bound.");
                _publisher = publisher;
            }
        }

        /// <summary>
        /// Binds the host side that retires a peer once its carrier is gone.
        /// </summary>
        /// <remarks>
        /// Optional, and deliberately so: a client process registers no host
        /// peers, and a host that is still booting drops carriers before there
        /// is any authority to tell.
        /// </remarks>
        internal void BindPeerDepartures(IHostPeerDepartureObserver departures)
        {
            if (departures == null) throw new ArgumentNullException(nameof(departures));
            lock (_gate)
            {
                if (_departures != null)
                    throw new InvalidOperationException(
                        "host peer departure observer is already bound.");
                _departures = departures;
            }
        }

        public AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            AuthenticatedTransportConnection expectedConnection,
            WirePayload payload,
            out AuthenticatedTransportConnection observedConnection)
        {
            lock (_gate)
            {
                observedConnection = null;
                if (!TryResolveMatchingHostPeer(
                        peer,
                        binding,
                        out AuthenticatedTransportConnection current)
                    || !ReferenceEquals(current, expectedConnection))
                    return AuthenticatedHostPeerPublicationResult.BindingStale;
                observedConnection = current;
                if (!TryGetMatchingPeerCarrier(
                        current,
                        out NativeTransportCarrier carrier))
                    return AuthenticatedHostPeerPublicationResult.BindingStale;
                if (_publisher == null || payload == null)
                    return AuthenticatedHostPeerPublicationResult.SendRejected;
                try
                {
                    NativeTransportSendResult result = _publisher.TrySend(carrier, payload);
                    return result == NativeTransportSendResult.Published
                        ? AuthenticatedHostPeerPublicationResult.Published
                        : result == NativeTransportSendResult.CarrierClosed
                            ? AuthenticatedHostPeerPublicationResult.CarrierClosed
                            : AuthenticatedHostPeerPublicationResult.SendRejected;
                }
                catch
                {
                    return AuthenticatedHostPeerPublicationResult.SendRejected;
                }
            }
        }

        public bool TryRegisterCarrier(NativeTransportCarrier carrier)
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
            IHostPeerDepartureObserver departures;
            bool removedHostPeer;
            bool removedClientHost = false;
            lock (_gate)
            {
                if (identity.SenderIsHost)
                {
                    removedClientHost = RemoveClientHostCarrier(identity);
                    removedHostPeer = false;
                }
                else removedHostPeer = RemoveHostPeerCarrier(identity);
                departures = _departures;
            }
            if (removedClientHost) PhysicalGridCorrectionRuntime.Active?.CarrierRetired(this, identity);
            // Outside the registry lock. Retiring a peer takes the host
            // authority gate, and that gate's own publish path comes back in
            // here to resolve carriers -- announcing under both would order the
            // two locks one way here and the other way there.
            if (removedHostPeer && departures != null)
            {
                // The same spelling admission minted the lease under: the
                // binding carries this id as its invariant-culture string.
                departures.PeerDeparted(new LogicalPeerId(
                    identity.AuthenticatedSenderId.ToString(
                        CultureInfo.InvariantCulture)));
            }
            return removedHostPeer || removedClientHost;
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
            PhysicalGridCorrectionRuntime.Active?.DirectoryRetired(this);
        }

        public bool TryResolveClientHostCarrier(
            out NativeTransportCarrier carrier)
        {
            lock (_gate)
            {
                carrier = _clientHostCarrier;
                return carrier != null;
            }
        }

        public bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out NativeTransportCarrier carrier)
        {
            carrier = null;
            if (source == null || source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!_peerCarriers.TryGetValue(
                        source.AuthenticatedSenderId,
                        out NativeTransportCarrier current)
                    || !Matches(source, current.Identity))
                {
                    return false;
                }
                carrier = current;
                return true;
            }
        }

        public bool TryPromoteAcceptedClientHost(
            TrustedTransportBinding host,
            ClientAdmission admission)
        {
            if (host == null || admission == null || !host.Source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!Matches(host.Source, _clientHostCarrier?.Identity)
                    || !host.Connection.Equals(CreateBinding(host.Source))
                    || !admission.LeaseBinding.Equals(host.LeaseBinding))
                {
                    return false;
                }
                return BindClientHost(new AuthenticatedTransportConnection(
                    host.Source,
                    host.Connection,
                    host.LeaseBinding,
                    _clientHostCarrier.Connection));
            }
        }

        public bool TryPromoteAcceptedHostPeer(
            TrustedTransportBinding peer,
            ClientAdmission admission)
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
                if (!TryGetMatchingPeerCarrier(peer, out NativeTransportCarrier carrier)
                    || !admission.LeaseBinding.Equals(peer.LeaseBinding))
                {
                    return false;
                }
                return BindHostPeer(new AuthenticatedTransportConnection(
                    peer.Source,
                    peer.Connection,
                    peer.LeaseBinding,
                    carrier.Connection));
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
                        out AuthenticatedTransportConnection peer)
                    || !Matches(identity, peer.Identity))
                {
                    return false;
                }
                _peers.Remove(identity.AuthenticatedSenderId);
                return true;
            }
        }

        internal IReadOnlyList<AuthenticatedTransportConnection> ReadPresencePeers()
        {
            lock (_gate) return new List<AuthenticatedTransportConnection>(_peers.Values);
        }

        public bool TryResolveClientHost(
            out AuthenticatedTransportConnection host)
        {
            lock (_gate)
            {
                host = _clientHost;
                return host != null;
            }
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out AuthenticatedTransportConnection peer)
        {
            peer = null;
            if (source == null || source.SenderIsHost)
                return false;
            lock (_gate)
            {
                if (!_peers.TryGetValue(
                        source.AuthenticatedSenderId,
                        out AuthenticatedTransportConnection current)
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
            out AuthenticatedTransportConnection connection)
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
            out AuthenticatedTransportConnection connection)
        {
            connection = null;
            if (target == null) return false;
            lock (_gate)
            {
                if (!_peers.TryGetValue(
                        target.PeerId,
                        out AuthenticatedTransportConnection current)
                    || current.Binding.ConnectionGeneration.Value
                        != target.ConnectionGeneration)
                {
                    return false;
                }
                connection = current;
                return true;
            }
        }

        private bool RegisterClientHostCarrier(NativeTransportCarrier candidate)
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

        private bool RegisterHostPeerCarrier(NativeTransportCarrier candidate)
        {
            _peerCarriers.TryGetValue(
                candidate.Identity.AuthenticatedSenderId,
                out NativeTransportCarrier current);
            if (!CanReplaceCarrier(candidate, current))
                return false;
            if (_peers.TryGetValue(
                    candidate.Identity.AuthenticatedSenderId,
                    out AuthenticatedTransportConnection authenticated)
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
                    out NativeTransportCarrier carrier)
                || !Matches(identity, carrier.Identity))
            {
                return false;
            }
            _peerCarriers.Remove(identity.AuthenticatedSenderId);
            if (_peers.TryGetValue(
                    identity.AuthenticatedSenderId,
                    out AuthenticatedTransportConnection authenticated)
                && Matches(identity, authenticated.Identity))
            {
                _peers.Remove(identity.AuthenticatedSenderId);
            }
            return true;
        }

        private bool TryGetMatchingPeerCarrier(
            TrustedTransportBinding peer,
            out NativeTransportCarrier carrier)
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
            out AuthenticatedTransportConnection current)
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
            AuthenticatedTransportConnection current,
            out NativeTransportCarrier carrier)
        {
            carrier = null;
            return current != null
                && _peerCarriers.TryGetValue(
                    current.Identity.AuthenticatedSenderId,
                    out carrier)
                && Matches(current.Identity, carrier.Identity)
                && ReferenceEquals(current.Connection, carrier.Connection);
        }

        private bool BindClientHost(AuthenticatedTransportConnection candidate)
        {
            if (!CanReplaceAuthenticated(candidate, _clientHost))
                return false;
            _clientHost = candidate;
            return true;
        }

        private bool BindHostPeer(AuthenticatedTransportConnection candidate)
        {
            _peers.TryGetValue(
                candidate.Identity.AuthenticatedSenderId,
                out AuthenticatedTransportConnection current);
            if (!CanReplaceAuthenticated(candidate, current))
                return false;
            _peers[candidate.Identity.AuthenticatedSenderId] = candidate;
            return true;
        }

        private static bool CanReplaceCarrier(
            NativeTransportCarrier candidate,
            NativeTransportCarrier current)
        {
            if (current == null) return true;
            int generation = candidate.Identity.ConnectionGeneration.CompareTo(
                current.Identity.ConnectionGeneration);
            return generation > 0 || (generation == 0
                && ReferenceEquals(candidate.Connection, current.Connection)
                && Matches(candidate.Identity, current.Identity));
        }

        private static bool CanReplaceAuthenticated(
            AuthenticatedTransportConnection candidate,
            AuthenticatedTransportConnection current)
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

    public sealed class NetworkTrustedTransportBindingResolver
        : ONI_Together.Multiplayer.Integration.Transport
            .ITrustedTransportBindingResolver,
          ONI_Together.Multiplayer.Host.Joining
            .ITrustedTransportBindingResolver
    {
        private readonly INativeCarrierDirectory _carriers;

        public NetworkTrustedTransportBindingResolver(
            INativeCarrierDirectory carriers)
        {
            _carriers = carriers
                ?? throw new ArgumentNullException(nameof(carriers));
        }

        public bool TryResolveClientHost(
            TrustedTransportIdentity source,
            out TrustedTransportBinding binding)
        {
            binding = null;
            if (source == null || !source.SenderIsHost
                || !_carriers.TryResolveClientHostCarrier(
                    out NativeTransportCarrier carrier)
                || !Matches(source, carrier.Identity))
            {
                return false;
            }
            binding = new TrustedTransportBinding(
                source, NetworkSessionTransportDirectory.CreateBinding(source));
            return true;
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out TrustedTransportBinding binding)
        {
            binding = null;
            if (!_carriers.TryResolveHostPeerCarrier(
                    source, out NativeTransportCarrier carrier)
                || !Matches(source, carrier.Identity))
            {
                return false;
            }
            binding = new TrustedTransportBinding(
                source, NetworkSessionTransportDirectory.CreateBinding(source));
            return true;
        }

        bool ONI_Together.Multiplayer.Host.Joining
            .ITrustedTransportBindingResolver.TryResolve(
                TrustedTransportIdentity transport,
                out ConnectionBinding binding)
        {
            binding = null;
            return TryResolveHostPeer(transport, out TrustedTransportBinding trusted)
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
