using ONI_Together.Diagnostics;
using Steamworks;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
	public static class SteamRichPresence
	{
		public static void SetStatus(string status)
		{
			if (!SteamManager.Initialized)
			{
				ProductionLog.LogWarning("SteamRichPresence: Not initialized.");
				return;
			}

			SteamFriends.SetRichPresence("gamestatus", status);
			ProductionLog.Log($"SteamRichPresence: Status set to \"{status}\"");
		}

		public static void Clear()
		{
			if (!SteamManager.Initialized)
			{
				ProductionLog.LogWarning("SteamRichPresence: Not initialized.");
				return;
			}

			SteamFriends.ClearRichPresence();
			ProductionLog.Log("SteamRichPresence: Cleared.");
		}

		public static void SetLobbyInfo(CSteamID lobby, string status)
		{
			SteamFriends.ClearRichPresence();

			SteamFriends.SetRichPresence("gamestatus", "In Multiplayer Lobby");
			SteamFriends.SetRichPresence("steam_display", "Lobby");
			SteamFriends.SetRichPresence("steam_player_group", SteamLobby.CurrentLobby.ToString());
			int group_size = SteamMatchmaking.GetNumLobbyMembers(SteamLobby.CurrentLobby);
			SteamFriends.SetRichPresence("steam_player_group_size", $"{group_size}");

		}
	}
}
