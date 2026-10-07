using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam
{
    public sealed class SteamworksHostTransportConfiguration
        : INativeHostTransportConfiguration
    {
        private const int MaximumMessagesPerPump = 1024;
        public int VirtualPort { get; }
        public TimeSpan ConnectionTimeout { get; }
        public int MaxMessagesPerPump { get; }
        public long SessionEpoch { get; }

        public SteamworksHostTransportConfiguration(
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

    public sealed class SteamworksClientTransportConfiguration
        : INativeClientTransportConfiguration
    {
        private const int MaximumMessagesPerPump = 1024;
        public ulong HostPlatformId { get; }
        public int VirtualPort { get; }
        public TimeSpan ConnectionTimeout { get; }
        public int MaxMessagesPerPump { get; }
        public long SessionEpoch { get; }

        public SteamworksClientTransportConfiguration(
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

    internal sealed partial class SteamworksNativeTransportLifecycle
        : INativeTransportLifecycle, INativeTransportStatusSource
    {
        private const int SteamSendBufferBytes =
            WirePayload.MaximumPayloadBytes + SteamWireTransfer.MaximumMessageBytes;
        private static readonly object ActiveGate = new object();
        private static SteamworksNativeTransportLifecycle _active;

        private readonly object _gate = new object();
        private readonly NativeIngress _ingress;
        private readonly NativeConnectionGenerationAllocator _connectionGenerations;
        private readonly Dictionary<uint, NativeTransportCarrier> _hostCarriers
            = new Dictionary<uint, NativeTransportCarrier>();
        private readonly Dictionary<uint, SteamWireReassembler> _wireReassemblers
            = new Dictionary<uint, SteamWireReassembler>();
        private Callback<SteamNetConnectionStatusChangedCallback_t> _statusCallback;
        private INativeCarrierEventSink _carrierEvents;
        private HSteamListenSocket _listenSocket;
        private HSteamNetPollGroup _pollGroup;
        private HSteamNetConnection? _clientConnection;
        private NativeTransportCarrier _clientHostCarrier;
        private SteamworksHostTransportConfiguration _hostConfiguration;
        private SteamworksClientTransportConfiguration _clientConfiguration;
        private bool _terminalObserved;
        private NativeTransportFaultDetails _terminalDetails;
        private TransportFaultCause _terminalCause;
        private Exception _terminalException;
        private ulong _nextWireTransferId;

        internal SteamworksNativeTransportLifecycle(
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
            if (configuration is not SteamworksHostTransportConfiguration host
                || !SteamManager.Initialized
                || !TryClaim(carriers))
            {
                return false;
            }
            try
            {
                SteamNetworkingConfigValue_t[] options = ConnectionOptions(
                    host.TimeoutMilliseconds);
                SteamNetworkingUtils.InitRelayNetworkAccess();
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
                    "[/Steam] Failed to start the native host carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private bool TryStartClient(
            INativeClientTransportConfiguration configuration,
            INativeCarrierEventSink carriers)
        {
            if (configuration is not SteamworksClientTransportConfiguration client
                || !SteamManager.Initialized
                || !TryClaim(carriers))
            {
                return false;
            }
            try
            {
                var identity = new SteamNetworkingIdentity();
                identity.SetSteamID64(client.HostPlatformId);
                SteamNetworkingConfigValue_t[] options = ConnectionOptions(
                    client.TimeoutMilliseconds);
                SteamNetworkingUtils.InitRelayNetworkAccess();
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
                    "[/Steam] Failed to start the native client carrier: "
                    + exception.GetBaseException().Message);
                return false;
            }
        }

        private void PumpNative()
        {
            lock (_gate)
            {
                if (_terminalObserved)
                {
                    throw new NativeTransportTerminalException(
                        _terminalDetails, _terminalCause, _terminalException);
                }
            }
            try
            {
                SteamAPI.RunCallbacks();
                SteamLobby.RefreshGameInfo();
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
                    {
                        throw new NativeTransportTerminalException(
                            _terminalDetails, _terminalCause, _terminalException);
                    }
                }
            }
            catch (NativeTransportTerminalException)
            {
                throw;
            }
            catch (Exception exception)
            {
                ReportTerminal(TransportFaultCause.NativePumpThrew, null, exception);
                throw;
            }
        }

        private void StopNative()
        {
            Callback<SteamNetConnectionStatusChangedCallback_t> statusCallback;
            INativeCarrierEventSink carriers;
            HSteamListenSocket listen;
            HSteamNetPollGroup poll;
            HSteamNetConnection? client;
            NativeTransportCarrier clientCarrier;
            List<NativeTransportCarrier> hostCarriers;
            lock (_gate)
            {
                statusCallback = _statusCallback;
                carriers = _carrierEvents;
                listen = _listenSocket;
                poll = _pollGroup;
                client = _clientConnection;
                clientCarrier = _clientHostCarrier;
                hostCarriers = new List<NativeTransportCarrier>(_hostCarriers.Values);
                _carrierEvents = null;
                _listenSocket = default;
                _pollGroup = default;
                _clientConnection = null;
                _clientHostCarrier = null;
                _hostConfiguration = null;
                _clientConfiguration = null;
                _terminalObserved = false;
                _terminalDetails = null;
                _terminalCause = TransportFaultCause.None;
                _terminalException = null;
                _statusCallback = null;
                _hostCarriers.Clear();
                ResetWireReassemblersLocked();
            }
            try
            {
                // The SDK dispatcher owns a strong reference until Dispose
                // unregisters it. Dropping our field alone retains the session.
                statusCallback?.Dispose();
                if (client.HasValue)
                    SteamNetworkingSockets.CloseConnection(
                        client.Value, 0, "transport stopped", false);
                if (poll.m_HSteamNetPollGroup != 0)
                    SteamNetworkingSockets.DestroyPollGroup(poll);
                if (listen.m_HSteamListenSocket != 0)
                    SteamNetworkingSockets.CloseListenSocket(listen);
                if (clientCarrier != null) carriers?.TryRemoveCarrier(clientCarrier.Identity);
                foreach (NativeTransportCarrier carrier in hostCarriers)
                    carriers?.TryRemoveCarrier(carrier.Identity);
            }
            finally
            {
                Release();
            }
        }

        private NativeTransportSendResult TrySend(
            NativeTransportCarrier carrier,
            WirePayload payload)
        {
            if (carrier?.Connection is not HSteamNetConnection connection
                || payload == null
                || !IsWireCategory(payload.Category)
                || !IsExactCarrier(carrier, connection))
            {
                return NativeTransportSendResult.Rejected;
            }
            if (!NativeIngress.TryEncode(payload, out byte[] nativeWire))
            {
                return NativeTransportSendResult.Rejected;
            }
            if (payload.Category != WirePayloadCategory.SnapshotTransfer
                || nativeWire.Length < SteamWireTransfer.FragmentBytes)
                return SendCanonical(connection, nativeWire,
                    payload.Category == WirePayloadCategory.Presence);
            ulong transferId = NextWireTransferId();
            System.Collections.Generic.IReadOnlyList<byte[]> frames =
                SteamWireTransfer.Fragment(nativeWire, transferId);
            // The joiner's side of this is the one stretch of a join with no
            // other signal at all: it has been admitted, its deadline is
            // running, and until the last fragment lands nothing else is said.
            // Both halves are stated so a stalled transfer can be read off two
            // logs instead of guessed at.
            ProductionLog.Log(
                "[/Steam] sending transfer " + transferId + ": "
                + nativeWire.Length + " bytes in " + frames.Count
                + " fragment(s).");
            for (int index = 0; index < frames.Count; index++)
            {
                NativeTransportSendResult sent = SendCanonical(connection, frames[index]);
                if (sent == NativeTransportSendResult.Published) continue;
                ProductionLog.LogWarning(
                    "[/Steam] transfer " + transferId + " stopped at fragment "
                    + index + " of " + frames.Count
                    + "; Steam refused the send.");
                return sent;
            }
            return NativeTransportSendResult.Published;
        }

        private void AbortStart()
        {
            try { StopNative(); }
            catch (Exception exception)
            {
                ProductionLog.LogWarning(
                    "[/Steam] Native start cleanup failed: "
                    + exception.GetBaseException().Message);
            }
            finally { Release(); }
        }

        private static SteamNetworkingConfigValue_t[] ConnectionOptions(int milliseconds)
        {
            var options = new SteamNetworkingConfigValue_t[3];
            options[0].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial;
            options[0].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[0].m_val.m_int32 = milliseconds;
            options[1].m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected;
            options[1].m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            options[1].m_val.m_int32 = milliseconds;
            options[2].m_eValue = ESteamNetworkingConfigValue
                .k_ESteamNetworkingConfig_SendBufferSize;
            options[2].m_eDataType = ESteamNetworkingConfigDataType
                .k_ESteamNetworkingConfig_Int32;
            options[2].m_val.m_int32 = SteamSendBufferBytes;
            return options;
        }

        private ulong NextWireTransferId()
        {
            lock (_gate)
            {
                _nextWireTransferId++;
                if (_nextWireTransferId == 0) _nextWireTransferId++;
                return _nextWireTransferId;
            }
        }

        private bool TryClaim(INativeCarrierEventSink carriers)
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
            NativeTransportFaultDetails details = new NativeTransportFaultDetails(
                data.m_info.m_eState.ToString(),
                data.m_info.m_eEndReason,
                data.m_info.m_szEndDebug,
                data.m_info.m_szConnectionDescription);
            if (IsHostMode())
            {
                // Steam dispatches these callbacks process-wide, including
                // sockets owned by other listeners and previous sessions.
                if (!IsHostConnection(data)) return;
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
                ResetWireReassembler(data.m_hConn);
                // The carrier closed; the pump never threw. Defaulting the
                // cause here labelled every lost Steam host as NativePumpThrew
                // and sent the reader looking for an exception that does not
                // exist. The LAN leg reports the same fact under this cause.
                ReportTerminal(
                    TransportFaultCause.NativeCarrierClosed, details);
            }
        }

        private bool IsHostMode()
        {
            lock (_gate) return _listenSocket.m_HSteamListenSocket != 0;
        }

        private bool IsHostConnection(SteamNetConnectionStatusChangedCallback_t data)
        {
            lock (_gate)
                return _listenSocket.m_HSteamListenSocket != 0
                    && (data.m_info.m_hListenSocket.m_HSteamListenSocket
                            == _listenSocket.m_HSteamListenSocket
                        || _hostCarriers.ContainsKey(data.m_hConn.m_HSteamNetConnection));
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
                    connection, 0, "native carrier admission failed", false);
            }
        }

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
                _terminalException = exception;
            }
            // First cause, logged exactly once. Later pumps rethrow the stored
            // terminal state, so without this line the log shows only the
            // second pump's ThrowIfTerminal and never what actually failed.
            ProductionLog.LogError(
                "[/Steam] the transport went terminal: " + cause
                + (details == null ? string.Empty : " | " + details)
                + (exception == null ? " (no exception)" : " | " + exception));
        }

    }
}
