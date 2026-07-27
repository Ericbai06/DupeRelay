using HarmonyLib;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Frosty
{
	[HarmonyPatch(typeof(SpaceTreeConfig), "CreatePrefab")]
	internal static class SpaceTreePrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}

	[HarmonyPatch(typeof(SpaceTreeBranchConfig), "CreatePrefab")]
	internal static class SpaceTreeBranchPrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}
}
