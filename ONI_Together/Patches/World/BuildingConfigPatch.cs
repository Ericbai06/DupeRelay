using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	public static class BuildingConfigPatch
	{
		// Sync Logic Switches (User Toggles) - patch LogicSwitch.Toggle()
		// Toggle is called by ToggledByPlayer() when the player clicks the switch
		[HarmonyPatch(typeof(LogicSwitch), "Toggle")]
		public static class LogicSwitchTogglePatch
		{
			public static bool Prefix(LogicSwitch __instance)
			{
				using var _ = Profiler.Scope();
				return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
			}
		}

		// Sync Valve Flow
		[HarmonyPatch(typeof(Valve), "ChangeFlow")]
		public static class ValvePatch
		{
			public static bool Prefix(Valve __instance, float amount)
			{
				using var _ = Profiler.Scope();

				return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
			}
		}

		/*
		// Sync Slider Side Screen (Batteries, Sensors, etc.)
		// [HarmonyPatch(typeof(SingleSliderSideScreen), "OnRelease")] // Method not found
		public static class SingleSliderSideScreenPatch
		{
				public static void Postfix(SingleSliderSideScreen __instance)
				{
						// ... implementation ...
				}
		}
		*/

	}
}
