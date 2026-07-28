using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicEntityRegistry
	{
		internal readonly struct LocalEntityDescriptor
		{
			internal readonly int InstanceId;
			internal readonly int NetId;
			internal readonly int PrefabHash;
			internal readonly int WorldId;
			internal readonly int Cell;
			internal string StableRootKey => StableKeyForInstanceId(InstanceId);

			internal LocalEntityDescriptor(
				int instanceId, int netId, int prefabHash, int worldId, int cell)
			{
				InstanceId = instanceId;
				NetId = netId;
				PrefabHash = prefabHash;
				WorldId = worldId;
				Cell = cell;
			}
		}

		internal static int StablePrefabHash(GameObject gameObject)
			=> gameObject == null
				? 0
				: Hash.SDBMLower(gameObject.PrefabID().ToString());

		internal static int StablePrefabHash(KPrefabID prefab)
			=> prefab == null ? 0 : Hash.SDBMLower(prefab.PrefabTag.ToString());

		internal static bool ReconcileAll()
		{
			List<SaveLoadRoot> roots = GetLiveRoots().ToList();
			var instanceIds = new HashSet<int>();
			foreach (SaveLoadRoot root in roots)
				if (!TryGetPersistentInstanceId(root, out int instanceId)
				    || !instanceIds.Add(instanceId))
					return false;
			roots.Sort(static (left, right) =>
				left.GetComponent<KPrefabID>().InstanceID.CompareTo(
					right.GetComponent<KPrefabID>().InstanceID));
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
			var descriptors = new List<LocalEntityDescriptor>(roots.Count);
			foreach (SaveLoadRoot root in roots)
				if (!TryCreateLocalDescriptor(root, out LocalEntityDescriptor descriptor))
					return false;
				else
					descriptors.Add(descriptor);
			if (!TryResolveManifestDescriptors(
				    descriptors, manifest, out int[] localIndices))
				return false;
			resolved = new List<(SaveLoadRoot Root, int NetId)>(manifest.Count);
			for (int index = 0; index < manifest.Count; index++)
				resolved.Add((roots[localIndices[index]], manifest[index].NetId));
			return true;
		}

		internal static bool TryResolveManifestDescriptors(
			IReadOnlyList<LocalEntityDescriptor> locals,
			IReadOnlyList<DeterministicEntityManifestEntry> manifest,
			out int[] localIndices)
		{
			localIndices = null;
			if (locals == null || manifest == null || locals.Count != manifest.Count)
				return false;
			var localByKey =
				new Dictionary<string, (LocalEntityDescriptor Descriptor, int Index)>(
					StringComparer.Ordinal);
			for (int index = 0; index < locals.Count; index++)
			{
				LocalEntityDescriptor local = locals[index];
				if (!IsValid(local)
				    || !localByKey.TryAdd(local.StableRootKey, (local, index)))
					return false;
			}
			var expectedIds = new HashSet<int>();
			localIndices = new int[manifest.Count];
			for (int index = 0; index < manifest.Count; index++)
			{
				DeterministicEntityManifestEntry entry = manifest[index];
				if (!entry.IsValid || !expectedIds.Add(entry.NetId)
				    || !localByKey.Remove(
					    entry.StableRootKey,
					    out (LocalEntityDescriptor Descriptor, int Index) local)
				    || !Matches(entry, local.Descriptor))
					return false;
				localIndices[index] = local.Index;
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
				NetworkIdentity identity = root.GetComponent<NetworkIdentity>();
				if (identity == null || identity.IsUnavailableForBinding
				    || identity.NetId == 0)
					return false;
				bindings.Add((identity, netId));
			}
			var localIdentities = new HashSet<NetworkIdentity>(
				bindings.Select(binding => binding.Identity));
			return bindings.All(binding =>
				!NetworkIdentityRegistry.TryGetBindingOwner(
					binding.NetId, out NetworkIdentity owner)
				|| localIdentities.Contains(owner));
		}

		private static bool ApplyBindings(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings)
			=> ApplyBindingsTransaction(
				bindings, static (identity, netId) => identity.OverrideNetId(netId));

		internal static bool ApplyBindingsTransaction(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings,
			Func<NetworkIdentity, int, bool> bind)
		{
			if (!CanApplyBindings(bindings, bind))
				return false;
			NetworkIdentityRegistry.BindingTransactionSnapshot snapshot =
				NetworkIdentityRegistry.CaptureBindingTransaction(bindings);
			try
			{
				if (ApplyBindingMutations(bindings, bind)
				    && bindings.All(binding => NetworkIdentityRegistry.IsRegistered(
					    binding.Identity, binding.NetId)))
					return true;
			}
			catch
			{
				NetworkIdentityRegistry.RestoreBindingTransaction(snapshot);
				throw;
			}
			NetworkIdentityRegistry.RestoreBindingTransaction(snapshot);
			return false;
		}

		private static bool CanApplyBindings(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings,
			Func<NetworkIdentity, int, bool> bind)
		{
			if (bindings == null || bind == null)
				return false;
			var identities = new HashSet<NetworkIdentity>();
			var netIds = new HashSet<int>();
			foreach ((NetworkIdentity identity, int netId) in bindings)
				if (ReferenceEquals(identity, null)
				    || identity.IsUnavailableForBinding || netId == 0
				    || identity.NetId == 0
				    || !identities.Add(identity) || !netIds.Add(netId))
					return false;
			return bindings.All(binding =>
				!NetworkIdentityRegistry.TryGetBindingOwner(
					binding.NetId, out NetworkIdentity owner)
				|| identities.Contains(owner));
		}

		private static bool ApplyBindingMutations(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings,
			Func<NetworkIdentity, int, bool> bind)
		{
			foreach ((NetworkIdentity identity, int _) in bindings)
				if (identity.NetId != 0)
					NetworkIdentityRegistry.Unregister(identity, identity.NetId);
			foreach ((NetworkIdentity identity, int netId) in bindings)
				if (!bind(identity, netId))
					return false;
			return true;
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
				new DeterministicEntityManifestIdentity(
					CreateStableKey(root),
					gameObject.GetComponent<NetworkIdentity>()?.NetId ?? 0,
					StablePrefabHash(gameObject)),
				new DeterministicEntityManifestLocation(
					gameObject.GetMyWorldId(),
					Grid.PosToCell(gameObject.transform.position)));
		}

		private static bool TryCreateLocalDescriptor(
			SaveLoadRoot root, out LocalEntityDescriptor descriptor)
		{
			GameObject gameObject = root.gameObject;
			NetworkIdentity identity = root.GetComponent<NetworkIdentity>();
			KPrefabID prefab = root.GetComponent<KPrefabID>();
			descriptor = identity == null || prefab == null
				? default
				: new LocalEntityDescriptor(
					prefab.InstanceID, identity.NetId,
					StablePrefabHash(gameObject), gameObject.GetMyWorldId(),
					Grid.PosToCell(gameObject.transform.position));
			return identity != null && identity.NetId != 0
			       && prefab != null && IsValidInstanceId(prefab.InstanceID);
		}

		internal static string CreateStableKey(SaveLoadRoot root)
			=> TryGetPersistentInstanceId(root, out int instanceId)
				? StableKeyForInstanceId(instanceId)
				: string.Empty;

		internal static string StableKeyForInstanceId(int instanceId)
			=> !IsValidInstanceId(instanceId)
				? string.Empty
				: "kpid:" + instanceId.ToString(CultureInfo.InvariantCulture);

		private static bool IsValid(LocalEntityDescriptor local)
			=> IsValidInstanceId(local.InstanceId)
			   && local.NetId != 0 && local.PrefabHash != 0
			   && local.WorldId >= -1 && local.Cell >= Grid.InvalidCell;

		private static bool IsValidInstanceId(int instanceId)
			=> instanceId != 0 && instanceId != KPrefabID.InvalidInstanceID;

		private static bool TryGetPersistentInstanceId(
			SaveLoadRoot root, out int instanceId)
		{
			KPrefabID prefab = root?.GetComponent<KPrefabID>();
			instanceId = prefab?.InstanceID ?? KPrefabID.InvalidInstanceID;
			return IsValidInstanceId(instanceId);
		}

		private static bool Matches(
			DeterministicEntityManifestEntry entry, LocalEntityDescriptor local)
			=> entry.PrefabHash == local.PrefabHash
			   && entry.WorldId == local.WorldId
			   && entry.Cell == local.Cell;
	}
}
