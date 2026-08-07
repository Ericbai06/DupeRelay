using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for filter side screens (FilterSideScreen, TreeFilterable)
	/// </summary>

	/// <summary>
	/// Sync filter element selection
	/// </summary>
	[HarmonyPatch(typeof(FilterSideScreen), nameof(FilterSideScreen.SetFilterTag))]
	public static class FilterSideScreen_SetFilterTag_Patch
	{
		public static bool Prefix(FilterSideScreen __instance, Tag tag)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync storage filter add tag
	/// </summary>
	[HarmonyPatch(typeof(TreeFilterable), nameof(TreeFilterable.AddTagToFilter))]
	public static class TreeFilterable_AddTagToFilter_Patch
	{
		public static bool Prefix(TreeFilterable __instance, Tag t)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Sync storage filter remove tag
	/// </summary>
	[HarmonyPatch(typeof(TreeFilterable), nameof(TreeFilterable.RemoveTagFromFilter))]
	public static class TreeFilterable_RemoveTagFromFilter_Patch
	{
		public static bool Prefix(TreeFilterable __instance, Tag t)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
