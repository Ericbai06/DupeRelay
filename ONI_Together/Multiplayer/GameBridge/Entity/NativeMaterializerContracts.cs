using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class GenericPrefabDescriptor
    {
        public string PrefabId { get; }
        public WorldPosition Position { get; }
        public WorldRotation Rotation { get; }
        public bool IsNativeRequired { get; }
        public EntityLifecycleIdentity Identity { get; }

        public GenericPrefabDescriptor(
            string prefabId,
            WorldPosition position,
            WorldRotation rotation,
            bool isNativeRequired,
            EntityLifecycleIdentity identity)
        {
            if (string.IsNullOrWhiteSpace(prefabId))
                throw new ArgumentException("Prefab id is required.", nameof(prefabId));
            PrefabId = prefabId;
            Position = position;
            Rotation = rotation;
            IsNativeRequired = isNativeRequired;
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (identity.Descriptor.Family != EntityFamily.GenericPrefab)
                throw new ArgumentException(
                    "Generic prefab identity must use the generic prefab family.",
                    nameof(identity));
        }
    }

    public interface IGenericPrefabMaterializer
    {
        ExpectedBindingDescriptor Materialize(GenericPrefabDescriptor descriptor);
    }

    public interface IGenericPrefabNativeAdapter
    {
        ExpectedBindingDescriptor Instantiate(
            GenericPrefabDescriptor descriptor,
            INativeMaterializationObservation observation);
    }

    public sealed class ElementResourceDescriptor
    {
        public string ElementId { get; }
        public WorldPosition Position { get; }
        public float Mass { get; }
        public float Temperature { get; }
        public byte DiseaseIndex { get; }
        public int DiseaseCount { get; }
        public bool PreventMerge { get; }
        public bool ForceCopyElement { get; }
        public bool ForceTemperature { get; }
        public EntityLifecycleIdentity Identity { get; }

        public ElementResourceDescriptor(
            string elementId,
            WorldPosition position,
            float mass,
            float temperature,
            byte diseaseIndex,
            int diseaseCount,
            bool preventMerge,
            bool forceCopyElement,
            bool forceTemperature,
            EntityLifecycleIdentity identity)
        {
            if (string.IsNullOrWhiteSpace(elementId))
                throw new ArgumentException("Element id is required.", nameof(elementId));
            if (mass <= 0 || float.IsNaN(mass) || float.IsInfinity(mass))
                throw new ArgumentOutOfRangeException(nameof(mass));
            if (float.IsNaN(temperature) || float.IsInfinity(temperature))
                throw new ArgumentOutOfRangeException(nameof(temperature));
            if (diseaseCount < 0)
                throw new ArgumentOutOfRangeException(nameof(diseaseCount));
            ElementId = elementId;
            Position = position;
            Mass = mass;
            Temperature = temperature;
            DiseaseIndex = diseaseIndex;
            DiseaseCount = diseaseCount;
            PreventMerge = preventMerge;
            ForceCopyElement = forceCopyElement;
            ForceTemperature = forceTemperature;
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (identity.Descriptor.Family != EntityFamily.ElementResource)
                throw new ArgumentException(
                    "Element identity must use the element resource family.",
                    nameof(identity));
        }
    }

    public interface IElementResourceMaterializer
    {
        ExpectedBindingDescriptor Materialize(ElementResourceDescriptor descriptor);
    }

    public interface IElementResourceNativeAdapter
    {
        ExpectedBindingDescriptor Spawn(
            ElementResourceDescriptor descriptor,
            INativeMaterializationObservation observation);
    }

    public sealed class MinionDescriptor
    {
        public string ModelId { get; }
        public ImmutablePayload InitializerState { get; }
        public EntityLifecycleIdentity Identity { get; }

        public MinionDescriptor(
            string modelId,
            ImmutablePayload initializerState,
            EntityLifecycleIdentity identity)
        {
            if (string.IsNullOrWhiteSpace(modelId))
                throw new ArgumentException("Minion model id is required.", nameof(modelId));
            ModelId = modelId;
            InitializerState = initializerState == null
                ? throw new ArgumentNullException(nameof(initializerState))
                : new ImmutablePayload(initializerState.ToArray());
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (identity.Descriptor.Family != EntityFamily.Minion)
                throw new ArgumentException(
                    "Minion identity must use the minion family.",
                    nameof(identity));
        }
    }

    public interface IMinionMaterializer
    {
        ExpectedBindingDescriptor Materialize(MinionDescriptor descriptor);
    }

    public sealed class CreatureDescriptor
    {
        public string TemplateId { get; }
        public ImmutablePayload TemplateArguments { get; }
        public EntityLifecycleIdentity Identity { get; }

        public CreatureDescriptor(
            string templateId,
            ImmutablePayload templateArguments,
            EntityLifecycleIdentity identity)
        {
            if (string.IsNullOrWhiteSpace(templateId))
                throw new ArgumentException("Creature template id is required.", nameof(templateId));
            TemplateId = templateId;
            TemplateArguments = templateArguments == null
                ? throw new ArgumentNullException(nameof(templateArguments))
                : new ImmutablePayload(templateArguments.ToArray());
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (identity.Descriptor.Family != EntityFamily.Creature)
                throw new ArgumentException(
                    "Creature identity must use the creature family.",
                    nameof(identity));
        }
    }

    public interface ICreatureMaterializer
    {
        ExpectedBindingDescriptor Materialize(CreatureDescriptor descriptor);
    }

    public interface IDestructionCoordinator
    {
        void Destroy(EntityLifecycleIdentity identity, IResolvedSyncTarget target);
    }

    public interface IDestructionNativeAdapter
    {
        void Destroy(IResolvedSyncTarget target);
    }
}
