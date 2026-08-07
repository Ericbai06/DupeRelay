using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for LogicAlarm (Automated Notifier) and AlarmSideScreen
	/// </summary>

	/// <summary>
	/// Sync AlarmSideScreen.OnEndEditName (when user edits notification name)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.OnEndEditName))]
	public static class AlarmSideScreen_OnEndEditName_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
				using var _ = Profiler.Scope();

					return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.OnEndEditTooltip (when user edits notification tooltip)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.OnEndEditTooltip))]
	public static class AlarmSideScreen_OnEndEditTooltip_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
				using var _ = Profiler.Scope();

					return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.TogglePause
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.TogglePause))]
	public static class AlarmSideScreen_TogglePause_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
				using var _ = Profiler.Scope();

					return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.ToggleZoom
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.ToggleZoom))]
	public static class AlarmSideScreen_ToggleZoom_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance)
		{
				using var _ = Profiler.Scope();

					return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync AlarmSideScreen.SelectType (notification type selection)
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.SelectType))]
	public static class AlarmSideScreen_SelectType_Patch
	{
			public static bool Prefix(AlarmSideScreen __instance, NotificationType type)
		{
				using var _ = Profiler.Scope();

					return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Force AlarmSideScreen to refresh from component values when SetTarget is called.
	/// </summary>
	[HarmonyPatch(typeof(AlarmSideScreen), nameof(AlarmSideScreen.SetTarget))]
	public static class AlarmSideScreen_SetTarget_Patch
	{
		public static void Postfix(AlarmSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetAlarm == null) return;

			// Force update visuals from current component values
			__instance.UpdateVisuals();
			__instance.RefreshToggles();
		}
	}
}
