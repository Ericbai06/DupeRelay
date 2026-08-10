using System;
using System.Collections.Generic;
using System.Net;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using Riptide;
using Riptide.Utils;
using RiptideClient = Riptide.Client;
using RiptideSocketMode = Riptide.Transports.Udp.SocketMode;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal static class RiptideTransportDefaults
    {
        internal const ushort HostConnectionCapacity = 16;
        internal const int NativeSocketBufferBytes = 1024 * 1024;
        internal const ushort NativeMessageId = 1;
        internal const int MaximumSendAttempts = 30;
        internal const int MaximumAverageSendAttempts = 12;
        internal const int AverageSendAttemptsResilience = 128;
        internal const int HostConnectionTimeoutSeconds = 30;
        internal const int ClientJoinHandshakeTimeoutSeconds = 15;

        // A world snapshot frames into thousands of reliable messages. Riptide
        // sends every one of them the moment Connection.Send is called, on a
        // blocking UDP socket with a 1 MiB send buffer, and schedules a resend
        // for each within ~50 ms. Handing it the whole transfer at once blocks
        // the game thread inside sendto and then starts a retransmit storm that
        // ends at MaximumSendAttempts with a PoorConnection disconnect, so the
        // frames are metered out across pumps instead.
        internal const int OutboundFrameBytesPerPump = 64 * 1024;
        internal const int OutboundProgressFrameInterval = 500;
        internal const long MaximumQueuedOutboundBytes = 64L * 1024L * 1024L;
        internal static readonly TimeSpan HostConnectionTimeout =
            TimeSpan.FromSeconds(HostConnectionTimeoutSeconds);
        internal static readonly TimeSpan ClientConnectionTimeout =
            TimeSpan.FromSeconds(ClientJoinHandshakeTimeoutSeconds);
    }

    public sealed class RiptideHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        public IPAddress BindAddress { get; }
        public ushort Port { get; }
        public ushort NativeConnectionCapacity { get; }
        public TimeSpan ConnectionTimeout { get; }
        public long SessionEpoch { get; }

        public RiptideHostTransportConfiguration(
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

    public sealed class RiptideClientTransportConfiguration
        : INativeClientTransportConfiguration
    {
        public string HostAddress { get; }
        public ushort Port { get; }
        public TimeSpan ConnectionTimeout { get; }

        public RiptideClientTransportConfiguration(
            string hostAddress,
            ushort port,
            TimeSpan connectionTimeout)
        {
            if (string.IsNullOrWhiteSpace(hostAddress))
                throw new ArgumentException("A host address is required.", nameof(hostAddress));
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

    internal sealed partial class RiptideNativeTransportLifecycle
        : INativeTransportLifecycle
    {
        private static readonly object ActiveGate = new object();
        private static RiptideNativeTransportLifecycle _active;

        private readonly object _gate = new object();
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _connectionGenerations;
        private readonly Dictionary<Connection, NativeTransportCarrier>
            _hostCarriers = new Dictionary<Connection, NativeTransportCarrier>();
        private readonly Queue<PendingOutboundSend> _outbound =
            new Queue<PendingOutboundSend>();
        private long _outboundQueuedBytes;
        private Server _server;
        private RiptideClient _client;
        private INativeCarrierEventSink _carrierEvents;
        private NativeTransportCarrier _clientHostCarrier;
        private Connection _clientConnection;
        private RiptideHostTransportConfiguration _hostConfiguration;
        private RiptideClientTransportConfiguration _clientConfiguration;
        private bool _terminalObserved;

        internal RiptideNativeTransportLifecycle(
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

        bool INativeTransportSender.TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
            => TrySend(carrier, payload);

        private bool TryStartHost(
            INativeHostTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not RiptideHostTransportConfiguration host)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                RiptideLogger.Initialize(ProductionLog.Log, false);
                Server server = CreateServer(host.BindAddress, "/Riptide/Host");
                server.TimeoutTime = host.TimeoutMilliseconds;
                server.HandleConnection = (connection, _) => AcceptHostConnection(server, connection);
                server.MessageReceived += OnHostMessageReceived;
                server.ClientConnected += OnHostClientConnected;
                server.ClientDisconnected += OnHostClientDisconnected;
                server.ConnectionFailed += OnHostConnectionFailed;
                lock (_gate)
                {
                    _hostConfiguration = host;
                    _server = server;
                }
                server.Start(host.Port, host.NativeConnectionCapacity, useMessageHandlers: false);
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[/Riptide] Failed to start the native host carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not RiptideClientTransportConfiguration client)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                RiptideLogger.Initialize(ProductionLog.Log, false);
            RiptideClient native = CreateClient(client.HostAddress, "/Riptide/Client");
                native.TimeoutTime = client.TimeoutMilliseconds;
                native.Connected += OnClientConnected;
                native.ConnectionFailed += OnClientConnectionFailed;
                native.Disconnected += OnClientDisconnected;
                native.MessageReceived += OnClientMessageReceived;
                lock (_gate)
                {
                    _clientConfiguration = client;
                    _client = native;
                }
                native.Connect(
                    client.HostAddress + ":" + client.Port,
                    useMessageHandlers: false);
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[/Riptide] Failed to start the native client carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private void PumpNative()
        {
            Server server;
            RiptideClient client;
            lock (_gate)
            {
                if (_terminalObserved)
                    throw new InvalidOperationException(
                        "The  Riptide lifecycle observed a terminal callback.");
                server = _server;
                client = _client;
            }
            try
            {
                server?.Update();
                client?.Update();
                // Drains after Update so this pump's acks have already cleared
                // their pending messages before more frames go out.
                DrainOutbound();
                lock (_gate)
                {
                    if (_terminalObserved)
                        throw new InvalidOperationException(
                            "The  Riptide lifecycle observed a terminal callback.");
                }
            }
            catch (Exception)
            {
                ReportTerminal();
                throw;
            }
        }

        private void StopNative()
        {
            Server server;
            RiptideClient client;
            INativeCarrierEventSink carriers;
            NativeTransportCarrier clientCarrier;
            List<NativeTransportCarrier> hostCarriers;
            lock (_gate)
            {
                server = _server;
                client = _client;
                carriers = _carrierEvents;
                clientCarrier = _clientHostCarrier;
                hostCarriers = new List<NativeTransportCarrier>(_hostCarriers.Values);
                _server = null;
                _client = null;
                _carrierEvents = null;
                _clientHostCarrier = null;
                _clientConnection = null;
                _hostConfiguration = null;
                _clientConfiguration = null;
                _terminalObserved = false;
                _hostCarriers.Clear();
                _outbound.Clear();
                _outboundQueuedBytes = 0;
            }
            try
            {
                DetachAndStop(server, client);
                if (clientCarrier != null) carriers?.TryRemoveCarrier(clientCarrier.Identity);
                foreach (NativeTransportCarrier carrier in hostCarriers)
                    carriers?.TryRemoveCarrier(carrier.Identity);
                RiptideFrameCodec.ResetSessionState();
            }
            finally
            {
                Release();
            }
        }

        private bool TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            if (carrier?.Connection is not Connection connection
                || payload == null
                || !IsWireCategory(payload.Category))
            {
                return false;
            }
            return NativeIngress.TryEncode(payload, out byte[] nativeWire)
                && TrySendCanonical(carrier, connection, nativeWire);
        }

        private void AbortStart()
        {
            try { StopNative(); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[/Riptide] Native start cleanup failed: "
                    + exception.GetBaseException().Message);
            }
            finally { Release(); }
        }

        private bool TryClaim(INativeCarrierEventSink carriers)
        {
            if (carriers == null) return false;
            lock (_gate)
            {
                if (_carrierEvents != null || _server != null || _client != null)
                    return false;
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
            lock (ActiveGate)
            {
                if (ReferenceEquals(_active, this)) _active = null;
            }
        }

        private static Server CreateServer(IPAddress address, string logName)
            => new Server(CreateServerTransport(address), logName);

        // Riptide's UdpServer(IPAddress, int) constructor hardcodes
        // SocketMode.Both, so an IPv4 bind address such as the default 0.0.0.0
        // still opens a dual-mode IPv6 socket. UdpPeer.Receive reuses one
        // EndPoint across calls, and once an IPv4 peer has been received from,
        // that endpoint carries AddressFamily.InterNetwork and the next
        // ReceiveFrom throws on the IPv6 socket. The exception escapes
        // Server.Update and takes the whole host transport down on the first
        // packet from any IPv4 client. Pick the socket family from the bind
        // address, the same way the client side already does.
        private static Riptide.Transports.Udp.UdpServer CreateServerTransport(
            IPAddress address)
        {
            if (address.AddressFamily
                != System.Net.Sockets.AddressFamily.InterNetwork)
            {
                return new Riptide.Transports.Udp.UdpServer(
                    address, RiptideTransportDefaults.NativeSocketBufferBytes);
            }
            if (!address.Equals(IPAddress.Any))
                ProductionLog.LogWarning(
                    "[/Riptide] Host bind address " + address
                    + " listens on every IPv4 interface: Riptide cannot combine"
                    + " an explicit bind address with an IPv4 only socket.");
            return new Riptide.Transports.Udp.UdpServer(
                RiptideSocketMode.IPv4Only,
                RiptideTransportDefaults.NativeSocketBufferBytes);
        }

        private static RiptideClient CreateClient(string address, string logName)
        {
            var transport = new Riptide.Transports.Udp.UdpClient(
                SocketModeFor(address), RiptideTransportDefaults.NativeSocketBufferBytes);
            return new RiptideClient(transport, logName);
        }

        private static RiptideSocketMode SocketModeFor(string address)
        {
            return IPAddress.TryParse(address, out IPAddress parsed)
                   && parsed.AddressFamily
                       == System.Net.Sockets.AddressFamily.InterNetwork
                ? RiptideSocketMode.IPv4Only
                : RiptideSocketMode.Both;
        }

        private void AcceptHostConnection(Server server, Connection connection)
        {
            if (connection == null || !IsCurrentServer(server)) return;
            ConfigureNativeConnection(connection);
            server.Accept(connection);
        }

        private static void ConfigureNativeConnection(Connection connection)
        {
            connection.CanQualityDisconnect = false;
            connection.MaxSendAttempts = RiptideTransportDefaults.MaximumSendAttempts;
            connection.MaxAvgSendAttempts =
                RiptideTransportDefaults.MaximumAverageSendAttempts;
            connection.AvgSendAttemptsResilience =
                RiptideTransportDefaults.AverageSendAttemptsResilience;
        }

        private void OnHostClientConnected(object sender, ServerConnectedEventArgs args)
        {
            if (!IsCurrentServer(sender as Server) || args.Client?.Id == 0) return;
            RegisterHostCarrier(args.Client);
        }

        private void OnHostClientDisconnected(object sender, ServerDisconnectedEventArgs args)
        {
            if (!IsCurrentServer(sender as Server)) return;
            RemoveHostCarrier(args.Client);
        }

        private void OnHostConnectionFailed(object sender, ServerConnectionFailedEventArgs args)
        {
            if (!IsCurrentServer(sender as Server)) return;
            RemoveHostCarrier(args.Client);
        }

        private void OnHostMessageReceived(object sender, MessageReceivedEventArgs args)
        {
            if (!IsCurrentServer(sender as Server)
                || !TryGetHostCarrier(args.FromConnection, out TrustedTransportIdentity source))
            {
                return;
            }
            DispatchFramed(args.Message.GetBytes(), source);
        }

        private void OnClientConnected(object sender, EventArgs args)
        {
            RiptideClient native = sender as RiptideClient;
            lock (_gate)
            {
                if (!ReferenceEquals(native, _client)) return;
            }
            Connection connection = native?.Connection;
            if (connection == null)
            {
                native?.Disconnect();
                return;
            }
            ConfigureNativeConnection(connection);
            var identity = new TrustedTransportIdentity(
                ClientTransportIdentityDefaults.HostCarrierSenderId,
                senderIsHost: true,
                _connectionGenerations.Next(),
                ClientTransportIdentityDefaults.UnboundSessionEpoch);
            if (!RegisterClientHostCarrier(connection, identity))
                native.Disconnect();
        }

        private void OnClientConnectionFailed(
            object sender,
            ConnectionFailedEventArgs args)
        {
            if (IsCurrentClient(sender as RiptideClient)) ReportTerminal();
        }

        private void OnClientDisconnected(
            object sender,
            DisconnectedEventArgs args)
        {
            if (IsCurrentClient(sender as RiptideClient)) ReportTerminal();
        }

        private void OnClientMessageReceived(object sender, MessageReceivedEventArgs args)
        {
            // A snapshot transfer arrives as thousands of frames, so only the
            // drops are logged here; DispatchFramed logs one line per complete
            // message.
            if (!IsCurrentClient(sender as RiptideClient))
            {
                ProductionLog.LogWarning(
                    "[/Riptide/Client] a host message was dropped because it did"
                    + " not come from the current client.");
                return;
            }
            if (!TryGetClientHostCarrier(
                    args.FromConnection, out TrustedTransportIdentity source))
            {
                ProductionLog.LogWarning(
                    "[/Riptide/Client] a host message was dropped because no client"
                    + " host carrier is registered for its connection.");
                return;
            }
            DispatchFramed(args.Message.GetBytes(), source);
        }

        private void ReportTerminal()
        {
            lock (_gate) _terminalObserved = true;
        }
    }
}
