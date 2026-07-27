using HarmonyLib;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Aquatic
{
	[HarmonyPatch(typeof(SeaTreeRootConfig), "CreatePrefab")]
	internal static class SeaTreeRootPrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}

	[HarmonyPatch(typeof(SeaTreeBranchConfig), "CreatePrefab")]
	internal static class SeaTreeBranchPrefabIdentityPatch
	{
		internal static void Postfix(GameObject __result)
			=> NetworkIdentity.EnsurePersistentPrefabIdentity(__result);
	}
}
