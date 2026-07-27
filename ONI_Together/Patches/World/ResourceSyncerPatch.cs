using HarmonyLib;
using ONI_Together.Networking.Synchronization;

namespace ONI_Together.Patches.World
{
	// Attach ResourceSyncer to the Game or World object
	[HarmonyPatch(typeof(Game), "OnSpawn")]
	public static class GameSpawnPatch
	{
		public static void Postfix(Game __instance)
		{
			ResourceSyncer.ClientResources.Clear();
		}
	}
}
