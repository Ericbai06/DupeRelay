using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        internal static long NativeSimEveryTickStamp;

        public static void RefreshCanonicalEnvironmentPrefix()
        {
            if (_runtime?.Simulation.IsExecutingCanonicalTick != true) return;
#if OS_MAC
            CanonicalNativeFrameBoundaryMac.WaitBeforeSubmission();
#endif
            TimeOfDay sunlight = TimeOfDay.Instance
                ?? throw new InvalidOperationException("Canonical native sunlight inputs are unavailable.");
            // UnsafeSim200ms copies these values into its native region
            // payload. Recompute before that copy, independent of the last
            // rendered frame, using the game's own clock and calculation.
            sunlight.UpdateSunlightIntensity();
        }

        /// <summary>
        /// Substitutes a canonical draw stream for the game's global one, for
        /// the length of one canonical sub-step.
        /// </summary>
        /// <remarks>
        /// UnityEngine.Random is a single process-global generator, and ONI
        /// draws from it in gameplay code and in render, FX and UI code alike.
        /// Its state is therefore a function of this process's frame history,
        /// and two peers rendering at different rates can never hold the same
        /// state. That is not a small effect: the draws decide falling-water
        /// particle mass, comet mass and temperature, which element a
        /// geothermal vent emits, whether a critter drops polluted dirt, the
        /// cell a mopped chunk lands in, and the radiation written per ray --
        /// all of which end in SimMessages writes to the very cells the two
        /// peers were measured to disagree about.
        ///
        /// Worse than any single draw is stream poisoning: one extra draw on
        /// either side shifts every later gameplay draw by one, permanently.
        /// Render-frame FX draw from the same generator, so the shift is
        /// continuous and unavoidable while the streams are shared.
        ///
        /// Reseeding per canonical sub-step removes the whole class rather
        /// than any one path. A sub-step runs synchronously, so nothing can
        /// draw between the seed and the gameplay code that follows it, and
        /// the seed is a pure function of coordinates both peers agree on.
        /// Draws outside canonical execution keep the game's own stream, so
        /// single-player and presentation are untouched.
        ///
        /// It does not make the draw *sequence* identical -- that still needs
        /// the same code to run in the same order -- but it removes the
        /// standing guarantee that the sequences start from different states.
        /// </remarks>
        public static void CanonicalRandomSubTickPrefix()
        {
            if (_runtime?.Simulation.IsExecutingCanonicalTick != true) return;
            // Before the reseed, because this closes the window the reseed is
            // about to end: the native frame's own window on the tick's first
            // sub-step, and the previous sub-step's on every one after it --
            // including whatever UnsafeSim200ms drew, which Game.SimEveryTick
            // runs between two sub-steps rather than inside either.
            CanonicalRandomWindowObservation.CloseWindow();
            SeedCanonicalRandom(RequireRuntime().Simulation
                .NativeState.CurrentSimSubTick);
            // Open for the whole driver block and not for any one driver: two
            // of them reach a presentation draw that must not move the seeded
            // cursor -- the animation pass reaches the sound-event surface and
            // falling water reaches its splash sprite -- and the bracket that
            // stops them needs one flag that is true across both. See
            // CanonicalSubStepWindow for why it cannot be the session window.
            CanonicalSubStepWindow.Open();
            try
            {
                // These Update drivers first, because the game runs them from Unity
                // Update and Unity runs every Update before any LateUpdate --
                // which is where the brain pass and falling water live. Keeping
                // that relative order means the only thing this repair changes
                // is which clock decides when each of them comes due.
                //
                // Animations ahead of the scheduler because Global.Update is the
                // game's own root Update; Unity's order between two equal
                // scripts is arbitrary, and what matters is only that this one
                // is fixed.
                CanonicalAnimationClock.DriveSubStep();
                DriveCanonicalGameScheduler();
                CanonicalUnstableDigRecheck.Drive();
                DriveCanonicalUnstableGround();
                DriveCanonicalFallingWater();
                CanonicalDissolvingInputs.Drive(SimSubStepSeconds, ReverseDissolvingUpdate);
                // Before the brains, and only ever before them: a brain picks a
                // chore out of what reachability currently says, so committing
                // this sub-step's probes afterwards would hand every brain the
                // previous sub-step's answers.
                CanonicalPathProbeScheduler.RunSubStep();
                DriveCanonicalBrains();
            }
            finally
            {
                // A finally for the reason the animation pass has one: a state
                // machine that throws out of any driver must not leave every
                // later rendered frame believing it is inside a canonical
                // sub-step, which would put the bracket on the game's own
                // stream and rewind it once per animation event.
                CanonicalSubStepWindow.Close();
            }
        }

        /// <summary>
        /// Borrows the canonical draw stream for one animation event.
        /// </summary>
        /// <remarks>
        /// AnimEvent.Play rather than SoundEvent.OnPlay, verified against the
        /// decompiled assembly: VoiceSoundEvent.OnPlay overrides OnPlay and
        /// calls PlayVoice directly without calling base, so a patch on the
        /// base override never fires for the one path that draws
        /// `Random.Range(0, 100)`. Play is the single funnel --
        /// AnimEventManager.PlayEvents is its only caller -- and it dispatches
        /// to OnPlay, which is where all three drawing overrides live.
        ///
        /// TriggerStop is deliberately outside the bracket. It is raised from
        /// AnimEventManager.Update after the event loop, not from Play, and it
        /// is what fires GameHashes.AnimQueueComplete into state machines --
        /// simulation, which must keep consuming the canonical stream.
        /// </remarks>
        public static void CanonicalPresentationTickDrawPrefix(out bool __state)
            => __state = CanonicalPresentationDrawBracket.TryEnterForCanonicalTick(
                _runtime?.Simulation.IsExecutingCanonicalTick == true);

        public static void CanonicalAnimEventDrawPrefix(out bool __state)
            => __state = CanonicalPresentationDrawBracket.TryEnter();

        /// <summary>
        /// Hands the stream back even when the event throws.
        /// </summary>
        /// <remarks>
        /// A finalizer and not a postfix, and the throw is not hypothetical:
        /// VoiceSoundEvent.PlayVoice dereferences the WorkerBase it just fetched
        /// without a null check (`component2.GetSMI&lt;StaminaMonitor.Instance&gt;()`)
        /// and parses the `name:NN` probability suffix with float.Parse. A
        /// postfix would skip the restore on either, leaving the sub-step's
        /// stream advanced by however far the event got.
        /// </remarks>
        public static void CanonicalAnimEventDrawFinalizer(bool __state)
            => CanonicalPresentationDrawBracket.Exit(__state);

        /// <summary>
        /// The same bracket for the splash sprite the falling-water driver
        /// picks.
        /// </summary>
        public static void CanonicalLiquidSplashDrawPrefix(out bool __state)
            => __state = CanonicalPresentationDrawBracket.TryEnter();

        public static void CanonicalLiquidSplashDrawFinalizer(bool __state)
            => CanonicalPresentationDrawBracket.Exit(__state);

        /// <summary>
        /// Counts one countable draw, when the canonical sub-step is the thing
        /// taking it.
        /// </summary>
        /// <remarks>
        /// Deliberately the whole body: the gate and the bracket test both live
        /// in <see cref="CanonicalDrawCount.Note"/>, so a rendered frame pays
        /// one call and one static bool read here and nothing else. This is on
        /// the hot path -- UnityEngine.Random.Range(int, int) has 203 call
        /// sites across the game -- and the cost is bounded by the counters
        /// RuntimeTelemetry already keeps: the per-tick `nativeSim` phase and
        /// the per-frame `gameUpdate` figure. No counter is added for it.
        /// </remarks>
        public static void CanonicalDrawCountPrefix()
        {
            CanonicalDrawCount.Note();
        }

        /// <summary>
        /// Closes the tick's last seeded window, once its sub-steps are done.
        /// </summary>
        /// <remarks>
        /// Here rather than in a postfix on AdvanceOneSimSubTick, because every
        /// other window is closed by the next sub-step's prefix and this is the
        /// only one with no next sub-step to close it. Ahead of
        /// CompleteSimEveryTick, so the windows are in place before anything
        /// seals the tick.
        /// </remarks>
        internal static void CloseFinalCanonicalRandomWindow()
            => CanonicalRandomWindowObservation.CloseWindow();

        /// <summary>
        /// One brain-scheduler pass, on the canonical clock.
        /// </summary>
        /// <remarks>
        /// BrainScheduler is an IRenderEveryTick updater, so the game runs it
        /// once per rendered frame from Game.LateUpdate. Each pass advances a
        /// round-robin cursor over the brain list, drains a priority queue, and
        /// flips a per-call flag that decides which of the two supplies the
        /// next brain -- and each pass calls Brain.UpdateBrain, which is where
        /// a chore is chosen. Two peers at different frame rates therefore give
        /// different brains a different number of chances to pick a chore per
        /// canonical tick, and the cursor they share drifts apart permanently.
        /// Chores are what move duplicants, and duplicant positions were
        /// measured to agree over short windows and diverge over long ones.
        ///
        /// One pass per sim sub-step matches the cadence the game gets at its
        /// intended 60fps while making it a function of canonical ticks.
        /// </remarks>
        private static void DriveCanonicalBrains()
        {
            BrainScheduler brains = Game.BrainScheduler;
            if (brains == null) return;
            // Immediately before the pass, not at some earlier boundary: a
            // brain can be added, removed or prioritised by anything the
            // sub-step already ran, and the pass has to see the ordered result
            // of all of it rather than an order taken before those happened.
            CanonicalBrainOrder.ApplyToAllGroups();
            ReverseRenderBrainScheduler(brains, SimSubStepSeconds);
        }

        /// <summary>
        /// Hands one controller the canonical animation time instead of letting
        /// it count rendered frames.
        /// </summary>
        /// <remarks>
        /// The parameter name is the game's, because Harmony binds a prefix's
        /// arguments by name -- and the catalog pins that name, so a rename in
        /// the game fails at target resolution rather than silently here.
        /// </remarks>
        public static void CanonicalAnimControllerPrefix(
            KBatchedAnimController __instance,
            ref float dt)
            => CanonicalAnimationClock.SlaveToEventManager(__instance, ref dt);

        /// <summary>
        /// Stops a controller coming back on screen from rewinding the world's
        /// animation clock.
        /// </summary>
        public static void CanonicalAnimVisibilityPrefix(
            KBatchedAnimController __instance,
            bool is_visible)
            => CanonicalAnimationClock.SyncBeforeVisibilityChange(
                __instance, is_visible);

        /// <summary>
        /// One GameScheduler pump, on the canonical clock.
        /// </summary>
        /// <remarks>
        /// GameScheduler.Update is a Unity Update and the only pump for the
        /// game-time scheduler: nothing else calls Scheduler.Update on the
        /// instance GameScheduler.OnPrefabInit hands to
        /// StateMachineManager.RegisterScheduler, which only ever schedules
        /// into it. The queue's clock is already canonical -- GameSchedulerClock
        /// returns GameClock.Instance.GetTime() -- so what diverges is not
        /// *whether* an entry is due but *when* this process notices, and every
        /// callback then runs at a rendered frame.
        ///
        /// That is how IdleStates leaves the canonical draw stream.
        /// loop.ToggleScheduleCallback("IdleMove", GetIdleTime, GoMove) puts
        /// GoMove on this queue; GoMove enters the move state, whose enter
        /// action MoveToNewCell calls MoveCellQuery.Instance.Reset, and Reset
        /// draws maxIterations = Random.Range(5, 25). IsMatch returns
        /// `--maxIterations &lt;= 0`, so that draw *is* how many cells the flood
        /// fill visits before it calls the last one the destination. Dispatched
        /// from a rendered frame the draw lands outside the mod's per-sub-step
        /// Random.InitState window, and because MoveCellQuery.Instance is a
        /// process-wide static every critter's idle wander interleaves in that
        /// same poisoned stream. Duplicants take their idle destination from
        /// smi.GetIdleCell() instead and never reach this query, which is
        /// exactly the measured asymmetry: 21 of 39 Navigators in different
        /// cells, every one of them a critter.
        ///
        /// UIScheduler is deliberately left on the render clock. It is a second,
        /// separate Scheduler whose UISchedulerClock reads Time.unscaledTime,
        /// and it exists to run screen callbacks while the game is paused;
        /// nothing it dispatches writes to the simulation.
        /// </remarks>
        private static void DriveCanonicalGameScheduler()
        {
            GameScheduler scheduler = GameScheduler.Instance;
            if (scheduler == null) return;
            CanonicalSpawnClothesRefresh.BeginPump();
            try
            {
                ReverseGameSchedulerUpdate(scheduler);
                // All due callbacks have run; registration still completes
                // before this substep enters the native simulation.
                CanonicalSpawnClothesRefresh.Flush();
            }
            finally { CanonicalSpawnClothesRefresh.EndPump(); }
        }

        /// <summary>
        /// Refuses the render-clocked GameScheduler pump while a session is
        /// under way, leaving the canonical driver as its only caller.
        /// </summary>
        /// <remarks>
        /// Refusing it outright costs nothing outside a canonical tick, which
        /// is the one window the driver does not cover: Scheduler.Update begins
        /// by comparing the clock against previousTime and returns when they
        /// match, and the clock it reads is GameClock, which only advances from
        /// inside a canonical tick. A frame the mod skips is a frame the game's
        /// own call would have spent on that comparison.
        /// </remarks>
        public static bool CanonicalGameSchedulerPrefix()
            => !CanonicalSessionWindow.IsOpen;

        public static bool CanonicalCellChangePrefix()
            => !CanonicalSessionWindow.IsOpen;

        public static bool CanonicalWorldInputPrefix()
            => !CanonicalSessionWindow.IsOpen || _runtime?.Simulation.IsExecutingCanonicalTick == true;

        internal static bool CanonicalLogicIsPaused(SpeedControlScreen screen)
            => _runtime?.Simulation.IsExecutingCanonicalTick == true
                ? CanonicalGameplayPause.IsPaused : screen.IsPaused;

        private static void DriveCanonicalUtilityInputs(float dt)
        {
            Game game = Game.Instance ?? throw new InvalidOperationException("Canonical world inputs need a loaded game.");
            CanonicalSubStepWindow.Open();
            try
            {
                game.gasConduitSystem.Update();
                game.liquidConduitSystem.Update();
                game.solidConduitSystem.Update();
                game.circuitManager.RenderEveryTick(dt);
                game.logicCircuitManager.RenderEveryTick(dt);
                game.solidConduitFlow.RenderEveryTick(dt);
            }
            finally { CanonicalSubStepWindow.Close(); }
        }

        public static bool CanonicalThermalRenderPrefix()
            => !NativeWorldReloadWindow.IsOpen && !CanonicalSessionWindow.IsOpen;

        public static void CanonicalThermalSamplePrefix(CreatureSimTemperatureTransfer __instance, float dt)
        {
            if (_runtime?.Simulation.IsExecutingCanonicalTick == true)
                __instance.unsafeUpdateAverageKiloWattsExchanged(dt);
        }

        private static void DriveCanonicalCellChanges()
        {
            CellChangeMonitor monitor = Singleton<CellChangeMonitor>.Instance
                ?? throw new InvalidOperationException("Canonical cell-change monitor is unavailable.");
            CanonicalSubStepWindow.Open();
            try
            {
#if DEBUG
                ObserveChunkPumpDebug("before");
#endif
                ReverseCellChangeUpdate(monitor);
            }
            finally
            {
#if DEBUG
                ObserveChunkPumpDebug("after");
#endif
                CanonicalSubStepWindow.Close();
            }
        }

        private static void ReverseCellChangeUpdate(CellChangeMonitor monitor)
            => throw new NotSupportedException("Cell-change reverse patch was not installed.");

        private static void ReverseGameSchedulerUpdate(GameScheduler instance)
            => throw new NotSupportedException(
                "Game scheduler reverse patch was not installed.");

        /// <summary>
        /// Checks falling terrain for landing once per canonical sub-step.
        /// </summary>
        /// <remarks>
        /// The game's private Unity Update reads each falling object's position
        /// and the cell below, then deposits its element, mass and temperature
        /// through AddRemoveSubstance. Gravity already advances on a sim rate;
        /// leaving the landing check on rendered frames still changes when the
        /// mass returns to the grid. Keep the original list order, callbacks,
        /// collision events and loading guard by invoking its original body.
        /// The world owns the manager, so resolve it from the current world
        /// each pass instead of retaining an instance across a join reload.
        /// </remarks>
        private static void DriveCanonicalUnstableGround()
        {
            Game game = Game.Instance;
            if (game == null || game.world == null) return;
            UnstableGroundManager ground =
                game.world.GetComponent<UnstableGroundManager>();
            if (ground == null) return;
            ReverseUnstableGroundUpdate(ground);
        }

        public static bool CanonicalUnstableGroundPrefix()
            => !CanonicalSessionWindow.IsOpen;

        public static void CanonicalNativeSeedPrefix()
        {
            NativeLifecyclePatchAdapter.ResetWorldTransientState();
            CanonicalNativeSeed.BeforeStart();
        }

        internal static void CanonicalIdleQueryReset(IdleStates.MoveCellQuery query,
            NavType navType, IdleStates.Instance owner)
        {
            NativeSimulationLoopAdapter simulation = _runtime?.Simulation;
            var lease = simulation?.ActiveCanonicalLease;
            bool canonical = simulation?.IsExecutingCanonicalTick == true && lease != null;
            CanonicalIdleQueryRandom.Reset(query, navType, owner,
                canonical,
                lease == null ? 0 : lease.CanonicalGeneration.Value,
                lease == null ? 0 : lease.Tick,
                canonical ? simulation.NativeState.CurrentSimSubTick : 0);
        }

        internal static void CanonicalIdleTimerPrefix(IdleStates.Instance smi,
            out CanonicalIdleTimerRandom.Scope __state)
        {
            NativeSimulationLoopAdapter simulation = _runtime?.Simulation;
            var lease = simulation?.ActiveCanonicalLease;
            bool canonical = simulation?.IsExecutingCanonicalTick == true && lease != null;
            __state = CanonicalIdleTimerRandom.Enter(smi, canonical,
                lease == null ? 0 : lease.CanonicalGeneration.Value,
                lease == null ? 0 : lease.Tick,
                canonical ? simulation.NativeState.CurrentSimSubTick : 0);
        }

        internal static Exception CanonicalIdleTimerFinalizer(
            CanonicalIdleTimerRandom.Scope __state, Exception __exception)
        {
            __state?.Restore();
            return __exception;
        }

        internal static void CanonicalEmoteTimerPrefix(CritterEmoteMonitor.Instance __0,
            out UnityEngine.Random.State? __state)
        {
            __state = CanonicalEmoteTimerRandom.Enter(__0, CanonicalSessionWindow.IsOpen,
                _runtime?.Simulation.IsExecutingCanonicalTick == true);
        }

        internal static Exception CanonicalEmoteTimerFinalizer(
            UnityEngine.Random.State? __state, Exception __exception)
        {
            CanonicalEmoteTimerRandom.Restore(__state);
            return __exception;
        }

        internal static void CanonicalCometInitializationPrefix(Comet __instance,
            out CanonicalCometInitialization.Scope __state)
            => __state = CanonicalCometInitialization.Enter(__instance,
                _runtime?.Simulation.IsExecutingCanonicalTick == true);

        internal static void CanonicalSlimeDiseaseInitializationPrefix(UnityEngine.GameObject go,
            out CanonicalCometInitialization.Scope __state)
            => __state = CanonicalCometInitialization.EnterDisease(
                go == null ? null : go.GetComponent<Comet>(),
                _runtime?.Simulation.IsExecutingCanonicalTick == true);

        internal static Exception CanonicalCometInitializationFinalizer(
            CanonicalCometInitialization.Scope __state, Exception __exception)
        {
            __state?.Restore();
            return __exception;
        }

        private static void ReverseUnstableGroundUpdate(UnstableGroundManager instance)
            => throw new NotSupportedException(
                "Unstable ground reverse patch was not installed.");

        /// <summary>
        /// Refuses the render-clocked path-probe pass while a session is under
        /// way, leaving the canonical batch as the only scheduler.
        /// </summary>
        /// <remarks>
        /// The original is never called during a session, not even to collect
        /// results: it would advance the probe serial a second time, age every
        /// candidate again and re-queue work behind the canonical batch's back.
        /// </remarks>
        public static bool CanonicalPathProbePrefix()
            => !CanonicalSessionWindow.IsOpen;

        /// <summary>
        /// Refuses the render-clocked brain pass while a session is under way,
        /// leaving the canonical driver as its only caller.
        /// </summary>
        public static bool CanonicalBrainSchedulerPrefix()
            => !CanonicalSessionWindow.IsOpen;

        private static void ReverseRenderBrainScheduler(
            BrainScheduler instance, float dt)
            => throw new NotSupportedException(
                "Brain scheduler reverse patch was not installed.");

        /// <summary>
        /// One sim sub-step of falling water, on the canonical clock.
        /// </summary>
        /// <remarks>
        /// The game integrates these particles from World.LateUpdate with
        /// Time.deltaTime, and FallingWater.AddToSim writes
        /// SimMessages.AddRemoveSubstance -- mass, temperature and disease --
        /// into whatever cell a particle has reached. Two peers rendering at
        /// different rates therefore move the same particle by different
        /// amounts per canonical tick and deposit it on different ticks. It was
        /// the largest surviving cell-state input: measured across eight
        /// consecutive paired seals the live particle counts were 0,2,3,1,2,1
        /// against 3,4,1,0,0,0 while duplicant positions matched exactly.
        ///
        /// One step per sim sub-step at the sub-step's own quantum. That is the
        /// same granularity the game gets at its intended 60fps, and unlike a
        /// single 0.2s step per native frame it keeps the Euler integration
        /// (`velocity += gravity*dt; position += velocity*dt`) close to what
        /// the game was tuned for. The LateUpdate call is refused for the
        /// length of the session by <see cref="CanonicalFallingWaterPrefix"/>,
        /// so particles are advanced here and only here; Render stays where it
        /// was, because drawing them is not simulation.
        ///
        /// Reached through the reverse patch rather than the public method so
        /// the refusal cannot swallow this call as well.
        /// </remarks>
        private static void DriveCanonicalFallingWater()
        {
            FallingWater water = FallingWater.instance;
            if (water == null) return;
            ReverseUpdateFallingWaterParticles(water, SimSubStepSeconds);
        }

        /// <summary>
        /// One sim sub-step, from StateMachineUpdater's own group construction
        /// (`CreateBucketGroup(n, 1f/60f, ...)` for every sim rate).
        /// </summary>
        private const float SimSubStepSeconds = 1f / 60f;

        /// <summary>
        /// Refuses the render-clocked call to falling water while a session is
        /// under way, leaving the canonical driver as its only caller.
        /// </summary>
        /// <remarks>
        /// Replaces the shared reload-quiesce prefix on this target rather than
        /// extending it: the other two targets it guards are ambience and a
        /// hover card, which are presentation and must keep running during a
        /// session.
        /// </remarks>
        public static bool CanonicalFallingWaterPrefix()
            => !NativeWorldReloadWindow.IsOpen && !CanonicalSessionWindow.IsOpen;

        private static void ReverseUpdateFallingWaterParticles(
            FallingWater instance, float dt)
            => throw new NotSupportedException(
                "Falling water reverse patch was not installed.");

        /// <summary>
        /// Distinguishes the native frame's own draws from those of the sim
        /// sub-steps that follow it inside the same tick.
        /// </summary>
        private const int NativeFrameSubStep = -1;

        private static void SeedCanonicalRandom(int subStep)
        {
            SimulationTickLease lease = _runtime?.Simulation.ActiveCanonicalLease;
            if (lease == null) return;
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                hash = Mix(hash, (ulong)lease.CanonicalGeneration.Value);
                hash = Mix(hash, (ulong)lease.Tick);
                hash = Mix(hash, (ulong)(uint)subStep);
                int seed = (int)(hash ^ (hash >> 32));
                UnityEngine.Random.InitState(seed);
                CanonicalUtilityRandom.Seed(seed);
            }
        }

        private static ulong Mix(ulong hash, ulong value)
        {
            unchecked
            {
                for (int shift = 0; shift < 64; shift += 8)
                {
                    hash ^= (value >> shift) & 0xFF;
                    hash *= 1099511628211UL;
                }
                return hash;
            }
        }

        /// <summary>
        /// Hands every scheduler registration the canonical first-step offset
        /// while a session holds the world.
        /// </summary>
        /// <remarks>
        /// Skips the original outright rather than adjusting its result: the
        /// original's answer is derived from this process's own bucket-group
        /// cursor, so there is nothing in it worth keeping. Outside a session
        /// the original runs untouched and the game keeps its own staggering.
        /// See <see cref="CanonicalSessionWindow"/> for why a 1/60s
        /// difference here became differing gas and temperature.
        /// </remarks>
        public static bool CanonicalSchedulerFrameTimePrefix(ref float __result)
        {
            if (!CanonicalSessionWindow.IsOpen) return true;
            __result = 0f;
            return false;
        }

        private static void ReverseDissolvingUpdate(DissolvingElementDiseaseEmitter emitter)
            => throw new NotImplementedException("Dissolving update reverse patch is not installed.");

        public static void CanonicalResourceActivationPostfix(UnityEngine.GameObject obj)
        {
            if (_runtime?.Simulation.IsExecutingCanonicalTick != true || obj == null) return;
            // SetActive does not run Unity.Start synchronously. Pickupable is
            // invisible to SpawnResource's merge search until its OnSpawn has
            // installed the object-layer entry. Complete that same initialization
            // before another canonical step can generate more ore in this cell.
            foreach (KMonoBehaviour component in obj.GetComponents<KMonoBehaviour>())
                if (component != null && component.isActiveAndEnabled)
                    Util.SpawnComponent(component);
        }

        public static bool SimEveryTickPrefix(
            ref float dt,
            out NativeSimEveryTickPatchState __state)
        {
            if (TerminalWorldBlocksSimulation())
            {
                __state = null;
                return false;
            }
            SimulationTickStart start = RequireRuntime().Simulation
                .BeginSimEveryTick(ref dt);
            // The transport pump inside Begin can terminate and detach this
            // generation without throwing. Its local-world latch survives that
            // cleanup, so even a subsequently ordinary invocation cannot pass.
            if (TerminalWorldBlocksSimulation())
            {
                if (start is SimulationTickStart.Execute terminalExecute)
                {
                    try
                    {
                        RequireRuntime().Simulation.AbortSimEveryTick(
                            terminalExecute.Lease, _terminalFailure);
                    }
                    catch (Exception cleanupFailure)
                    {
                        LogPatchCleanupFailure("terminal Game.SimEveryTick", cleanupFailure);
                    }
                }
                __state = null;
                return false;
            }
            if (start is SimulationTickStart.PassThrough)
            {
                NativePreGenerationNativeTickCapture capture = RequireRuntime()
                    .PreGenerationTicks.BeginOrdinaryInvocation(dt);
                __state = capture == null
                    ? null
                    : new NativeSimEveryTickPatchState(null, capture);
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
            __state = new NativeSimEveryTickPatchState(execute.Lease, null);
            // Here rather than in the sunlight prefix: the lease has just been
            // taken, so this is the first point in the tick where the canonical
            // coordinates exist, and it is still ahead of everything the tick
            // runs -- UnsafeSim200ms included, which draws through its own
            // callbacks before any sub-step starts.
            //
            // The window buffer is dropped on the same statement pair, so the
            // entries a seal carries are always this tick's and never a
            // previous tick's left in a process-wide array.
            CanonicalRandomWindowObservation.BeginTick();
            SeedCanonicalRandom(NativeFrameSubStep);
            CanonicalComponentLifecycle.Begin();
            NativeSimEveryTickStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            // BeginSimEveryTick has already executed this tick's ordered commands.
            // Keep the lease and postfix, and pump the native zero-time frame
            // that vanilla uses while paused. It drains the last submitted frame
            // and applies queued native messages without advancing simulation.
            // Skipping the pump entirely leaves Grid reading the previous buffer;
            // saving/rejoining would then reveal a hidden pending physical step.
            // Utilities and all canonical sub-step drivers remain stopped.
            if (CanonicalGameplayPause.IsPaused)
            {
                dt = 0f;
                return true;
            }
            // Game.Update's render pump ran before this lease and seed. Its
            // handlers move native heat sources and draw for element drops.
            // Dispatch once here, before this tick's UnsafeSim200ms consumes
            // those inputs, regardless of how many frames the peer rendered.
            DriveCanonicalUtilityInputs(dt);
            CanonicalCarriedTrackerClock.Drive();
            DriveCanonicalCellChanges();
            // Everything after this returns into ONI's own SimEveryTick. That
            // stretch was never timed, so a 150ms frame could not be split into
            // "the mod's work" (measured at 2.4ms) and "the game's work".
            NativeSimEveryTickStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            return true;
        }
    }
}
