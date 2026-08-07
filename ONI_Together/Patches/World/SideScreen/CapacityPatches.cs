using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for capacity control side screens (batteries, gas reservoirs, etc.)
	/// </summary>

	/// <summary>
	/// Sync capacity changes from CapacityControlSideScreen
	/// </summary>
	[HarmonyPatch(typeof(CapacityControlSideScreen), nameof(CapacityControlSideScreen.UpdateMaxCapacity))]
	public static class CapacityControlSideScreen_UpdateMaxCapacity_Patch
	{
		private static readonly ConditionalWeakTable<CapacityControlSideScreen, SideScreenTarget> Targets = new();

		internal static void Bind(CapacityControlSideScreen screen, GameObject target)
		{
			Targets.Remove(screen);
			Targets.Add(screen, new SideScreenTarget { GameObject = target });
		}

		internal static void Unbind(CapacityControlSideScreen screen) => Targets.Remove(screen);

		public static bool Prefix(CapacityControlSideScreen __instance, float newValue)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.target == null) return false;

			if (!Targets.TryGetValue(__instance, out SideScreenTarget target))
				return false;
			return SideScreenSyncHelper.SyncCapacityChange(target.GameObject, newValue);
		}
	}

	[HarmonyPatch(typeof(CapacityControlSideScreen), nameof(CapacityControlSideScreen.SetTarget))]
	public static class CapacityControlSideScreen_SetTarget_Patch
	{
		public static void Prefix(CapacityControlSideScreen __instance)
			=> CapacityControlSideScreen_UpdateMaxCapacity_Patch.Unbind(__instance);

		public static void Postfix(CapacityControlSideScreen __instance, GameObject new_target)
		{
			using var _ = Profiler.Scope();

			if (new_target == null) return;
			CapacityControlSideScreen_UpdateMaxCapacity_Patch.Bind(__instance, new_target);
		}
	}
}
