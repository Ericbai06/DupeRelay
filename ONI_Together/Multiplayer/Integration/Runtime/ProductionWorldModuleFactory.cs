using System;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration.Modules.World;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public static class ProductionWorldModuleFactory
    {
        public static WorldStateModule CreateNative(
            NativeWorldModuleDependencies dependencies,
            EntityMaterializerRegistry materializers)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            if (materializers == null)
                throw new ArgumentNullException(nameof(materializers));

            var targets = new NativeWorldTargetPorts(
                dependencies.Lifecycles, dependencies.NativeTargets);
            var state = new NativeWorldStateCommandPorts(
                dependencies.NativeTargets,
                dependencies.PermitIssuer,
                dependencies.IngressBindings);
            var nativeEvents = new NativeEventMaterializationPort(
                materializers,
                dependencies);
            IncubationMaterializer incubation = materializers.RequireIncubation();
            var executions = new WorldExecutionCatalog(
                targets,
                state,
                state,
                state,
                state,
                state,
                state,
                nativeEvents,
                targets,
                incubation,
                dependencies.MutationGate);
            return new WorldStateModule(
                executions,
                new AuthoritativeWorldRevisionPlanningPort(),
                new NativeBuildingConfigurationAdmissionPort(
                    targets,
                    dependencies.NativeTargets));
        }
    }
}
