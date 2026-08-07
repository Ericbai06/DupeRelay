using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for space/DLC buildings: GeoTuner, MissileLauncher, Gantry
	/// </summary>

	[HarmonyPatch(typeof(GeoTuner.Instance), nameof(GeoTuner.Instance.AssignFutureGeyser))]
	public static class GeoTuner_Instance_AssignFutureGeyser_Patch
	{
		public static bool Prefix(GeoTuner.Instance __instance, Geyser newFutureGeyser)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(GeoTunerSideScreen), nameof(GeoTunerSideScreen.SetTarget))]
	public static class GeoTunerSideScreen_SetTarget_Patch
	{
		public static void Postfix(GeoTunerSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetGeotuner == null) return;
			__instance.RefreshOptions();
		}
	}

	[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.ChangeAmmunition))]
	public static class MissileLauncher_Instance_ChangeAmmunition_Patch
	{
		public static bool Prefix(MissileLauncher.Instance __instance, Tag tag, bool allowed)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(MissileSelectionSideScreen), nameof(MissileSelectionSideScreen.SetTarget))]
	public static class MissileSelectionSideScreen_SetTarget_Patch
	{
		public static void Postfix(MissileSelectionSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetMissileLauncher == null) return;
			__instance.Refresh();
		}
	}

	[HarmonyPatch(typeof(Gantry), nameof(Gantry.Toggle))]
	public static class Gantry_Toggle_Patch
	{
		public static bool Prefix(Gantry __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
