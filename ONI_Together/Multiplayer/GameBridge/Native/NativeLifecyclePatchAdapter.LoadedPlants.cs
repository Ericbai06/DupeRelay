using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed partial class NativeLifecyclePatchAdapter
    {
        private int AdmitHostGenesisLoadedPlants(bool validateOnly = false)
        {
            if (_lifecycles.IsSnapshotAuthoritative) return 0;
            var otherSavedIds = new HashSet<int>();
            foreach (MinionIdentity actor in Components.LiveMinionIdentities.Items)
                if (actor != null && Simulation.LoadedPrefabIdentity.TryGetSavedId(actor.GetComponent<KPrefabID>(), out int actorId))
                    otherSavedIds.Add(actorId);
            foreach (BuildingComplete building in Components.BuildingCompletes.Items)
                if (building != null && building.gameObject != null && !building.gameObject.IsNullOrDestroyed()
                    && building.Def.isUtility && building.GetComponent<KAnimGraphTileVisualizer>() != null
                    && Simulation.LoadedPrefabIdentity.TryGetSavedId(building.GetComponent<KPrefabID>(), out int utilityId))
                    otherSavedIds.Add(utilityId);

            var ordered = new SortedDictionary<int, GameObject>();
            foreach (Uprootable plant in Components.Uprootables.Items)
            {
                if (plant == null || plant.gameObject == null || plant.gameObject.IsNullOrDestroyed()
                    || plant.gameObject.GetComponent<EntityPreview>() != null)
                    continue;
                GameObject target = plant.gameObject;
                KPrefabID prefab = target.GetComponent<KPrefabID>();
                if (!Simulation.LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId) || savedId < 0)
                    throw new InvalidOperationException("Host genesis plant has no exact deserialized prefab identity.");
                Simulation.LoadedPrefabIdentity.Validate(prefab, savedId);
                if (otherSavedIds.Contains(savedId) || ordered.ContainsKey(savedId))
                    throw new InvalidOperationException("Host genesis plant shares a deserialized prefab identity.");
                if (!Grid.IsValidCell(Grid.PosToCell(target)))
                    throw new InvalidOperationException("Host genesis plant is outside the native grid.");
                _ = new EntityAllocationDescriptor(EntityFamily.GenericPrefab, target.PrefabID().GetHashCode(), target.GetMyWorldId());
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
                        || restoring || existing.Descriptor.Family != EntityFamily.GenericPrefab
                        || !binding.Matches(existing) || !existing.ToTarget(CommandScope.Building).Equals(captured)
                        || captured.PrefabHash != target.PrefabID().GetHashCode() || captured.WorldId != target.GetMyWorldId())
                        throw new InvalidOperationException("Host genesis plant handle has no exact bound prefab identity.");
                    continue;
                }
                NativeIdentity view = target.GetComponent<NativeIdentity>();
                if (view != null && (view.NetId != 0 || view.LifecycleRevision != 0))
                    throw new InvalidOperationException("Host genesis plant carries an identity that did not rebind.");
                missing.Add(target);
            }
            long next = _lifecycles.CaptureSnapshot().Allocator.NextNetId;
            if (next > long.MaxValue - missing.Count)
                throw new OverflowException("Host genesis plant allocator is exhausted.");
            if (validateOnly) return missing.Count;
            foreach (GameObject target in missing)
            {
                var identity = new EntityLifecycleIdentity(next++, 1,
                    new EntityAllocationDescriptor(EntityFamily.GenericPrefab, target.PrefabID().GetHashCode(), target.GetMyWorldId()));
                _lifecycles.Admit(identity);
                _lifecycles.Bind(identity, new ExpectedBindingDescriptor(identity));
                _nativeTargets.Bind(identity, target);
            }
            if (missing.Count > 0)
                Diagnostics.ProductionLog.Log("[host-genesis] admitted " + missing.Count + " loaded plant identities before snapshot capture.");
            return missing.Count;
        }
    }
}
