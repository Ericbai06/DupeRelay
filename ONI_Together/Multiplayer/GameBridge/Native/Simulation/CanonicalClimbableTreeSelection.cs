using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Canonicalizes the tree/locker candidate order at selection.</summary>
    /// <remarks>
    /// Uses world state only. Distinct objects with the same complete structural
    /// key are outside this selector's supported domain and are refused. Repeated
    /// entries for the same object remain repeated, preserving their weight.
    /// </remarks>
    internal static class CanonicalClimbableTreeSelection
    {
        internal readonly struct Key : IComparable<Key>
        {
            internal readonly int World, Cell, Kind, XBits, YBits;
            internal readonly string Prefab;

            internal Key(int world, int cell, int kind, string prefab, int xBits, int yBits)
            {
                World = world; Cell = cell; Kind = kind; Prefab = prefab;
                XBits = xBits; YBits = yBits;
            }

            public int CompareTo(Key other)
            {
                int order = World.CompareTo(other.World);
                if (order == 0) order = Cell.CompareTo(other.Cell);
                if (order == 0) order = Kind.CompareTo(other.Kind);
                if (order == 0) order = string.CompareOrdinal(Prefab, other.Prefab);
                if (order == 0) order = XBits.CompareTo(other.XBits);
                if (order == 0) order = YBits.CompareTo(other.YBits);
                return order;
            }

            public override string ToString()
                => "world=" + World + ",cell=" + Cell + ",kind=" + Kind
                    + ",prefab=" + Prefab + ",xBits=" + XBits + ",yBits=" + YBits;
        }

        internal readonly struct Candidate
        {
            internal readonly KMonoBehaviour Value;
            internal readonly object Identity;
            internal readonly Key Structure;

            internal Candidate(KMonoBehaviour value, object identity, Key structure)
            { Value = value; Identity = identity; Structure = structure; }
        }

        internal static KMonoBehaviour Select(List<KMonoBehaviour> targets, int index)
        {
            if (!CanonicalSessionWindow.IsOpen) return targets[index];
            var candidates = new Candidate[targets.Count];
            for (int i = 0; i < targets.Count; i++)
            {
                KMonoBehaviour target = targets[i];
                if (target == null)
                    throw new InvalidOperationException("Canonical tree selection contains a missing target.");
                int cell = Grid.PosToCell(target);
                if (!Grid.IsValidCell(cell))
                    throw new InvalidOperationException("Canonical tree selection contains an invalid cell.");
                KPrefabID prefab = target.GetComponent<KPrefabID>();
                string tag = prefab == null ? null : prefab.PrefabTag.Name;
                int kind = target.GetComponent<ForestTreeSeedMonitor>() != null ? 1
                    : target.GetComponent<StorageLocker>() != null ? 2 : 0;
                Vector3 position = target.transform.position;
                if (kind == 0 || string.IsNullOrEmpty(tag)
                    || float.IsNaN(position.x) || float.IsInfinity(position.x)
                    || float.IsNaN(position.y) || float.IsInfinity(position.y))
                    throw new InvalidOperationException("Canonical tree selection cannot form a structural key.");
                candidates[i] = new Candidate(target, target.gameObject,
                    new Key(Grid.WorldIdx[cell], cell, kind, tag,
                        BitConverter.SingleToInt32Bits(position.x),
                        BitConverter.SingleToInt32Bits(position.y)));
            }
            return Choose(candidates, index);
        }

        internal static KMonoBehaviour Choose(Candidate[] candidates, int index)
        {
            // The caller creates this array; the game's pooled list is untouched.
            Array.Sort(candidates, (left, right) => left.Structure.CompareTo(right.Structure));
            for (int i = 1; i < candidates.Length; i++)
                if (candidates[i - 1].Structure.CompareTo(candidates[i].Structure) == 0
                    && !ReferenceEquals(candidates[i - 1].Identity, candidates[i].Identity))
                    throw new InvalidOperationException(
                        "Canonical tree selection has distinct targets with the same structural key: "
                        + candidates[i].Structure + ". No process identity fallback is permitted.");
            return candidates[index].Value;
        }
    }
}
