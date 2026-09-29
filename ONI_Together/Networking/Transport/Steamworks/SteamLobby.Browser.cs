using System;
using System.Collections.Generic;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
    public static partial class SteamLobby
    {
        private static CallResult<LobbyMatchList_t> _lobbyListResult;
        private static Action<List<LobbyListEntry>> _onLobbyListReceived;
        private static readonly LobbyGameInfoRefreshGate GameInfoRefresh = new();
        private static bool _hostWorldReady;

        internal static void MarkHostWorldReady()
        {
            _hostWorldReady = true;
            RefreshGameInfo();
        }

        internal static void RefreshGameInfo()
        {
            if (!_hostWorldReady || !IsLocalLobbyOwner()
                || Game.Instance == null || SaveGame.Instance == null) return;
            try
            {
                string colony = SaveGame.Instance.BaseName;
                int cycle = GameClock.Instance?.GetCycle() ?? 0;
                int alive = global::Components.LiveMinionIdentities?.Count ?? 0;
                int total = global::Components.MinionIdentities?.Count ?? 0;
                string signature = colony + "|" + cycle + "|" + alive + "|" + total;
                double now = (double)System.Diagnostics.Stopwatch.GetTimestamp()
                    / System.Diagnostics.Stopwatch.Frequency;
                if (!GameInfoRefresh.ShouldPublish(CurrentLobby.m_SteamID, signature, now)) return;
                SteamMatchmaking.SetLobbyData(CurrentLobby, "colony_name", colony);
                SteamMatchmaking.SetLobbyData(CurrentLobby, "cycle", cycle.ToString());
                SteamMatchmaking.SetLobbyData(CurrentLobby, "duplicant_alive", alive.ToString());
                SteamMatchmaking.SetLobbyData(CurrentLobby, "duplicant_count", total.ToString());
            }
            catch (Exception exception)
            {
                ONI_Together.Diagnostics.ProductionLog.LogWarning(
                    "[SteamLobby] Game-info update failed: " + exception.Message);
            }
        }

        public static void RequestLobbyList(Action<List<LobbyListEntry>> onComplete)
        {
            if (!SteamManager.Initialized)
            {
                onComplete?.Invoke(new List<LobbyListEntry>());
                return;
            }
            _onLobbyListReceived = onComplete;
            SteamMatchmaking.AddRequestLobbyListStringFilter(
                "game_id", "oni_multiplayer", ELobbyComparison.k_ELobbyComparisonEqual);
            _lobbyListResult = CallResult<LobbyMatchList_t>.Create(OnLobbyListReceived);
            _lobbyListResult.Set(SteamMatchmaking.RequestLobbyList());
        }

        private static void OnLobbyListReceived(LobbyMatchList_t result, bool ioFailure)
        {
            var lobbies = new List<LobbyListEntry>();
            if (!ioFailure)
            {
                for (int index = 0; index < result.m_nLobbiesMatching; index++)
                {
                    CSteamID lobby = SteamMatchmaking.GetLobbyByIndex(index);
                    if (lobby.IsValid()) TryAddLobbyListEntry(lobby, lobbies);
                }
            }
            _onLobbyListReceived?.Invoke(lobbies);
            _onLobbyListReceived = null;
        }

        private static void TryAddLobbyListEntry(CSteamID lobby, List<LobbyListEntry> lobbies)
        {
            string hostText = SteamMatchmaking.GetLobbyData(lobby, "host");
            ulong.TryParse(hostText, out ulong hostId);
            CSteamID host = new CSteamID(hostId);
            bool friend = host.IsValid()
                && SteamFriends.HasFriend(host, EFriendFlags.k_EFriendFlagImmediate);
            bool privateLobby = SteamMatchmaking.GetLobbyData(lobby, "visibility") == "private";
            if (privateLobby && !friend) return;
            var entry = new LobbyListEntry
            {
                LobbyId = lobby.m_SteamID,
                HostSteamId = hostId,
                LobbyName = SteamMatchmaking.GetLobbyData(lobby, "name"),
                HostName = GetHostName(lobby, host, friend),
                PlayerCount = SteamMatchmaking.GetNumLobbyMembers(lobby),
                MaxPlayers = SteamMatchmaking.GetLobbyMemberLimit(lobby),
                HasPassword = SteamMatchmaking.GetLobbyData(lobby, "has_password") == "1",
                IsFriend = friend,
                IsPrivate = privateLobby,
                IsLan = false,
                LanAddress = string.Empty,
                PingMs = -1,
                ColonyName = SteamMatchmaking.GetLobbyData(lobby, "colony_name"),
                Cycle = ParseInt(lobby, "cycle"),
                DuplicantAlive = ParseInt(lobby, "duplicant_alive"),
                DuplicantTotal = ParseInt(lobby, "duplicant_count")
            };
            entry.LobbyName = string.IsNullOrEmpty(entry.LobbyName)
                ? "Unnamed Lobby" : entry.LobbyName;
            entry.ColonyName = string.IsNullOrEmpty(entry.ColonyName)
                ? "---" : entry.ColonyName;
            lobbies.Add(entry);
        }

        private static int ParseInt(CSteamID lobby, string key)
            => int.TryParse(SteamMatchmaking.GetLobbyData(lobby, key), out int value)
                ? value : 0;

        private static string GetHostName(CSteamID lobby, CSteamID host, bool friend)
        {
            if (friend) return SteamFriends.GetFriendPersonaName(host);
            string hostName = SteamMatchmaking.GetLobbyData(lobby, "hostname");
            return string.IsNullOrWhiteSpace(hostName)
                ? "Unknown Host" : TruncateHostName(hostName);
        }

        private static string TruncateHostName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Unknown Host";
            const int maximumCharacters = 24;
            return value.Length <= maximumCharacters
                ? value
                : value.Substring(0, maximumCharacters);
        }
    }
}
