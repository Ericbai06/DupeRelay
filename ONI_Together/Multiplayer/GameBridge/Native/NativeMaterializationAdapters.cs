using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeGenericPrefabNativeAdapter : IGenericPrefabNativeAdapter
    {
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeGenericPrefabNativeAdapter(NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public ExpectedBindingDescriptor Instantiate(
            GenericPrefabDescriptor descriptor,
            INativeMaterializationObservation observation)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            GameObject prefab = Assets.GetPrefab(new Tag(descriptor.PrefabId))
                ?? throw new InvalidOperationException(
                    $"Unknown Native prefab '{descriptor.PrefabId}'.");
            if (prefab.GetComponent<Building>() != null)
                throw new InvalidOperationException(
                    "Building prefabs must use NativeBuildingNativeAdapter.");
            GameObject result = Util.KInstantiate(
                prefab,
                new Vector3(
                    descriptor.Position.X,
                    descriptor.Position.Y,
                    descriptor.Position.Z),
                new Quaternion(
                    descriptor.Rotation.X,
                    descriptor.Rotation.Y,
                    descriptor.Rotation.Z,
                    descriptor.Rotation.W));
            if (result == null || result.IsNullOrDestroyed())
                throw new InvalidOperationException(
                    "Native generic prefab instantiation returned no native object.");
            observation.MarkObservableSideEffect();
            return _nativeTargets.Bind(descriptor.Identity, result);
        }
    }

    public sealed class NativeElementResourceNativeAdapter : IElementResourceNativeAdapter
    {
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeElementResourceNativeAdapter(NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public ExpectedBindingDescriptor Spawn(
            ElementResourceDescriptor descriptor,
            INativeMaterializationObservation observation)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            if (observation == null)
                throw new ArgumentNullException(nameof(observation));
            Substance substance = ElementLoader.GetElement(new Tag(descriptor.ElementId))?.substance
                ?? throw new InvalidOperationException(
                    $"Unknown Native element substance '{descriptor.ElementId}'.");
            GameObject result = substance.SpawnResource(
                new Vector3(
                    descriptor.Position.X,
                    descriptor.Position.Y,
                    descriptor.Position.Z),
                descriptor.Mass,
                descriptor.Temperature,
                descriptor.DiseaseIndex,
                descriptor.DiseaseCount,
                descriptor.PreventMerge,
                descriptor.ForceCopyElement,
                descriptor.ForceTemperature);
            if (result == null || result.IsNullOrDestroyed())
                throw new InvalidOperationException(
                    "Native element resource spawn returned no native object.");
            observation.MarkObservableSideEffect();
            return _nativeTargets.Bind(descriptor.Identity, result);
        }
    }

    public sealed class NativeDestructionNativeAdapter : IDestructionNativeAdapter
    {
        private readonly NativeTargetHandlePort _nativeTargets;

        public NativeDestructionNativeAdapter(NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public void Destroy(IResolvedSyncTarget target)
            => Util.KDestroyGameObject(_nativeTargets.Require(target));
    }
}
