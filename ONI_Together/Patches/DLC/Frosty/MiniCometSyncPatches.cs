using HarmonyLib;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Frosty
{
	[HarmonyPatch(typeof(MiniCometConfig), "CreatePrefab")]
	internal static class MiniCometPrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}

	[HarmonyPatch(typeof(SpaceTreeSeedCometConfig), "CreatePrefab")]
	internal static class SpaceTreeSeedCometPrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}
}
