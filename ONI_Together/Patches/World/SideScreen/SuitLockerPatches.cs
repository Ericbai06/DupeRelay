using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for Suit Locker (atmo suit, jet suit lockers) synchronization.
	/// </summary>

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.ConfigRequestSuit))]
	public static class SuitLocker_ConfigRequestSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.ConfigNoSuit))]
	public static class SuitLocker_ConfigNoSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.DropSuit))]
	public static class SuitLocker_DropSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
