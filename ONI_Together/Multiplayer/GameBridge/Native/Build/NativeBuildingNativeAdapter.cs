using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeBuildingNativeAdapter : IUtilityBuildingNativeAdapter
    {
        /// <summary>
        /// Never restrict an authoritative build to the locally viewed
        /// asteroid. The planner asks the same question with the same value;
        /// see <see cref="NativeBuildPlanningReadAdapter"/>.
        /// </summary>
        internal const bool RestrictToActiveWorld = false;

        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeBuildingNativeAdapter(NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public ExpectedBindingDescriptor Materialize(
            BuildCommit commit,
            INativeMaterializationObservation observation)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            if (commit.ExistingUtility)
                throw new InvalidOperationException("Existing utilities must use the connection update route.");
            BuildingDef definition = Assets.GetBuildingDef(commit.BuildingDefId)
                ?? throw new InvalidOperationException(
                    $"Unknown Native building definition '{commit.BuildingDefId}'.");
            if (commit.UtilityConnections >= 0)
                NativeUtilityBuildingConnections.RequireUtilityDefinition(definition);
            // Against the prefab this kind instantiates, not the def's own name:
            // a queued build raises BuildingUnderConstruction, and that is what
            // the planner recorded as the entity identity.
            int expectedPrefabHash = NativeBuildPrefab.HashFor(
                definition, commit.Kind);
            if (expectedPrefabHash != commit.PrefabHash)
                throw new InvalidOperationException(
                    "Resolved Native building definition has a different prefab"
                    + " hash for kind " + commit.Kind + ": expected "
                    + expectedPrefabHash + ", commit carries "
                    + commit.PrefabHash + ".");
            IList<Tag> selectedElements = commit.CopySelectedElementIds()
                .Select(id => new Tag(id))
                .ToList();
            Orientation orientation = (Orientation)commit.Orientation.Value;
            Vector3 position = ToVector(commit.Position);
            GameObject result = commit.Kind switch
            {
                BuildMaterializationKind.Completed => definition.Build(
                    commit.Cell,
                    orientation,
                    null,
                    selectedElements,
                    commit.Temperature,
                    commit.FacadeId,
                    true,
                    commit.TimeBuilt),
                // The sixth argument is restrictToActiveWorld, not a
                // replacement flag: TryPlace hardcodes replace_tile to false
                // and forwards this to IsValidPlaceLocation, which compares
                // Grid.WorldIdx[cell] against ClusterManager.activeWorldId --
                // the asteroid the *local camera* is looking at. Passing
                // commit.ReplacementAllowed here made an authoritative command
                // succeed or fail on each machine's own view: two players on
                // different asteroids would disagree about the same build, and
                // the one that refused threw terminal and killed the session.
                // An authoritative apply must not consult local view state.
                BuildMaterializationKind.Queued => definition.TryPlace(
                    null,
                    position,
                    orientation,
                    selectedElements,
                    commit.FacadeId,
                    RestrictToActiveWorld,
                    commit.ObjectLayer),
                BuildMaterializationKind.Replacement => definition.TryReplaceTile(
                    null,
                    position,
                    orientation,
                    selectedElements,
                    commit.FacadeId),
                _ => throw new ArgumentOutOfRangeException()
            };
            if (result == null || result.IsNullOrDestroyed())
            {
                // Still terminal: the command is journaled, so a peer that
                // cannot raise the building has left lockstep. But it has to
                // name what it failed to raise -- the planner is supposed to
                // have refused this location already, and the only way to find
                // out which check it slipped past is to know the cell.
                throw new InvalidOperationException(
                    "Native building materialization returned no native object"
                    + $" for '{commit.BuildingDefId}' at cell {commit.Cell}"
                    + $" ({commit.Kind}, orientation {orientation},"
                    + $" facade '{commit.FacadeId}').");
            }
            observation.MarkObservableSideEffect();
            if (commit.UtilityConnections >= 0)
            {
                NativeUtilityBuildingConnections.Apply(result, commit.UtilityConnections);
            }
            // BuildingDef creates the object without the build tool's final
            // priority assignment. Every peer must apply the captured command
            // value here, before binding, rather than its local UI selection.
            // Completed prefabs can legitimately have no priority component.
            result.GetComponent<Prioritizable>()?.SetMasterPriority(
                new PrioritySetting(
                    (PriorityScreen.PriorityClass)commit.PriorityClass,
                    commit.PriorityValue));
            return _nativeTargets.Bind(commit.Identity, result);
        }

        public ExpectedBindingDescriptor ApplyUtilityConnections(BuildCommit commit)
        {
            if (commit == null || !commit.ExistingUtility || commit.UtilityConnections < 0)
                throw new ArgumentException("An existing utility connection commit is required.", nameof(commit));
            BuildingDef definition = Assets.GetBuildingDef(commit.BuildingDefId)
                ?? throw new InvalidOperationException("The utility definition is unavailable.");
            GameObject target = _nativeTargets.Require(commit.Identity.ToTarget(
                ONI_Together.Multiplayer.Common.Protocol.CommandScope.Building));
            NativeUtilityBuildingConnections.RequireExisting(definition, target, commit);
            NativeUtilityBuildingConnections.Apply(target, commit.UtilityConnections);
            return new ExpectedBindingDescriptor(commit.Identity);
        }

        private static Vector3 ToVector(WorldPosition value)
            => new(value.X, value.Y, value.Z);
    }
}
