using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public enum P13ClientHandshakeState
    {
        Unbound = 1,
        HelloPending = 2,
        ReconnectPending = 3,
        AdmissionInstalled = 4,
        Terminal = 5
    }

    public enum P13ClientHandshakeDisposition
    {
        Applied = 1,
        Rejected = 2,
        Terminal = 3
    }

    public sealed class P13ClientHandshakeDriver
    {
        private readonly object _gate = new object();
        private readonly P13ClientHelloCodec _helloCodec;
        private readonly P13ClientReconnectCodec _reconnectCodec;
        private readonly IP13SessionHandshakeTransportPort _transport;
        private readonly IP13TrustedTransportBindingResolver _bindings;
        private readonly IP13AdmissionConnectionPromotion _promotions;
        private readonly IAuthenticatedClientSessionProjectionMaterializer _materializer;
        private readonly AuthenticatedClientSessionProjectionSlot _projections;
        private P13ClientHandshakeState _state = P13ClientHandshakeState.Unbound;

        public P13ClientHandshakeState State
        {
            get { lock (_gate) return _state; }
        }

        public P13ClientHandshakeDriver(
            P13ClientHelloCodec helloCodec,
            P13ClientReconnectCodec reconnectCodec,
            IP13SessionHandshakeTransportPort transport,
            IP13TrustedTransportBindingResolver bindings,
            IP13AdmissionConnectionPromotion promotions,
            IAuthenticatedClientSessionProjectionMaterializer materializer,
            AuthenticatedClientSessionProjectionSlot projections)
        {
            _helloCodec = helloCodec ?? throw new ArgumentNullException(nameof(helloCodec));
            _reconnectCodec = reconnectCodec
                ?? throw new ArgumentNullException(nameof(reconnectCodec));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            _promotions = promotions
                ?? throw new ArgumentNullException(nameof(promotions));
            _materializer = materializer
                ?? throw new ArgumentNullException(nameof(materializer));
            _projections = projections
                ?? throw new ArgumentNullException(nameof(projections));
        }

        public bool TryStartHello(P13ClientHello hello)
        {
            if (hello == null) throw new ArgumentNullException(nameof(hello));
            ImmutablePayload encoded = _helloCodec.Encode(hello);
            lock (_gate)
            {
                if (_state != P13ClientHandshakeState.Unbound)
                    return false;
                _state = P13ClientHandshakeState.HelloPending;
                try
                {
                    if (_transport.TrySendHello(encoded))
                        return true;
                }
                catch
                {
                    if (_state == P13ClientHandshakeState.HelloPending)
                        _state = P13ClientHandshakeState.Unbound;
                    throw;
                }
                if (_state == P13ClientHandshakeState.HelloPending)
                    _state = P13ClientHandshakeState.Unbound;
                return false;
            }
        }

        public bool TryStartReconnect(P13ClientReconnect reconnect)
        {
            if (reconnect == null) throw new ArgumentNullException(nameof(reconnect));
            ImmutablePayload encoded = _reconnectCodec.Encode(reconnect);
            lock (_gate)
            {
                if (_state != P13ClientHandshakeState.Unbound)
                    return false;
                _state = P13ClientHandshakeState.ReconnectPending;
                try
                {
                    if (_transport.TrySendReconnect(encoded))
                        return true;
                }
                catch
                {
                    if (_state == P13ClientHandshakeState.ReconnectPending)
                        _state = P13ClientHandshakeState.Unbound;
                    throw;
                }
                if (_state == P13ClientHandshakeState.ReconnectPending)
                    _state = P13ClientHandshakeState.Unbound;
                return false;
            }
        }

        public P13ClientHandshakeDisposition TryAcceptAdmission(
            P13ClientAdmission admission,
            TrustedTransportIdentity source)
        {
            if (admission == null || source == null)
                return P13ClientHandshakeDisposition.Rejected;
            lock (_gate)
            {
                if (_state == P13ClientHandshakeState.Terminal)
                    return P13ClientHandshakeDisposition.Terminal;
                if (_state == P13ClientHandshakeState.HelloPending)
                {
                    P13AdmissionMode pendingMode = P13AdmissionMode.Fresh;
                    return TryAcceptAdmissionLocked(admission, source, pendingMode);
                }
                if (_state == P13ClientHandshakeState.ReconnectPending)
                {
                    P13AdmissionMode pendingMode = P13AdmissionMode.Reconnect;
                    return TryAcceptAdmissionLocked(admission, source, pendingMode);
                }
                return Terminal();
            }
        }

        private P13ClientHandshakeDisposition TryAcceptAdmissionLocked(
            P13ClientAdmission admission,
            TrustedTransportIdentity source,
            P13AdmissionMode pendingMode)
        {
            if (admission.Mode != pendingMode
                || admission.RestoreDescriptor == null
                || admission.RestoreDescriptor.Mode != pendingMode)
                return Terminal();
            if (!source.SenderIsHost
                || !_bindings.TryResolveClientHost(source, out P13TrustedTransportBinding host)
                || host == null
                || !admission.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(host.Connection)))
                return Terminal();
            return TryInstallProjectionLocked(admission, host);
        }

        public bool Invalidate(ConnectionGeneration connectionGeneration)
        {
            lock (_gate)
            {
                if (_state == P13ClientHandshakeState.Terminal
                    || !_projections.Invalidate(connectionGeneration))
                    return false;
                _state = P13ClientHandshakeState.Unbound;
                return true;
            }
        }

        public void Terminate()
        {
            lock (_gate)
            {
                _projections.Terminate();
                _state = P13ClientHandshakeState.Terminal;
            }
        }

        private P13ClientHandshakeDisposition TryInstallProjectionLocked(
            P13ClientAdmission admission,
            P13TrustedTransportBinding host)
        {
            try
            {
                if (!_materializer.TryMaterialize(admission, host,
                        out AuthenticatedClientSessionProjection projection)
                    || projection == null
                    || !_projections.TryBind(admission, host, projection)
                    || !_promotions.TryPromoteAcceptedClientHost(host, admission))
                    return Terminal();
            }
            catch (ArgumentException)
            {
                return Terminal();
            }
            catch (InvalidOperationException)
            {
                return Terminal();
            }
            _state = P13ClientHandshakeState.AdmissionInstalled;
            return P13ClientHandshakeDisposition.Applied;
        }

        private P13ClientHandshakeDisposition Terminal()
        {
            _projections.Terminate();
            _state = P13ClientHandshakeState.Terminal;
            return P13ClientHandshakeDisposition.Terminal;
        }
    }
}
