using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
    /// <summary>
    /// Patches for Artable (painting/sculpture) selection synchronization
    /// </summary>
	[HarmonyPatch(typeof(Artable), nameof(Artable.SetUserChosenTargetState))]
	public static class Artable_SetUserChosenTargetState_Patch
	{
		public static bool Prefix(Artable __instance, string stageID)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(Artable), nameof(Artable.SetDefault))]
	public static class Artable_SetDefault_Patch
	{
		public static bool Prefix(Artable __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
