using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using System;
using Shared.Profiling;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(typeof(GameClock))]
	public static class GameClockPatch
	{
		public static bool allowAddTimeForSetTime = false;

		private static float _lastSentTime = 0f;

		[HarmonyPatch(nameof(GameClock.OnPrefabInit))]
		[HarmonyPostfix]
		public static void OnPrefabInit_Postfix(GameClock __instance)
		{
			// Initialize as what the game starts at.
			_lastSentTime = __instance.GetTime();
        }

		[HarmonyPatch(nameof(GameClock.OnDeserialized))]
		[HarmonyPostfix]
		public static void OnDeserialized_Postfix(GameClock __instance)
		{
            // Save loaded
			_lastSentTime = __instance.GetTime();
        }

		// Prevent clients from running AddTime
		[HarmonyPatch(nameof(GameClock.AddTime))]
		[HarmonyPrefix]
		public static bool AddTime_Prefix()
		{
			using var _ = Profiler.Scope();

			try
			{
				if (!MultiplayerSession.InSession)
					return true;

				if (MultiplayerSession.IsClient && !allowAddTimeForSetTime)
					return false;

				return true;
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[GameClockPatch.AddTime_Prefix] {ex}");
				return true;
			}
		}

		[HarmonyPatch(nameof(GameClock.AddTime))]
		[HarmonyPostfix]
		public static void AddTime_Postfix(GameClock __instance)
		{
			using var _ = Profiler.Scope();

			try
			{
				if (!MultiplayerSession.InSession || !MultiplayerSession.IsHost)
					return;

				float currentTime = __instance.GetTime();
				// 1. Broadcast world time every 1s
				if (currentTime - _lastSentTime >= 1f)
				{
					_lastSentTime = currentTime;

					PacketSender.SendToAllClients(new WorldCyclePacket
					{
						Cycle = __instance.GetCycle(),
						CycleTime = __instance.GetTimeSinceStartOfCycle(),
						HostSimTick = PresentationTickClock.CurrentTick,
						Revision = NetworkIdentityRegistry.NextAuthorityRevision()
					}, PacketSendMode.Unreliable);
				}

			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[GameClockPatch.AddTime_Postfix] {ex}");
			}
		}

	}
}
