using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Identities observed in the actual save deserializer, valid for this loaded world only.</summary>
    internal static class LoadedPrefabIdentity
    {
        // KPrefabID.Equals/GetHashCode compare PrefabTag, so the default
        // comparer would collapse every minion (or same-kind critter) into
        // one entry. This table records actual deserialized object references.
        private sealed class ObjectReferenceComparer : IEqualityComparer<KPrefabID>
        {
            public bool Equals(KPrefabID left, KPrefabID right) => ReferenceEquals(left, right);
            public int GetHashCode(KPrefabID value) => RuntimeHelpers.GetHashCode(value);
        }

        private static readonly Dictionary<KPrefabID, int> Loaded = new(new ObjectReferenceComparer());

        internal static void ObserveDeserialized(KPrefabID __instance)
            => Loaded[__instance] = __instance.InstanceID;

        internal static void ResetWorld() => Loaded.Clear();

        internal static bool TryGetSavedId(KPrefabID prefab, out int savedId)
        {
            savedId = -1;
            return prefab != null && Loaded.TryGetValue(prefab, out savedId);
        }

        // Fetch comparers run inside GlobalJobManager. Validate the same loaded
        // identity facts using managed fields and dictionaries exclusively;
        // Unity's overloaded null/boolean operators are unavailable here.
        internal static bool TryGetSavedIdForCanonicalFetch(KPrefabID prefab, out int savedId)
        {
            savedId = -1;
            if (ReferenceEquals(prefab, null) || !Loaded.TryGetValue(prefab, out savedId))
                return false;
            KPrefabID tracked = savedId < 0 ? null : KPrefabIDTracker.Get().GetInstance(savedId);
            if (savedId < 0 || prefab.conflicted || prefab.pendingDestruction
                || prefab.InstanceID != savedId || !ReferenceEquals(tracked, prefab))
                throw new InvalidOperationException("Loaded fetch pickup lost its deserialized identity: saved="
                    + savedId + ", current=" + prefab.InstanceID + ", conflicted=" + prefab.conflicted
                    + ", pending=" + prefab.pendingDestruction + ", trackerRef=" + ReferenceEquals(tracked, prefab) + ".");
            return true;
        }

        internal static void Validate(KPrefabID prefab, int savedId)
        {
            bool alive = prefab != null;
            bool captured = alive && Loaded.TryGetValue(prefab, out _);
            int capturedId = captured ? Loaded[prefab] : -1;
            KPrefabID tracked = savedId < 0 ? null : KPrefabIDTracker.Get().GetInstance(savedId);
            if (prefab == null || savedId < 0 || prefab.conflicted || prefab.pendingDestruction
                || prefab.InstanceID != savedId
                || !captured || capturedId != savedId || !ReferenceEquals(tracked, prefab))
                throw new InvalidOperationException("Loaded object lost its deserialized prefab identity: "
                    + "saved=" + savedId + ",current=" + (alive ? prefab.InstanceID.ToString() : "null")
                    + ",prefab=" + (alive ? prefab.PrefabTag.ToString() : "null")
                    + ",conflicted=" + (alive ? prefab.conflicted.ToString() : "null")
                    + ",pending=" + (alive ? prefab.pendingDestruction.ToString() : "null")
                    + ",trackerRef=" + ReferenceEquals(tracked, prefab)
                    + ",trackerId=" + (tracked == null ? "null" : tracked.InstanceID.ToString())
                    + ",captured=" + captured + ",capturedId=" + capturedId + ".");
        }
    }
}
