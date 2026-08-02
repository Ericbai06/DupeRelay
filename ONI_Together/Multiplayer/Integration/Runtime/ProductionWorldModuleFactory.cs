using System;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.U59;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.Integration.Modules.World;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public static class ProductionWorldModuleFactory
    {
        public static WorldStateModule CreateU59(
            U59WorldModuleDependencies dependencies,
            EntityMaterializerRegistry materializers)
        {
            if (dependencies == null)
                throw new ArgumentNullException(nameof(dependencies));
            if (materializers == null)
                throw new ArgumentNullException(nameof(materializers));

            var targets = new U59WorldTargetPorts(
                dependencies.Lifecycles, dependencies.NativeTargets);
            var state = new U59WorldStateCommandPorts(
                dependencies.NativeTargets,
                dependencies.PermitIssuer,
                dependencies.IngressBindings);
            var nativeEvents = new U59NativeEventMaterializationPort(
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
                new U59BuildingConfigurationAdmissionPort(
                    targets,
                    dependencies.NativeTargets));
        }
    }
}
