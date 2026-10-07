using System;
using ONI_Together.Multiplayer.GameBridge.Build;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal static class NativeUtilityBuildingConnections
    {
        internal static void RequirePathCell(BuildingDef definition, int cell)
        {
            // The same blockers as BaseUtilityBuildTool.CheckValidPathPiece,
            // evaluated on authoritative state instead of the local preview.
            if ((definition.BuildLocationRule == BuildLocationRule.NotInTiles
                    && (Grid.Objects[cell, 9] != null || Grid.HasDoor[cell]))
                || IsBlocker(Grid.Objects[cell, (int)definition.ObjectLayer])
                || IsBlocker(Grid.Objects[cell, (int)definition.TileLayer]))
                throw new InvalidOperationException("The utility path cell is blocked by a tile, door or incompatible object.");
        }

        private static bool IsBlocker(GameObject target)
            => target != null && target.GetComponent<BuildingPreview>() == null
                && target.GetComponent<KAnimGraphTileVisualizer>() == null;

        internal static void RequireEdge(BuildingDef definition, int fromCell, int toCell)
        {
            KAnimGraphTileVisualizer prefab = definition.BuildingComplete
                .GetComponent<KAnimGraphTileVisualizer>();
            // WireBuildTool admits every valid neighbouring wire edge. Other
            // utility tools also ask the manager whether each end can connect.
            if (prefab.connectionSource == KAnimGraphTileVisualizer.ConnectionSource.Electrical)
                return;
            IUtilityNetworkMgr manager = prefab.ConnectionManager
                ?? throw new InvalidOperationException("The utility network manager is unavailable.");
            UtilityConnections forward = UtilityConnectionsExtensions.DirectionFromToCell(fromCell, toCell);
            if (forward == 0
                || !manager.CanAddConnection(forward, fromCell, false, out string reason)
                || !manager.CanAddConnection(forward.InverseDirection(), toCell, false, out reason))
                throw new InvalidOperationException("The utility network refuses an adjacent path edge.");
        }

        internal static void RequireUtilityDefinition(BuildingDef definition)
        {
            if (!definition.isUtility
                || definition.BuildingComplete.GetComponent<KAnimGraphTileVisualizer>() == null
                || definition.BuildingUnderConstruction.GetComponent<KAnimGraphTileVisualizer>() == null)
                throw new InvalidOperationException("The selected definition has no utility connection path.");
        }

        internal static void RequireExisting(
            BuildingDef definition, GameObject target, BuildCommit commit)
        {
            RequireUtilityDefinition(definition);
            if (!Grid.IsValidCell(commit.Cell)
                || Grid.WorldIdx[commit.Cell] != commit.Identity.Descriptor.WorldId
                || commit.ObjectLayer != (int)definition.ObjectLayer
                || !ReferenceEquals(Grid.Objects[commit.Cell, (int)definition.TileLayer], target)
                || target.GetComponent<BuildingPreview>() != null
                || target.GetComponent<Building>()?.Def.PrefabID != commit.BuildingDefId
                || target.GetComponent<PrimaryElement>()?.Element.tag.Name
                    != commit.SelectedElementIds[0]
                || NativeBuildPrefab.HashFor(definition, commit.Kind) != commit.PrefabHash
                || target.PrefabID().GetHashCode() != commit.PrefabHash)
                throw new InvalidOperationException("The existing utility target no longer matches its planned cell, definition, material or world.");
        }

        internal static void Apply(GameObject target, int addedConnections)
        {
            if (addedConnections < 0 || addedConnections > 15)
                throw new InvalidOperationException("The utility connection mask is invalid.");
            KAnimGraphTileVisualizer utility = target.GetComponent<KAnimGraphTileVisualizer>()
                ?? throw new InvalidOperationException("The utility target has no connection component.");
            UtilityConnections merged = utility.Connections | (UtilityConnections)addedConnections;
            if (merged == utility.Connections) return;
            // Persist the mask on the blueprint and update the live network.
            // Constructable.FinishConstruction copies Connections to the finished
            // building, retaining exactly these edges after dupe construction.
            utility.UpdateConnections(merged);
            utility.Connections = merged;
            Building building = target.GetComponent<Building>();
            TileVisualizer.RefreshCell(Grid.PosToCell(target.transform.GetPosition()),
                building.Def.TileLayer, building.Def.ReplacementLayer);
        }
    }
}
