using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Small miscellaneous building patches: Automatable, DirectionControl, IceMachine, BottleEmptier
	/// </summary>

	[HarmonyPatch(typeof(BottleEmptier), nameof(BottleEmptier.OnChangeAllowManualPumpingStationFetching))]
	public static class BottleEmptier_ManualPump_Patch
	{
		public static bool Prefix(BottleEmptier __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("BottleEmptierAllowManualPump"),
				Value = __instance.allowManualPumpingStationFetching ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}

	[HarmonyPatch(typeof(Automatable), nameof(Automatable.SetAutomationOnly))]
	public static class Automatable_SetAutomationOnly_Patch
	{
		public static bool Prefix(Automatable __instance, bool only)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("AutomationOnly"),
				Value = only ? 1f : 0f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[Automatable] Scheduled AutomationOnly={only} for {__instance.name}");
			return false;
		}
	}

	[HarmonyPatch(typeof(DirectionControl), nameof(DirectionControl.SetAllowedDirection))]
	public static class DirectionControl_SetAllowedDirection_Patch
	{
		public static bool Prefix(DirectionControl __instance, WorkableReactable.AllowedDirection new_direction)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("DirectionControl"),
				Value = (int)new_direction,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[DirectionControl] Scheduled direction={new_direction} for {__instance.name}");
			return false;
		}
	}

	[HarmonyPatch(typeof(IceMachine), nameof(IceMachine.OnOptionSelected))]
	public static class IceMachine_OnOptionSelected_Patch
	{
		public static bool Prefix(IceMachine __instance, FewOptionSideScreen.IFewOptionSideScreen.Option option)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("IceMachineElement"),
				StringValue = option.tag.Name,
				ConfigType = BuildingConfigType.String
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}
}
