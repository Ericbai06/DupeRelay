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
			List<SaveLoadRoot> roots = GetLiveRoots()
				.OrderBy(CreateStableKey)
				.ToList();
			foreach (SaveLoadRoot root in roots)
				if (!EnsureRegistered(root))
					return false;
			return ValidateComplete(roots);
		}

		internal static IReadOnlyList<DeterministicEntityManifestEntry> CaptureManifest()
		{
			if (!MultiplayerSession.IsTransportHost || !ReconcileAll())
				throw new InvalidOperationException(
					"Only the deterministic host may capture a complete entity manifest");
			List<SaveLoadRoot> roots = GetLiveRoots().ToList();
			var keys = new HashSet<string>(StringComparer.Ordinal);
			var netIds = new HashSet<int>();
			var manifest = new List<DeterministicEntityManifestEntry>(roots.Count);
			foreach (SaveLoadRoot root in roots.OrderBy(CreateStableKey))
			{
				DeterministicEntityManifestEntry entry = CreateManifestEntry(root);
				if (!entry.IsValid || !keys.Add(entry.StableRootKey)
				    || !netIds.Add(entry.NetId))
					throw new InvalidOperationException(
						$"Duplicate or invalid deterministic entity manifest entry: {entry.StableRootKey}");
				manifest.Add(entry);
			}
			return manifest;
		}

		internal static bool ApplyManifest(
			IReadOnlyList<DeterministicEntityManifestEntry> manifest)
		{
			if (!TryResolveRoots(manifest, out List<(SaveLoadRoot Root, int NetId)> resolved)
			    || !TryCreateBindings(
				    resolved, out List<(NetworkIdentity Identity, int NetId)> bindings))
				return false;
			return ApplyBindings(bindings);
		}

		private static bool TryResolveRoots(
			IReadOnlyList<DeterministicEntityManifestEntry> manifest,
			out List<(SaveLoadRoot Root, int NetId)> resolved)
		{
			resolved = null;
			if (manifest == null)
				return false;
			List<SaveLoadRoot> roots = GetLiveRoots().ToList();
			if (manifest.Count != roots.Count)
				return false;
			var localByKey = new Dictionary<string, SaveLoadRoot>(StringComparer.Ordinal);
			foreach (SaveLoadRoot root in roots)
				if (!localByKey.TryAdd(CreateStableKey(root), root))
					return false;
			var expectedIds = new HashSet<int>();
			resolved = new List<(SaveLoadRoot Root, int NetId)>(manifest.Count);
			foreach (DeterministicEntityManifestEntry entry in manifest)
			{
				if (!entry.IsValid || !expectedIds.Add(entry.NetId)
				    || !localByKey.Remove(entry.StableRootKey, out SaveLoadRoot root)
				    || !Matches(entry, root))
					return false;
				resolved.Add((root, entry.NetId));
			}
			return localByKey.Count == 0;
		}

		private static bool TryCreateBindings(
			IReadOnlyList<(SaveLoadRoot Root, int NetId)> resolved,
			out List<(NetworkIdentity Identity, int NetId)> bindings)
		{
			bindings = new List<(NetworkIdentity Identity, int NetId)>(resolved.Count);
			foreach ((SaveLoadRoot root, int netId) in resolved)
			{
				NetworkIdentity identity =
					NetworkIdentity.EnsurePersistentPrefabIdentity(root.gameObject);
				if (identity == null || identity.IsUnavailableForBinding)
					return false;
				bindings.Add((identity, netId));
			}
			var localIdentities = new HashSet<NetworkIdentity>(
				bindings.Select(binding => binding.Identity));
			foreach ((NetworkIdentity _, int netId) in bindings)
				if (NetworkIdentityRegistry.TryGet(netId, out NetworkIdentity owner)
				    && !localIdentities.Contains(owner))
					return false;
			return true;
		}

		private static bool ApplyBindings(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings)
		{
			foreach ((NetworkIdentity identity, int _) in bindings)
				if (identity.NetId != 0)
					NetworkIdentityRegistry.Unregister(identity, identity.NetId);
			foreach ((NetworkIdentity identity, int netId) in bindings)
				if (!identity.OverrideNetId(netId))
					return false;
			return bindings.All(binding =>
				NetworkIdentityRegistry.IsRegistered(binding.Identity, binding.NetId));
		}

		internal static bool ValidateAll()
		{
			List<SaveLoadRoot> roots = GetLiveRoots().ToList();
			return ValidateComplete(roots)
			       && roots.Select(CreateStableKey).Distinct(StringComparer.Ordinal).Count()
			       == roots.Count;
		}

		private static IEnumerable<SaveLoadRoot> GetLiveRoots()
			=> Resources.FindObjectsOfTypeAll<SaveLoadRoot>().Where(IsLiveGameplayRoot);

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

		private static DeterministicEntityManifestEntry CreateManifestEntry(SaveLoadRoot root)
		{
			GameObject gameObject = root.gameObject;
			return new DeterministicEntityManifestEntry(
				CreateStableKey(root),
				gameObject.GetComponent<NetworkIdentity>()?.NetId ?? 0,
				StablePrefabHash(gameObject),
				gameObject.GetMyWorldId(),
				Grid.PosToCell(gameObject.transform.position));
		}

		private static bool Matches(
			DeterministicEntityManifestEntry entry, SaveLoadRoot root)
		{
			GameObject gameObject = root.gameObject;
			return entry.PrefabHash == StablePrefabHash(gameObject)
			       && entry.WorldId == gameObject.GetMyWorldId()
			       && entry.Cell == Grid.PosToCell(gameObject.transform.position);
		}

		internal static string CreateStableKey(SaveLoadRoot root)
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
