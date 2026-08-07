using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for FlatTagFilterable synchronization.
	/// Used for meteor type selection on Missile Launcher and other buildings with tag filters.
	/// </summary>

	[HarmonyPatch(typeof(FlatTagFilterable), nameof(FlatTagFilterable.ToggleTag))]
	public static class FlatTagFilterable_ToggleTag_Patch
	{
		public static bool Prefix(FlatTagFilterable __instance, Tag tag)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
