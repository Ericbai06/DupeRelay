using System;
using ONI_Together.Multiplayer.GameBridge.Build;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    /// <summary>
    /// The prefab a build placement actually instantiates, per materialization
    /// kind.
    /// </summary>
    /// <remarks>
    /// A BuildingDef is three prefabs, and a build order does not create the one
    /// the def is named after. Verified against the game's IL:
    /// TryPlace and TryReplaceTile both instantiate BuildingUnderConstruction;
    /// only Build instantiates BuildingComplete.
    ///
    /// The planner used to record definition.PrefabID -- the completed
    /// building -- as the identity of an object the executor then created from
    /// BuildingUnderConstruction. The binding compared the two, found
    /// 'TileUnderConstruction' where it expected 'Tile', and threw after the
    /// object already existed, which is terminal: every queued build killed the
    /// session. Planner and executor now read this one rule.
    /// </remarks>
    internal static class NativeBuildPrefab
    {
        internal static GameObject For(
            BuildingDef definition,
            BuildMaterializationKind kind)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));
            GameObject prefab = kind switch
            {
                BuildMaterializationKind.Completed => definition.BuildingComplete,
                BuildMaterializationKind.Queued
                    => definition.BuildingUnderConstruction,
                BuildMaterializationKind.Replacement
                    => definition.BuildingUnderConstruction,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            return prefab != null && !prefab.IsNullOrDestroyed()
                ? prefab
                : throw new InvalidOperationException(
                    "Native building definition '" + definition.PrefabID
                    + "' has no prefab for materialization kind " + kind + ".");
        }

        internal static int HashFor(
            BuildingDef definition,
            BuildMaterializationKind kind)
        {
            int hash = For(definition, kind).PrefabID().GetHashCode();
            if (hash == 0)
                throw new InvalidOperationException(
                    "Native building definition '" + definition.PrefabID
                    + "' has no stable prefab hash for kind " + kind + ".");
            return hash;
        }
    }
}
