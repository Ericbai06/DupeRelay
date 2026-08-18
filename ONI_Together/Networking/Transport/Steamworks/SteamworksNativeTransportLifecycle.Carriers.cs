using System;
using System.Runtime.InteropServices;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Integration.Transport;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam
{
    internal sealed partial class SteamworksNativeTransportLifecycle
    {
        private const int MaximumSteamSendBytes =
            SteamWireTransfer.MaximumMessageBytes;

        private void RegisterHostCarrier(HSteamNetConnection connection, ulong senderId)
        {
            SteamworksHostTransportConfiguration configuration;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _hostConfiguration;
                carriers = _carrierEvents;
                if (_hostCarriers.ContainsKey(connection.m_HSteamNetConnection)) return;
            }
            if (connection.m_HSteamNetConnection == 0 || senderId == 0
                || configuration == null || carriers == null)
            {
                Close(connection, "native identity unavailable");
                return;
            }
            var identity = new TrustedTransportIdentity(
                senderId, senderIsHost: false,
                _connectionGenerations.Next(), configuration.SessionEpoch);
            if (!IsExpectedHostPeer(identity, connection, senderId, configuration))
            {
                Close(connection, "native identity unavailable");
                return;
            }
            var carrier = new NativeTransportCarrier(identity, connection);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                Close(connection, "raw-carrier registration rejected");
                return;
            }
            lock (_gate)
            {
                ResetWireReassemblerLocked(connection.m_HSteamNetConnection);
                _hostCarriers[connection.m_HSteamNetConnection] = carrier;
            }
        }

        private void RegisterClientHostCarrier(
            HSteamNetConnection connection,
            ulong remoteId)
        {
            SteamworksClientTransportConfiguration configuration;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _clientConfiguration;
                carriers = _carrierEvents;
                if (_clientHostCarrier != null) return;
            }
            if (configuration == null || carriers == null
                || remoteId != configuration.HostPlatformId)
            {
                Close(connection, "remote host identity rejected");
                return;
            }
            var identity = new TrustedTransportIdentity(
                remoteId, senderIsHost: true,
                _connectionGenerations.Next(), configuration.SessionEpoch);
            if (!IsExpectedClientHost(identity, connection, configuration))
            {
                Close(connection, "remote host identity rejected");
                return;
            }
            var carrier = new NativeTransportCarrier(identity, connection);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                Close(connection, "raw-carrier registration rejected");
                return;
            }
            lock (_gate)
            {
                if (!IsCurrentClientConnectionLocked(connection))
                {
                    carriers.TryRemoveCarrier(carrier.Identity);
                    return;
                }
                ResetWireReassemblerLocked(connection.m_HSteamNetConnection);
                _clientHostCarrier = carrier;
            }
        }

        private void RemoveHostCarrier(HSteamNetConnection connection)
        {
            NativeTransportCarrier carrier = null;
            INativeCarrierEventSink carriers;
            lock (_gate)
            {
                _hostCarriers.TryGetValue(connection.m_HSteamNetConnection, out carrier);
                if (carrier != null)
                    _hostCarriers.Remove(connection.m_HSteamNetConnection);
                ResetWireReassemblerLocked(connection.m_HSteamNetConnection);
                carriers = _carrierEvents;
            }
            if (carrier != null) carriers?.TryRemoveCarrier(carrier.Identity);
        }

        private void DrainPollGroup(HSteamNetPollGroup poll, int budget)
        {
            IntPtr[] messages = new IntPtr[budget];
            int count = SteamNetworkingSockets.ReceiveMessagesOnPollGroup(
                poll, messages, budget);
            for (int index = 0; index < count; index++)
                DispatchHostMessage(messages[index]);
        }

        private void DrainClientConnection(HSteamNetConnection connection, int budget)
        {
            IntPtr[] messages = new IntPtr[budget];
            int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(
                connection, messages, budget);
            for (int index = 0; index < count; index++)
                DispatchClientMessage(messages[index]);
        }

        private void DispatchHostMessage(IntPtr pointer)
        {
            try
            {
                SteamNetworkingMessage_t message = ReadMessage(pointer);
                if (!TryGetHostCarrier(
                        message.m_conn,
                        message.m_identityPeer.GetSteamID64(),
                        out TrustedTransportIdentity source))
                {
                    return;
                }
                if (TryReadBytes(message, out byte[] bytes)
                    && TryDispatchWireMessage(
                        message.m_conn, bytes, source,
                        out CanonicalWireIngressResult ingress))
                {
                    if (ingress == CanonicalWireIngressResult.Terminal)
                        // The ingress decided terminal; the deciding layer
                        // logs the reason. This label only has to stop
                        // pointing at the pump.
                        ReportTerminal(
                            TransportFaultCause.NativeIngressTerminal);
                }
            }
            catch (Exception exception)
            {
                ReportTerminal(
                    TransportFaultCause.NativeIngressThrew, null, exception);
                ProductionLog.LogWarning(
                    "[/Steam] Native host message rejected: "
                    + exception.GetBaseException().Message);
            }
            finally
            {
                SteamNetworkingMessage_t.Release(pointer);
            }
        }

        private void DispatchClientMessage(IntPtr pointer)
        {
            SteamNetworkingMessage_t message = default(SteamNetworkingMessage_t);
            try
            {
                message = ReadMessage(pointer);
                if (!TryGetClientHostCarrier(
                        message.m_conn,
                        message.m_identityPeer.GetSteamID64(),
                        out TrustedTransportIdentity source))
                {
                    return;
                }
                if (TryReadBytes(message, out byte[] bytes)
                    && TryDispatchWireMessage(
                        message.m_conn, bytes, source,
                        out CanonicalWireIngressResult ingress))
                {
                    if (ingress == CanonicalWireIngressResult.Terminal)
                    {
                        SteamNetConnectionInfo_t info;
                        NativeTransportFaultDetails details = null;
                        if (SteamNetworkingSockets.GetConnectionInfo(
                                message.m_conn, out info))
                        {
                            details = CreateFaultDetails(info);
                        }
                        ReportTerminal(
                            TransportFaultCause.NativeIngressTerminal, details);
                    }
                }
            }
            catch (Exception exception)
            {
                ReportTerminal(
                    TransportFaultCause.NativeIngressThrew,
                    ReadConnectionDetails(message.m_conn),
                    exception);
                ProductionLog.LogWarning(
                    "[/Steam] Native client message rejected: "
                    + exception.GetBaseException().Message);
            }
            finally
            {
                SteamNetworkingMessage_t.Release(pointer);
            }
        }

        private static NativeTransportFaultDetails ReadConnectionDetails(
            HSteamNetConnection connection)
        {
            SteamNetConnectionInfo_t info;
            if (!SteamNetworkingSockets.GetConnectionInfo(connection, out info))
                return null;
            return CreateFaultDetails(info);
        }

        private static NativeTransportFaultDetails CreateFaultDetails(
            SteamNetConnectionInfo_t info)
            => new NativeTransportFaultDetails(
                info.m_eState.ToString(),
                info.m_eEndReason,
                info.m_szEndDebug,
                info.m_szConnectionDescription);

        private static SteamNetworkingMessage_t ReadMessage(IntPtr pointer)
            => Marshal.PtrToStructure<SteamNetworkingMessage_t>(pointer);

        private static bool TryReadBytes(
            SteamNetworkingMessage_t message,
            out byte[] bytes)
        {
            bytes = null;
            if (message.m_cbSize <= 0
                || message.m_cbSize > WirePayload.MaximumPayloadBytes)
            {
                return false;
            }
            bytes = new byte[message.m_cbSize];
            Marshal.Copy(message.m_pData, bytes, 0, message.m_cbSize);
            return true;
        }

        private bool TryDispatchWireMessage(
            HSteamNetConnection connection,
            byte[] message,
            TrustedTransportIdentity source,
            out CanonicalWireIngressResult ingress)
        {
            ingress = CanonicalWireIngressResult.Rejected;
            if (!SteamWireTransfer.HasMagic(message))
            {
                ingress = _ingress.Dispatch(message, source);
                return true;
            }
            SteamWireReassembler reassembler = WireReassembler(connection);
            if (!reassembler.TryAccept(message, out byte[] canonicalWire))
            {
                if (!reassembler.IsPending) ResetWireReassembler(connection);
                return false;
            }
            ResetWireReassembler(connection);
            ingress = _ingress.Dispatch(canonicalWire, source);
            return true;
        }

        private SteamWireReassembler WireReassembler(HSteamNetConnection connection)
        {
            lock (_gate)
            {
                uint id = connection.m_HSteamNetConnection;
                if (!_wireReassemblers.TryGetValue(
                        id, out SteamWireReassembler reassembler))
                {
                    reassembler = new SteamWireReassembler();
                    _wireReassemblers.Add(id, reassembler);
                }
                return reassembler;
            }
        }

        private void ResetWireReassembler(HSteamNetConnection connection)
        {
            lock (_gate)
                ResetWireReassemblerLocked(connection.m_HSteamNetConnection);
        }

        private void ResetWireReassemblerLocked(uint connection)
        {
            if (_wireReassemblers.TryGetValue(
                    connection, out SteamWireReassembler reassembler))
            {
                reassembler.Reset();
                _wireReassemblers.Remove(connection);
            }
        }

        private void ResetWireReassemblersLocked()
        {
            foreach (SteamWireReassembler reassembler in _wireReassemblers.Values)
                reassembler.Reset();
            _wireReassemblers.Clear();
        }

        private bool TryGetHostCarrier(
            HSteamNetConnection connection,
            ulong remoteId,
            out TrustedTransportIdentity identity)
        {
            lock (_gate)
            {
                identity = null;
                if (connection.m_HSteamNetConnection == 0
                    || remoteId == 0
                    || !_hostCarriers.TryGetValue(
                        connection.m_HSteamNetConnection,
                        out NativeTransportCarrier carrier)
                    || carrier.Connection is not HSteamNetConnection carrierConnection
                    || carrierConnection.m_HSteamNetConnection
                        != connection.m_HSteamNetConnection
                    || !IsExpectedHostPeer(
                        carrier.Identity, connection, remoteId, _hostConfiguration))
                {
                    return false;
                }
                identity = carrier.Identity;
                return true;
            }
        }

        private bool TryGetClientHostCarrier(
            HSteamNetConnection connection,
            ulong remoteId,
            out TrustedTransportIdentity identity)
        {
            lock (_gate)
            {
                identity = null;
                NativeTransportCarrier carrier = _clientHostCarrier;
                if (!IsCurrentClientConnectionLocked(connection)
                    || carrier?.Connection is not HSteamNetConnection carrierConnection
                    || carrierConnection.m_HSteamNetConnection
                        != connection.m_HSteamNetConnection
                    || !IsExpectedClientHost(
                        carrier.Identity, connection, _clientConfiguration)
                    || carrier.Identity.AuthenticatedSenderId != remoteId)
                {
                    return false;
                }
                identity = carrier.Identity;
                return true;
            }
        }

        private bool IsExactCarrier(
            NativeTransportCarrier carrier,
            HSteamNetConnection connection)
        {
            lock (_gate)
            {
                bool exactHost = _hostCarriers.TryGetValue(
                    connection.m_HSteamNetConnection,
                    out NativeTransportCarrier host)
                    && ReferenceEquals(carrier, host)
                    && carrier.Connection is HSteamNetConnection hostConnection
                    && hostConnection.m_HSteamNetConnection
                        == connection.m_HSteamNetConnection
                    && IsExpectedHostPeer(
                        carrier.Identity,
                        connection,
                        carrier.Identity.AuthenticatedSenderId,
                        _hostConfiguration);
                bool exactClient = IsCurrentClientConnectionLocked(connection)
                    && ReferenceEquals(carrier, _clientHostCarrier)
                    && carrier.Connection is HSteamNetConnection clientConnection
                    && clientConnection.m_HSteamNetConnection
                        == connection.m_HSteamNetConnection
                    && IsExpectedClientHost(
                        carrier.Identity, connection, _clientConfiguration);
                return exactHost || exactClient;
            }
        }

        private static bool IsExpectedHostPeer(
            TrustedTransportIdentity identity,
            HSteamNetConnection connection,
            ulong remoteId,
            SteamworksHostTransportConfiguration configuration)
        {
            return identity != null && configuration != null && remoteId != 0
                && connection.m_HSteamNetConnection != 0
                && !identity.SenderIsHost
                && identity.AuthenticatedSenderId == remoteId
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch == configuration.SessionEpoch;
        }

        private static bool IsExpectedClientHost(
            TrustedTransportIdentity identity,
            HSteamNetConnection connection,
            SteamworksClientTransportConfiguration configuration)
        {
            return identity != null && configuration != null
                && connection.m_HSteamNetConnection != 0
                && identity.SenderIsHost
                && identity.AuthenticatedSenderId == configuration.HostPlatformId
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch == configuration.SessionEpoch;
        }

        private static bool IsWireCategory(WirePayloadCategory category)
            => category is WirePayloadCategory.SessionControl
                or WirePayloadCategory.Authority
                or WirePayloadCategory.ClientIntent
                or WirePayloadCategory.Ready
                or WirePayloadCategory.SnapshotTransfer;

        private static bool SendCanonical(
            HSteamNetConnection connection,
            byte[] bytes)
        {
            const int ReliableNoNagle = 9;
            if (bytes == null || bytes.Length == 0
                || bytes.Length >= MaximumSteamSendBytes)
            {
                return false;
            }
            IntPtr buffer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, buffer, bytes.Length);
                return SteamNetworkingSockets.SendMessageToConnection(
                    connection,
                    buffer,
                    (uint)bytes.Length,
                    ReliableNoNagle,
                    out _) == EResult.k_EResultOK;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private bool IsCurrentClientConnection(HSteamNetConnection connection)
        {
            lock (_gate) return IsCurrentClientConnectionLocked(connection);
        }

        private bool IsCurrentClientConnectionLocked(HSteamNetConnection connection)
            => _clientConnection.HasValue
                && _clientConnection.Value.m_HSteamNetConnection
                    == connection.m_HSteamNetConnection;

        private static ulong RemoteId(
            SteamNetConnectionStatusChangedCallback_t data)
            => data.m_info.m_identityRemote.GetSteamID().m_SteamID;

        private static bool ShouldRemoveCarrier(
            ESteamNetworkingConnectionState state)
            => state is ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_None
                or ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_ClosedByPeer
                or ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_ProblemDetectedLocally;

        private static void Close(HSteamNetConnection connection, string reason)
            => SteamNetworkingSockets.CloseConnection(connection, 0, reason, false);
    }
}
