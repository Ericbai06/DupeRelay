using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public interface IEntityMaterializer
    {
        EntityFamily Family { get; }
        ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command);
        void ApplyState(EntityLifecycleCommand command, IResolvedSyncTarget target);
    }

    public sealed class EntityMaterializerRegistry
    {
        private interface IEntityFamilyRoute
        {
            EntityFamily Family { get; }
        }

        private sealed class GenericPrefabRoute : IEntityFamilyRoute
        {
            internal GenericPrefabMaterializer Materializer { get; }
            public EntityFamily Family => EntityFamily.GenericPrefab;

            internal GenericPrefabRoute(GenericPrefabMaterializer materializer)
                => Materializer = materializer;
        }

        private sealed class ElementResourceRoute : IEntityFamilyRoute
        {
            internal ElementResourceMaterializer Materializer { get; }
            public EntityFamily Family => EntityFamily.ElementResource;

            internal ElementResourceRoute(ElementResourceMaterializer materializer)
                => Materializer = materializer;
        }

        private sealed class BuildingRoute : IEntityFamilyRoute
        {
            internal BuildingMaterializer Materializer { get; }
            public EntityFamily Family => EntityFamily.Building;

            internal BuildingRoute(BuildingMaterializer materializer)
                => Materializer = materializer;
        }

        private sealed class IncubationRoute : IEntityFamilyRoute
        {
            internal IncubationMaterializer Materializer { get; }
            public EntityFamily Family => EntityFamily.Creature;

            internal IncubationRoute(IncubationMaterializer materializer)
                => Materializer = materializer;
        }

        private readonly Dictionary<EntityFamily, IEntityMaterializer> _materializers = new();
        private readonly Dictionary<EntityFamily, IEntityFamilyRoute> _familyRoutes = new();
        private readonly EntityCreationMaterialization _creation;
        private readonly NativeMutationGate _mutationGate;

        public EntityMaterializerRegistry(
            EntityCreationMaterialization creation,
            NativeMutationGate mutationGate)
        {
            _creation = creation ?? throw new ArgumentNullException(nameof(creation));
            _mutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
        }

        public void Register(IEntityMaterializer materializer)
        {
            if (materializer == null)
                throw new ArgumentNullException(nameof(materializer));
            if (!_materializers.TryAdd(materializer.Family, materializer))
                throw new InvalidOperationException(
                    $"Entity family '{materializer.Family}' already has a materializer.");
        }

        public ExpectedBindingDescriptor Materialize(EntityLifecycleCommand command)
            => Require(command).Materialize(command);

        public GenericPrefabMaterializer RegisterGenericPrefab(
            IGenericPrefabNativeAdapter nativeAdapter)
        {
            var materializer = new GenericPrefabMaterializer(
                nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter)),
                _creation,
                _mutationGate);
            RegisterRoute(new GenericPrefabRoute(materializer));
            return materializer;
        }

        public ElementResourceMaterializer RegisterElementResource(
            IElementResourceNativeAdapter nativeAdapter)
        {
            var materializer = new ElementResourceMaterializer(
                nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter)),
                _creation,
                _mutationGate);
            RegisterRoute(new ElementResourceRoute(materializer));
            return materializer;
        }

        public BuildingMaterializer RegisterBuilding(
            IBuildingNativeAdapter nativeAdapter)
        {
            var materializer = new BuildingMaterializer(
                nativeAdapter ?? throw new ArgumentNullException(nameof(nativeAdapter)),
                _creation,
                _mutationGate);
            RegisterRoute(new BuildingRoute(materializer));
            return materializer;
        }

        public IncubationMaterializer RegisterIncubation(
            IIncubationNativePort nativePort)
        {
            var materializer = new IncubationMaterializer(
                _creation,
                nativePort ?? throw new ArgumentNullException(nameof(nativePort)),
                _mutationGate);
            RegisterRoute(new IncubationRoute(materializer));
            return materializer;
        }

        public IncubationMaterializer RequireIncubation()
            => RequireRoute<IncubationRoute>(EntityFamily.Creature).Materializer;

        public void ApplyState(
            EntityLifecycleCommand command,
            IResolvedSyncTarget target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            Require(command).ApplyState(command, target);
        }

        public CommandExecutionResult Execute(
            EntityLifecycleCommand command,
            EntityLifecycleTarget target,
            CommandExecutionContext context)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            if (command.Operation == EntityLifecycleOperation.Create)
            {
                if (!target.IsCreation)
                    return CommandExecutionResult.Failure(
                        "Entity creation requires a planned creation target.");
                ExpectedBindingDescriptor observed = Materialize(command);
                if (!observed.Equals(target.PlannedCreation.ExpectedBinding))
                    return CommandExecutionResult.Failure(
                        "Entity materialization returned a conflicting binding.");
                return CommandExecutionResult.Success;
            }

            if (command.Operation == EntityLifecycleOperation.ApplyState)
            {
                if (target.IsCreation)
                    return CommandExecutionResult.Failure(
                        "Entity state application requires an existing target.");
                ApplyState(command, target.Existing);
                return CommandExecutionResult.Success;
            }

            throw new InvalidOperationException(
                "Entity lifecycle operation has no registered native execution seam.");
        }

        internal void RegisterLifecycleMaterializers()
        {
            RegisterLifecycleMaterializer<GenericPrefabRoute,
                GenericPrefabEntityLifecycleMaterializer>(
                EntityFamily.GenericPrefab,
                route => new GenericPrefabEntityLifecycleMaterializer(
                    route.Materializer));
            RegisterLifecycleMaterializer<ElementResourceRoute,
                ElementResourceEntityLifecycleMaterializer>(
                EntityFamily.ElementResource,
                route => new ElementResourceEntityLifecycleMaterializer(
                    route.Materializer));
            RegisterLifecycleMaterializer<BuildingRoute,
                BuildingEntityLifecycleMaterializer>(
                EntityFamily.Building,
                route => new BuildingEntityLifecycleMaterializer(
                    route.Materializer));
        }

        private void RegisterLifecycleMaterializer<TRoute, TMaterializer>(
            EntityFamily family,
            Func<TRoute, TMaterializer> factory)
            where TRoute : class, IEntityFamilyRoute
            where TMaterializer : class, IEntityMaterializer
        {
            if (_materializers.ContainsKey(family))
                return;
            if (_familyRoutes.TryGetValue(family, out IEntityFamilyRoute route)
                && route is TRoute typedRoute)
                Register(factory(typedRoute));
        }

        private IEntityMaterializer Require(EntityLifecycleCommand command)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (!_materializers.TryGetValue(
                    command.Identity.Descriptor.Family,
                    out IEntityMaterializer materializer))
                throw new InvalidOperationException(
                    $"No materializer is registered for '{command.Identity.Descriptor.Family}'.");
            return materializer;
        }

        private void RegisterRoute(IEntityFamilyRoute route)
        {
            if (!_familyRoutes.TryAdd(route.Family, route))
                throw new InvalidOperationException(
                    $"Entity family '{route.Family}' already has a typed materialization route.");
        }

        private TRoute RequireRoute<TRoute>(EntityFamily family)
            where TRoute : class, IEntityFamilyRoute
        {
            if (!_familyRoutes.TryGetValue(family, out IEntityFamilyRoute route)
                || route is not TRoute typedRoute)
                throw new InvalidOperationException(
                    $"No typed materialization route is registered for '{family}'.");
            return typedRoute;
        }
    }

}
