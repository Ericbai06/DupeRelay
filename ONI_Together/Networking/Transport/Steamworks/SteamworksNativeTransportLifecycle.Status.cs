using System.Collections.Generic;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Steamworks;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam
{
    internal sealed partial class SteamworksNativeTransportLifecycle
    {
        IReadOnlyList<NativeTransportPlayerStatus>
            INativeTransportStatusSource.CapturePlayers()
            => CapturePlayers();

        private IReadOnlyList<NativeTransportPlayerStatus> CapturePlayers()
        {
            Dictionary<ulong, HSteamNetConnection> connections =
                CapturePlayerConnections();
            List<CSteamID> members = SteamLobby.GetAllLobbyMembers();
            ulong localId = SteamManager.Initialized
                ? SteamUser.GetSteamID().m_SteamID
                : 0;
            if (members.Count == 0 && localId != 0)
                members.Add(new CSteamID(localId));
            AddExpectedRemoteMember(members);
            var players = new List<NativeTransportPlayerStatus>(members.Count);
            foreach (CSteamID member in members)
                players.Add(CapturePlayer(member, localId, connections));
            return players;
        }

        private static NativeTransportPlayerStatus CapturePlayer(
            CSteamID member,
            ulong localId,
            IReadOnlyDictionary<ulong, HSteamNetConnection> connections)
        {
            ulong memberId = member.m_SteamID;
            bool local = memberId == localId;
            connections.TryGetValue(memberId, out HSteamNetConnection connection);
            return new NativeTransportPlayerStatus(
                SteamPlayerName(member, local),
                local ? 0 : ReadLatency(connection),
                local,
                memberId == SteamLobby.CurrentHostPlatformId,
                local ? "Connected" : ReadConnectionState(connection));
        }

        private Dictionary<ulong, HSteamNetConnection> CapturePlayerConnections()
        {
            var connections = new Dictionary<ulong, HSteamNetConnection>();
            lock (_gate)
            {
                foreach (NativeTransportCarrier carrier in _hostCarriers.Values)
                {
                    if (carrier.Connection is HSteamNetConnection connection)
                        connections[carrier.Identity.AuthenticatedSenderId] = connection;
                }
                if (_clientConnection.HasValue && _clientConfiguration != null)
                {
                    connections[_clientConfiguration.HostPlatformId] =
                        _clientConnection.Value;
                }
            }
            return connections;
        }

        private void AddExpectedRemoteMember(List<CSteamID> members)
        {
            ulong hostId;
            lock (_gate) hostId = _clientConfiguration?.HostPlatformId ?? 0;
            if (hostId != 0 && !members.Exists(member => member.m_SteamID == hostId))
                members.Add(new CSteamID(hostId));
        }

        private static string SteamPlayerName(CSteamID member, bool local)
        {
            string name = local
                ? SteamFriends.GetPersonaName()
                : SteamFriends.GetFriendPersonaName(member);
            return string.IsNullOrWhiteSpace(name)
                ? "Steam " + member.m_SteamID
                : name;
        }

        private static int? ReadLatency(HSteamNetConnection connection)
        {
            if (connection.m_HSteamNetConnection == 0) return null;
            var status = new SteamNetConnectionRealTimeStatus_t();
            var lane = new SteamNetConnectionRealTimeLaneStatus_t();
            EResult result = SteamNetworkingSockets.GetConnectionRealTimeStatus(
                connection,
                ref status,
                0,
                ref lane);
            return result == EResult.k_EResultOK && status.m_nPing >= 0
                ? status.m_nPing
                : null;
        }

        private static string ReadConnectionState(HSteamNetConnection connection)
        {
            if (connection.m_HSteamNetConnection == 0) return "Connecting";
            return SteamNetworkingSockets.GetConnectionInfo(
                    connection, out SteamNetConnectionInfo_t info)
                && info.m_eState == ESteamNetworkingConnectionState
                    .k_ESteamNetworkingConnectionState_Connected
                ? "Connected"
                : "Connecting";
        }
    }
}
