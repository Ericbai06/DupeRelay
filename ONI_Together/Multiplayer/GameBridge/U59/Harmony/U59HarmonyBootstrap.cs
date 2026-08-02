using System;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;
using ONI_Together.Multiplayer.GameBridge.U59.World;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    public sealed class U59HarmonyBootstrap
    {
        private sealed class InstalledCallbackRuntime
        {
            internal U59SimulationLoopAdapter Simulation { get; }
            internal U59PreGenerationNativeTickFactsSource PreGenerationTicks
                { get; }
            internal HarmonySyncBridge ProposalBridge { get; }
            internal U59NativeLayoutProducerIngress NativeProducerIngress { get; }
            internal System.Reflection.MethodInfo NativeProducerTarget { get; }
            internal ToolHarmonyIngressBindings ToolIngress { get; }
            internal WorldHarmonyIngressBindings WorldIngress { get; }
            internal SocialHarmonyIngressBindings SocialIngress { get; }

            internal InstalledCallbackRuntime(
                U59SimulationLoopAdapter simulation,
                U59PreGenerationNativeTickFactsSource preGenerationTicks,
                HarmonySyncBridge proposalBridge,
                U59NativeLayoutProducerIngress nativeProducerIngress,
                System.Reflection.MethodInfo nativeProducerTarget,
                ToolHarmonyIngressBindings toolIngress,
                WorldHarmonyIngressBindings worldIngress,
                SocialHarmonyIngressBindings socialIngress)
            {
                Simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
                PreGenerationTicks = preGenerationTicks
                    ?? throw new ArgumentNullException(nameof(preGenerationTicks));
                ProposalBridge = proposalBridge
                    ?? throw new ArgumentNullException(nameof(proposalBridge));
                NativeProducerIngress = nativeProducerIngress
                    ?? throw new ArgumentNullException(nameof(nativeProducerIngress));
                NativeProducerTarget = nativeProducerTarget
                    ?? throw new ArgumentNullException(nameof(nativeProducerTarget));
                ToolIngress = toolIngress
                    ?? throw new ArgumentNullException(nameof(toolIngress));
                WorldIngress = worldIngress
                    ?? throw new ArgumentNullException(nameof(worldIngress));
                SocialIngress = socialIngress
                    ?? throw new ArgumentNullException(nameof(socialIngress));
            }
        }

        private static InstalledCallbackRuntime _runtime;
        private InstalledCallbackRuntime _installedRuntime;
        private U59NativeObservationIngressBindings _nativeObservations;
        private U59WorldLifecycleAdapter _worldLifecycle;
        private U59LifecyclePatchAdapter _entityLifecycle;

        internal U59HarmonyTargetCatalog InstallPrepared(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog,
            U59SimulationLoopAdapter simulation,
            U59PreGenerationNativeTickFactsSource preGenerationTicks,
            U59WorldLifecycleAdapter worldLifecycle,
            U59LifecyclePatchAdapter entityLifecycle,
            U59NativeObservationIngressBindings nativeObservations,
            U59NativeLayoutProducerIngress nativeProducerIngress,
            ToolHarmonyIngressBindings toolIngress,
            WorldHarmonyIngressBindings worldIngress,
            SocialHarmonyIngressBindings socialIngress)
        {
            if (harmony == null)
                throw new ArgumentNullException(nameof(harmony));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            if (_runtime != null)
                throw new InvalidOperationException(
                    "The U59 Harmony boundary is already installed.");
            if (nativeObservations == null)
                throw new ArgumentNullException(nameof(nativeObservations));
            if (worldLifecycle == null)
                throw new ArgumentNullException(nameof(worldLifecycle));
            if (entityLifecycle == null)
                throw new ArgumentNullException(nameof(entityLifecycle));
            var runtime = new InstalledCallbackRuntime(
                simulation,
                preGenerationTicks,
                nativeObservations.Bridge,
                nativeProducerIngress,
                catalog.Get("producer.state-machine-updater.add-bucket"),
                toolIngress,
                worldIngress,
                socialIngress);
            InstallCallbackRuntime(runtime);
            try
            {
                U59NativeObservationIngress.Install(nativeObservations);
                worldLifecycle.Install();
                entityLifecycle.Install();
                PatchLifecycle(harmony, catalog);
                PatchToolProposalIngress(harmony, catalog);
                PatchSocialProposalIngress(harmony, catalog);
                PatchNativeProducerCallbacks(harmony, catalog);
                PatchNativeSpawnOreCallsites(harmony, catalog);
                PatchIncubationIngress(harmony, catalog);
                _installedRuntime = runtime;
                _nativeObservations = nativeObservations;
                _worldLifecycle = worldLifecycle;
                _entityLifecycle = entityLifecycle;
                return catalog;
            }
            catch
            {
                harmony.UnpatchAll(harmony.Id);
                ResetCallbackRuntime(runtime, nativeObservations, worldLifecycle, entityLifecycle);
                throw;
            }
        }

        internal static bool TryGetToolIngressBindings(
            out ToolHarmonyIngressBindings bindings)
        {
            bindings = _runtime?.ToolIngress;
            return bindings != null;
        }

        internal static bool TryGetToolIngressBindings(
            out ToolHarmonyIngressBindings bindings,
            out HarmonySyncBridge bridge)
        {
            bindings = _runtime?.ToolIngress;
            bridge = _runtime?.ProposalBridge;
            return bindings != null && bridge != null;
        }

        internal static bool TryGetWorldIngressBindings(
            out WorldHarmonyIngressBindings bindings)
        {
            bindings = _runtime?.WorldIngress;
            return bindings != null;
        }

        internal static bool TryGetSocialIngressBindings(
            out SocialHarmonyIngressBindings bindings)
        {
            bindings = _runtime?.SocialIngress;
            return bindings != null;
        }

        internal static bool TryGetSocialIngressBindings(
            out SocialHarmonyIngressBindings bindings,
            out HarmonySyncBridge bridge)
        {
            bindings = _runtime?.SocialIngress;
            bridge = _runtime?.ProposalBridge;
            return bindings != null && bridge != null;
        }

        internal static U59NativeLayoutProducerIngress RequireNativeProducerIngress()
            => RequireRuntime().NativeProducerIngress;

        internal static System.Reflection.MethodInfo RequireNativeProducerTarget()
            => RequireRuntime().NativeProducerTarget;

        internal static bool ShouldRunOriginal(
            HarmonyIngressBinding ingress,
            Func<NativeProposal> capture)
        {
            if (ingress == null)
                throw new ArgumentNullException(nameof(ingress));
            if (capture == null)
                throw new ArgumentNullException(nameof(capture));
            InstalledCallbackRuntime runtime = _runtime;
            return runtime == null || runtime.ProposalBridge.Enter(
                ingress,
                capture) == HarmonyCallDisposition.RunOriginal;
        }

        internal void Teardown(HarmonyLib.Harmony harmony)
        {
            if (harmony == null)
                throw new ArgumentNullException(nameof(harmony));
            InstalledCallbackRuntime runtime = _installedRuntime;
            if (runtime == null)
                return;
            try
            {
                harmony.UnpatchAll(harmony.Id);
            }
            finally
            {
                ResetCallbackRuntime(
                    runtime,
                    _nativeObservations,
                    _worldLifecycle,
                    _entityLifecycle);
                _installedRuntime = null;
                _nativeObservations = null;
                _worldLifecycle = null;
                _entityLifecycle = null;
            }
        }

        public static bool SimEveryTickPrefix(
            ref float dt,
            out U59SimEveryTickPatchState __state)
        {
            SimulationTickStart start = RequireRuntime().Simulation
                .BeginSimEveryTick(ref dt);
            if (start is SimulationTickStart.PassThrough)
            {
                U59PreGenerationNativeTickCapture capture = RequireRuntime()
                    .PreGenerationTicks.BeginOrdinaryInvocation(dt);
                __state = capture == null
                    ? null
                    : new U59SimEveryTickPatchState(null, capture);
                return true;
            }
            if (start is SimulationTickStart.Skip)
            {
                __state = null;
                return false;
            }
            var execute = start as SimulationTickStart.Execute
                ?? throw new InvalidOperationException(
                    "Unknown simulation tick start decision.");
            __state = new U59SimEveryTickPatchState(execute.Lease, null);
            return true;
        }

        public static void SimEveryTickPostfix(ref U59SimEveryTickPatchState __state)
        {
            if (__state == null)
                return;
            InstalledCallbackRuntime runtime = RequireRuntime();
            if (__state.SimulationLease != null)
                runtime.Simulation.CompleteSimEveryTick(__state.SimulationLease);
            if (__state.PreGenerationCapture != null)
                runtime.PreGenerationTicks.Commit(__state.PreGenerationCapture);
            __state = null;
        }

        public static Exception SimEveryTickFinalizer(
            Exception __exception,
            U59SimEveryTickPatchState __state)
        {
            if (__state == null || __exception == null)
                return __exception;
            InstalledCallbackRuntime runtime = RequireRuntime();
            if (__state.SimulationLease != null)
                runtime.Simulation.AbortSimEveryTick(
                    __state.SimulationLease, __exception);
            if (__state.PreGenerationCapture != null)
                runtime.PreGenerationTicks.Abort(
                    __state.PreGenerationCapture, __exception);
            return __exception;
        }

        public static void GameUpdatePostfix()
            => RequireRuntime().PreGenerationTicks.PumpActivationAfterGameUpdate();

        internal static void InvokeOriginalSimEveryTick(float deltaTime)
        {
            if (Game.Instance == null)
                throw new InvalidOperationException(
                    "U59 has no active Game instance for canonical simulation.");
            ReverseSimEveryTick(Game.Instance, deltaTime);
        }

        private static void ReverseSimEveryTick(Game instance, float dt)
            => throw new NotSupportedException(
                "U59 SimEveryTick reverse patch was not installed.");


        private static void InstallCallbackRuntime(InstalledCallbackRuntime runtime)
        {
            if (runtime == null)
                throw new ArgumentNullException(nameof(runtime));
            if (_runtime != null)
                throw new InvalidOperationException(
                    "The U59 Harmony callback runtime is already installed.");
            _runtime = runtime;
        }

        private static InstalledCallbackRuntime RequireRuntime()
            => _runtime ?? throw new InvalidOperationException(
                "U59 Harmony callback runtime is not installed.");

        private static void ResetCallbackRuntime(
            InstalledCallbackRuntime runtime,
            U59NativeObservationIngressBindings nativeObservations,
            U59WorldLifecycleAdapter worldLifecycle,
            U59LifecyclePatchAdapter entityLifecycle)
        {
            entityLifecycle?.Uninstall();
            worldLifecycle?.Uninstall();
            if (nativeObservations != null)
                U59NativeObservationIngress.Uninstall(nativeObservations);
            if (!ReferenceEquals(_runtime, runtime))
                throw new InvalidOperationException(
                    "U59 Harmony callback runtime does not match the installed boundary.");
            _runtime = null;
        }

        private static void PatchLifecycle(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            System.Reflection.MethodInfo simulationTarget = catalog.Get("game.sim-every-tick");
            harmony.Patch(
                simulationTarget,
                prefix: Method(nameof(SimEveryTickPrefix)),
                postfix: Method(nameof(SimEveryTickPostfix)),
                finalizer: Method(nameof(SimEveryTickFinalizer)));
            harmony.CreateReversePatcher(
                simulationTarget,
                Method(nameof(ReverseSimEveryTick))).Patch();
            PatchPostfix(
                harmony,
                catalog.Get("game.update"),
                nameof(GameUpdatePostfix),
                typeof(U59HarmonyBootstrap));
            PatchPostfix(harmony, catalog.Get("game.on-spawn"),
                nameof(U59WorldLifecycleAdapter.GameOnSpawnPostfix),
                typeof(U59WorldLifecycleAdapter));
            harmony.Patch(
                catalog.Get("save.load-world-gen"),
                prefix: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadFromWorldGenPrefix)),
                postfix: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadFromWorldGenPostfix)),
                finalizer: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadFromWorldGenFinalizer)));
            harmony.Patch(
                catalog.Get("save.load-reader"),
                prefix: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadReaderPrefix)),
                postfix: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadReaderPostfix)),
                finalizer: Method(
                    typeof(U59WorldLifecycleAdapter),
                    nameof(U59WorldLifecycleAdapter.LoadReaderFinalizer)));
            PatchPostfix(harmony, catalog.Get("lifecycle.on-spawn"),
                nameof(U59LifecyclePatchAdapter.OnSpawnPostfix),
                typeof(U59LifecyclePatchAdapter));
            System.Reflection.MethodInfo cleanupTarget =
                catalog.Get("lifecycle.on-clean-up");
            harmony.Patch(
                cleanupTarget,
                prefix: new HarmonyMethod(AccessTools.Method(
                    typeof(U59LifecyclePatchAdapter),
                    nameof(U59LifecyclePatchAdapter.OnCleanUpPrefix))),
                postfix: new HarmonyMethod(AccessTools.Method(
                    typeof(U59LifecyclePatchAdapter),
                    nameof(U59LifecyclePatchAdapter.OnCleanUpPostfix))),
                finalizer: new HarmonyMethod(AccessTools.Method(
                    typeof(U59LifecyclePatchAdapter),
                    nameof(U59LifecyclePatchAdapter.OnCleanUpFinalizer))));
        }

        private static void PatchNativeProducerCallbacks(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            System.Reflection.MethodInfo target = catalog.Get(
                "producer.state-machine-updater.add-bucket");
            PatchPrefix(
                harmony,
                target,
                nameof(U59NativeProducerCallbacks.AddBucketPrefix),
                typeof(U59NativeProducerCallbacks));
            PatchPostfix(
                harmony,
                target,
                nameof(U59NativeProducerCallbacks.AddBucketPostfix),
                typeof(U59NativeProducerCallbacks));
            PatchFinalizer(
                harmony,
                target,
                nameof(U59NativeProducerCallbacks.AddBucketFinalizer),
                typeof(U59NativeProducerCallbacks));
        }

        private static void PatchToolProposalIngress(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            PatchPrefix(
                harmony,
                catalog.Get("building.queue-deconstruction"),
                nameof(U59ToolProposalIngress.QueueDeconstructionPrefix),
                typeof(U59ToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("building.cancel-deconstruction"),
                nameof(U59ToolProposalIngress.CancelDeconstructionPrefix),
                typeof(U59ToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("building.cancel-construction"),
                nameof(U59ToolProposalIngress.CancelConstructionPrefix),
                typeof(U59ToolProposalIngress));
        }

        private static void PatchSocialProposalIngress(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.shift"),
                nameof(U59SocialProposalIngress.ShiftTimetablePrefix),
                typeof(U59SocialProposalIngress));
        }

        private static void PatchPrefix(
            HarmonyLib.Harmony harmony,
            System.Reflection.MethodInfo target,
            string patchName,
            Type patchType = null)
            => harmony.Patch(
                target,
                prefix: new HarmonyMethod(
                    AccessTools.Method(patchType ?? typeof(U59HarmonyBootstrap), patchName)));

        private static void PatchPostfix(
            HarmonyLib.Harmony harmony,
            System.Reflection.MethodInfo target,
            string patchName,
            Type patchType)
            => harmony.Patch(
                target,
                postfix: new HarmonyMethod(AccessTools.Method(patchType, patchName)));

        private static void PatchFinalizer(
            HarmonyLib.Harmony harmony,
            System.Reflection.MethodInfo target,
            string patchName,
            Type patchType)
            => harmony.Patch(
                target,
                finalizer: new HarmonyMethod(
                    AccessTools.Method(patchType, patchName)));

        private static void PatchNativeSpawnOreCallsites(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            System.Reflection.MethodInfo spawnResource =
                catalog.Get("substance.spawn-resource");
            foreach (System.Reflection.MethodBase target in
                     DeterministicNativeSpawnOrePatch.TargetMethods(spawnResource))
            {
                harmony.Patch(
                    target,
                    transpiler: new HarmonyMethod(AccessTools.Method(
                        typeof(DeterministicNativeSpawnOrePatch),
                        nameof(DeterministicNativeSpawnOrePatch.Transpiler))));
            }
        }

        private static void PatchIncubationIngress(
            HarmonyLib.Harmony harmony,
            U59HarmonyTargetCatalog catalog)
        {
            PatchPostfix(
                harmony,
                catalog.Get("world.incubation.go-to"),
                nameof(DeterministicIncubationTransitionPatch.IsReadyToHatchPostfix),
                typeof(DeterministicIncubationTransitionPatch));
            System.Reflection.MethodInfo spawnBaby =
                catalog.Get("world.incubation.spawn-baby");
            harmony.Patch(
                spawnBaby,
                prefix: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicIncubationSaveMembershipPatch),
                    nameof(DeterministicIncubationSaveMembershipPatch.SpawnBabyPrefix))),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicIncubationSaveMembershipPatch),
                    nameof(DeterministicIncubationSaveMembershipPatch.SpawnBabyTranspiler))));
        }

        private static HarmonyMethod Method(string methodName)
            => new(AccessTools.Method(typeof(U59HarmonyBootstrap), methodName));

        private static HarmonyMethod Method(Type type, string methodName)
            => new(AccessTools.Method(type, methodName));
    }
}
