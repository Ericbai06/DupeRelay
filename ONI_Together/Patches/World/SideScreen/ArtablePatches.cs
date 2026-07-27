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
    /// Patches for Artable (painting/sculpture) selection synchronization
    /// </summary>
    [HarmonyPatch(typeof(Artable), nameof(Artable.OnSpawn))]
    public static class Artable_OnSpawn_Patch
    {
        public static void Postfix(Artable __instance)
        {
	        using var _ = Profiler.Scope();

            var receptacleIdentity = __instance.gameObject.AddOrGet<NetworkIdentity>();
            receptacleIdentity.RegisterIdentity();
        }
    }

    [HarmonyPatch(typeof(Artable), nameof(Artable.SetUserChosenTargetState))]
	public static class Artable_SetUserChosenTargetState_Patch
	{
		public static bool Prefix(Artable __instance, string stageID)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.GetComponent<NetworkIdentity>();
			if (!identity) return false;

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("ArtableState"),
				ConfigType = BuildingConfigType.String,
				StringValue = stageID ?? ""
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[Artable_SetUserChosenTargetState_Patch] Scheduled art state={stageID} on {__instance.name}");
			return false;
		}
	}

	[HarmonyPatch(typeof(Artable), nameof(Artable.SetDefault))]
	public static class Artable_SetDefault_Patch
	{
		public static bool Prefix(Artable __instance)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.GetComponent<NetworkIdentity>();
			if (!identity) return false;

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("ArtableDefault"),
				ConfigType = BuildingConfigType.Boolean,
				Value = 0f
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[Artable_SetDefault_Patch] Scheduled art reset on {__instance.name}");
			return false;
		}
	}
}
