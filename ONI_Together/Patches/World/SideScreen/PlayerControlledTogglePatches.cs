using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for player-controlled toggle switches using the side screen.
	/// Uses ToggleRequested property to detect if toggle came from a paused request.
	/// </summary>
	[HarmonyPatch(typeof(PlayerControlledToggleSideScreen), "RequestToggle")]
	public static class PlayerControlledToggleSideScreen_RequestToggle_Patch
	{
		public static bool Prefix(PlayerControlledToggleSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(PlayerControlledToggleSideScreen), "Toggle")]
	public static class PlayerControlledToggleSideScreen_Toggle_Patch
	{
		public static bool Prefix(PlayerControlledToggleSideScreen __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
