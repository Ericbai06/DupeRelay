using System;
using System.Collections.Generic;
using System.Net;
using LiteNetLib;
using ONI_Together.Diagnostics;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal static class LiteNetTransportDefaults
    {
        internal const ushort HostConnectionCapacity = 16;
        internal const string ConnectionKey = "oni-together/native/v1";
        internal const int HostConnectionTimeoutSeconds = 30;
        internal const int ClientJoinHandshakeTimeoutSeconds = 15;

        internal static readonly TimeSpan HostConnectionTimeout =
            TimeSpan.FromSeconds(HostConnectionTimeoutSeconds);
        internal static readonly TimeSpan ClientConnectionTimeout =
            TimeSpan.FromSeconds(ClientJoinHandshakeTimeoutSeconds);
    }

    public sealed class LiteNetHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public IPAddress BindAddress { get; }
        public ushort Port { get; }
        public ushort NativeConnectionCapacity { get; }
        public TimeSpan ConnectionTimeout { get; }
        public long SessionEpoch { get; }

        public LiteNetHostTransportConfiguration(
            string bindAddress,
            ushort port,
            ushort nativeConnectionCapacity,
            TimeSpan connectionTimeout,
            long sessionEpoch)
        {
            if (!LanAddressResolver.TryResolveLiteralAddress(
                    bindAddress, out IPAddress parsedAddress))
            {
                throw new ArgumentException(
                    "The bind address could not be parsed or resolved to an IP.",
                    nameof(bindAddress));
            }
            if (port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (nativeConnectionCapacity == 0)
                throw new ArgumentOutOfRangeException(nameof(nativeConnectionCapacity));
            ValidateTimeout(connectionTimeout, nameof(connectionTimeout));
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            BindAddress = parsedAddress;
            Port = port;
            NativeConnectionCapacity = nativeConnectionCapacity;
            ConnectionTimeout = connectionTimeout;
            SessionEpoch = sessionEpoch;
        }

        internal int TimeoutMilliseconds => ToMilliseconds(ConnectionTimeout);

        private static void ValidateTimeout(TimeSpan timeout, string parameterName)
        {
            if (timeout <= TimeSpan.Zero
                || timeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }
        }

        private static int ToMilliseconds(TimeSpan timeout)
            => checked((int)Math.Ceiling(timeout.TotalMilliseconds));
    }

    public sealed class LiteNetClientTransportConfiguration
        : INativeClientTransportConfiguration
    {
        public string HostAddress { get; }
        public ushort Port { get; }
        public TimeSpan ConnectionTimeout { get; }

        public LiteNetClientTransportConfiguration(
            string hostAddress,
            ushort port,
            TimeSpan connectionTimeout)
        {
            if (string.IsNullOrWhiteSpace(hostAddress))
                throw new ArgumentException(
                    "A host address is required.", nameof(hostAddress));
            if (!LanAddressResolver.TryResolveLiteralAddress(
                    hostAddress, out IPAddress resolvedAddress))
            {
                throw new ArgumentException(
                    "The host address could not be parsed or resolved to an IP.",
                    nameof(hostAddress));
            }
            if (port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (connectionTimeout <= TimeSpan.Zero
                || connectionTimeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(connectionTimeout));
            }
            HostAddress = resolvedAddress.ToString();
            Port = port;
            ConnectionTimeout = connectionTimeout;
        }

        internal int TimeoutMilliseconds
            => checked((int)Math.Ceiling(ConnectionTimeout.TotalMilliseconds));
    }

    /// <summary>
    /// The LAN native carrier.
    ///
    /// A canonical payload goes out as one ReliableOrdered send, whole. There is
    /// no framing, no outbound queue and no send pacing here on purpose:
    /// LiteNetLib splits anything above the MTU into fragments itself, reassembles
    /// them on the far side, and its ReliableChannel only puts as much on the wire
    /// as its window allows, advancing as acks arrive. That windowed flow control
    /// is exactly what a multi-megabyte world snapshot needs and exactly what this
    /// carrier used to have to fake.
    /// </summary>
    internal sealed partial class LiteNetNativeTransportLifecycle
        : INativeTransportLifecycle, INativeTransportStatusSource
    {
        private static readonly object ActiveGate = new object();
        private static LiteNetNativeTransportLifecycle _active;

        private readonly object _gate = new object();
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _connectionGenerations;
        private readonly Dictionary<NetPeer, NativeTransportCarrier> _hostCarriers =
            new Dictionary<NetPeer, NativeTransportCarrier>();

        private NetManager _manager;
        private EventBasedNetListener _listener;
        private bool _isHost;
        private INativeCarrierEventSink _carrierEvents;
        private NativeTransportCarrier _clientHostCarrier;
        private NetPeer _clientPeer;
        private LiteNetHostTransportConfiguration _hostConfiguration;
        private LiteNetClientTransportConfiguration _clientConfiguration;
        private bool _terminalObserved;
        private NativeTransportFaultDetails _terminalDetails;
        private TransportFaultCause _terminalCause = TransportFaultCause.None;

        internal LiteNetNativeTransportLifecycle(
            NativeIngress ingress,
            NativeConnectionGenerationAllocator connectionGenerations)
        {
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _connectionGenerations = connectionGenerations
                ?? throw new ArgumentNullException(nameof(connectionGenerations));
        }

        bool INativeTransportLifecycle.TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
            => TryStartHost(configuration, carriers);

        bool INativeTransportLifecycle.TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
            => TryStartClient(configuration, carriers);

        void INativeTransportLifecycle.Pump() => PumpNative();

        void INativeTransportLifecycle.Stop() => StopNative();

        NativeTransportSendResult INativeTransportSender.TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
            => TrySend(carrier, payload);

        private bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not LiteNetHostTransportConfiguration host)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                var listener = new EventBasedNetListener();
                listener.ConnectionRequestEvent += OnConnectionRequest;
                listener.PeerConnectedEvent += OnHostPeerConnected;
                listener.PeerDisconnectedEvent += OnHostPeerDisconnected;
                listener.NetworkReceiveEvent += OnHostNetworkReceive;
                var manager = new NetManager(listener)
                {
                    DisconnectTimeout = host.TimeoutMilliseconds,
                    AllowPeerAddressChange = true,
                    // Events are drained on the game thread from Pump so the
                    // ingress never runs off LiteNetLib's own receive thread.
                    UnsyncedEvents = false
                };
                lock (_gate)
                {
                    _hostConfiguration = host;
                    _listener = listener;
                    _manager = manager;
                    _isHost = true;
                }
                if (!manager.Start(host.BindAddress, IPAddress.IPv6None, host.Port))
                    throw new InvalidOperationException(
                        "LiteNetLib refused to bind " + host.BindAddress
                        + ":" + host.Port + ".");
                ProductionLog.Log(
                    "[/LiteNet/Host] Started on port " + host.Port + ".");
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[/LiteNet] Failed to start the native host carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not LiteNetClientTransportConfiguration client)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                var listener = new EventBasedNetListener();
                listener.PeerConnectedEvent += OnClientPeerConnected;
                listener.PeerDisconnectedEvent += OnClientPeerDisconnected;
                listener.NetworkReceiveEvent += OnClientNetworkReceive;
                var manager = new NetManager(listener)
                {
                    DisconnectTimeout = client.TimeoutMilliseconds,
                    AllowPeerAddressChange = true,
                    UnsyncedEvents = false
                };
                lock (_gate)
                {
                    _clientConfiguration = client;
                    _listener = listener;
                    _manager = manager;
                    _isHost = false;
                }
                if (!manager.Start())
                    throw new InvalidOperationException(
                        "LiteNetLib refused to open a client socket.");
                manager.Connect(
                    client.HostAddress,
                    client.Port,
                    LiteNetTransportDefaults.ConnectionKey);
                ProductionLog.Log(
                    "[/LiteNet/Client] Connecting to " + client.HostAddress
                    + ":" + client.Port + "...");
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[/LiteNet] Failed to start the native client carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private void PumpNative()
        {
            NetManager manager;
            lock (_gate)
            {
                ThrowIfTerminalLocked();
                manager = _manager;
            }
            try
            {
                manager?.PollEvents();
                lock (_gate) ThrowIfTerminalLocked();
            }
            catch (NativeTransportTerminalException)
            {
                throw;
            }
            catch (Exception exception)
            {
                ReportTerminal(
                    TransportFaultCause.NativePumpThrew, null, exception);
                throw;
            }
        }

        private void ThrowIfTerminalLocked()
        {
            if (!_terminalObserved) return;
            throw new NativeTransportTerminalException(
                _terminalDetails,
                _terminalCause == TransportFaultCause.None
                    ? TransportFaultCause.NativePumpThrew
                    : _terminalCause,
                null,
                "LiteNet");
        }

        private void StopNative()
        {
            NetManager manager;
            EventBasedNetListener listener;
            INativeCarrierEventSink carriers;
            NativeTransportCarrier clientCarrier;
            List<NativeTransportCarrier> hostCarriers;
            lock (_gate)
            {
                manager = _manager;
                listener = _listener;
                carriers = _carrierEvents;
                clientCarrier = _clientHostCarrier;
                hostCarriers = new List<NativeTransportCarrier>(_hostCarriers.Values);
                _manager = null;
                _listener = null;
                _clientHostCarrier = null;
                _clientPeer = null;
                _hostConfiguration = null;
                _clientConfiguration = null;
                _hostCarriers.Clear();
                // Cleared with the rest of the binding, as the Steam lifecycle
                // clears its own: the terminal flag is now set from a
                // disconnect callback as well as from the pump, so leaving it
                // standing would fail the next session on its first pump for a
                // carrier that closed in the previous one.
                _terminalObserved = false;
                _terminalDetails = null;
                _terminalCause = TransportFaultCause.None;
            }
            try
            {
                Detach(listener);
                manager?.Stop();
            }
            finally
            {
                if (carriers != null)
                {
                    foreach (NativeTransportCarrier carrier in hostCarriers)
                        carriers.TryRemoveCarrier(carrier.Identity);
                    if (clientCarrier != null)
                        carriers.TryRemoveCarrier(clientCarrier.Identity);
                }
                Release();
            }
        }

        private void OnConnectionRequest(ConnectionRequest request)
        {
            LiteNetHostTransportConfiguration configuration;
            NetManager manager;
            lock (_gate)
            {
                configuration = _hostConfiguration;
                manager = _manager;
            }
            if (configuration == null || manager == null
                || manager.ConnectedPeersCount
                    >= configuration.NativeConnectionCapacity)
            {
                request.Reject();
                return;
            }
            request.AcceptIfKey(LiteNetTransportDefaults.ConnectionKey);
        }

        private void OnHostPeerConnected(NetPeer peer)
        {
            LiteNetHostTransportConfiguration configuration;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _hostConfiguration;
                carriers = _carrierEvents;
                if (_hostCarriers.ContainsKey(peer)) return;
            }
            if (configuration == null || carriers == null) return;
            var identity = new TrustedTransportIdentity(
                SenderIdOf(peer),
                senderIsHost: false,
                _connectionGenerations.Next(),
                configuration.SessionEpoch);
            var carrier = new NativeTransportCarrier(identity, peer);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                peer.Disconnect();
                return;
            }
            lock (_gate) _hostCarriers[peer] = carrier;
            ProductionLog.Log(
                "[/LiteNet/Host] Peer " + peer.Id + " (" + peer.Address
                + ") connected.");
        }

        private void OnHostPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            NativeTransportCarrier carrier;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                _hostCarriers.TryGetValue(peer, out carrier);
                if (carrier != null) _hostCarriers.Remove(peer);
                carriers = _carrierEvents;
            }
            if (carrier != null) carriers?.TryRemoveCarrier(carrier.Identity);
            ProductionLog.Log(
                "[/LiteNet/Host] Peer " + peer.Id + " disconnected: "
                + info.Reason + ".");
        }

        private void OnClientPeerConnected(NetPeer peer)
        {
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                if (_clientHostCarrier != null) return;
                carriers = _carrierEvents;
            }
            if (carriers == null) return;
            var identity = new TrustedTransportIdentity(
                ClientTransportIdentityDefaults.HostCarrierSenderId,
                senderIsHost: true,
                _connectionGenerations.Next(),
                ClientTransportIdentityDefaults.UnboundSessionEpoch);
            var carrier = new NativeTransportCarrier(identity, peer);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                peer.Disconnect();
                return;
            }
            lock (_gate)
            {
                _clientPeer = peer;
                _clientHostCarrier = carrier;
            }
            ProductionLog.Log("[/LiteNet/Client] Connected successfully!");
        }

        private void OnClientPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            NativeTransportCarrier carrier;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                carrier = _clientHostCarrier;
                if (!ReferenceEquals(peer, _clientPeer)) return;
                _clientHostCarrier = null;
                _clientPeer = null;
                carriers = _carrierEvents;
            }
            if (carrier != null) carriers?.TryRemoveCarrier(carrier.Identity);
            ProductionLog.Log(
                "[/LiteNet/Client] Disconnected: " + info.Reason + ".");
            // Losing the host is terminal for a client: lockstep has no other
            // source of authority frames, so without this the world simply
            // stops advancing and nothing ever tells the player why. The Steam
            // lifecycle already reports its equivalent carrier loss; this is
            // the LAN leg of the same fact.
            ReportTerminal(
                TransportFaultCause.NativeCarrierClosed,
                DescribeClientDisconnect(peer, info));
        }

        private static NativeTransportFaultDetails DescribeClientDisconnect(
            NetPeer peer,
            DisconnectInfo info)
            => new NativeTransportFaultDetails(
                "Disconnected",
                (int)info.Reason,
                info.Reason == DisconnectReason.RemoteConnectionClose
                    ? "the host closed the session"
                    : info.Reason + " (socket " + info.SocketErrorCode + ")",
                peer?.ToString());

        private void OnHostNetworkReceive(
            NetPeer peer,
            NetPacketReader reader,
            byte channel,
            DeliveryMethod deliveryMethod)
            => Receive(peer, reader, host: true);

        private void OnClientNetworkReceive(
            NetPeer peer,
            NetPacketReader reader,
            byte channel,
            DeliveryMethod deliveryMethod)
            => Receive(peer, reader, host: false);

        private void Receive(NetPeer peer, NetPacketReader reader, bool host)
        {
            byte[] raw;
            try { raw = reader.GetRemainingBytes(); }
            finally { reader.Recycle(); }
            TrustedTransportIdentity source;
            lock (_gate)
            {
                NativeTransportCarrier carrier = null;
                if (host)
                    _hostCarriers.TryGetValue(peer, out carrier);
                else if (ReferenceEquals(peer, _clientPeer))
                    carrier = _clientHostCarrier;
                source = carrier?.Identity;
            }
            if (source == null)
            {
                ProductionLog.WarnEverySeconds(
                    "litenet.no-carrier", 5.0, peer.Id,
                    static peerId => "[/LiteNet] a message was dropped because no carrier"
                        + " is registered for peer " + peerId + ".");
                return;
            }
            RuntimeTelemetry.RecordReceived(raw.Length);
            CanonicalWireIngressResult ingress = _ingress.Dispatch(raw, source);
            if (ingress == CanonicalWireIngressResult.Rejected)
                ProductionLog.WarnEverySeconds(
                    "litenet.rejected", 5.0,
                    static () => "[/LiteNet] a message was rejected by the canonical"
                        + " wire ingress.");
            if (ingress == CanonicalWireIngressResult.Terminal)
                // Not a pump throw: the ingress DECIDED terminal. The layer
                // that decided it owns the reason and logs it; this label just
                // has to stop pointing at the wrong layer.
                ReportTerminal(TransportFaultCause.NativeIngressTerminal);
        }

        private NativeTransportSendResult TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            if (carrier?.Connection is not NetPeer peer
                || payload == null
                || !IsWireCategory(payload.Category))
            {
                return NativeTransportSendResult.Rejected;
            }
            if (!IsExactCarrier(carrier, peer))
            {
                ProductionLog.WarnEverySeconds(
                    "litenet.inexact-carrier", 5.0,
                    static () => "[/LiteNet] send dropped: the carrier is not exact"
                        + " for its peer.");
                return NativeTransportSendResult.Rejected;
            }
            if (peer.ConnectionState == ConnectionState.Disconnected
                || peer.ConnectionState == ConnectionState.ShutdownRequested)
                return NativeTransportSendResult.CarrierClosed;
            if (!NativeIngress.TryEncode(payload, out byte[] nativeWire))
                return NativeTransportSendResult.Rejected;
            try
            {
                // One send, whole. LiteNetLib fragments past the MTU and its
                // reliable window decides how fast that actually goes out.
                peer.Send(nativeWire, payload.Category == WirePayloadCategory.Presence
                    ? DeliveryMethod.Unreliable : DeliveryMethod.ReliableOrdered);
                RuntimeTelemetry.RecordSent(nativeWire.Length);
                return NativeTransportSendResult.Published;
            }
            catch (Exception exception)
            {
                if (peer.ConnectionState == ConnectionState.Disconnected
                    || peer.ConnectionState == ConnectionState.ShutdownRequested)
                    return NativeTransportSendResult.CarrierClosed;
                if (payload.Category != WirePayloadCategory.Presence && payload.Category != WirePayloadCategory.Chat)
                    ReportTerminal(TransportFaultCause.NativePumpThrew, null, exception);
                ProductionLog.WarnEverySeconds(
                    payload.Category == WirePayloadCategory.Presence
                        ? "litenet.send.presence-exception" : "litenet.send.reliable-exception",
                    5.0, (Error: exception, Category: payload.Category),
                    static failure => "[/LiteNet] Native send failed (" + failure.Category + "): "
                        + failure.Error.GetBaseException().Message);
                return NativeTransportSendResult.Rejected;
            }
        }

        private bool IsExactCarrier(NativeTransportCarrier carrier, NetPeer peer)
        {
            lock (_gate)
            {
                bool exactHost = _hostCarriers.TryGetValue(
                        peer, out NativeTransportCarrier host)
                    && ReferenceEquals(carrier, host)
                    && ReferenceEquals(carrier.Connection, peer)
                    && IsExpectedHostPeer(carrier.Identity, peer, _hostConfiguration);
                bool exactClient = ReferenceEquals(peer, _clientPeer)
                    && ReferenceEquals(carrier, _clientHostCarrier)
                    && ReferenceEquals(carrier.Connection, peer)
                    && IsExpectedClientHost(carrier.Identity);
                return exactHost || exactClient;
            }
        }

        private static bool IsExpectedHostPeer(
            TrustedTransportIdentity identity,
            NetPeer peer,
            LiteNetHostTransportConfiguration configuration)
        {
            return identity != null && peer != null && configuration != null
                && !identity.SenderIsHost
                && identity.AuthenticatedSenderId == SenderIdOf(peer)
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch == configuration.SessionEpoch;
        }

        private static bool IsExpectedClientHost(TrustedTransportIdentity identity)
        {
            return identity != null
                && identity.SenderIsHost
                && identity.AuthenticatedSenderId
                    == ClientTransportIdentityDefaults.HostCarrierSenderId
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch
                    == ClientTransportIdentityDefaults.UnboundSessionEpoch;
        }

        /// <summary>
        /// LiteNetLib numbers peers from zero but a trusted sender id may not be
        /// zero, so peer ids are carried one-based.
        /// </summary>
        private static ulong SenderIdOf(NetPeer peer)
            => checked((ulong)peer.Id + 1UL);

        private static bool IsWireCategory(WirePayloadCategory category)
            => category is WirePayloadCategory.SessionControl
                or WirePayloadCategory.Authority
                or WirePayloadCategory.ClientIntent
                or WirePayloadCategory.Ready
                or WirePayloadCategory.SnapshotTransfer
                or WirePayloadCategory.Presence
                or WirePayloadCategory.Chat;

        private void Detach(EventBasedNetListener listener)
        {
            if (listener == null) return;
            listener.ConnectionRequestEvent -= OnConnectionRequest;
            listener.PeerConnectedEvent -= OnHostPeerConnected;
            listener.PeerDisconnectedEvent -= OnHostPeerDisconnected;
            listener.NetworkReceiveEvent -= OnHostNetworkReceive;
            listener.PeerConnectedEvent -= OnClientPeerConnected;
            listener.PeerDisconnectedEvent -= OnClientPeerDisconnected;
            listener.NetworkReceiveEvent -= OnClientNetworkReceive;
        }

        private void AbortStart()
        {
            try { StopNative(); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[/LiteNet] Native start cleanup failed: "
                    + exception.GetBaseException().Message);
            }
            finally { Release(); }
        }

        private bool TryClaim(INativeCarrierEventSink carriers)
        {
            if (carriers == null) return false;
            lock (_gate)
            {
                if (_carrierEvents != null || _manager != null) return false;
                lock (ActiveGate)
                {
                    if (_active != null) return false;
                    _active = this;
                }
                _carrierEvents = carriers;
                return true;
            }
        }

        private void Release()
        {
            lock (_gate) _carrierEvents = null;
            lock (ActiveGate)
            {
                if (ReferenceEquals(_active, this)) _active = null;
            }
        }

        /// <summary>
        /// Records the first terminal observation, and says what it was.
        /// </summary>
        /// <remarks>
        /// Logged here because here is the only place the first cause exists.
        /// The pump rethrows what it caught, so the immediate fault does carry
        /// it -- but once the flag is set, every later pump throws from
        /// <see cref="ThrowIfTerminalLocked"/> instead, and that is what the
        /// session reports. A silent flag therefore produced a fault whose
        /// stack began at the check that noticed it, with the exception that
        /// actually killed the transport nowhere in the log.
        /// </remarks>
        // The cause is deliberately the required first parameter. It used to be
        // optional and default to NativePumpThrew, so a caller that just wrote
        // ReportTerminal() reported someone else's failure as a pump throw --
        // which is exactly how a dead session came to read "NativePumpThrew (no
        // exception)" when the pump had never run.
        private void ReportTerminal(
            TransportFaultCause cause,
            NativeTransportFaultDetails details = null,
            Exception exception = null)
        {
            lock (_gate)
            {
                if (_terminalObserved) return;
                _terminalObserved = true;
                _terminalDetails = details;
                _terminalCause = cause;
            }
            ProductionLog.LogError(
                "[/LiteNet] the transport went terminal: " + cause
                + (details == null ? string.Empty : " | " + details)
                + (exception == null
                    ? " (no exception)"
                    : " | " + exception));
        }
    }
}
