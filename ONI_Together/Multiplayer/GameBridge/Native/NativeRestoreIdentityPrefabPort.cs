using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Loading;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    /// <summary>
    /// Puts the identity component onto the prefabs a restore is about to
    /// re-bind, before the native load instantiates them.
    /// </summary>
    /// <remarks>
    /// <see cref="NativeIdentity"/> is added to an object at bind time, which
    /// is long after that object's prefab was built. The base game writes it
    /// out happily -- SaveLoadRoot.SaveWithoutTransform serialises every
    /// KMonoBehaviour it finds on the instance -- but it cannot read it back:
    /// SaveLoadRoot.LoadInternal looks each serialised component up among the
    /// components of the *freshly instantiated prefab*, and a type that is on
    /// neither the prefab nor its m_optionalComponentTypeNames list is skipped
    /// with reader.SkipBytes. So the netId the host wrote survived the save and
    /// was dropped by the load, in silence.
    ///
    /// That is what made a second join fail while the first one passed. With an
    /// empty lifecycle registry there is nothing to re-bind and the seal
    /// reproduces trivially; the moment one entity has been created through a
    /// command, its entry comes back from the snapshot as
    /// Allocated + RequiresNativeRestoreBinding, no spawn callback ever carries
    /// its netId, the entry never returns to Bound, and entity.lifecycle/v1
    /// disagrees with the host by exactly that one field.
    ///
    /// Adding the component to the prefab is enough because LoadInternal
    /// enumerates the instance's components after Util.KInstantiate has copied
    /// them from the prefab. An instance that carries no serialised identity
    /// bytes simply keeps netId 0, which every reader already treats as "not a
    /// multiplayer identity".
    /// </remarks>
    public sealed class NativeRestoreIdentityPrefabPort
        : INativeRestoreIdentityPrefabPort
    {
        public void CarryEveryIdentityThroughNativeLoad()
        {
            int carried = 0;
            foreach (KPrefabID prefab in RequirePrefabs())
            {
                if (prefab == null) continue;
                if (Carry(prefab)) carried++;
            }
            ProductionLog.Log(
                "[native-restore-identity] carried the identity component onto "
                + carried + " prefab(s) so this world's own entity ids survive"
                + " its load.");
        }

        public void CarryIdentitiesThroughNativeLoad(
            IReadOnlyCollection<int> prefabHashes)
        {
            if (prefabHashes == null)
                throw new ArgumentNullException(nameof(prefabHashes));
            var wanted = new HashSet<int>(prefabHashes);
            var carried = new HashSet<int>();
            foreach (KPrefabID prefab in RequirePrefabs())
            {
                if (prefab == null) continue;
                int hash = prefab.PrefabTag.GetHashCode();
                // Birth tuples/counters live on the same serialized component even when
                // the equipment itself owns no lifecycle net id. Restore them too.
                if (prefab.GetComponent<Equippable>() != null || prefab.GetComponent<ComplexFabricator>() != null)
                    Carry(prefab);
                if (!wanted.Contains(hash)) continue;
                carried.Add(hash);
                Carry(prefab);
            }
            ProductionLog.Log(
                "[native-restore-identity] carried the identity component onto "
                + carried.Count + " of " + wanted.Count
                + " prefab(s) the restore expects to re-bind.");
            // Named, not swallowed: an expected prefab that no longer exists is
            // the one shape that still ends in a seal mismatch, and the hash on
            // its own is the only thing that can say which entry it was.
            if (carried.Count == wanted.Count)
                return;
            var missing = new List<string>();
            foreach (int hash in wanted)
                if (!carried.Contains(hash))
                    missing.Add(hash.ToString(
                        System.Globalization.CultureInfo.InvariantCulture));
            ProductionLog.LogWarning(
                "[native-restore-identity] no prefab matches these expected"
                + " binding hashes, so their entities cannot re-bind after the"
                + " load: " + string.Join(", ", missing) + ".");
        }

        private static List<KPrefabID> RequirePrefabs()
            => Assets.Prefabs
                ?? throw new InvalidOperationException(
                    "Native identity restore has no prefab catalogue.");

        private static bool Carry(KPrefabID prefab)
        {
            GameObject prefabObject = prefab.gameObject;
            if (prefabObject.GetComponent<NativeIdentity>() != null)
                return false;
            prefabObject.AddComponent<NativeIdentity>();
            return true;
        }
    }
}
