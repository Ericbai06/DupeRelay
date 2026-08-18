using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeBuildPlanningReadAdapter : IBuildPlanningReadPort
    {
        /// <summary>
        /// The planner has to ask the executor's exact question. A queued build
        /// runs through BuildingDef.TryPlace, whose IL calls
        /// IsValidPlaceLocation with replace_tile hardcoded to false and
        /// forwards restrictToActiveWorld. Asking a different predicate here --
        /// IsValidBuildLocation with replace_tile true -- approved placements
        /// TryPlace then refused, which is terminal at execution and takes the
        /// session down.
        /// </summary>
        private const bool ReplaceTile = false;

        /// <summary>
        /// Kept equal to <see cref="NativeBuildingNativeAdapter.RestrictToActiveWorld"/>.
        /// </summary>
        private const bool RestrictToActiveWorld =
            NativeBuildingNativeAdapter.RestrictToActiveWorld;

        /// <summary>
        /// Queued builds are planned as replaceable; nothing in the native
        /// placement call consumes this -- replacement is expressed by
        /// <see cref="BuildMaterializationKind.Replacement"/> -- but it stays on
        /// the commit because it is part of the canonical wire shape.
        /// </summary>
        private const bool ReplacementAllowed = true;

        /// <summary>
        /// A player's build order raises a construction site that dupes then
        /// build; it does not conjure the finished building.
        /// </summary>
        private const BuildMaterializationKind Kind
            = BuildMaterializationKind.Queued;


        public BuildPlanningResult Validate(BuildProposal proposal)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            BuildingDef definition = Assets.GetBuildingDef(proposal.BuildingDefId)
                ?? throw new InvalidOperationException(
                    $"Unknown Native building definition '{proposal.BuildingDefId}'.");
            // The hash of the prefab this placement will really instantiate --
            // for a queued build that is BuildingUnderConstruction, not the
            // completed building the def is named after. It becomes the planned
            // entity identity, which the binding compares against the object
            // the executor creates.
            int prefabHash = NativeBuildPrefab.HashFor(definition, Kind);
            Orientation nativeOrientation = (Orientation)proposal.Orientation.Value;
            if (!Enum.IsDefined(typeof(Orientation), nativeOrientation)
                || !IsOrientationAllowed(
                    nativeOrientation, definition.PermittedRotations))
                throw new InvalidOperationException(
                    "Requested orientation is not allowed by the Native building definition.");
            var placements = new List<BuildPlacement>(proposal.Cells.Count);
            foreach (int cell in proposal.Cells)
            {
                if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != proposal.WorldId)
                    throw new InvalidOperationException(
                        $"Build cell {cell} is not in world {proposal.WorldId}.");
                // Ask the game whether it will actually place here, and refuse
                // with its own reason. Without this the only thing that ever
                // noticed an unbuildable cell was TryPlace returning null at
                // execution -- long after the command was journaled, where the
                // failure is terminal and takes the session down. In
                // multiplayer this is not an edge case: a location is checked
                // in one player's UI and executed ticks later, by which time
                // another player may have filled it or dug it out.
                if (!definition.IsValidPlaceLocation(
                        null, cell, nativeOrientation, ReplaceTile,
                        out string invalidReason, RestrictToActiveWorld))
                {
                    throw new InvalidOperationException(
                        $"Build cell {cell} is not a valid location for "
                        + $"'{proposal.BuildingDefId}': "
                        + (string.IsNullOrWhiteSpace(invalidReason)
                            ? "the game gave no reason"
                            : invalidReason));
                }
                UnityEngine.Vector3 position = Grid.CellToPosCBC(
                    cell, Grid.SceneLayer.Building);
                placements.Add(new BuildPlacement(
                    cell,
                    new WorldPosition(position.x, position.y, position.z),
                    Kind,
                    prefabHash,
                    Grid.Temperature[cell],
                    (int)definition.ObjectLayer,
                    ReplacementAllowed,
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
