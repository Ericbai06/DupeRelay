using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    internal sealed class ProductionProcessTransportBindingSlot :
        IP13AuthenticatedTransportDirectory,
        IP13NativeCarrierDirectory,
        IP13NativeTransportSender,
        IP13AuthenticatedHostPeerPublisher
    {
        private readonly object _gate = new object();
        private ProductionP13SessionControl _active;
        private CanonicalEpochGeneration _lastGeneration;

        internal void Bind(ProductionP13SessionControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            lock (_gate)
            {
                if (_active != null)
                    throw new InvalidOperationException(
                        "A process transport generation is already bound.");
                if (control.CanonicalGeneration.Value <= _lastGeneration.Value)
                    throw new InvalidOperationException(
                        "Process transport generations must increase monotonically.");
                _active = control;
                _lastGeneration = control.CanonicalGeneration;
            }
        }

        internal void ClearExact(
            CanonicalEpochGeneration generation,
            ProductionP13SessionControl control)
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
            out P13AuthenticatedTransportConnection host)
        {
            ProductionP13SessionControl active = Capture();
            if (active == null)
            {
                host = null;
                return false;
            }
            return active.Connections.TryResolveClientHost(out host);
        }

        public bool TryResolveHostPeer(
            TrustedTransportIdentity source,
            out P13AuthenticatedTransportConnection peer)
        {
            ProductionP13SessionControl active = Capture();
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
            out P13AuthenticatedTransportConnection connection)
        {
            ProductionP13SessionControl active = Capture();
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
            out P13AuthenticatedTransportConnection connection)
        {
            ProductionP13SessionControl active = Capture();
            if (active == null)
            {
                connection = null;
                return false;
            }
            return active.Connections.TryResolveHostPeer(target, out connection);
        }

        public bool TryResolveClientHostCarrier(
            out P13NativeTransportCarrier carrier)
        {
            ProductionP13SessionControl active = Capture();
            if (active == null)
            {
                carrier = null;
                return false;
            }
            return active.Connections.TryResolveClientHostCarrier(out carrier);
        }

        public bool TryResolveHostPeerCarrier(
            TrustedTransportIdentity source,
            out P13NativeTransportCarrier carrier)
        {
            ProductionP13SessionControl active = Capture();
            if (active == null)
            {
                carrier = null;
                return false;
            }
            return active.Connections.TryResolveHostPeerCarrier(source, out carrier);
        }

        public P13AuthenticatedHostPeerPublicationResult TryPublishHostPeer(
            LogicalPeerId peer,
            ConnectionBinding binding,
            P13AuthenticatedTransportConnection expectedConnection,
            P13WirePayload payload,
            out P13AuthenticatedTransportConnection observedConnection)
        {
            ProductionP13SessionControl active = Capture();
            if (active == null)
            {
                observedConnection = null;
                return P13AuthenticatedHostPeerPublicationResult.BindingStale;
            }
            return active.Connections.TryPublishHostPeer(
                peer,
                binding,
                expectedConnection,
                payload,
                out observedConnection);
        }

        public bool TrySend(
            P13NativeTransportCarrier carrier,
            P13WirePayload payload)
        {
            ProductionP13SessionControl active = Capture();
            return active != null
                && ((IP13NativeTransportSender)active.TransportLifecycle)
                    .TrySend(carrier, payload);
        }

        private ProductionP13SessionControl Capture()
        {
            lock (_gate) return _active;
        }
    }
}
