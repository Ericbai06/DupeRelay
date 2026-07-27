using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicEntityRegistry
	{
		internal static int StablePrefabHash(GameObject gameObject)
			=> gameObject == null
				? 0
				: Hash.SDBMLower(gameObject.PrefabID().ToString());

		internal static int StablePrefabHash(KPrefabID prefab)
			=> prefab == null ? 0 : Hash.SDBMLower(prefab.PrefabTag.ToString());

		internal static bool ReconcileAll()
		{
			List<SaveLoadRoot> roots = Resources.FindObjectsOfTypeAll<SaveLoadRoot>()
				.Where(IsLiveGameplayRoot)
				.OrderBy(CreateStableKey)
				.ToList();
			foreach (SaveLoadRoot root in roots)
				if (!EnsureRegistered(root))
					return false;
			return ValidateComplete(roots);
		}

		private static bool IsLiveGameplayRoot(SaveLoadRoot root)
			=> root != null
			   && !root.gameObject.IsNullOrDestroyed()
			   && root.gameObject.scene.IsValid()
			   && root.gameObject.TryGetComponent(out KPrefabID prefab)
			   && StablePrefabHash(prefab) != 0;

		private static bool EnsureRegistered(SaveLoadRoot root)
		{
			NetworkIdentity identity =
				NetworkIdentity.EnsurePersistentPrefabIdentity(root.gameObject);
			identity.RegisterIdentity();
			if (identity.NetId != 0
			    && NetworkIdentityRegistry.IsRegistered(identity, identity.NetId))
				return true;
			DebugConsole.LogError(
				$"[DeterministicEntityRegistry] Could not register {CreateStableKey(root)}");
			return false;
		}

		private static bool ValidateComplete(IEnumerable<SaveLoadRoot> roots)
		{
			foreach (SaveLoadRoot root in roots)
			{
				NetworkIdentity identity = root.GetComponent<NetworkIdentity>();
				if (identity == null || identity.NetId == 0
				    || !NetworkIdentityRegistry.IsRegistered(identity, identity.NetId))
					return false;
			}
			return true;
		}

		private static string CreateStableKey(SaveLoadRoot root)
		{
			GameObject gameObject = root.gameObject;
			Vector3 position = gameObject.transform.position;
			return string.Join("|",
				gameObject.GetMyWorldId().ToString("D8"),
				Grid.PosToCell(position).ToString("D10"),
				StablePrefabHash(gameObject).ToString("X8"),
				FloatBits(position.x), FloatBits(position.y), FloatBits(position.z),
				CreateHierarchyPath(gameObject.transform));
		}

		private static string CreateHierarchyPath(Transform transform)
		{
			var segments = new Stack<string>();
			for (Transform current = transform; current != null; current = current.parent)
				segments.Push($"{current.GetSiblingIndex():D6}:{current.name}");
			return string.Join("/", segments);
		}

		private static string FloatBits(float value)
			=> BitConverter.ToInt32(BitConverter.GetBytes(value), 0).ToString("X8");
	}
}
