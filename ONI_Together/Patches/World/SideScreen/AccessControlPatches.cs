using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for AccessControl (door permissions) synchronization
	/// </summary>

	[HarmonyPatch(typeof(AccessControl), nameof(AccessControl.SetDefaultPermission))]
	public static class AccessControl_SetDefaultPermission_Patch
	{
		public static bool Prefix(AccessControl __instance, Tag groupTag, AccessControl.Permission permission)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(AccessControl), nameof(AccessControl.SetPermission), typeof(MinionAssignablesProxy), typeof(AccessControl.Permission))]
	public static class AccessControl_SetPermission_Patch
	{
		public static bool Prefix(AccessControl __instance, MinionAssignablesProxy key, AccessControl.Permission permission)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(AccessControl), nameof(AccessControl.ClearPermission), typeof(MinionAssignablesProxy))]
	public static class AccessControl_ClearPermission_Patch
	{
		public static bool Prefix(AccessControl __instance, MinionAssignablesProxy key)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Patch for robot tag-based permissions (FetchDrone, ScoutRover, MorbRover)
	/// </summary>
	[HarmonyPatch(typeof(AccessControl), nameof(AccessControl.SetPermission), typeof(Tag), typeof(AccessControl.Permission))]
	public static class AccessControl_SetPermission_Robot_Patch
	{
		public static bool Prefix(AccessControl __instance, Tag gameTag, AccessControl.Permission permission)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Patch for clearing robot permissions (reset to default)
	/// </summary>
	[HarmonyPatch(typeof(AccessControl), nameof(AccessControl.ClearPermission), typeof(Tag), typeof(Tag))]
	public static class AccessControl_ClearPermission_Robot_Patch
	{
		public static bool Prefix(AccessControl __instance, Tag tag, Tag default_key)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
