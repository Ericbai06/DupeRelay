using HarmonyLib;
using ONI_Together.Networking.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	internal class WorkablePatch
	{
		[HarmonyPatch(typeof(Workable), nameof(Workable.OnPrefabInit))]
		public class Workable_OnPrefabInit_Patch
		{
			public static void Postfix(Workable __instance)
			{
				using var _ = Profiler.Scope();

				GameObject gameObject = __instance.gameObject;
				if (!NetworkIdentity.ShouldResolveBehaviourIdentity(
					    isWorkable: true,
					    gameObject.GetComponent<SaveLoadRoot>() != null,
					    gameObject.GetComponent<NetworkIdentity>() != null))
					return;
				NetworkIdentity.EnsurePersistentPrefabIdentity(gameObject);
			}
		}

	}
}
