using System;
using System.Runtime.InteropServices;
using ONI_Together.Diagnostics;
using ONI_Together.Misc;
using ONI_Together.Multiplayer.Integration.Transport;
using Steamworks;

namespace ONI_Together.Networking.Transport.Steam
{
    internal sealed partial class P13SteamworksNativeTransportLifecycle
    {
        private void RegisterHostCarrier(HSteamNetConnection connection, ulong senderId)
        {
            P13SteamworksHostTransportConfiguration configuration;
            IP13NativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _hostConfiguration;
                carriers = _carrierEvents;
                if (_hostCarriers.ContainsKey(connection.m_HSteamNetConnection)) return;
            }
            if (connection.m_HSteamNetConnection == 0 || senderId == 0
                || configuration == null || carriers == null)
            {
                Close(connection, "P13 native identity unavailable");
                return;
            }
            var identity = new TrustedTransportIdentity(
                senderId, senderIsHost: false,
                _connectionGenerations.Next(), configuration.SessionEpoch);
            if (!IsExpectedHostPeer(identity, connection, senderId, configuration))
            {
                Close(connection, "P13 native identity unavailable");
                return;
            }
            var carrier = new P13NativeTransportCarrier(identity, connection);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                Close(connection, "P13 raw-carrier registration rejected");
                return;
            }
            lock (_gate) _hostCarriers[connection.m_HSteamNetConnection] = carrier;
        }

        private void RegisterClientHostCarrier(
            HSteamNetConnection connection,
            ulong remoteId)
        {
            P13SteamworksClientTransportConfiguration configuration;
            IP13NativeCarrierEventSink carriers;
            lock (_gate)
            {
                configuration = _clientConfiguration;
                carriers = _carrierEvents;
                if (_clientHostCarrier != null) return;
            }
            if (configuration == null || carriers == null
                || remoteId != configuration.HostPlatformId)
            {
                Close(connection, "P13 remote host identity rejected");
                return;
            }
            var identity = new TrustedTransportIdentity(
                remoteId, senderIsHost: true,
                _connectionGenerations.Next(), configuration.SessionEpoch);
            if (!IsExpectedClientHost(identity, connection, configuration))
            {
                Close(connection, "P13 remote host identity rejected");
                return;
            }
            var carrier = new P13NativeTransportCarrier(identity, connection);
            if (!carriers.TryRegisterCarrier(carrier))
            {
                Close(connection, "P13 raw-carrier registration rejected");
                return;
            }
            lock (_gate)
            {
                if (!IsCurrentClientConnectionLocked(connection))
                {
                    carriers.TryRemoveCarrier(carrier.Identity);
                    return;
                }
                _clientHostCarrier = carrier;
            }
        }

        private void RemoveHostCarrier(HSteamNetConnection connection)
        {
            P13NativeTransportCarrier carrier = null;
            IP13NativeCarrierEventSink carriers;
            lock (_gate)
            {
                _hostCarriers.TryGetValue(connection.m_HSteamNetConnection, out carrier);
                if (carrier != null)
                    _hostCarriers.Remove(connection.m_HSteamNetConnection);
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
                if (TryReadBytes(message, out byte[] bytes))
                {
                    P13CanonicalWireIngressResult ingress = _ingress.Dispatch(bytes, source);
                    if (ingress == P13CanonicalWireIngressResult.Terminal)
                        ReportTerminal();
                }
            }
            catch (Exception exception)
            {
                ReportTerminal();
                ProductionLog.LogWarning(
                    "[P13/Steam] Native host message rejected: "
                    + exception.GetBaseException().Message);
            }
            finally
            {
                SteamNetworkingMessage_t.Release(pointer);
            }
        }

        private void DispatchClientMessage(IntPtr pointer)
        {
            try
            {
                SteamNetworkingMessage_t message = ReadMessage(pointer);
                if (!TryGetClientHostCarrier(
                        message.m_conn,
                        message.m_identityPeer.GetSteamID64(),
                        out TrustedTransportIdentity source))
                {
                    return;
                }
                if (TryReadBytes(message, out byte[] bytes))
                {
                    P13CanonicalWireIngressResult ingress = _ingress.Dispatch(bytes, source);
                    if (ingress == P13CanonicalWireIngressResult.Terminal)
                        ReportTerminal();
                }
            }
            catch (Exception exception)
            {
                ReportTerminal();
                ProductionLog.LogWarning(
                    "[P13/Steam] Native client message rejected: "
                    + exception.GetBaseException().Message);
            }
            finally
            {
                SteamNetworkingMessage_t.Release(pointer);
            }
        }

        private static SteamNetworkingMessage_t ReadMessage(IntPtr pointer)
            => Marshal.PtrToStructure<SteamNetworkingMessage_t>(pointer);

        private static bool TryReadBytes(
            SteamNetworkingMessage_t message,
            out byte[] bytes)
        {
            bytes = null;
            if (message.m_cbSize <= 0
                || message.m_cbSize > P13WirePayload.MaximumPayloadBytes)
            {
                return false;
            }
            bytes = new byte[message.m_cbSize];
            Marshal.Copy(message.m_pData, bytes, 0, message.m_cbSize);
            return true;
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
                        out P13NativeTransportCarrier carrier)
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
                P13NativeTransportCarrier carrier = _clientHostCarrier;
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
            P13NativeTransportCarrier carrier,
            HSteamNetConnection connection)
        {
            lock (_gate)
            {
                bool exactHost = _hostCarriers.TryGetValue(
                    connection.m_HSteamNetConnection,
                    out P13NativeTransportCarrier host)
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
            P13SteamworksHostTransportConfiguration configuration)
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
            P13SteamworksClientTransportConfiguration configuration)
        {
            return identity != null && configuration != null
                && connection.m_HSteamNetConnection != 0
                && identity.SenderIsHost
                && identity.AuthenticatedSenderId == configuration.HostPlatformId
                && identity.ConnectionGeneration > 0
                && identity.SessionEpoch == configuration.SessionEpoch;
        }

        private static bool IsWireCategory(P13WirePayloadCategory category)
            => category is P13WirePayloadCategory.SessionControl
                or P13WirePayloadCategory.Authority
                or P13WirePayloadCategory.ClientIntent
                or P13WirePayloadCategory.Ready;

        private static bool SendCanonical(
            HSteamNetConnection connection,
            byte[] bytes)
        {
            const int ReliableNoNagle = 9;
            if (bytes == null || bytes.Length == 0
                || bytes.Length >= Utils.MaxSteamNetworkingSocketsMessageSizeSend)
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
