using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Small miscellaneous building patches: Automatable, DirectionControl, IceMachine, BottleEmptier
	/// </summary>

	[HarmonyPatch(typeof(BottleEmptier), nameof(BottleEmptier.OnChangeAllowManualPumpingStationFetching))]
	public static class BottleEmptier_ManualPump_Patch
	{
		public static bool Prefix(BottleEmptier __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(Automatable), nameof(Automatable.SetAutomationOnly))]
	public static class Automatable_SetAutomationOnly_Patch
	{
		public static bool Prefix(Automatable __instance, bool only)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(DirectionControl), nameof(DirectionControl.SetAllowedDirection))]
	public static class DirectionControl_SetAllowedDirection_Patch
	{
		public static bool Prefix(DirectionControl __instance, WorkableReactable.AllowedDirection new_direction)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(IceMachine), nameof(IceMachine.OnOptionSelected))]
	public static class IceMachine_OnOptionSelected_Patch
	{
		public static bool Prefix(IceMachine __instance, FewOptionSideScreen.IFewOptionSideScreen.Option option)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
