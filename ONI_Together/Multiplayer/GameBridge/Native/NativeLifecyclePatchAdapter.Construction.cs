using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed partial class NativeLifecyclePatchAdapter
    {
        internal static void OnConstructionCompleted(GameObject completed, Constructable construction)
        {
            NativeLifecyclePatchAdapter adapter = _installed;
            if (adapter == null || construction == null || completed == null
                || construction.gameObject.IsNullOrDestroyed() || completed.IsNullOrDestroyed())
                return;
            GameObject blueprint = construction.gameObject;
            if (!adapter._nativeTargets.TryCapture(blueprint, CommandScope.Building, out SyncTargetId target))
            {
                NativeIdentity view = blueprint.GetComponent<NativeIdentity>();
                if (view != null && (view.NetId != 0 || view.LifecycleRevision != 0))
                    throw new InvalidOperationException("Construction blueprint has an identity without an exact native handle.");
                // Ordinary solo buildings and pre-session objects have no canonical identity.
                return;
            }
            if (!adapter._lifecycles.TryGetBindingExpectation(target.NetId,
                    out EntityLifecycleIdentity prior, out ExpectedBindingDescriptor expected, out bool restoring)
                || restoring || !expected.Matches(prior)
                || !prior.ToTarget(CommandScope.Building).Equals(target)
                || adapter._lifecycles.Lookup(target).Status != IdentityLookupStatus.Found)
                throw new InvalidOperationException("Construction blueprint is not exactly bound in the lifecycle registry.");
            Building before = blueprint.GetComponent<Building>();
            BuildingComplete after = completed.GetComponent<BuildingComplete>();
            NativeIdentity completedView = completed.GetComponent<NativeIdentity>();
            if (before == null || after == null || before.Def != after.Def
                || ReferenceEquals(blueprint, completed)
                || blueprint.PrefabID().GetHashCode() != prior.Descriptor.PrefabHash
                || before.Def.BuildingUnderConstruction.PrefabID().GetHashCode() != prior.Descriptor.PrefabHash
                || before.Def.BuildingComplete.PrefabID().GetHashCode() != completed.PrefabID().GetHashCode()
                || completed.GetMyWorldId() != prior.Descriptor.WorldId
                || blueprint.GetMyWorldId() != prior.Descriptor.WorldId
                || Grid.PosToCell(blueprint) != Grid.PosToCell(completed)
                || completedView == null || completedView.NetId != 0 || completedView.LifecycleRevision != 0
                || adapter._nativeTargets.TryCapture(completed, CommandScope.Building, out _))
                throw new InvalidOperationException("Native completion does not match its exact blueprint and completed prefab.");
            var replacement = new EntityLifecycleIdentity(prior.NetId, checked(prior.Revision + 1),
                new EntityAllocationDescriptor(EntityFamily.Building,
                    completed.PrefabID().GetHashCode(), prior.Descriptor.WorldId));
            adapter._observations.Record(new NativeLifecycleObservation(NativeLifecycleObservationKind.CleanedUp,
                prior.NetId, prior.Revision, prior.Descriptor.WorldId, prior.Descriptor.PrefabHash));
            adapter._lifecycles.CompleteBuildingConstruction(prior, replacement, () =>
            {
                adapter._nativeTargets.Forget(prior);
                adapter._nativeTargets.Bind(replacement, completed);
                adapter._observations.Record(new NativeLifecycleObservation(NativeLifecycleObservationKind.Spawned,
                    replacement.NetId, replacement.Revision, replacement.Descriptor.WorldId, replacement.Descriptor.PrefabHash));
            });
        }

        private int AdmitHostGenesisCompletedUtilities(bool validateOnly = false)
        {
            if (_lifecycles.IsSnapshotAuthoritative) return 0;
            var ordered = new SortedDictionary<int, GameObject>();
            var actorIds = new HashSet<int>();
            foreach (MinionIdentity minion in Components.LiveMinionIdentities.Items)
                if (minion != null && Simulation.LoadedPrefabIdentity.TryGetSavedId(minion.GetComponent<KPrefabID>(), out int actorId))
                    actorIds.Add(actorId);
            foreach (BuildingComplete building in Components.BuildingCompletes.Items)
            {
                if (building == null || building.gameObject == null || building.gameObject.IsNullOrDestroyed()
                    || !building.Def.isUtility || building.GetComponent<KAnimGraphTileVisualizer>() == null)
                    continue;
                GameObject target = building.gameObject;
                KPrefabID prefab = target.GetComponent<KPrefabID>();
                if (!Simulation.LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId) || savedId < 0)
                    throw new InvalidOperationException("Host genesis utility has no exact deserialized prefab identity.");
                Simulation.LoadedPrefabIdentity.Validate(prefab, savedId);
                if (actorIds.Contains(savedId) || ordered.ContainsKey(savedId))
                    throw new InvalidOperationException("Host genesis utility shares a deserialized prefab identity.");
                if (building.Def.BuildingComplete.PrefabID().GetHashCode() != target.PrefabID().GetHashCode())
                    throw new InvalidOperationException("Host genesis utility does not match its completed prefab.");
                ordered.Add(savedId, target);
            }
            var missing = new List<GameObject>();
            foreach (GameObject target in ordered.Values)
            {
                if (_nativeTargets.TryCapture(target, CommandScope.Building, out SyncTargetId captured))
                {
                    if (_lifecycles.Lookup(captured).Status != IdentityLookupStatus.Found
                        || !_lifecycles.TryGetBindingExpectation(captured.NetId, out EntityLifecycleIdentity existing,
                            out ExpectedBindingDescriptor binding, out bool restoring)
                        || restoring || existing.Descriptor.Family != EntityFamily.Building
                        || !binding.Matches(existing) || !existing.ToTarget(CommandScope.Building).Equals(captured)
                        || captured.PrefabHash != target.PrefabID().GetHashCode() || captured.WorldId != target.GetMyWorldId())
                        throw new InvalidOperationException("Host genesis utility handle has no exact bound building identity.");
                    continue;
                }
                NativeIdentity view = target.GetComponent<NativeIdentity>();
                if (view != null && (view.NetId != 0 || view.LifecycleRevision != 0))
                    throw new InvalidOperationException("Host genesis utility carries an identity that did not rebind.");
                _ = new EntityAllocationDescriptor(EntityFamily.Building, target.PrefabID().GetHashCode(), target.GetMyWorldId());
                missing.Add(target);
            }
            long next = _lifecycles.CaptureSnapshot().Allocator.NextNetId;
            if (next > long.MaxValue - missing.Count)
                throw new OverflowException("Host genesis utility allocator is exhausted.");
            if (validateOnly) return missing.Count;
            foreach (GameObject target in missing)
            {
                var identity = new EntityLifecycleIdentity(next++, 1,
                    new EntityAllocationDescriptor(EntityFamily.Building, target.PrefabID().GetHashCode(), target.GetMyWorldId()));
                _lifecycles.Admit(identity);
                _lifecycles.Bind(identity, new ExpectedBindingDescriptor(identity));
                _nativeTargets.Bind(identity, target);
            }
            if (missing.Count > 0)
                Diagnostics.ProductionLog.Log("[host-genesis] admitted " + missing.Count + " loaded completed utility identities.");
            return missing.Count;
        }
    }
}
