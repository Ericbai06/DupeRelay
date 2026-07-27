using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;
using Shared;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.SideScreen
{
	/// <summary>
	/// Patches for space/DLC buildings: GeoTuner, MissileLauncher, Gantry
	/// </summary>

	[HarmonyPatch(typeof(GeoTuner.Instance), nameof(GeoTuner.Instance.AssignFutureGeyser))]
	public static class GeoTuner_Instance_AssignFutureGeyser_Patch
	{
		public static bool Prefix(GeoTuner.Instance __instance, Geyser newFutureGeyser)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			int geyserCell = (newFutureGeyser != null) ? Grid.PosToCell(newFutureGeyser.gameObject) : -1;

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("GeoTunerGeyser"),
				Value = geyserCell,
				ConfigType = BuildingConfigType.Float
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[GeoTuner] Scheduled geyser assignment: cell={geyserCell}");
			return false;
		}
	}

	[HarmonyPatch(typeof(GeoTunerSideScreen), nameof(GeoTunerSideScreen.SetTarget))]
	public static class GeoTunerSideScreen_SetTarget_Patch
	{
		public static void Postfix(GeoTunerSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetGeotuner == null) return;
			__instance.RefreshOptions();
		}
	}

	[HarmonyPatch(typeof(MissileLauncher.Instance), nameof(MissileLauncher.Instance.ChangeAmmunition))]
	public static class MissileLauncher_Instance_ChangeAmmunition_Patch
	{
		public static bool Prefix(MissileLauncher.Instance __instance, Tag tag, bool allowed)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("MissileLauncherAmmo"),
				Value = allowed ? 1f : 0f,
				ConfigType = BuildingConfigType.String,
				StringValue = tag.Name
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[MissileLauncher] Scheduled ammo: tag={tag.Name}, allowed={allowed}");
			return false;
		}
	}

	[HarmonyPatch(typeof(MissileSelectionSideScreen), nameof(MissileSelectionSideScreen.SetTarget))]
	public static class MissileSelectionSideScreen_SetTarget_Patch
	{
		public static void Postfix(MissileSelectionSideScreen __instance, GameObject target)
		{
			using var _ = Profiler.Scope();

			if (__instance.targetMissileLauncher == null) return;
			__instance.Refresh();
		}
	}

	[HarmonyPatch(typeof(Gantry), nameof(Gantry.Toggle))]
	public static class Gantry_Toggle_Patch
	{
		public static bool Prefix(Gantry __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("GantryToggle"),
				Value = __instance.IsSwitchedOn ? 0f : 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);
			return false;
		}
	}
}
