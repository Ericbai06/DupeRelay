using HarmonyLib;
using ONI_Together.Networking.Components;

namespace ONI_Together.Patches.World
{
	public static class PickupablePatches
	{
		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnPrefabInit))]
		public static class PickupablePrefabPatch
		{
			public static void Postfix(Pickupable __instance)
				=> NetworkIdentity.EnsurePersistentPrefabIdentity(__instance.gameObject);
		}

		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnSpawn))]
		public static class PickupableSpawnPatch
		{
			public static void Postfix(Pickupable __instance)
				=> __instance.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
		}
	}
}
