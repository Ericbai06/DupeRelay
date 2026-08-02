using System;
using System.Collections.Generic;
using System.Net;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using Riptide;
using Riptide.Utils;
using RiptideSocketMode = Riptide.Transports.Udp.SocketMode;

namespace ONI_Together.Networking.Transport.Lan
{
    public sealed class P13RiptideHostTransportConfiguration
        : IP13NativeHostTransportConfiguration
    {
        public IPAddress BindAddress { get; }
        public ushort Port { get; }
        public ushort NativeConnectionCapacity { get; }
        public TimeSpan ConnectionTimeout { get; }
        public long SessionEpoch { get; }

        public P13RiptideHostTransportConfiguration(
            string bindAddress,
            ushort port,
            ushort nativeConnectionCapacity,
            TimeSpan connectionTimeout,
            long sessionEpoch)
        {
            if (!IPAddress.TryParse(bindAddress, out IPAddress parsedAddress))
            {
                throw new ArgumentException(
                    "A literal bind address is required.", nameof(bindAddress));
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

    public sealed class P13RiptideClientTransportConfiguration
        : IP13NativeClientTransportConfiguration
    {
        public string HostAddress { get; }
        public ushort Port { get; }
        public ulong HostSenderId { get; }
        public TimeSpan ConnectionTimeout { get; }
        public long SessionEpoch { get; }

        public P13RiptideClientTransportConfiguration(
            string hostAddress,
            ushort port,
            ulong hostSenderId,
            TimeSpan connectionTimeout,
            long sessionEpoch)
        {
            if (string.IsNullOrWhiteSpace(hostAddress))
                throw new ArgumentException("A host address is required.", nameof(hostAddress));
            if (port == 0)
                throw new ArgumentOutOfRangeException(nameof(port));
            if (hostSenderId == 0)
                throw new ArgumentOutOfRangeException(nameof(hostSenderId));
            if (connectionTimeout <= TimeSpan.Zero
                || connectionTimeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(connectionTimeout));
            }
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            HostAddress = hostAddress;
            Port = port;
            HostSenderId = hostSenderId;
            ConnectionTimeout = connectionTimeout;
            SessionEpoch = sessionEpoch;
        }

        internal int TimeoutMilliseconds
            => checked((int)Math.Ceiling(ConnectionTimeout.TotalMilliseconds));
    }

    internal sealed partial class P13RiptideNativeTransportLifecycle
        : IP13NativeTransportLifecycle
    {
        private const int NativeSocketBufferBytes = 1024 * 1024;
        private const ushort NativeMessageId = 1;
        private static readonly object ActiveGate = new object();
        private static P13RiptideNativeTransportLifecycle _active;

        private readonly object _gate = new object();
        private readonly P13NativeIngress _ingress;
        private readonly P13NativeConnectionGenerationAllocator _connectionGenerations
            = new P13NativeConnectionGenerationAllocator();
        private readonly Dictionary<Connection, P13NativeTransportCarrier>
            _hostCarriers = new Dictionary<Connection, P13NativeTransportCarrier>();
        private Server _server;
        private Client _client;
        private IP13NativeCarrierEventSink _carrierEvents;
        private P13NativeTransportCarrier _clientHostCarrier;
        private Connection _clientConnection;
        private P13RiptideHostTransportConfiguration _hostConfiguration;
        private P13RiptideClientTransportConfiguration _clientConfiguration;
        private bool _terminalObserved;

        internal P13RiptideNativeTransportLifecycle(P13NativeIngress ingress)
        {
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        }

        bool IP13NativeTransportLifecycle.TryStartHost(
            IP13NativeHostTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers)
            => TryStartHost(configuration, carriers);

        bool IP13NativeTransportLifecycle.TryStartClient(
            IP13NativeClientTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers)
            => TryStartClient(configuration, carriers);

        void IP13NativeTransportLifecycle.Pump() => PumpNative();

        void IP13NativeTransportLifecycle.Stop() => StopNative();

        bool IP13NativeTransportSender.TrySend(
            P13NativeTransportCarrier carrier,
            P13WirePayload payload)
            => TrySend(carrier, payload);

        private bool TryStartHost(
            IP13NativeHostTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers)
        {
            if (configuration is not P13RiptideHostTransportConfiguration host)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                RiptideLogger.Initialize(ProductionLog.Log, false);
                Server server = CreateServer(host.BindAddress, "P13/Riptide/Host");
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
                    "[P13/Riptide] Failed to start the native host carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private bool TryStartClient(
            IP13NativeClientTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers)
        {
            if (configuration is not P13RiptideClientTransportConfiguration client)
                return false;
            if (!TryClaim(carriers)) return false;
            try
            {
                RiptideLogger.Initialize(ProductionLog.Log, false);
                Client native = CreateClient(client.HostAddress, "P13/Riptide/Client");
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
                    "[P13/Riptide] Failed to start the native client carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private void PumpNative()
        {
            Server server;
            Client client;
            lock (_gate)
            {
                if (_terminalObserved)
                    throw new InvalidOperationException(
                        "The P13 Riptide lifecycle observed a terminal callback.");
                server = _server;
                client = _client;
            }
            try
            {
                server?.Update();
                client?.Update();
                lock (_gate)
                {
                    if (_terminalObserved)
                        throw new InvalidOperationException(
                            "The P13 Riptide lifecycle observed a terminal callback.");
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
            Client client;
            IP13NativeCarrierEventSink carriers;
            P13NativeTransportCarrier clientCarrier;
            List<P13NativeTransportCarrier> hostCarriers;
            lock (_gate)
            {
                server = _server;
                client = _client;
                carriers = _carrierEvents;
                clientCarrier = _clientHostCarrier;
                hostCarriers = new List<P13NativeTransportCarrier>(_hostCarriers.Values);
                _server = null;
                _client = null;
                _carrierEvents = null;
                _clientHostCarrier = null;
                _clientConnection = null;
                _hostConfiguration = null;
                _clientConfiguration = null;
                _terminalObserved = false;
                _hostCarriers.Clear();
            }
            try
            {
                DetachAndStop(server, client);
                if (clientCarrier != null) carriers?.TryRemoveCarrier(clientCarrier.Identity);
                foreach (P13NativeTransportCarrier carrier in hostCarriers)
                    carriers?.TryRemoveCarrier(carrier.Identity);
                RiptideFrameCodec.ResetSessionState();
            }
            finally
            {
                Release();
            }
        }

        private bool TrySend(
            P13NativeTransportCarrier carrier,
            P13WirePayload payload)
        {
            if (carrier?.Connection is not Connection connection
                || payload == null
                || !IsWireCategory(payload.Category))
            {
                return false;
            }
            return P13NativeIngress.TryEncode(payload, out byte[] nativeWire)
                && TrySendCanonical(carrier, connection, nativeWire);
        }

        private void AbortStart()
        {
            try { StopNative(); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[P13/Riptide] Native start cleanup failed: "
                    + exception.GetBaseException().Message);
            }
            finally { Release(); }
        }

        private bool TryClaim(IP13NativeCarrierEventSink carriers)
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
        {
            var transport = new Riptide.Transports.Udp.UdpServer(
                address, NativeSocketBufferBytes);
            return new Server(transport, logName);
        }

        private static Client CreateClient(string address, string logName)
        {
            var transport = new Riptide.Transports.Udp.UdpClient(
                SocketModeFor(address), NativeSocketBufferBytes);
            return new Client(transport, logName);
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
            connection.MaxSendAttempts = 30;
            connection.MaxAvgSendAttempts = 12;
            connection.AvgSendAttemptsResilience = 128;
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
            Client native = sender as Client;
            P13RiptideClientTransportConfiguration configuration;
            lock (_gate)
            {
                if (!ReferenceEquals(native, _client)) return;
                configuration = _clientConfiguration;
            }
            Connection connection = native?.Connection;
            if (connection == null || configuration == null)
            {
                native?.Disconnect();
                return;
            }
            ConfigureNativeConnection(connection);
            var identity = new TrustedTransportIdentity(
                configuration.HostSenderId,
                senderIsHost: true,
                _connectionGenerations.Next(),
                configuration.SessionEpoch);
            if (!RegisterClientHostCarrier(connection, identity))
                native.Disconnect();
        }

        private void OnClientConnectionFailed(
            object sender,
            ConnectionFailedEventArgs args)
        {
            if (IsCurrentClient(sender as Client)) ReportTerminal();
        }

        private void OnClientDisconnected(
            object sender,
            DisconnectedEventArgs args)
        {
            if (IsCurrentClient(sender as Client)) ReportTerminal();
        }

        private void OnClientMessageReceived(object sender, MessageReceivedEventArgs args)
        {
            if (!IsCurrentClient(sender as Client)
                || !TryGetClientHostCarrier(
                    args.FromConnection, out TrustedTransportIdentity source))
            {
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
