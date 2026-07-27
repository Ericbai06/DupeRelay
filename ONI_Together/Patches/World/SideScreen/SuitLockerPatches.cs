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
	/// Patches for Suit Locker (atmo suit, jet suit lockers) synchronization.
	/// </summary>

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.ConfigRequestSuit))]
	public static class SuitLocker_ConfigRequestSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SuitLockerRequestSuit"),
				Value = 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[SuitLocker_ConfigRequestSuit_Patch] Scheduled ConfigRequestSuit on {__instance.name}");
			return false;
		}
	}

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.ConfigNoSuit))]
	public static class SuitLocker_ConfigNoSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SuitLockerNoSuit"),
				Value = 0f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[SuitLocker_ConfigNoSuit_Patch] Scheduled ConfigNoSuit on {__instance.name}");
			return false;
		}
	}

	[HarmonyPatch(typeof(SuitLocker), nameof(SuitLocker.DropSuit))]
	public static class SuitLocker_DropSuit_Patch
	{
		public static bool Prefix(SuitLocker __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("SuitLockerDropSuit"),
				Value = 1f,
				ConfigType = BuildingConfigType.Boolean
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[SuitLocker_DropSuit_Patch] Scheduled DropSuit on {__instance.name}");
			return false;
		}
	}
}
