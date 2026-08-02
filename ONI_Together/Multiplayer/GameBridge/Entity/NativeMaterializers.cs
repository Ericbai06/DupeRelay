using System;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public sealed class GenericPrefabMaterializer : IGenericPrefabMaterializer
    {
        private readonly IGenericPrefabNativeAdapter _nativeAdapter;
        private readonly EntityCreationMaterialization _creation;
        private readonly NativeMutationGate _mutationGate;

        public GenericPrefabMaterializer(
            IGenericPrefabNativeAdapter nativeAdapter,
            EntityCreationMaterialization creation,
            NativeMutationGate mutationGate)
        {
            _nativeAdapter = nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter));
            _creation = creation ?? throw new ArgumentNullException(nameof(creation));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public ExpectedBindingDescriptor Materialize(GenericPrefabDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            if (descriptor.IsNativeRequired
                || descriptor.Identity.Descriptor.Family == EntityFamily.Building)
                throw new InvalidOperationException(
                    "Native-required prefab and completed building cannot use generic materialization.");
            _mutationGate.Require(
                NativeMutationAdmission.CommandExecution | NativeMutationAdmission.LoadApplication,
                "generic-prefab.instantiate");
            return _creation.Execute(
                descriptor.Identity,
                new ExpectedBindingDescriptor(descriptor.Identity),
                observation => _nativeAdapter.Instantiate(
                    descriptor, observation));
        }
    }

    public sealed class ElementResourceMaterializer : IElementResourceMaterializer
    {
        private readonly IElementResourceNativeAdapter _nativeAdapter;
        private readonly EntityCreationMaterialization _creation;
        private readonly NativeMutationGate _mutationGate;

        public ElementResourceMaterializer(
            IElementResourceNativeAdapter nativeAdapter,
            EntityCreationMaterialization creation,
            NativeMutationGate mutationGate)
        {
            _nativeAdapter = nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter));
            _creation = creation ?? throw new ArgumentNullException(nameof(creation));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public ExpectedBindingDescriptor Materialize(ElementResourceDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            _mutationGate.Require(
                NativeMutationAdmission.CommandExecution,
                "element-resource.spawn");
            return _creation.Execute(
                descriptor.Identity,
                new ExpectedBindingDescriptor(descriptor.Identity),
                observation => _nativeAdapter.Spawn(
                    descriptor, observation));
        }
    }

    public sealed class DestructionCoordinator : IDestructionCoordinator
    {
        private readonly LifecycleRegistry _lifecycles;
        private readonly IDestructionNativeAdapter _nativeAdapter;
        private readonly NativeMutationGate _mutationGate;

        public DestructionCoordinator(
            LifecycleRegistry lifecycles,
            IDestructionNativeAdapter nativeAdapter,
            NativeMutationGate mutationGate)
        {
            _lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            _nativeAdapter = nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter));
            _mutationGate = mutationGate ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public void Destroy(EntityLifecycleIdentity identity, IResolvedSyncTarget target)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            _mutationGate.Require(
                NativeMutationAdmission.CommandExecution | NativeMutationAdmission.LoadApplication,
                "entity.destroy");
            if (!_lifecycles.BeginNativeCleanup(identity))
                return;
            try
            {
                _nativeAdapter.Destroy(target);
                _lifecycles.CompleteNativeCleanup(identity);
            }
            catch (Exception exception)
            {
                _lifecycles.PoisonAfterNativeSideEffect(identity);
                throw new InvalidOperationException(
                    "Native entity destruction failed and poisoned the lifecycle registry.",
                    exception);
            }
        }
    }
}
