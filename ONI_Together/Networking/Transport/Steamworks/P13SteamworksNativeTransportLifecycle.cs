using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using Steamworks;

namespace ONI_Together.Networking.Transport.Steam
{
    public sealed class P13SteamworksHostTransportConfiguration
        : IP13NativeHostTransportConfiguration
    {
        private const int MaximumMessagesPerPump = 1024;
        public int VirtualPort { get; }
        public TimeSpan ConnectionTimeout { get; }
        public int MaxMessagesPerPump { get; }
        public long SessionEpoch { get; }

        public P13SteamworksHostTransportConfiguration(
            int virtualPort,
            TimeSpan connectionTimeout,
            int maxMessagesPerPump,
            long sessionEpoch)
        {
            Validate(virtualPort, connectionTimeout, maxMessagesPerPump, sessionEpoch);
            VirtualPort = virtualPort;
            ConnectionTimeout = connectionTimeout;
            MaxMessagesPerPump = maxMessagesPerPump;
            SessionEpoch = sessionEpoch;
        }

        internal int TimeoutMilliseconds
            => checked((int)Math.Ceiling(ConnectionTimeout.TotalMilliseconds));

        private static void Validate(
            int virtualPort,
            TimeSpan connectionTimeout,
            int maxMessagesPerPump,
            long sessionEpoch)
        {
            if (virtualPort < 0) throw new ArgumentOutOfRangeException(nameof(virtualPort));
            if (connectionTimeout <= TimeSpan.Zero
                || connectionTimeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(connectionTimeout));
            }
            if (maxMessagesPerPump <= 0
                || maxMessagesPerPump > MaximumMessagesPerPump)
                throw new ArgumentOutOfRangeException(nameof(maxMessagesPerPump));
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
        }
    }

    public sealed class P13SteamworksClientTransportConfiguration
        : IP13NativeClientTransportConfiguration
    {
        private const int MaximumMessagesPerPump = 1024;
        public ulong HostPlatformId { get; }
        public int VirtualPort { get; }
        public TimeSpan ConnectionTimeout { get; }
        public int MaxMessagesPerPump { get; }
        public long SessionEpoch { get; }

        public P13SteamworksClientTransportConfiguration(
            ulong hostPlatformId,
            int virtualPort,
            TimeSpan connectionTimeout,
            int maxMessagesPerPump,
            long sessionEpoch)
        {
            if (hostPlatformId == 0)
                throw new ArgumentOutOfRangeException(nameof(hostPlatformId));
            if (virtualPort < 0)
                throw new ArgumentOutOfRangeException(nameof(virtualPort));
            if (connectionTimeout <= TimeSpan.Zero
                || connectionTimeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(connectionTimeout));
            }
            if (maxMessagesPerPump <= 0
                || maxMessagesPerPump > MaximumMessagesPerPump)
                throw new ArgumentOutOfRangeException(nameof(maxMessagesPerPump));
            if (sessionEpoch < 0)
                throw new ArgumentOutOfRangeException(nameof(sessionEpoch));
            HostPlatformId = hostPlatformId;
            VirtualPort = virtualPort;
            ConnectionTimeout = connectionTimeout;
            MaxMessagesPerPump = maxMessagesPerPump;
            SessionEpoch = sessionEpoch;
        }

        internal int TimeoutMilliseconds
            => checked((int)Math.Ceiling(ConnectionTimeout.TotalMilliseconds));
    }

    internal sealed partial class P13SteamworksNativeTransportLifecycle
        : IP13NativeTransportLifecycle
    {
        private static readonly object ActiveGate = new object();
        private static P13SteamworksNativeTransportLifecycle _active;

        private readonly object _gate = new object();
        private readonly P13NativeIngress _ingress;
        private readonly P13NativeConnectionGenerationAllocator _connectionGenerations
            = new P13NativeConnectionGenerationAllocator();
        private readonly Dictionary<uint, P13NativeTransportCarrier> _hostCarriers
            = new Dictionary<uint, P13NativeTransportCarrier>();
        private Callback<SteamNetConnectionStatusChangedCallback_t> _statusCallback;
        private IP13NativeCarrierEventSink _carrierEvents;
        private HSteamListenSocket _listenSocket;
        private HSteamNetPollGroup _pollGroup;
        private HSteamNetConnection? _clientConnection;
        private P13NativeTransportCarrier _clientHostCarrier;
        private P13SteamworksHostTransportConfiguration _hostConfiguration;
        private P13SteamworksClientTransportConfiguration _clientConfiguration;
        private bool _terminalObserved;

        internal P13SteamworksNativeTransportLifecycle(P13NativeIngress ingress)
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
            if (configuration is not P13SteamworksHostTransportConfiguration host
                || !SteamManager.Initialized
                || !TryClaim(carriers))
            {
                return false;
            }
            try
            {
                SteamNetworkingConfigValue_t[] options = TimeoutOptions(
                    host.TimeoutMilliseconds);
                HSteamListenSocket listen = SteamNetworkingSockets.CreateListenSocketP2P(
                    host.VirtualPort, options.Length, options);
                if (listen.m_HSteamListenSocket == 0)
                    throw new InvalidOperationException("Steam listen socket creation failed.");
                lock (_gate) _listenSocket = listen;
                HSteamNetPollGroup poll = SteamNetworkingSockets.CreatePollGroup();
                if (poll.m_HSteamNetPollGroup == 0)
                    throw new InvalidOperationException("Steam poll-group creation failed.");
                lock (_gate)
                {
                    _pollGroup = poll;
                    _hostConfiguration = host;
                    _statusCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(
                        OnConnectionStatusChanged);
                }
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[P13/Steam] Failed to start the native host carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private bool TryStartClient(
            IP13NativeClientTransportConfiguration configuration,
            IP13NativeCarrierEventSink carriers)
        {
            if (configuration is not P13SteamworksClientTransportConfiguration client
                || !SteamManager.Initialized
                || !TryClaim(carriers))
            {
                return false;
            }
            try
            {
                var identity = new SteamNetworkingIdentity();
                identity.SetSteamID64(client.HostPlatformId);
                SteamNetworkingConfigValue_t[] options = TimeoutOptions(
                    client.TimeoutMilliseconds);
                HSteamNetConnection connection = SteamNetworkingSockets.ConnectP2P(
                    ref identity, client.VirtualPort, options.Length, options);
                if (connection.m_HSteamNetConnection == 0)
                    throw new InvalidOperationException("Steam P2P connection creation failed.");
                lock (_gate)
                {
                    _clientConnection = connection;
                    _clientConfiguration = client;
                    _statusCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(
                        OnConnectionStatusChanged);
                }
                return true;
            }
            catch (Exception exception)
            {
                AbortStart();
                ProductionLog.LogError(
                    "[P13/Steam] Failed to start the native client carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private void PumpNative()
        {
            lock (_gate)
            {
                if (_terminalObserved)
                    throw new InvalidOperationException(
                        "The P13 Steam lifecycle observed a terminal callback.");
            }
            try
            {
                SteamNetworkingSockets.RunCallbacks();
                HSteamNetPollGroup poll;
                HSteamNetConnection? client;
                int budget;
                lock (_gate)
                {
                    poll = _pollGroup;
                    client = _clientConnection;
                    budget = _hostConfiguration?.MaxMessagesPerPump
                        ?? _clientConfiguration?.MaxMessagesPerPump ?? 0;
                }
                if (budget != 0 && poll.m_HSteamNetPollGroup != 0)
                    DrainPollGroup(poll, budget);
                else if (budget != 0 && client.HasValue)
                    DrainClientConnection(client.Value, budget);
                lock (_gate)
                {
                    if (_terminalObserved)
                        throw new InvalidOperationException(
                            "The P13 Steam lifecycle observed a terminal callback.");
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
            IP13NativeCarrierEventSink carriers;
            HSteamListenSocket listen;
            HSteamNetPollGroup poll;
            HSteamNetConnection? client;
            P13NativeTransportCarrier clientCarrier;
            List<P13NativeTransportCarrier> hostCarriers;
            lock (_gate)
            {
                carriers = _carrierEvents;
                listen = _listenSocket;
                poll = _pollGroup;
                client = _clientConnection;
                clientCarrier = _clientHostCarrier;
                hostCarriers = new List<P13NativeTransportCarrier>(_hostCarriers.Values);
                _carrierEvents = null;
                _listenSocket = default;
                _pollGroup = default;
                _clientConnection = null;
                _clientHostCarrier = null;
                _hostConfiguration = null;
                _clientConfiguration = null;
                _terminalObserved = false;
                _statusCallback = null;
                _hostCarriers.Clear();
            }
            try
            {
                if (client.HasValue)
                    SteamNetworkingSockets.CloseConnection(
                        client.Value, 0, "P13 transport stopped", false);
                if (poll.m_HSteamNetPollGroup != 0)
                    SteamNetworkingSockets.DestroyPollGroup(poll);
                if (listen.m_HSteamListenSocket != 0)
                    SteamNetworkingSockets.CloseListenSocket(listen);
                if (clientCarrier != null) carriers?.TryRemoveCarrier(clientCarrier.Identity);
                foreach (P13NativeTransportCarrier carrier in hostCarriers)
                    carriers?.TryRemoveCarrier(carrier.Identity);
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
            if (carrier?.Connection is not HSteamNetConnection connection
                || payload == null
                || !IsWireCategory(payload.Category)
                || !IsExactCarrier(carrier, connection))
            {
                return false;
            }
            return P13NativeIngress.TryEncode(payload, out byte[] nativeWire)
                && SendCanonical(connection, nativeWire);
        }

        private void AbortStart()
        {
            try { StopNative(); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[P13/Steam] Native start cleanup failed: "
                    + exception.GetBaseException().Message);
            }
            finally { Release(); }
        }

        private static SteamNetworkingConfigValue_t[] TimeoutOptions(int milliseconds)
        {
            var options = new SteamNetworkingConfigValue_t[2];
            options[0].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial;
            options[0].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[0].m_val.m_int32 = milliseconds;
            options[1].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected;
            options[1].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[1].m_val.m_int32 = milliseconds;
            return options;
        }

        private bool TryClaim(IP13NativeCarrierEventSink carriers)
        {
            if (carriers == null) return false;
            lock (_gate)
            {
                if (_carrierEvents != null) return false;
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

        private void OnConnectionStatusChanged(
            SteamNetConnectionStatusChangedCallback_t data)
            => HandleConnectionStatus(data);

        private void HandleConnectionStatus(
            SteamNetConnectionStatusChangedCallback_t data)
        {
            ESteamNetworkingConnectionState state = data.m_info.m_eState;
            if (IsHostMode())
            {
                if (state == ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_Connecting)
                {
                    AcceptHostConnection(data.m_hConn);
                    return;
                }
                if (state == ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_Connected)
                {
                    RegisterHostCarrier(data.m_hConn, RemoteId(data));
                    return;
                }
                if (ShouldRemoveCarrier(state))
                    RemoveHostCarrier(data.m_hConn);
                return;
            }
            if (!IsCurrentClientConnection(data.m_hConn)) return;
            if (state == ESteamNetworkingConnectionState
                .k_ESteamNetworkingConnectionState_Connected)
            {
                RegisterClientHostCarrier(data.m_hConn, RemoteId(data));
            }
            else if (ShouldRemoveCarrier(state))
            {
                ReportTerminal();
            }
        }

        private bool IsHostMode()
        {
            lock (_gate) return _listenSocket.m_HSteamListenSocket != 0;
        }

        private void AcceptHostConnection(HSteamNetConnection connection)
        {
            HSteamNetPollGroup poll;
            lock (_gate) poll = _pollGroup;
            if (poll.m_HSteamNetPollGroup == 0
                || SteamNetworkingSockets.AcceptConnection(connection)
                    != EResult.k_EResultOK
                || !SteamNetworkingSockets.SetConnectionPollGroup(connection, poll))
            {
                SteamNetworkingSockets.CloseConnection(
                    connection, 0, "P13 native carrier admission failed", false);
            }
        }

        private void ReportTerminal()
        {
            lock (_gate) _terminalObserved = true;
        }

    }
}
