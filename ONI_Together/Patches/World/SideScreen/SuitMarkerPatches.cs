using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for SuitMarker (checkpoint) clearance settings synchronization.
	/// Controls whether duplicants can traverse only when suit locker room is available.
	/// </summary>

	[HarmonyPatch(typeof(SuitMarker), "OnEnableTraverseIfUnequipAvailable")]
	public static class SuitMarker_OnEnableTraverse_Patch
	{
		public static bool Prefix(SuitMarker __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(SuitMarker), "OnDisableTraverseIfUnequipAvailable")]
	public static class SuitMarker_OnDisableTraverse_Patch
	{
		public static bool Prefix(SuitMarker __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
