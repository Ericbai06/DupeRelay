using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeBuildingNativeAdapter : IBuildingNativeAdapter
    {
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
            BuildingDef definition = Assets.GetBuildingDef(commit.BuildingDefId)
                ?? throw new InvalidOperationException(
                    $"Unknown Native building definition '{commit.BuildingDefId}'.");
            if (definition.PrefabID.GetHashCode() != commit.PrefabHash)
                throw new InvalidOperationException(
                    "Resolved Native building definition has a different prefab hash.");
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
                BuildMaterializationKind.Queued => definition.TryPlace(
                    null,
                    position,
                    orientation,
                    selectedElements,
                    commit.FacadeId,
                    commit.ReplacementAllowed,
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
                throw new InvalidOperationException(
                    "Native building materialization returned no native object.");
            observation.MarkObservableSideEffect();
            return _nativeTargets.Bind(commit.Identity, result);
        }

        private static Vector3 ToVector(WorldPosition value)
            => new(value.X, value.Y, value.Z);
    }
}
