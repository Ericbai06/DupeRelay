using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59BuildPlanningReadAdapter : IBuildPlanningReadPort
    {
        public BuildPlanningResult Validate(BuildProposal proposal)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            BuildingDef definition = Assets.GetBuildingDef(proposal.BuildingDefId)
                ?? throw new InvalidOperationException(
                    $"Unknown U59 building definition '{proposal.BuildingDefId}'.");
            int prefabHash = definition.PrefabID.GetHashCode();
            if (prefabHash == 0)
                throw new InvalidOperationException(
                    "U59 building definition has no stable prefab hash.");
            Orientation nativeOrientation = (Orientation)proposal.Orientation.Value;
            if (!Enum.IsDefined(typeof(Orientation), nativeOrientation)
                || !IsOrientationAllowed(
                    nativeOrientation, definition.PermittedRotations))
                throw new InvalidOperationException(
                    "Requested orientation is not allowed by the U59 building definition.");
            var placements = new List<BuildPlacement>(proposal.Cells.Count);
            foreach (int cell in proposal.Cells)
            {
                if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != proposal.WorldId)
                    throw new InvalidOperationException(
                        $"Build cell {cell} is not in world {proposal.WorldId}.");
                UnityEngine.Vector3 position = Grid.CellToPosCBC(
                    cell, Grid.SceneLayer.Building);
                placements.Add(new BuildPlacement(
                    cell,
                    new WorldPosition(position.x, position.y, position.z),
                    BuildMaterializationKind.Queued,
                    prefabHash,
                    Grid.Temperature[cell],
                    (int)definition.ObjectLayer,
                    true,
                    0f));
            }
            return new BuildPlanningResult(placements);
        }

        private static bool IsOrientationAllowed(
            Orientation orientation,
            PermittedRotations permitted)
        {
            if (orientation == Orientation.Neutral)
                return true;
            return permitted switch
            {
                PermittedRotations.R360 => orientation == Orientation.R90
                    || orientation == Orientation.R180
                    || orientation == Orientation.R270,
                PermittedRotations.R90 => orientation == Orientation.R90,
                PermittedRotations.FlipH => orientation == Orientation.FlipH,
                PermittedRotations.FlipV => orientation == Orientation.FlipV,
                _ => false
            };
        }
    }
}
