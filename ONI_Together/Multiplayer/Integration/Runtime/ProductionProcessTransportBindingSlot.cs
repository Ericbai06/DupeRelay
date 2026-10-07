using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionProcessTransportBindingSlot :
        IAuthenticatedTransportDirectory,
        INativeCarrierDirectory,
        INativeTransportSender,
        IAuthenticatedHostPeerPublisher
    {
        private readonly object _gate = new object();
        private ProductionSessionControl _active;

        internal void Bind(ProductionSessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "A process transport generation is already bound.");
                // No high-water mark across sessions: the canonical generation
                // is the host session's counter, and this process can talk to a
                // different host next time, whose counter starts again at one.
                // The check above -- one bound control at a time -- is the whole
                // exclusivity rule, and unlike a high-water mark it is released
                // when the session it belongs to ends.
                _active = control;
            }
        }

        internal void ClearExact(
            CanonicalEpochGeneration generation,
            ProductionSessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (!ReferenceEquals(_active, control)
                    || _active.CanonicalGeneration != generation)
                {
                    throw new InvalidOperationException(
                        "Only the exact active transport generation may clear.");
                }
                _active = null;
            }
        }

        public bool TryResolveClientHost(
            out AuthenticatedTransportConnection host)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                host = null;
                return false;
            }
            return active.Connections.TryResolveClientHost(out host);
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out AuthenticatedTransportConnection peer)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                peer = null;
                return false;
            }
            return active.Connections.TryResolveHostPeer(source, out peer);
        }

        public bool TryResolveHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            out AuthenticatedTransportConnection connection)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                connection = null;
                return false;
            }
            return active.Connections.TryResolveHostPeer(
                peer, binding, out connection);
        }

        public bool TryResolveHostPeer(
            AuthorityPeerTarget target,
            out AuthenticatedTransportConnection connection)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                connection = null;
                return false;
            }
            return active.Connections.TryResolveHostPeer(target, out connection);
        }

        public bool TryResolveClientHostCarrier(
            out NativeTransportCarrier carrier)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                carrier = null;
                return false;
            }
            return active.Connections.TryResolveClientHostCarrier(out carrier);
        }

        public bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out NativeTransportCarrier carrier)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                carrier = null;
                return false;
            }
            return active.Connections.TryResolveHostPeerCarrier(source, out carrier);
        }

        public AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            AuthenticatedTransportConnection expectedConnection,
            WirePayload payload,
            out AuthenticatedTransportConnection observedConnection)
        {
            ProductionSessionControl active = Capture();
            if (active == null)
            {
                observedConnection = null;
                return AuthenticatedHostPeerPublicationResult.BindingStale;
            }
            return active.Connections.TryPublishHostPeer(
                peer,
                binding,
                expectedConnection,
                payload,
                out observedConnection);
        }

        public NativeTransportSendResult TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            ProductionSessionControl active = Capture();
            return active == null ? NativeTransportSendResult.Rejected
                : ((INativeTransportSender)active.TransportLifecycle).TrySend(carrier, payload);
        }

        internal NetworkSessionTransportDirectory PresenceDirectory => Capture()?.Connections;

        private ProductionSessionControl Capture()
        {
            lock (_gate) return _active;
        }
    }
}
