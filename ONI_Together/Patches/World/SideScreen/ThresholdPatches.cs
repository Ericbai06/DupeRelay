using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for threshold side screens (temperature, pressure, gas sensors, etc.)
	/// </summary>

	/// <summary>
	/// Sync threshold value changes (e.g., temperature/pressure sensors)
	/// </summary>
	[HarmonyPatch(typeof(ThresholdSwitchSideScreen), nameof(ThresholdSwitchSideScreen.UpdateThresholdValue))]
	public static class ThresholdSwitchSideScreen_UpdateThresholdValue_Patch
	{
		public static bool Prefix(ThresholdSwitchSideScreen __instance, float newValue)
		{
			using var _ = Profiler.Scope();

			if (ThresholdSwitchSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.target == null) return false;

			return SideScreenSyncHelper.SyncThresholdChange(
				__instance.target, newValue);
		}
	}

	/// <summary>
	/// Sync threshold direction changes (above/below)
	/// </summary>
	[HarmonyPatch(typeof(ThresholdSwitchSideScreen), nameof(ThresholdSwitchSideScreen.OnConditionButtonClicked))]
	public static class ThresholdSwitchSideScreen_OnConditionButtonClicked_Patch
	{
		public static bool Prefix(ThresholdSwitchSideScreen __instance, bool activate_above_threshold)
		{
			using var _ = Profiler.Scope();

			if (ThresholdSwitchSideScreen_SetTarget_Patch.IsSettingTarget)
				return true;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.target == null) return false;

			return SideScreenSyncHelper.SyncThresholdDirection(
				__instance.target, activate_above_threshold);
		}
	}

	[HarmonyPatch(typeof(ThresholdSwitchSideScreen), nameof(ThresholdSwitchSideScreen.SetTarget))]
	public static class ThresholdSwitchSideScreen_SetTarget_Patch
	{
		internal static bool IsSettingTarget;

		public static void Prefix()
		{
			IsSettingTarget = true;
		}

		public static void Postfix(ThresholdSwitchSideScreen __instance, GameObject new_target)
		{
			using var _ = Profiler.Scope();

			IsSettingTarget = false;
		}

		public static System.Exception Finalizer(System.Exception __exception)
		{
			IsSettingTarget = false;
			return __exception;
		}
	}
}
