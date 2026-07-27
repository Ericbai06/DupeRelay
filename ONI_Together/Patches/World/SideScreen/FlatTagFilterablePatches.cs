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
	/// Patches for FlatTagFilterable synchronization.
	/// Used for meteor type selection on Missile Launcher and other buildings with tag filters.
	/// </summary>

	[HarmonyPatch(typeof(FlatTagFilterable), nameof(FlatTagFilterable.ToggleTag))]
	public static class FlatTagFilterable_ToggleTag_Patch
	{
		public static bool Prefix(FlatTagFilterable __instance, Tag tag)
		{
			using var _ = Profiler.Scope();

			if (BuildingConfigPacket.IsApplyingPacket || !MultiplayerSession.InSession) return true;

			var identity = __instance.gameObject.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();

			bool shouldBeSelected = !__instance.selectedTags.Contains(tag);

			var packet = new BuildingConfigPacket
			{
				NetId = identity.NetId,
				Cell = Grid.PosToCell(__instance.gameObject),
				ConfigHash = NetworkingHash.ForConfigKey("FlatTagFilter"),
				Value = shouldBeSelected ? 1f : 0f,
				ConfigType = BuildingConfigType.String,
				StringValue = tag.Name
			};

			BuildingConfigPacket.SubmitCommand(packet);

			DebugConsole.Log($"[FlatTagFilterable_ToggleTag_Patch] Scheduled tag={tag.Name}, selected={shouldBeSelected} on {__instance.name}");
			return false;
		}
	}
}
