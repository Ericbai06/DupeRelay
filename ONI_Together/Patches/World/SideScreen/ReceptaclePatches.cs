using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Networking;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	    [HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.CreateOrder))]
	public static class SingleEntityReceptacle_CreateOrder_Patch
	{
		public static bool Prefix(SingleEntityReceptacle __instance, Tag entityTag, Tag additionalFilterTag)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.IsNullOrDestroyed()) return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("ReceptacleOrder"),
				Value = 0,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.String,
				StringValue = entityTag.IsValid ? entityTag.Name : "",
				SecondaryStringValue = additionalFilterTag.IsValid ? additionalFilterTag.Name : ""
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.receptacle-order", target, packet);
        }
    }

	[HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.CancelActiveRequest))]
	public static class SingleEntityReceptacle_CancelActiveRequest_Patch
	{
		public static bool Prefix(SingleEntityReceptacle __instance)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			if (__instance.IsNullOrDestroyed()) return false;

			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject, CommandScope.Building, out SyncTargetId target))
				return false;

			var packet = new ONI_Together.Multiplayer.Integration.Modules.World.NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("ReceptacleCancelRequest"),
				Value = 1f,
				ConfigType = ONI_Together.Multiplayer.GameBridge.World.BuildingConfigurationKind.Boolean
			};

			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.receptacle-cancel", target, packet);
        }
    }
}
