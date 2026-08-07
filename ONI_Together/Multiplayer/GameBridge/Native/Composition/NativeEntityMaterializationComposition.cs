using System;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.World;
using ONI_Together.Multiplayer.GameBridge.Native.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal sealed class NativeEntityMaterializationComposition
    {
        internal LifecycleRegistry Lifecycles { get; }
        internal NativeTargetHandlePort NativeTargets { get; }
        internal NativeMutationGate MutationGate { get; }
        internal IHarmonyExecutionPermitIssuer PermitIssuer { get; }
        internal WorldHarmonyIngressBindings WorldIngress { get; }
        internal EntityMaterializerRegistry Materializers { get; }
        internal EntityLifecycleExecutionCatalog EntityLifecycles { get; }
        internal GenericPrefabMaterializer GenericPrefab { get; }
        internal ElementResourceMaterializer ElementResource { get; }
        internal BuildingMaterializer Building { get; }
        internal IncubationMaterializer Incubation { get; }
        internal NativeEventMaterializationPort NativeEvents { get; }

        internal NativeEntityMaterializationComposition(
            LifecycleRegistry lifecycles,
            NativeTargetHandlePort nativeTargets,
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
                new NativeGenericPrefabNativeAdapter(NativeTargets));
            ElementResource = Materializers.RegisterElementResource(
                new NativeElementResourceNativeAdapter(NativeTargets));
            Building = Materializers.RegisterBuilding(
                new NativeBuildingNativeAdapter(NativeTargets));
            NativeEvents = new NativeEventMaterializationPort(
                Materializers,
                new NativeWorldModuleDependencies(
                    new NativeWorldRuntimeDependencies(
                        Lifecycles, MutationGate, NativeTargets),
                    new NativeWorldHarmonyDependencies(PermitIssuer, WorldIngress)));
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
