using System;
using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Presentation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        private sealed class InstalledCallbackRuntime
        {
            internal NativeSimulationLoopAdapter Simulation { get; }
            internal NativePreGenerationNativeTickFactsSource PreGenerationTicks
                { get; }
            internal HarmonySyncBridge ProposalBridge { get; }
            internal ToolHarmonyIngressBindings ToolIngress { get; }
            internal WorldHarmonyIngressBindings WorldIngress { get; }
            internal SocialHarmonyIngressBindings SocialIngress { get; }

            internal InstalledCallbackRuntime(
                NativeSimulationLoopAdapter simulation,
                NativePreGenerationNativeTickFactsSource preGenerationTicks,
                HarmonySyncBridge proposalBridge,
                ToolHarmonyIngressBindings toolIngress,
                WorldHarmonyIngressBindings worldIngress,
                SocialHarmonyIngressBindings socialIngress)
            {
                Simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
                PreGenerationTicks = preGenerationTicks
                    ?? throw new ArgumentNullException(nameof(preGenerationTicks));
                ProposalBridge = proposalBridge
                    ?? throw new ArgumentNullException(nameof(proposalBridge));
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
        private NativeObservationIngressBindings _nativeObservations;
        private NativeWorldLifecycleAdapter _worldLifecycle;
        private NativeLifecyclePatchAdapter _entityLifecycle;

        internal NativeHarmonyTargetCatalog InstallPrepared(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog,
            NativeSimulationLoopAdapter simulation,
            NativePreGenerationNativeTickFactsSource preGenerationTicks,
            NativeWorldLifecycleAdapter worldLifecycle,
            NativeLifecyclePatchAdapter entityLifecycle,
            NativeObservationIngressBindings nativeObservations,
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
                    "The Native Harmony boundary is already installed.");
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
                toolIngress,
                worldIngress,
                socialIngress);
            InstallCallbackRuntime(runtime);
            try
            {
                NativeObservationIngress.Install(nativeObservations);
                worldLifecycle.Install();
                entityLifecycle.Install();
                PatchLifecycle(harmony, catalog);
                NativeHarmonyIngressValidator.BeginProposalPrefixInstallation(harmony);
                PatchToolProposalIngress(harmony, catalog);
                PatchSocialProposalIngress(harmony, catalog);
                NativeHarmonyIngressValidator.ValidateInstalledProposalPrefixes(
                    harmony,
                    catalog,
                    toolIngress.Bindings.Concat(socialIngress.Bindings));
                PatchNativeSpawnOreCallsites(harmony, catalog);
                PatchIncubationIngress(harmony, catalog);
                PatchPresentationEntries(harmony, catalog);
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

        public static void SimEveryTickPostfix(ref NativeSimEveryTickPatchState __state)
        {
            if (__state == null)
                return;
            // Closes the interval opened in the prefix: this is ONI's own
            // simulation work, separate from anything the mod does around it.
            if (__state.SimulationLease != null)
                Diagnostics.RuntimeTelemetry.RecordPhase(
                    Diagnostics.RuntimeTelemetry.PhaseNativeSim,
                    NativeSimEveryTickStamp);
            InstalledCallbackRuntime runtime = RequireRuntime();
            if (__state.SimulationLease != null)
            {
                SimulationTickLease lease = __state.SimulationLease;
                __state = null;
                runtime.Simulation.CompleteSimEveryTick(lease);
                return;
            }
            if (__state.PreGenerationCapture != null)
                runtime.PreGenerationTicks.Commit(__state.PreGenerationCapture);
            __state = null;
        }

        public static Exception SimEveryTickFinalizer(
            Exception __exception,
            NativeSimEveryTickPatchState __state)
        {
            if (__state == null || __exception == null)
                return ContainModTerminalFailure(
                    __exception, "Game.SimEveryTick");
            try
            {
                InstalledCallbackRuntime runtime = RequireRuntime();
                if (__state.SimulationLease != null)
                    runtime.Simulation.AbortSimEveryTick(
                        __state.SimulationLease, __exception);
                if (__state.PreGenerationCapture != null)
                    runtime.PreGenerationTicks.Abort(
                        __state.PreGenerationCapture, __exception);
            }
            catch (Exception cleanupFailure)
            {
                LogPatchCleanupFailure("Game.SimEveryTick", cleanupFailure);
            }
            return ContainModTerminalFailure(
                __exception, "Game.SimEveryTick");
        }

        /// <summary>
        /// Runs once per rendered frame, so nothing here may scan the scene.
        /// </summary>
        /// <remarks>
        /// This used to call MainMenuEntryPoint.AttachToCurrentMenu, whose
        /// FindFirstObjectByType&lt;MainMenu&gt; walks every loaded object. Game
        /// lives in the backend scene and MainMenu in the frontend one, so the
        /// sweep could never find anything -- it was a full scan of a colony's
        /// worth of GameObjects, every frame, to return null. It cost ~150ms of
        /// a 158ms frame and is why the mod dropped the game to 6fps. The menu
        /// button is installed by the MainMenu.OnPrefabInit postfix, plus one
        /// AttachToCurrentMenu at patch-install time for a menu that already
        /// exists; neither needs help from the game loop.
        /// </remarks>
        public static void GameUpdatePrefix(out long __state)
        {
            __state = System.Diagnostics.Stopwatch.GetTimestamp();
            Diagnostics.RuntimeTelemetry.NoteUpdateStart(__state);
#if DEBUG
            Diagnostics.FrameProbe.EnsureInstalled();
#endif
        }

        public static void GameUpdatePostfix(long __state)
        {
            long ours = System.Diagnostics.Stopwatch.GetTimestamp();
            Diagnostics.RuntimeTelemetry.RecordFrame();
            RequireRuntime().PreGenerationTicks.PumpActivationAfterGameUpdate();
            MultiplayerRuntimeBootstrap.PumpSessionTransportFromUpdate();
            Diagnostics.RuntimeTelemetry.RecordOurPostfix(ours);
            Diagnostics.RuntimeTelemetry.RecordGameUpdate(__state);
        }

        public static Exception GameUpdateFinalizer(Exception __exception)
            => ContainModTerminalFailure(__exception, "Game.Update");

        public static void SteamManagerUpdatePostfix()
            => MultiplayerRuntimeBootstrap.PumpClientHandshakeBeforeNativeTickCapture();

        internal static void InvokeOriginalSimEveryTick(float deltaTime)
        {
            if (Game.Instance == null)
                throw new InvalidOperationException(
                    "Native has no active Game instance for canonical simulation.");
            ReverseSimEveryTick(Game.Instance, deltaTime);
        }

        private static void ReverseSimEveryTick(Game instance, float dt)
            => throw new NotSupportedException(
                "Native SimEveryTick reverse patch was not installed.");


        private static void InstallCallbackRuntime(InstalledCallbackRuntime runtime)
        {
            if (runtime == null)
                throw new ArgumentNullException(nameof(runtime));
            if (_runtime != null)
                throw new InvalidOperationException(
                    "The Native Harmony callback runtime is already installed.");
            _runtime = runtime;
        }

        private static InstalledCallbackRuntime RequireRuntime()
            => _runtime ?? throw new InvalidOperationException(
                "Native Harmony callback runtime is not installed.");

        private static void ResetCallbackRuntime(
            InstalledCallbackRuntime runtime,
            NativeObservationIngressBindings nativeObservations,
            NativeWorldLifecycleAdapter worldLifecycle,
            NativeLifecyclePatchAdapter entityLifecycle)
        {
            entityLifecycle?.Uninstall();
            worldLifecycle?.Uninstall();
            if (nativeObservations != null)
                NativeObservationIngress.Uninstall(nativeObservations);
            if (!ReferenceEquals(_runtime, runtime))
                throw new InvalidOperationException(
                    "Native Harmony callback runtime does not match the installed boundary.");
            _runtime = null;
        }

        private static void PatchLifecycle(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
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
            harmony.Patch(
                catalog.Get("game.update"),
                prefix: Method(nameof(GameUpdatePrefix)),
                postfix: Method(nameof(GameUpdatePostfix)),
                finalizer: Method(nameof(GameUpdateFinalizer)));
            PatchSteamUpdate(harmony, catalog);
            PatchPrefix(harmony, catalog.Get("ambience.late-update"),
                nameof(WorldReloadQuiesceLateUpdatePrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("interface-tool.late-update"),
                nameof(WorldReloadQuiesceLateUpdatePrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("falling-water.update-particles"),
                nameof(WorldReloadQuiesceLateUpdatePrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPostfix(harmony, catalog.Get("game.on-spawn"),
                nameof(NativeWorldLifecycleAdapter.GameOnSpawnPostfix),
                typeof(NativeWorldLifecycleAdapter));
            harmony.Patch(
                catalog.Get("save.load-world-gen"),
                prefix: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadFromWorldGenPrefix)),
                postfix: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadFromWorldGenPostfix)),
                finalizer: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadFromWorldGenFinalizer)));
            harmony.Patch(
                catalog.Get("save.load-reader"),
                prefix: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadReaderPrefix)),
                postfix: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadReaderPostfix)),
                finalizer: Method(
                    typeof(NativeWorldLifecycleAdapter),
                    nameof(NativeWorldLifecycleAdapter.LoadReaderFinalizer)));
            PatchPostfix(harmony, catalog.Get("lifecycle.on-spawn"),
                nameof(NativeLifecyclePatchAdapter.OnSpawnPostfix),
                typeof(NativeLifecyclePatchAdapter));
            System.Reflection.MethodInfo cleanupTarget =
                catalog.Get("lifecycle.on-clean-up");
            harmony.Patch(
                cleanupTarget,
                prefix: new HarmonyMethod(AccessTools.Method(
                    typeof(NativeLifecyclePatchAdapter),
                    nameof(NativeLifecyclePatchAdapter.OnCleanUpPrefix))),
                postfix: new HarmonyMethod(AccessTools.Method(
                    typeof(NativeLifecyclePatchAdapter),
                    nameof(NativeLifecyclePatchAdapter.OnCleanUpPostfix))),
                finalizer: new HarmonyMethod(AccessTools.Method(
                    typeof(NativeLifecyclePatchAdapter),
                    nameof(NativeLifecyclePatchAdapter.OnCleanUpFinalizer))));
        }

        private static void PatchSteamUpdate(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
            => PatchPostfix(
                harmony,
                catalog.Get("steam.manager-update"),
                nameof(SteamManagerUpdatePostfix),
                typeof(NativeHarmonyBootstrap));

        private static void PatchToolProposalIngress(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPrefix(
                harmony,
                catalog.Get("tool.attack"),
                nameof(NativeToolProposalIngress.AttackPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.capture"),
                nameof(NativeToolProposalIngress.CapturePrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.build"),
                nameof(NativeToolProposalIngress.BuildPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.utility-build"),
                nameof(NativeToolProposalIngress.UtilityBuildPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.cancel"),
                nameof(NativeToolProposalIngress.CancelPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.clear"),
                nameof(NativeToolProposalIngress.ClearPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.deconstruct"),
                nameof(NativeToolProposalIngress.DeconstructPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.disinfect"),
                nameof(NativeToolProposalIngress.DisinfectPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.empty-pipe"),
                nameof(NativeToolProposalIngress.EmptyPipePrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.harvest"),
                nameof(NativeToolProposalIngress.HarvestPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.mop"),
                nameof(NativeToolProposalIngress.MopPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.prioritize"),
                nameof(NativeToolProposalIngress.PrioritizePrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.copy-settings"),
                nameof(NativeToolProposalIngress.CopySettingsPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.disconnect"),
                nameof(NativeToolProposalIngress.DisconnectPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.dig"),
                nameof(NativeToolProposalIngress.DigPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("building.queue-deconstruction"),
                nameof(NativeToolProposalIngress.QueueDeconstructionPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("building.cancel-deconstruction"),
                nameof(NativeToolProposalIngress.CancelDeconstructionPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("building.cancel-construction"),
                nameof(NativeToolProposalIngress.CancelConstructionPrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.move"),
                nameof(NativeToolProposalIngress.MovePrefix),
                typeof(NativeToolProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("tool.entity-priority"),
                nameof(NativeToolProposalIngress.EntityPriorityPrefix),
                typeof(NativeToolProposalIngress));
        }

        private static void PatchSocialProposalIngress(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.add"),
                nameof(NativeSocialProposalIngress.AddSchedulePrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.assignment"),
                nameof(NativeSocialProposalIngress.ChangeAssignmentPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.shift"),
                nameof(NativeSocialProposalIngress.ShiftTimetablePrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.rotate"),
                nameof(NativeSocialProposalIngress.RotateBlocksPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.duplicate"),
                nameof(NativeSocialProposalIngress.DuplicateSchedulePrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.delete"),
                nameof(NativeSocialProposalIngress.DeleteSchedulePrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.delete-click"),
                nameof(NativeSocialProposalIngress.DeleteClickedPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.duplicate-row"),
                nameof(NativeSocialProposalIngress.DuplicateTimetableRowPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.remove-row"),
                nameof(NativeSocialProposalIngress.RemoveTimetableRowPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.name"),
                nameof(NativeSocialProposalIngress.NameChangedPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.alarm"),
                nameof(NativeSocialProposalIngress.AlarmClickedPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.paint"),
                nameof(NativeSocialProposalIngress.PaintBlockPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.schedule.reset"),
                nameof(NativeSocialProposalIngress.ResetClickedPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.policy.consumable"),
                nameof(NativeSocialProposalIngress.SetConsumableInfoPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.policy.outfit-items"),
                nameof(NativeSocialProposalIngress.WriteOutfitItemsPrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.policy.outfit-name"),
                nameof(NativeSocialProposalIngress.WriteOutfitNamePrefix),
                typeof(NativeSocialProposalIngress));
            PatchPrefix(
                harmony,
                catalog.Get("social.policy.outfit-delete"),
                nameof(NativeSocialProposalIngress.DeleteOutfitPrefix),
                typeof(NativeSocialProposalIngress));
        }

        /// <summary>
        /// Skips a cosmetic vanilla LateUpdate pass while a world reload is in
        /// flight. SaveLoader.LoadScene releases the Sim buffers while the old
        /// scene keeps ticking, and Grid's dimensions are plain statics that
        /// outlive them, so every unchecked Grid read taken in that window
        /// dereferences freed unmanaged memory and segfaults the process:
        /// AmbienceManager's Quadrant sweep through IsSubstantialLiquidUnsafe,
        /// and the hover-text card's Grid.Mass read under InterfaceTool. Both
        /// passes are audio and UI only, so dropping their frames costs nothing.
        /// </summary>
        public static bool WorldReloadQuiesceLateUpdatePrefix()
            => !NativeWorldReloadWindow.IsOpen;

        private static void PatchPrefix(
            HarmonyLib.Harmony harmony,
            System.Reflection.MethodInfo target,
            string patchName,
            Type patchType = null)
        {
            System.Reflection.MethodInfo patch = AccessTools.Method(
                patchType ?? typeof(NativeHarmonyBootstrap),
                patchName);
            if (patch == null)
                throw new InvalidOperationException(
                    "Native Harmony prefix method was not found: "
                    + (patchType ?? typeof(NativeHarmonyBootstrap)).FullName
                    + "." + patchName);
            harmony.Patch(target, prefix: new HarmonyMethod(patch));
            NativeHarmonyIngressValidator.RecordProposalPrefix(
                harmony,
                target,
                patch);
        }

        private static void PatchPostfix(
            HarmonyLib.Harmony harmony,
            System.Reflection.MethodInfo target,
            string patchName,
            Type patchType)
            => harmony.Patch(
                target,
                postfix: new HarmonyMethod(AccessTools.Method(patchType, patchName)));

        private static void PatchNativeSpawnOreCallsites(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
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
            NativeHarmonyTargetCatalog catalog)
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

        private static void PatchPresentationEntries(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPostfix(
                harmony,
                catalog.Get("menu.main-prefab-init"),
                nameof(MainMenuEntryPoint.OnPrefabInitPostfix),
                typeof(MainMenuEntryPoint));
            MainMenuEntryPoint.AttachToCurrentMenu();
            PatchPostfix(
                harmony,
                catalog.Get("menu.pause-configure-buttons"),
                nameof(PauseMenuEntryPoint.ConfigureButtonInfosPostfix),
                typeof(PauseMenuEntryPoint));
        }

        private static HarmonyMethod Method(string methodName)
            => new(AccessTools.Method(typeof(NativeHarmonyBootstrap), methodName));

        private static HarmonyMethod Method(Type type, string methodName)
            => new(AccessTools.Method(type, methodName));
    }
}
