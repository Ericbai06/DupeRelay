using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration.Modules.World;
using ONI_Together.Patches.World;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	[HarmonyPatch(typeof(Door), nameof(Door.OrderUnseal))]
	public static class Door_OrderUnseal_Patch
	{
		internal const string ConfigKey = "DoorUnseal";
		internal static readonly int ConfigHash = NetworkingHash.ForConfigKey(ConfigKey);

		public static bool Prefix(Door __instance)
		{
			using var profiler = Profiler.Scope();

			if (!ShouldOrderUnseal(__instance)) return false;
			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out _))
				return true;
			if (!NativeWorldProposalTargetCapture.TryCapture(
					__instance.gameObject,
					CommandScope.Building,
					out SyncTargetId target))
				return false;
			var intent = new NativeBuildingConfigurationIntent
			{
				Target = target,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = ConfigHash,
				ConfigType = BuildingConfigurationKind.Boolean,
				Value = 1f
			};
			return WorldProposalSubmission.SubmitBuildingConfiguration(
				"world.config.door-unseal", target, intent);
		}

		internal static bool ShouldOrderUnseal(Door door)
		{
			return door != null &&
			       door.isSealed &&
			       door.controller != null &&
			       door.controller.IsInsideState(door.controller.sm.Sealed.closed);
		}
	}

}
