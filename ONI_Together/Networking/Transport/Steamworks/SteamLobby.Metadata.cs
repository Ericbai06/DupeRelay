using ONI_Together.Diagnostics;
using Steamworks;
using System;

namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks
{
	public static partial class SteamLobby
	{
		private static Callback<LobbyDataUpdate_t> _lobbyDataUpdate;
		private static CSteamID _pendingLobbyData = CSteamID.Nil;
		private static Action<CSteamID, bool> _onLobbyDataReceived;

		private static void InitializeLobbyDataCallback()
			=> _lobbyDataUpdate = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdate);

		internal static bool RequestLobbyMetadata(
			CSteamID lobbyId,
			Action<CSteamID, bool> onReceived)
		{
			if (!SteamManager.Initialized || !lobbyId.IsValid() || onReceived == null)
			{
				onReceived?.Invoke(lobbyId, false);
				return false;
			}

			_pendingLobbyData = lobbyId;
			_onLobbyDataReceived = onReceived;
			if (SteamMatchmaking.RequestLobbyData(lobbyId))
				return true;

			CompleteLobbyDataRequest(false);
			return false;
		}

		private static void OnLobbyDataUpdate(LobbyDataUpdate_t data)
		{
			if (data.m_ulSteamIDLobby == _pendingLobbyData.m_SteamID)
				CompleteLobbyDataRequest(data.m_bSuccess != 0);
		}

		private static void CompleteLobbyDataRequest(bool success)
		{
			CSteamID lobbyId = _pendingLobbyData;
			Action<CSteamID, bool> callback = _onLobbyDataReceived;
			_pendingLobbyData = CSteamID.Nil;
			_onLobbyDataReceived = null;
			callback?.Invoke(lobbyId, success);
		}

		private static void OnLobbyJoinRequested(GameLobbyJoinRequested_t request)
		{
			ProductionLog.Log($"[SteamLobby] Joining lobby invited by {request.m_steamIDFriend}");
			RequestLobbyMetadata(request.m_steamIDLobby, HandleInvitedLobbyMetadata);
		}

		private static void HandleInvitedLobbyMetadata(CSteamID lobbyId, bool success)
		{
			if (!success || !TryGetLobbyPasswordRequirement(lobbyId, out bool requiresPassword))
			{
				ProductionLog.LogWarning($"[SteamLobby] Could not read access metadata for lobby {lobbyId}");
				return;
			}

			// The invite is the UI's to act on, not the transport's: a
			// password-protected lobby needs a prompt, and even an open one
			// should land the player on the page that reports the join. The
			// old behaviour -- auto-join open lobbies, silently drop protected
			// ones -- is kept only for a process with no UI handler installed.
			SteamInviteReceivedHandler handler = _inviteReceivedHandler;
			if (handler != null)
			{
				handler(
					lobbyId.m_SteamID,
					requiresPassword,
					SteamMatchmaking.GetLobbyData(lobbyId, "colony_name"),
					SteamMatchmaking.GetLobbyData(lobbyId, "hostname"));
				return;
			}
			if (requiresPassword)
			{
				ProductionLog.LogWarning(
					"[SteamLobby] Invite requires a password; explicit lobby join is required.");
				return;
			}
			JoinLobby(lobbyId);
		}

		internal static bool TryGetLobbyPasswordRequirement(
			CSteamID lobbyId,
			out bool requiresPassword)
			=> TryParsePasswordRequirement(
				SteamMatchmaking.GetLobbyData(lobbyId, "has_password"),
				out requiresPassword);

		internal static bool TryParsePasswordRequirement(string value, out bool requiresPassword)
		{
			requiresPassword = value == "1";
			return requiresPassword || value == "0";
		}
	}
}
