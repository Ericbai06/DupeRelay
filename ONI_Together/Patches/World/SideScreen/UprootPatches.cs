using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Networking;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Uprootable), nameof(Uprootable.MarkForUproot))]
	public static class Uprootable_MarkForUproot_Patch
	{
		public static bool Prefix(Uprootable __instance)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.IsNullOrDestroyed()) return false;

			return Send(__instance);
		}

		private static bool Send(Uprootable uprootable)
		{
			if (!NativeWorldProposalTargetCapture.TryCapture(
					uprootable.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			int cell = Grid.PosToCell(uprootable.gameObject);

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = cell,
				ConfigHash = NetworkingHash.ForConfigKey("UprootPlant"),
				Value = 1f,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Boolean
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.uproot", target, packet);
		}
	}
}
