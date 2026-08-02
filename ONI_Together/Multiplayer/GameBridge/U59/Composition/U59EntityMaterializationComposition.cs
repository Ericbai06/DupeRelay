using System;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.U59.World;

namespace ONI_Together.Multiplayer.GameBridge.U59.Composition
{
    internal sealed class U59EntityMaterializationComposition
    {
        internal LifecycleRegistry Lifecycles { get; }
        internal U59NativeTargetHandlePort NativeTargets { get; }
        internal NativeMutationGate MutationGate { get; }
        internal IHarmonyExecutionPermitIssuer PermitIssuer { get; }
        internal WorldHarmonyIngressBindings WorldIngress { get; }
        internal EntityMaterializerRegistry Materializers { get; }
        internal EntityLifecycleExecutionCatalog EntityLifecycles { get; }
        internal GenericPrefabMaterializer GenericPrefab { get; }
        internal ElementResourceMaterializer ElementResource { get; }
        internal BuildingMaterializer Building { get; }
        internal IncubationMaterializer Incubation { get; }
        internal U59NativeEventMaterializationPort NativeEvents { get; }

        internal U59EntityMaterializationComposition(
            LifecycleRegistry lifecycles,
            U59NativeTargetHandlePort nativeTargets,
            NativeMutationGate mutationGate,
            IHarmonyExecutionPermitIssuer permitIssuer,
            WorldHarmonyIngressBindings worldIngress,
            IDestructionCoordinator destruction)
        {
            if (lifecycles == null) throw new ArgumentNullException(nameof(lifecycles));
            if (nativeTargets == null) throw new ArgumentNullException(nameof(nativeTargets));
            if (mutationGate == null) throw new ArgumentNullException(nameof(mutationGate));
            if (permitIssuer == null) throw new ArgumentNullException(nameof(permitIssuer));
            if (worldIngress == null) throw new ArgumentNullException(nameof(worldIngress));
            if (destruction == null) throw new ArgumentNullException(nameof(destruction));

            Lifecycles = lifecycles;
            NativeTargets = nativeTargets;
            MutationGate = mutationGate;
            PermitIssuer = permitIssuer;
            WorldIngress = worldIngress;
            Materializers = new EntityMaterializerRegistry(
                new EntityCreationMaterialization(Lifecycles), MutationGate);
            GenericPrefab = Materializers.RegisterGenericPrefab(
                new U59GenericPrefabNativeAdapter(NativeTargets));
            ElementResource = Materializers.RegisterElementResource(
                new U59ElementResourceNativeAdapter(NativeTargets));
            Building = Materializers.RegisterBuilding(
                new U59BuildingNativeAdapter(NativeTargets));
            NativeEvents = new U59NativeEventMaterializationPort(
                Materializers,
                new U59WorldModuleDependencies(
                    new U59WorldRuntimeDependencies(
                        Lifecycles, MutationGate, NativeTargets),
                    new U59WorldHarmonyDependencies(PermitIssuer, WorldIngress)));
            Incubation = Materializers.RegisterIncubation(NativeEvents);
            EntityLifecycles = new EntityLifecycleExecutionCatalog(
                Lifecycles,
                NativeTargets,
                Materializers,
                MutationGate,
                destruction);
        }
    }
}
