using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for Comet Detector (Space Scanner) synchronization.
	/// Handles both DLC (ClusterCometDetector) and base game (CometDetector).
	/// </summary>

	// ==================== DLC (Spaced Out) Patches ====================

	/// <summary>
	/// Patch for ClusterCometDetector state changes (meteors, ballistic, rocket tracking)
	/// </summary>
	[HarmonyPatch(typeof(ClusterCometDetector.Instance), nameof(ClusterCometDetector.Instance.SetDetectorState))]
	public static class ClusterCometDetector_SetDetectorState_Patch
	{
		public static bool Prefix(ClusterCometDetector.Instance __instance, ClusterCometDetector.Instance.ClusterCometDetectorState newState)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	/// <summary>
	/// Patch for ClusterCometDetector clustercraft target (which rocket to track)
	/// </summary>
	[HarmonyPatch(typeof(ClusterCometDetector.Instance), nameof(ClusterCometDetector.Instance.SetClustercraftTarget))]
	public static class ClusterCometDetector_SetClustercraftTarget_Patch
	{
		public static bool Prefix(ClusterCometDetector.Instance __instance, Clustercraft target)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}

	// ==================== Base Game Patches ====================

	/// <summary>
	/// Patch for CometDetector target craft (base game - non-DLC)
	/// </summary>
	[HarmonyPatch(typeof(CometDetector.Instance), nameof(CometDetector.Instance.SetTargetCraft))]
	public static class CometDetector_SetTargetCraft_Patch
	{
		public static bool Prefix(CometDetector.Instance __instance, LaunchConditionManager target)
		{
			using var _ = Profiler.Scope();

			return !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings);
		}
	}
}
