using HarmonyLib;
using ProductionLog = ONI_Together.Diagnostics.ProductionLog;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using System;

namespace ONI_Together.Patches
{
	[HarmonyPatch(typeof(SpeedControlScreen))]
	public static class SpeedControlScreen_SendSpeedPacketPatch
	{
		private static bool ShouldPassThrough()
			=> !MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				out RuntimeSessionStatus status) || !status.IsRoleBound;

		[HarmonyPatch("SetSpeed")]
		[HarmonyPrefix]
		public static bool SetSpeed_Prefix(int Speed)
			=> CaptureOrPassThrough(
				"world.speed.set", (GameplaySpeed)Speed);

		[HarmonyPatch(nameof(SpeedControlScreen.TogglePause))]
		[HarmonyPrefix]
		public static bool TogglePause_Prefix(SpeedControlScreen __instance)
			=> CaptureOrPassThrough("world.speed.toggle-pause", __instance.IsPaused
				? (GameplaySpeed)__instance.GetSpeed()
				: GameplaySpeed.Paused);

		[HarmonyPatch(nameof(SpeedControlScreen.Unpause))]
		[HarmonyPrefix]
		public static bool Unpause_Prefix(SpeedControlScreen __instance)
			=> CaptureOrPassThrough(
				"world.speed.unpause",
				(GameplaySpeed)__instance.GetSpeed());

		[HarmonyPatch(nameof(SpeedControlScreen.Pause))]
		[HarmonyPrefix]
		public static bool Pause_Prefix(bool isCrashed = false)
			=> isCrashed || CaptureOrPassThrough(
				"world.speed.pause", GameplaySpeed.Paused);

		private static bool CaptureOrPassThrough(
			string targetId,
			GameplaySpeed speed)
		{
			if (ShouldPassThrough())
				return true;
			try
			{
				if (WorldProposalSubmission.SubmitGameplaySpeed(
					    targetId, speed))
					return true;
				ProductionLog.Log($"[SpeedControl] Submitted deterministic speed change: {speed}");
			}
			catch (Exception ex)
			{
				ProductionLog.LogError($"[SpeedControlPatch] {ex}");
			}
			return false;
		}
	}
}
