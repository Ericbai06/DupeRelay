using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59GenericPrefabNativeAdapter : IGenericPrefabNativeAdapter
    {
        private readonly U59NativeTargetHandlePort _nativeTargets;

        public U59GenericPrefabNativeAdapter(U59NativeTargetHandlePort nativeTargets)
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
                    $"Unknown U59 prefab '{descriptor.PrefabId}'.");
            if (prefab.GetComponent<Building>() != null)
                throw new InvalidOperationException(
                    "Building prefabs must use U59BuildingNativeAdapter.");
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
                    "U59 generic prefab instantiation returned no native object.");
            observation.MarkObservableSideEffect();
            return _nativeTargets.Bind(descriptor.Identity, result);
        }
    }

    public sealed class U59ElementResourceNativeAdapter : IElementResourceNativeAdapter
    {
        private readonly U59NativeTargetHandlePort _nativeTargets;

        public U59ElementResourceNativeAdapter(U59NativeTargetHandlePort nativeTargets)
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
                    $"Unknown U59 element substance '{descriptor.ElementId}'.");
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
                    "U59 element resource spawn returned no native object.");
            observation.MarkObservableSideEffect();
            return _nativeTargets.Bind(descriptor.Identity, result);
        }
    }

    public sealed class U59DestructionNativeAdapter : IDestructionNativeAdapter
    {
        private readonly U59NativeTargetHandlePort _nativeTargets;

        public U59DestructionNativeAdapter(U59NativeTargetHandlePort nativeTargets)
        {
            _nativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
        }

        public void Destroy(IResolvedSyncTarget target)
            => Util.KDestroyGameObject(_nativeTargets.Require(target));
    }
}
