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
                PatchWorldSpeedProposalIngress(harmony, catalog);
                PatchPrefix(harmony, catalog.Get("world.research.set-active"),
                    nameof(NativeWorldResearchProposalIngress.SetActiveResearchPrefix),
                    typeof(NativeWorldResearchProposalIngress));
                PatchPrefix(harmony, catalog.Get("world.research.click"),
                    nameof(NativeWorldResearchProposalIngress.ResearchClickPrefix),
                    typeof(NativeWorldResearchProposalIngress));
                harmony.Patch(catalog.Get("world.research.next-tech"),
                    prefix: Method(typeof(NativeWorldResearchProposalIngress),
                        nameof(NativeWorldResearchProposalIngress.NativeResearchEffectPrefix)),
                    finalizer: Method(typeof(NativeWorldResearchProposalIngress),
                        nameof(NativeWorldResearchProposalIngress.NativeResearchEffectFinalizer)));
                harmony.Patch(catalog.Get("world.research.deserialize"),
                    prefix: Method(typeof(NativeWorldResearchProposalIngress),
                        nameof(NativeWorldResearchProposalIngress.NativeResearchEffectPrefix)),
                    finalizer: Method(typeof(NativeWorldResearchProposalIngress),
                        nameof(NativeWorldResearchProposalIngress.NativeResearchEffectFinalizer)));
                NativeReceptacleProposalIngress.Install(harmony, catalog);
                PatchFabricatorProposalIngress(harmony, catalog);
                NativeUprootProposalIngress.Install(harmony, catalog);
                NativeBuildingEnabledPolicyApi.Install(harmony, catalog);
                NativeAssignmentProposalIngress.Install(harmony, catalog);
                NativeFilterDockProposalIngress.Install(harmony, catalog);
                NativeHarmonyIngressValidator.ValidateInstalledProposalPrefixes(
                    harmony,
                    catalog,
                    toolIngress.Bindings.Concat(socialIngress.Bindings)
                        .Concat(new[]
                        {
                            worldIngress.Require("world.speed.toggle-pause"),
                            worldIngress.Require("world.speed.set"),
                            worldIngress.Require("world.research.click"),
                            worldIngress.Require("world.research.set-active"),
                            worldIngress.Require("world.config.queue-toggle"),
                            worldIngress.Require("world.assignment.change"),
                            worldIngress.Require("world.config.filter-click"),
                            worldIngress.Require("world.config.mask-initial-request"),
                            worldIngress.Require("world.config.mask-initial-none"),
                            worldIngress.Require("world.config.mask-regular-request"),
                            worldIngress.Require("world.config.receptacle-order"),
                            worldIngress.Require("world.config.plantable-order"),
                            worldIngress.Require("world.config.receptacle-cancel"),
                            worldIngress.Require("world.config.uproot"),
                            worldIngress.Require("world.config.uproot-cancel"),
                            worldIngress.Require("world.config.recipe-queue"),
                            worldIngress.Require("world.config.recipe-increment"),
                            worldIngress.Require("world.config.recipe-decrement")
                        }));
                PatchNativeSpawnOreCallsites(harmony, catalog);
                PatchCanonicalBucketAxis(harmony, catalog);
                NativeBucketDispatchPatch.Install(harmony);
                NativeEntityPreviewIsolation.Install(harmony, catalog);
                harmony.Patch(catalog.Get("entombed-items.sim-33ms"),
                    prefix: Method(typeof(CanonicalEntombedItemDispatch),
                        nameof(CanonicalEntombedItemDispatch.Prefix)));
                harmony.Patch(catalog.Get("diggable.periodic-unstable-recheck"),
                    prefix: Method(typeof(CanonicalUnstableDigRecheck),
                        nameof(CanonicalUnstableDigRecheck.PeriodicRecheckPrefix)));
                PatchCanonicalFallSpeedKey(harmony, catalog);
                PatchCanonicalFlopVisibility(harmony, catalog);
                PatchCanonicalWallClockGates(harmony, catalog);
                NativeWorkCompletionClockPatch.Install(harmony);
                NativeThermalObjectObservation.Install(harmony);
                NativeBreathRecoveryClockPatch.Install(harmony);
                NativeCarriedTrackerClockPatch.Install(harmony, catalog);
                NativeFetchPickupOrderPatch.Install(harmony, catalog);
                NativeCraftedPickupIdentityPatch.Install(harmony, catalog);
                NativeSerializationTemperatureCachePatch.Install(harmony, catalog);
                NativeOxygenAirTimerPatch.Install(harmony, catalog.Get("oxygen.sim-200ms"));
                NativeSleepableWakeClockPatch.Install(harmony,
                    catalog.Get("sleepable.on-work-tick"));
                PatchCanonicalAnimationClock(harmony, catalog);
                PatchCanonicalPresentationDraws(harmony, catalog);
                PatchCanonicalSearchTimerOffsets(harmony, catalog);
                PatchCanonicalDrawCount(harmony, catalog);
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

        private static void PatchFabricatorProposalIngress(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            foreach (string id in new[] { "world.config.recipe-queue", "world.config.recipe-increment", "world.config.recipe-decrement" })
                NativeFabricatorProposalIngress.Validate(catalog.Get(id), PatchProcessor.GetOriginalInstructions(catalog.Get(id)));
            PatchPrefix(harmony, catalog.Get("world.config.recipe-queue"),
                nameof(NativeFabricatorProposalIngress.SetRecipeQueueCountPrefix), typeof(NativeFabricatorProposalIngress));
            PatchPrefix(harmony, catalog.Get("world.config.recipe-increment"),
                nameof(NativeFabricatorProposalIngress.IncrementRecipeQueueCountPrefix), typeof(NativeFabricatorProposalIngress));
            PatchPrefix(harmony, catalog.Get("world.config.recipe-decrement"),
                nameof(NativeFabricatorProposalIngress.DecrementRecipeQueueCountPrefix), typeof(NativeFabricatorProposalIngress));
        }

        internal static bool IsExecutingCanonicalTick => _runtime?.Simulation.IsExecutingCanonicalTick == true;

        internal static bool TryGetWorldIngressBindings(
            out WorldHarmonyIngressBindings bindings,
            out HarmonySyncBridge bridge)
        {
            bindings = _runtime?.WorldIngress;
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
                CanonicalComponentLifecycle.End();
                SimulationTickLease lease = __state.SimulationLease;
                __state = null;
                // The tick's last seeded window has no following sub-step to
                // close it, so it is closed here -- before the lease completes
                // and anything seals.
                CloseFinalCanonicalRandomWindow();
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
            CanonicalUtilityRandom.Release();
            if (__state == null || __exception == null)
                return ContainModTerminalFailure(
                    __exception, "Game.SimEveryTick");
            try
            {
                if (__state.SimulationLease != null) CanonicalComponentLifecycle.Abort();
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
            EnsureTerminalWorldPaused();
            __state = System.Diagnostics.Stopwatch.GetTimestamp();
            Diagnostics.RuntimeTelemetry.NoteUpdateStart(__state);
#if DEBUG
            Diagnostics.FrameProbe.EnsureInstalled();
#endif
        }

        public static void GameUpdatePostfix(long __state)
        {
            Multiplayer.Integration.Runtime.ProductionSessionActivationOwner.PumpRecoveryFromUpdate();
            long ours = System.Diagnostics.Stopwatch.GetTimestamp();
            Diagnostics.RuntimeTelemetry.RecordFrame();
            RequireRuntime().PreGenerationTicks.PumpActivationAfterGameUpdate();
            MultiplayerRuntimeBootstrap.PumpSessionTransportFromUpdate();
            // Not under DEBUG: this is the only on-screen notice a player gets
            // that their session has stopped moving.
            Multiplayer.Integration.Presentation.SessionLagIndicator
                .EnsureInstalled();
            Multiplayer.Integration.Presentation.PlayerPresenceOverlay.EnsureInstalled();
            Multiplayer.Integration.Presentation.RoomChatOverlay.EnsureInstalled();
            RefreshCanonicalSessionWindow();
            Diagnostics.RuntimeTelemetry.RecordOurPostfix(ours);
            Diagnostics.RuntimeTelemetry.RecordGameUpdate(__state);
        }

        public static Exception GameUpdateFinalizer(Exception __exception)
            => ContainModTerminalFailure(__exception, "Game.Update");

        public static void SteamManagerUpdatePostfix()
        {
            Multiplayer.Integration.Runtime.ProductionSessionActivationOwner.PumpRecoveryFromUpdate();
            // Also here, not only after Game.Update: a session binds its role
            // while the player is still in the menu, and the world load that
            // follows registers GameClock without ever running a Game.Update.
            // Refreshed from live status every frame rather than latched on a
            // lifecycle edge, so the window closes with the session on its own.
            RefreshCanonicalSessionWindow();
            MultiplayerRuntimeBootstrap.PumpClientHandshakeBeforeNativeTickCapture();
            // The transport, and only the transport. Game.Update carries the
            // full pump and there is no Game across a scene swap, so without
            // this a canonical join point's world load is a 13.5-second gap in
            // the socket's callback pump on every peer at once.
            MultiplayerRuntimeBootstrap.PumpTransportAcrossWorldLoad();
        }

        /// <summary>
        /// Opens the canonical offset window for the length of a session
        /// attempt.
        /// </summary>
        /// <remarks>
        /// Read from the session activation port, not from the runtime role.
        /// A joiner binds its role and then loads the transferred world, but a
        /// host captures its snapshot, reloads the world, and binds only once
        /// that world is up -- so a role-bound test would have canonicalised
        /// the joiner's GameClock registration and left the host's alone,
        /// which is the divergence this repair exists to remove.
        /// </remarks>
        private static void RefreshCanonicalSessionWindow()
        {
            bool open = MultiplayerRuntimeBootstrap.TryReadSessionActivation(
                out Multiplayer.Integration.Runtime.ISessionActivationPort activation)
                && activation.Read().IsSessionUnderway;
            bool wasOpen = CanonicalSessionWindow.IsOpen;
            if (open != wasOpen)
            {
                CanonicalUnstableDigRecheck.Reset();
                if (open) CanonicalComponentLifecycle.ResetWorld();
            }
            CanonicalSessionWindow.Set(open);
        }

        internal static void InvokeOriginalSimEveryTick(float deltaTime)
        {
            if (Game.Instance == null)
                throw new InvalidOperationException(
                    "Native has no active Game instance for canonical simulation.");
            // Tail replay uses the reverse patch and bypasses our normal prefix.
            // It must make the same post-command pause decision as live execution.
            ReverseSimEveryTick(Game.Instance,
                CanonicalGameplayPause.IsPaused ? 0f : deltaTime);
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
            CanonicalUnstableDigRecheck.Reset();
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
            PatchPrefix(harmony, catalog.Get("game.unsafe-sim-200ms"),
                nameof(RefreshCanonicalEnvironmentPrefix), typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("scheduler.frame-time"),
                nameof(CanonicalSchedulerFrameTimePrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("game.sim-subtick"),
                nameof(CanonicalRandomSubTickPrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("ambience.late-update"),
                nameof(WorldReloadQuiesceLateUpdatePrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("interface-tool.late-update"),
                nameof(WorldReloadQuiesceLateUpdatePrefix),
                typeof(NativeHarmonyBootstrap));
            System.Reflection.MethodInfo fallingWater =
                catalog.Get("falling-water.update-particles");
            PatchPrefix(harmony, fallingWater,
                nameof(CanonicalFallingWaterPrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.CreateReversePatcher(
                fallingWater,
                Method(nameof(ReverseUpdateFallingWaterParticles))).Patch();
            PatchPrefix(harmony, catalog.Get("pathing.tick-frame"),
                nameof(CanonicalPathProbePrefix),
                typeof(NativeHarmonyBootstrap));
            System.Reflection.MethodInfo brains =
                catalog.Get("brain.render-every-tick");
            PatchPrefix(harmony, brains,
                nameof(CanonicalBrainSchedulerPrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.CreateReversePatcher(
                brains,
                Method(nameof(ReverseRenderBrainScheduler))).Patch();
            System.Reflection.MethodInfo gameScheduler =
                catalog.Get("scheduler.game-update");
            PatchPrefix(harmony, gameScheduler,
                nameof(CanonicalGameSchedulerPrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.CreateReversePatcher(
                gameScheduler,
                Method(nameof(ReverseGameSchedulerUpdate))).Patch();
            System.Reflection.MethodInfo cellChanges = catalog.Get("cell-change.update");
            PatchPrefix(harmony, cellChanges, nameof(CanonicalCellChangePrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.CreateReversePatcher(cellChanges, Method(nameof(ReverseCellChangeUpdate))).Patch();
            harmony.Patch(catalog.Get("speech.random-mouth"),
                prefix: Method(nameof(CanonicalPresentationTickDrawPrefix)),
                finalizer: Method(nameof(CanonicalAnimEventDrawFinalizer)));
            harmony.Patch(catalog.Get("blink.random-delay"),
                prefix: Method(nameof(CanonicalPresentationTickDrawPrefix)),
                finalizer: Method(nameof(CanonicalAnimEventDrawFinalizer)));
            harmony.Patch(catalog.Get("speech.play-voice"),
                prefix: Method(nameof(CanonicalPresentationTickDrawPrefix)),
                finalizer: Method(nameof(CanonicalAnimEventDrawFinalizer)));
            harmony.Patch(NativeFxSpawnRandomPatch.TargetMethod(catalog.Get("fx.deferred-spawn")),
                prefix: Method(nameof(CanonicalPresentationTickDrawPrefix)),
                finalizer: Method(nameof(CanonicalAnimEventDrawFinalizer)));
            PatchPrefix(harmony, catalog.Get("components.spawn-update"),
                "SpawnUpdatePrefix", typeof(CanonicalComponentLifecycle));
            foreach (string phase in new[] { "components.spawn-fixed-update", "components.cleanup-update", "components.cleanup-fixed-update" })
                PatchPrefix(harmony, catalog.Get(phase), "AllowOriginalLifecycle", typeof(CanonicalComponentLifecycle));
            System.Reflection.MethodInfo dissolving = catalog.Get("dissolving.render-update");
            PatchPrefix(harmony, dissolving, "AllowRenderUpdate", typeof(CanonicalDissolvingInputs));
            harmony.CreateReversePatcher(dissolving, Method(nameof(ReverseDissolvingUpdate))).Patch();
            harmony.Patch(NativeDissolvingDeltaPatch.TargetMethod(catalog.Get("dissolving.make-bubbles")),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeDissolvingDeltaPatch),
                    nameof(NativeDissolvingDeltaPatch.Transpiler))));
            PatchPostfix(harmony, catalog.Get("substance.activate-resource"),
                nameof(CanonicalResourceActivationPostfix), typeof(NativeHarmonyBootstrap));
            PatchPostfix(harmony, catalog.Get("game.load-settings"),
                nameof(CanonicalPrefabAllocator.AfterLoadSettings), typeof(CanonicalPrefabAllocator));
            PatchPrefix(harmony, catalog.Get("storage-tile.current-filter"),
                "Prefix", typeof(CanonicalStorageTileSelection));
            PatchPrefix(harmony, catalog.Get("thermal.add-element-chunk"),
                "Prefix", typeof(CanonicalElementChunkRegistration));
            harmony.Patch(catalog.Get("trait.flatulence-spawn"),
                prefix: Method(typeof(CanonicalLoadedTraitRandom), "Prefix"),
                finalizer: Method(typeof(CanonicalLoadedTraitRandom), "Finalizer"));
            harmony.Patch(catalog.Get("trait.stinky-spawn"),
                prefix: Method(typeof(CanonicalLoadedTraitRandom), "Prefix"),
                finalizer: Method(typeof(CanonicalLoadedTraitRandom), "Finalizer"));
            harmony.Patch(catalog.Get("trait.narcolepsy-spawn"),
                prefix: Method(typeof(CanonicalLoadedTraitRandom), "Prefix"),
                finalizer: Method(typeof(CanonicalLoadedTraitRandom), "Finalizer"));
            PatchPrefix(harmony, catalog.Get("sim.new-game-frame"),
                "Flush", typeof(CanonicalElementChunkRegistration));
            PatchPrefix(harmony, catalog.Get("thermal.render-update"),
                nameof(CanonicalThermalRenderPrefix), typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("thermal.sim-sample"),
                nameof(CanonicalThermalSamplePrefix), typeof(NativeHarmonyBootstrap));
            foreach (string input in new[] { "circuit.render-input", "logic.render-input", "solid-conduit.render-input" })
                PatchPrefix(harmony, catalog.Get(input), nameof(CanonicalWorldInputPrefix), typeof(NativeHarmonyBootstrap));
            foreach (string caller in new[] { "game.update", "game.late-update" })
                harmony.Patch(NativeUtilityUpdateCallsites.TargetMethod(catalog.Get(caller)),
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeUtilityUpdateCallsites),
                        nameof(NativeUtilityUpdateCallsites.Transpiler))));
            harmony.Patch(NativeLogicPauseReadPatch.TargetMethod(catalog.Get("logic.refresh")),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeLogicPauseReadPatch),
                    nameof(NativeLogicPauseReadPatch.Transpiler))));
            System.Reflection.MethodInfo unstableGround =
                catalog.Get("unstable-ground.update");
            PatchPrefix(harmony, unstableGround,
                nameof(CanonicalUnstableGroundPrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.CreateReversePatcher(
                unstableGround,
                Method(nameof(ReverseUnstableGroundUpdate))).Patch();
            PatchPrefix(harmony, catalog.Get("sim.start"),
                nameof(CanonicalNativeSeedPrefix),
                typeof(NativeHarmonyBootstrap));
            harmony.Patch(
                DeterministicClimbableTreeSelectionPatch.TargetMethod(
                    catalog.Get("climbable-tree.find-target")),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicClimbableTreeSelectionPatch),
                    nameof(DeterministicClimbableTreeSelectionPatch.Transpiler))));
            harmony.Patch(catalog.Get("comet.randomize-initial-state"),
                prefix: Method(nameof(CanonicalCometInitializationPrefix)),
                finalizer: Method(nameof(CanonicalCometInitializationFinalizer)));
            harmony.Patch(catalog.Get("slime-comet.initialize-disease"),
                prefix: Method(nameof(CanonicalSlimeDiseaseInitializationPrefix)),
                finalizer: Method(nameof(CanonicalCometInitializationFinalizer)));
            PatchPostfix(harmony, catalog.Get("prefab.observe-deserialized"),
                nameof(LoadedPrefabIdentity.ObserveDeserialized), typeof(LoadedPrefabIdentity));
            harmony.Patch(NativeSpawnClothesRefreshPatch.TargetMethod(catalog.Get("clothing.apply-spawn-clothes")),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeSpawnClothesRefreshPatch),
                    nameof(NativeSpawnClothesRefreshPatch.Transpiler))));
            harmony.Patch(NativeIdleQueryRandomPatch.TargetMethod(catalog.Get("idle.move-to-new-cell")),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeIdleQueryRandomPatch),
                    nameof(NativeIdleQueryRandomPatch.Transpiler))));
            harmony.Patch(catalog.Get("idle.get-idle-time"),
                prefix: Method(nameof(CanonicalIdleTimerPrefix)),
                finalizer: Method(nameof(CanonicalIdleTimerFinalizer)));
            harmony.Patch(NativeEmoteTimerRandomPatch.TargetMethod(catalog.Get("critter-emote.cooldown-delay")),
                prefix: Method(nameof(CanonicalEmoteTimerPrefix)),
                finalizer: Method(nameof(CanonicalEmoteTimerFinalizer)));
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

        private static void PatchWorldSpeedProposalIngress(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPrefix(
                harmony,
                catalog.Get("world.speed.toggle-pause"),
                nameof(NativeWorldSpeedProposalIngress.TogglePausePrefix),
                typeof(NativeWorldSpeedProposalIngress));
            PatchPrefix(harmony, catalog.Get("world.speed.set"),
                nameof(NativeWorldSpeedProposalIngress.SetSpeedPrefix),
                typeof(NativeWorldSpeedProposalIngress));
            harmony.Patch(catalog.Get("world.speed.unpause"),
                prefix: Method(typeof(NativeWorldSpeedProposalIngress),
                    nameof(NativeWorldSpeedProposalIngress.NativeHoldTransitionPrefix)),
                finalizer: Method(typeof(NativeWorldSpeedProposalIngress),
                    nameof(NativeWorldSpeedProposalIngress.NativeHoldTransitionFinalizer)));
        }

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
            PatchPrefix(
                harmony,
                catalog.Get("social.policy.duplicant-priority"),
                nameof(NativeDuplicantPriorityProposalIngress.SetPersonalPriorityPrefix),
                typeof(NativeDuplicantPriorityProposalIngress));
            NativeSkillMasteryProposalIngress.Install(harmony,
                catalog.Get("social.policy.skill-mastery"));
            harmony.Patch(catalog.Get("social.policy.spawn-default-priorities"),
                prefix: Method(typeof(NativeDuplicantPriorityProposalIngress),
                    nameof(NativeDuplicantPriorityProposalIngress.SpawnDefaultsPrefix)),
                finalizer: Method(typeof(NativeDuplicantPriorityProposalIngress),
                    nameof(NativeDuplicantPriorityProposalIngress.SpawnDefaultsFinalizer)));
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

        /// <summary>
        /// Replaces the Unity instance id that decides how fast a falling
        /// object sinks through liquid.
        /// </summary>
        /// <remarks>
        /// Unconditional, and deliberately not behind the session window: no
        /// clock is involved, only a key. The replacement is a per-entity
        /// constant in single player exactly as the original was, so leaving it
        /// on costs nothing -- while gating it would make debris already in
        /// flight change speed at the instant a host opened a session.
        /// </remarks>
        private static void PatchCanonicalFallSpeedKey(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
            => harmony.Patch(
                DeterministicGravityFallSpeedPatch.TargetMethod(
                    catalog.Get("gravity.fixed-update")),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicGravityFallSpeedPatch),
                    nameof(DeterministicGravityFallSpeedPatch.Transpiler))));

        /// <summary>
        /// Puts the sub-tick an entity is updated on under the updater's name
        /// instead of this process's registration order.
        /// </summary>
        /// <remarks>
        /// Both or neither, in one method, because each covers the half the
        /// other leaves open: the frame count makes both bucket cursors
        /// constant, and the slot hash is what then decides where the single
        /// remaining bucket sits. Installing only the first would concentrate
        /// every load-balanced name onto whichever slot a per-process counter
        /// had reached, which is the defect with a smaller modulus.
        ///
        /// Unconditional, and deliberately not behind the session window,
        /// unlike the first-step offset next to it. Bucket placement is formed
        /// while a world loads, so a gate that stands down for a load cannot
        /// work at all -- but the reason to leave the gate off entirely is the
        /// other direction. The window is recomputed from live session status
        /// every SteamManager.Update, so it can open or close in the middle of
        /// a Game's life, and everything registered on one side of that edge
        /// would keep the shape it was given: half a colony on hashed slots and
        /// half on counted ones is not canonical on either peer. Nothing resets
        /// it in between, either -- Game.OnCleanUp rebuilds all of it at once
        /// (SimAndRenderScheduler.DestroyInstance, StateMachineManager.Clear
        /// and StateMachineUpdater.Clear, Game.cs:2171-2174), which is a world
        /// teardown, not a session edge.
        ///
        /// What single player pays: a differently shaped, still valid schedule.
        /// Rates, sub-tick counts and dt are untouched -- AdvanceOneSimSubTick
        /// reads the group's own subTickCount, not the patched frame count --
        /// so what changes is only that a load-balanced name updates its whole
        /// population on one sub-tick rather than a slice of it on each.
        /// </remarks>
        private static void PatchCanonicalBucketAxis(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPrefix(harmony, catalog.Get("scheduler.frame-count"),
                nameof(CanonicalBucketAxis.FrameCountPrefix),
                typeof(CanonicalBucketAxis));
            PatchPrefix(harmony, catalog.Get("scheduler.bucket-slot"),
                nameof(CanonicalBucketAxis.BucketSlotPrefix),
                typeof(CanonicalBucketAxis));
        }

        /// <summary>
        /// Replaces the camera read that decides whether a flopping fish moves
        /// this sim update.
        /// </summary>
        /// <remarks>
        /// Behind the session window, unlike the fall-speed key: this one does
        /// change what a watching player sees -- a fish under the camera slides
        /// continuously instead of only during the flop frames -- and single
        /// player has no second peer to disagree with.
        /// </remarks>
        private static void PatchCanonicalFlopVisibility(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
            => harmony.Patch(
                DeterministicFlopVisibilityPatch.TargetMethod(
                    catalog.Get("flop.flop-forward")),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicFlopVisibilityPatch),
                    nameof(DeterministicFlopVisibilityPatch.Transpiler))));

        /// <summary>
        /// Puts every wall-clock gate that reaches a chore or a cell on the
        /// canonical clock, and takes the last camera read out of the falling
        /// particle path.
        /// </summary>
        /// <remarks>
        /// One method, four installs, because they only work together and
        /// nothing here is worth having on its own:
        ///
        /// - the entry stamp writes the instant the timeinstate substitution
        ///   measures from, so installing the readers without it would leave
        ///   all 23 of them on the lazy fallback;
        /// - the 23 readers without the stamp would still be an improvement and
        ///   with it are exact, but the stamp without the readers is dead
        ///   weight;
        /// - the sixteen critter monitors pair readers with the writers whose
        ///   fields they subtract, and a field written in one unit and read in
        ///   the other is wrong by minutes with nothing to show for it.
        ///
        /// The falling-liquid visibility read is here rather than beside the
        /// flop one because it is what turns the critter half of this into a
        /// cell: `CreatureCalorieMonitor.Stomach.PoopInStorage` reaches
        /// `FallingWater.AddParticle`, and that camera boolean picks the cell
        /// the poop lands in.
        ///
        /// Unconditional, and deliberately not behind the session window --
        /// except the visibility read, which follows it exactly as the flop one
        /// does. A clock the session window could switch would let a field be
        /// stamped in wall-clock units and subtracted in game-clock units
        /// across the instant a host opened a session, which is a permanent
        /// per-entity error that nothing would ever surface. The visibility
        /// read stores nothing, so gating it costs single player nothing and
        /// keeps its mist.
        /// </remarks>
        private static void PatchCanonicalWallClockGates(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            PatchPostfix(
                harmony,
                catalog.Get("state.transition-register"),
                nameof(DeterministicStateDwellClockPatch.EntryStampPostfix),
                typeof(DeterministicStateDwellClockPatch));
            foreach (System.Reflection.MethodBase target in
                     DeterministicStateDwellClockPatch.TargetMethods())
                harmony.Patch(
                    target,
                    transpiler: new HarmonyMethod(AccessTools.Method(
                        typeof(DeterministicStateDwellClockPatch),
                        nameof(DeterministicStateDwellClockPatch.Transpiler))));
            foreach (System.Reflection.MethodBase target in
                     DeterministicCritterWallClockPatch.TargetMethods())
                harmony.Patch(
                    target,
                    transpiler: new HarmonyMethod(AccessTools.Method(
                        typeof(DeterministicCritterWallClockPatch),
                        nameof(DeterministicCritterWallClockPatch.Transpiler))));
            harmony.Patch(
                DeterministicLiquidDecorVisibilityPatch.TargetMethod(
                    catalog.Get("water.liquid-top-decor")),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicLiquidDecorVisibilityPatch),
                    nameof(DeterministicLiquidDecorVisibilityPatch.Transpiler))));
        }

        /// <summary>
        /// Puts world animation time on the canonical clock and stops every
        /// controller keeping a second copy of it.
        /// </summary>
        /// <remarks>
        /// Three seams, one repair. The event manager becomes the only clock;
        /// the two controller prefixes are what keep a rendered frame from
        /// writing its own time back over it. See
        /// <see cref="Simulation.CanonicalAnimationClock"/> for why the whole
        /// method could not simply be refused.
        /// </remarks>
        private static void PatchCanonicalAnimationClock(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            harmony.Patch(
                DeterministicAnimationClockPatch.TargetMethod(
                    catalog.Get("anim.event-manager-update")),
                transpiler: new HarmonyMethod(AccessTools.Method(
                    typeof(DeterministicAnimationClockPatch),
                    nameof(DeterministicAnimationClockPatch.Transpiler))));
            PatchPrefix(harmony, catalog.Get("anim.controller-update"),
                nameof(CanonicalAnimControllerPrefix),
                typeof(NativeHarmonyBootstrap));
            PatchPrefix(harmony, catalog.Get("anim.controller-set-visibility"),
                nameof(CanonicalAnimVisibilityPrefix),
                typeof(NativeHarmonyBootstrap));
        }

        /// <summary>
        /// Takes the presentation draws that run inside a canonical sub-step
        /// out of the seeded stream.
        /// </summary>
        /// <remarks>
        /// Installed as one method and immediately after the animation clock,
        /// because the first of the two exists only because of it: moving
        /// AnimEventManager.Update inside the seeded window is what put the
        /// sound-event surface on the canonical draw stream. The second arrived
        /// with the falling-water repair the same way.
        ///
        /// Prefix and finalizer rather than prefix and postfix on both, so a
        /// throw inside the bracketed method cannot leave the stream advanced.
        /// See CanonicalPresentationDrawBracket for the measured shape of the
        /// exposure and for why RimWorld Multiplayer's Rand.PushState/PopState
        /// is the model.
        ///
        /// Deliberately ungated at install time and gated at call time on
        /// CanonicalSubStepWindow.IsDriving, never on
        /// CanonicalSessionWindow.IsOpen: the session window is true throughout
        /// a joiner's world load, when the game animates a loading screen from
        /// its own stream and nothing canonical is running.
        /// </remarks>
        private static void PatchCanonicalPresentationDraws(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            harmony.Patch(
                catalog.Get("anim.event-play"),
                prefix: Method(nameof(CanonicalAnimEventDrawPrefix)),
                finalizer: Method(nameof(CanonicalAnimEventDrawFinalizer)));
            harmony.Patch(
                catalog.Get("water.liquid-splash"),
                prefix: Method(nameof(CanonicalLiquidSplashDrawPrefix)),
                finalizer: Method(nameof(CanonicalLiquidSplashDrawFinalizer)));
        }

        /// <summary>
        /// Takes the three critter search timers off the shared draw stream
        /// wherever that stream was never canonical.
        /// </summary>
        /// <remarks>
        /// Installed immediately after the presentation draws because it is the
        /// same question asked from the other end: those two seams keep
        /// presentation out of the canonical stream, and this one keeps a
        /// simulation value off the *non*-canonical stream. Both are gated at
        /// call time on CanonicalSubStepWindow.IsDriving and neither is gated
        /// at install time, for the reason the bracket is not: the session
        /// window is true throughout a joiner's world load, which is exactly
        /// when these constructors run.
        ///
        /// One method and three targets, because the three monitors are one
        /// defect. Each is checked to hold exactly one draw before anything is
        /// rewritten, and the transpiler asserts the same count again on the
        /// way out.
        /// </remarks>
        private static void PatchCanonicalSearchTimerOffsets(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            foreach (string targetId in new[]
                     {
                         "critter.call-adult-refresh",
                         "critter.seed-search-refresh",
                         "critter.tree-search-refresh"
                     })
                harmony.Patch(
                    DeterministicSearchTimerOffsetPatch.TargetMethod(
                        catalog.Get(targetId)),
                    transpiler: new HarmonyMethod(AccessTools.Method(
                        typeof(DeterministicSearchTimerOffsetPatch),
                        nameof(DeterministicSearchTimerOffsetPatch.Transpiler))));
        }

        /// <summary>
        /// Counts the countable draws each canonical sub-step takes.
        /// </summary>
        /// <remarks>
        /// The two patchable UnityEngine.Random entry points, and there are
        /// only two: see CanonicalDrawCount for what the other 171 call sites
        /// leave uncovered and why they cannot be reached.
        ///
        /// A prefix and not a postfix, so the count is taken whether or not the
        /// draw returns -- an extern that threw would otherwise be counted on
        /// one peer and not the other. No finalizer, because the prefix owns no
        /// state to give back.
        /// </remarks>
        private static void PatchCanonicalDrawCount(
            HarmonyLib.Harmony harmony,
            NativeHarmonyTargetCatalog catalog)
        {
            foreach (string targetId in new[]
                     {
                         "random.range-int",
                         "random.inside-unit-circle"
                     })
                PatchPrefix(harmony, catalog.Get(targetId),
                    nameof(CanonicalDrawCountPrefix),
                    typeof(NativeHarmonyBootstrap));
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
