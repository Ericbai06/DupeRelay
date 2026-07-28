using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;
using System;

namespace ONI_Together.Patches
{
	[HarmonyPatch(typeof(SpeedControlScreen))]
	public static class SpeedControlScreen_SendSpeedPacketPatch
	{
		public static bool IsSyncing = false;
		internal static bool SafetyFreezeActive;

		private static bool ShouldPassThrough()
			=> !MultiplayerSession.InSession || IsSyncing || SafetyFreezeActive;

		[HarmonyPatch("SetSpeed")]
		[HarmonyPrefix]
		public static bool SetSpeed_Prefix(int Speed)
			=> CaptureOrPassThrough((SpeedChangePacket.SpeedState)Speed);

		[HarmonyPatch(nameof(SpeedControlScreen.TogglePause))]
		[HarmonyPrefix]
		public static bool TogglePause_Prefix(SpeedControlScreen __instance)
			=> CaptureOrPassThrough(__instance.IsPaused
				? (SpeedChangePacket.SpeedState)__instance.GetSpeed()
				: SpeedChangePacket.SpeedState.Paused);

		[HarmonyPatch(nameof(SpeedControlScreen.Unpause))]
		[HarmonyPrefix]
		public static bool Unpause_Prefix(SpeedControlScreen __instance)
			=> CaptureOrPassThrough(
				(SpeedChangePacket.SpeedState)__instance.GetSpeed());

		[HarmonyPatch(nameof(SpeedControlScreen.Pause))]
		[HarmonyPrefix]
		public static bool Pause_Prefix(bool isCrashed = false)
			=> isCrashed || CaptureOrPassThrough(SpeedChangePacket.SpeedState.Paused);

		private static bool CaptureOrPassThrough(SpeedChangePacket.SpeedState speed)
		{
			if (ShouldPassThrough())
				return true;
			if (DeterministicGameplayCoroutineScheduler.IsAdvancing
			    || DeterministicPresentationContext.Active
			    || SpeedChangePacket.IsBarrierPauseLocked)
				return false;
			try
			{
				ReadyManager.ClearAutomaticPauseOwnership();
				SpeedChangePacket.SubmitLocalChange(speed);
				DebugConsole.Log($"[SpeedControl] Submitted deterministic speed change: {speed}");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[SpeedControlPatch] {ex}");
			}
			return false;
		}
	}
}
