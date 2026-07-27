using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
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
			using var _ = Profiler.Scope();

			if (!ShouldOrderUnseal(__instance)) return false;
			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = ConfigHash,
				ConfigType = BuildingConfigType.Boolean,
				Value = 1f
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}

		internal static bool ShouldOrderUnseal(Door door)
		{
			return door != null &&
			       door.isSealed &&
			       door.controller != null &&
			       door.controller.IsInsideState(door.controller.sm.Sealed.closed);
		}
	}

	/// <summary>
	/// Patches for door state synchronization
	/// </summary>

	/// <summary>
	/// Sync door state changes (Open/Close/Auto)
	/// </summary>
	///

	///DO NOT PATCH "Door" DIRECTLY !!

	//[HarmonyPatch(typeof(Door), "QueueStateChange")]
	public static class Door_QueueStateChange_Patch
	{
		public static bool Prefix(Door __instance, Door.ControlState nextState)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;
			SideScreenSyncHelper.SyncDoorState(__instance.gameObject, nextState);
			return false;
		}
		public static void ExecutePatch()
		{
			using var _ = Profiler.Scope();

			var m_TargetMethod = AccessTools.Method("Door, Assembly-CSharp:QueueStateChange");
			var m_Prefix = AccessTools.Method(typeof(Door_QueueStateChange_Patch), "Prefix");
			MultiplayerMod.Harmony.Patch(m_TargetMethod, new HarmonyMethod(m_Prefix));
		}
	}

}
