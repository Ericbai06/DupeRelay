using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;

namespace ONI_Together.Multiplayer.GameBridge.U59
{
    public sealed class U59BuildLifecycleDependencies
    {
        public LifecycleRegistry Lifecycles { get; }
        public BuildingMaterializer BuildingMaterializer { get; }
        public IBuildingIdentityReservationPort BuildingReservations { get; }

        public U59BuildLifecycleDependencies(
            LifecycleRegistry lifecycles,
            BuildingMaterializer buildingMaterializer,
            IBuildingIdentityReservationPort buildingReservations)
        {
            Lifecycles = lifecycles ?? throw new ArgumentNullException(nameof(lifecycles));
            BuildingMaterializer = buildingMaterializer
                ?? throw new ArgumentNullException(nameof(buildingMaterializer));
            BuildingReservations = buildingReservations
                ?? throw new ArgumentNullException(nameof(buildingReservations));
        }
    }

    public sealed class U59ToolHarmonyDependencies
    {
        public ToolHarmonyIngressBindings Bindings { get; }
        public IHarmonyExecutionPermitIssuer Permits { get; }

        public U59ToolHarmonyDependencies(
            ToolHarmonyIngressBindings bindings,
            IHarmonyExecutionPermitIssuer permits)
        {
            Bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
            Permits = permits ?? throw new ArgumentNullException(nameof(permits));
        }
    }

    public sealed class U59BuildToolProductionDependencies
    {
        public U59BuildLifecycleDependencies Lifecycle { get; }
        public NativeMutationGate MutationGate { get; }
        public U59ToolHarmonyDependencies Harmony { get; }

        public U59BuildToolProductionDependencies(
            U59BuildLifecycleDependencies lifecycle,
            NativeMutationGate mutationGate,
            U59ToolHarmonyDependencies harmony)
        {
            Lifecycle = lifecycle
                ?? throw new ArgumentNullException(nameof(lifecycle));
            MutationGate = mutationGate
                ?? throw new ArgumentNullException(nameof(mutationGate));
            Harmony = harmony ?? throw new ArgumentNullException(nameof(harmony));
        }
    }

    public sealed class U59BuildToolProductionPorts
    {
        public U59NativeTargetHandlePort NativeTargets { get; }
        public U59ToolCommandPorts ToolCommands { get; }
        public U59CellRangeTargetPort CellRangeTargets { get; }
        public IBuildPlanningReadPort BuildPlanning { get; }
        public IMovePlanningReadPort MovePlanning { get; }
        public IBuildingIdentityReservationPort BuildingReservations { get; }
        public BuildCommitPlanFactory BuildPlans { get; }
        public BuildPlannedCreationTargetBinding BuildTargets { get; }
        public BuildingMaterializer BuildingMaterializer { get; }
        public BuildingCommandExecutor BuildExecutor { get; }
        public CopySettingsTargetResolver CopySettingsTargets { get; }
        public IdentityLookupTargetResolver<BuildingLifecycleCommit>
            BuildingLifecycleTargets { get; }
        public IdentityLookupTargetResolver<MoveCommit> MoveTargets { get; }
        public IdentityLookupTargetResolver<EntityPriorityCommit>
            EntityPriorityTargets { get; }

        public static U59BuildToolProductionPorts Create(
            U59NativeTargetHandlePort nativeTargets,
            U59BuildToolProductionDependencies dependencies)
            => new(nativeTargets, dependencies);

        public U59BuildToolProductionPorts(
            U59NativeTargetHandlePort nativeTargets,
            U59BuildToolProductionDependencies dependencies)
        {
            NativeTargets = nativeTargets
                ?? throw new ArgumentNullException(nameof(nativeTargets));
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));

            ToolCommands = new U59ToolCommandPorts(
                nativeTargets,
                dependencies.Harmony.Bindings,
                dependencies.Harmony.Permits);
            CellRangeTargets = new U59CellRangeTargetPort();
            BuildPlanning = new U59BuildPlanningReadAdapter();
            MovePlanning = new U59MovePlanningReadAdapter(nativeTargets);
            BuildingReservations = dependencies.Lifecycle.BuildingReservations;
            BuildPlans = new BuildCommitPlanFactory();
            BuildTargets = new BuildPlannedCreationTargetBinding();
            CopySettingsTargets = new CopySettingsTargetResolver(
                dependencies.Lifecycle.Lifecycles, nativeTargets);
            BuildingLifecycleTargets = ExistingTarget<BuildingLifecycleCommit>(
                dependencies.Lifecycle.Lifecycles, nativeTargets);
            MoveTargets = ExistingTarget<MoveCommit>(
                dependencies.Lifecycle.Lifecycles, nativeTargets);
            EntityPriorityTargets = ExistingTarget<EntityPriorityCommit>(
                dependencies.Lifecycle.Lifecycles, nativeTargets);

            BuildingMaterializer = dependencies.Lifecycle.BuildingMaterializer;
            BuildExecutor = new BuildingCommandExecutor(BuildingMaterializer);
        }

        private static IdentityLookupTargetResolver<TPayload> ExistingTarget<TPayload>(
            IIdentityLookup lifecycles,
            INativeTargetHandlePort nativeTargets)
            where TPayload : ICommandPayload
            => new(lifecycles, nativeTargets);
    }
}
