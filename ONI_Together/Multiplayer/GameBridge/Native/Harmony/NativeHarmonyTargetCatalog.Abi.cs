using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        private void RegisterInfrastructureTargets()
        {
            RegisterInfrastructure("building-enabled.spawn", Signature<BuildingEnabledButton>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("primary-element.serialize-data",
                Signature<KSerialization.SerializationTemplate>("SerializeData", typeof(void), false, typeof(object), typeof(System.IO.BinaryWriter)));
            RegisterInfrastructure(NativeCraftedPickupIdentityPatch.CompleteTarget,
                Signature<ComplexFabricator>(nameof(ComplexFabricator.CompleteWorkingOrder), typeof(void), false));
            RegisterInfrastructure(NativeCraftedPickupIdentityPatch.SpawnTarget,
                Signature<ComplexFabricator>("SpawnOrderProduct", typeof(List<UnityEngine.GameObject>), false, typeof(ComplexRecipe)));
            RegisterInfrastructure("carried-tracker.add-item", Signature<MinionBrain>("AddAnimTracker", typeof(void), false, typeof(UnityEngine.GameObject)));
            RegisterInfrastructure("carried-tracker.remove-item", Signature<MinionBrain>("RemoveTracker", typeof(void), false, typeof(UnityEngine.GameObject)));
            RegisterInfrastructure("carried-tracker.start", Signature<KBatchedAnimTracker>("Start", typeof(void), false));
            RegisterInfrastructure("carried-tracker.set-controllers", Signature<KBatchedAnimTracker>("SetAnimControllers", typeof(void), false, typeof(KBatchedAnimController), typeof(KBatchedAnimController)));
            RegisterInfrastructure("carried-tracker.destroy", Signature<KBatchedAnimTracker>("OnDestroy", typeof(void), false));
            RegisterInfrastructure("carried-tracker.late-update", Signature<KBatchedAnimTracker>("LateUpdate", typeof(void), false));

            RegisterInfrastructure("uproot.spawn", Signature<Uprootable>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("constructable.place-diggables", Signature<Constructable>("PlaceDiggables", typeof(void), false));
            RegisterInfrastructure("receptacle.ui-render", Signature<ReceptacleSideScreen>("Render1000ms", typeof(void), false, typeof(float)));
            RegisterInfrastructure("receptacle.ui-validity", Signature<ReceptacleSideScreen>("OnOccupantValidChanged", typeof(void), false, typeof(object)));
            RegisterInfrastructure("receptacle.cleanup", Signature<SingleEntityReceptacle>("OnCleanUp", typeof(void), false));
            RegisterInfrastructure("receptacle.spawn", Signature<SingleEntityReceptacle>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("receptacle.occupant-destroyed", Signature<SingleEntityReceptacle>("OnOccupantDestroyed", typeof(void), false, typeof(object)));
            RegisterInfrastructure("plantable.copy-settings", Signature<PlantablePlot>("OnCopySettings", typeof(void), false, typeof(object)));
            RegisterInfrastructure("plantable.valid-changed", Signature<PlantablePlot>("OnValidChanged", typeof(void), false, typeof(object)));
            RegisterInfrastructure("planter.ui-subspecies-request", Signature<PlanterSideScreen>("LoadTargetSubSpeciesRequest", typeof(void), false));
            RegisterInfrastructure(NativeFetchPickupOrderPatch.IncludingPriorityTarget,
                Signature(typeof(FetchManager).GetNestedType("PickupComparerIncludingPriority",
                    BindingFlags.Public | BindingFlags.NonPublic), "Compare", typeof(int), true,
                    typeof(FetchManager.Pickup), typeof(FetchManager.Pickup)));
            RegisterInfrastructure(NativeFetchPickupOrderPatch.NoPriorityTarget,
                Signature(typeof(FetchManager).GetNestedType("PickupComparerNoPriority",
                    BindingFlags.Public | BindingFlags.NonPublic), "Compare", typeof(int), true,
                    typeof(FetchManager.Pickup), typeof(FetchManager.Pickup)));
            RegisterInfrastructure(NativeFetchPickupOrderPatch.UpdatePickupsTarget,
                Signature<FetchManager>(nameof(FetchManager.UpdatePickups), typeof(void), false,
                    typeof(Navigator), typeof(WorkerBase)));
            RegisterInfrastructure("game.unsafe-sim-200ms", Signature<Game>(
                "UnsafeSim200ms", typeof(void), false, typeof(float)));
            // Diggable starts a WaitForSeconds coroutine when unstable terrain
            // remains above a target. Its later OnSolidChanged callback can
            // clear dig flags and complete a worker outside the canonical tick.
            RegisterInfrastructure("diggable.periodic-unstable-recheck",
                Signature<Diggable>("PeriodicUnstableFallingRecheck",
                    typeof(System.Collections.IEnumerator), false));
            // Sleepable stamps its randomized post-sleep delay and compares it
            // against Time.time. That clock is process-local, so two peers can
            // wake the same duplicant in different canonical sub-steps.
            RegisterInfrastructure("oxygen.sim-200ms",
                Signature<OxygenBreather>(nameof(OxygenBreather.Sim200ms), typeof(void), false, typeof(float)));
            RegisterInfrastructure("sleepable.on-work-tick",
                Signature<Sleepable>("OnWorkTick", typeof(bool), false,
                    typeof(WorkerBase), typeof(float)));
            RegisterInfrastructure("game.update", Signature<Game>(
                "Update", typeof(void), false));
            RegisterInfrastructure("steam.manager-update", Signature<SteamManager>(
                "Update", typeof(void), false));
            // The only caller in either game assembly is
            // SimAndRenderScheduler.Schedule, which hands the result straight
            // to UpdateBucketWithUpdater.Add as the new entry's one-shot
            // first-step discount. Patching the supplier rather than the
            // registration keeps this off the generic Schedule/Add pair and
            // covers registrations made mid-session as well as during load.
            // Reachability is what decides which chores a duplicant can see.
            // The game schedules it once per rendered frame, picks candidates
            // out of a reference-hash dictionary, sorts them with an unstable
            // sort under a comparator that leaves ties, and takes its answers
            // from a worker thread whenever it finishes.
            RegisterInfrastructure(
                "pathing.tick-frame",
                Signature<AsyncPathProber.Manager>(
                    nameof(AsyncPathProber.Manager.TickFrame), typeof(void), false));
            // Brains pick chores, and chores are what move duplicants. The
            // game runs this once per rendered frame from LateUpdate, with a
            // round-robin cursor and a priority flag that flips per call, so
            // two peers at different frame rates update different brains a
            // different number of times per canonical tick.
            RegisterInfrastructure(
                "brain.render-every-tick",
                Signature<BrainScheduler>(nameof(BrainScheduler.RenderEveryTick),
                    typeof(void), false, typeof(float)));
            RegisterInfrastructure(
                "scheduler.frame-time",
                Signature<StateMachineUpdater>("GetFrameTime",
                    typeof(float), false, typeof(UpdateRate), typeof(int)));
            // The size both bucket cursors are taken modulo. Its only two
            // callers in either game assembly are bucket-array sizing --
            // SimAndRenderScheduler.ManifestEntry and
            // GameStateMachine.State.InternalUpdate -- so replacing its answer
            // reaches SimAndRenderScheduler.Entry.nextBucketIdx and
            // StateMachine.UpdateAction.nextBucketIdx at once, neither of which
            // can be patched: one is a generic method and the other sits on a
            // generic declaring type. Non-generic method on a non-generic
            // declaring type, unlike both of them.
            RegisterInfrastructure(
                "scheduler.frame-count",
                Signature<StateMachineUpdater>("GetFrameCount",
                    typeof(int), false, typeof(UpdateRate))
                    .WithParameterNames("update_rate"));
            // Which sub-tick a bucket is dispatched on. The game takes it from
            // nextBucketFrame, a third per-process registration counter, so two
            // peers that registered in a different order put the same updater
            // on a different sub-tick for the rest of the session. BucketGroup
            // is a non-generic nested class, and this is where its one
            // placement decision is made.
            RegisterInfrastructure(
                "scheduler.bucket-slot",
                Signature<StateMachineUpdater.BucketGroup>("AddBucket",
                    typeof(void), false,
                    typeof(StateMachineUpdater.BaseUpdateBucket))
                    .WithParameterNames("bucket"));
            // The one and only pump for GameScheduler's queue, and a Unity
            // Update. Its clock is already canonical -- GameSchedulerClock
            // reads GameClock.Instance.GetTime() -- but the moment a due
            // callback is dispatched is a rendered frame, which is what puts
            // IdleStates.MoveCellQuery.Reset's Random.Range(5, 25) outside the
            // per-sub-step InitState window. UIScheduler is left alone: its
            // UISchedulerClock reads Time.unscaledTime and nothing it dispatches
            // reaches the simulation.
            RegisterInfrastructure(
                "scheduler.game-update",
                Signature<GameScheduler>("Update", typeof(void), false));
            // Landing deposits the falling object's element, mass and heat
            // into native cells. Unity Update must not choose that write's tick.
            RegisterInfrastructure(
                "unstable-ground.update",
                Signature<UnstableGroundManager>("Update", typeof(void), false));
            // Last managed boundary before native Start launches SimThread.
            RegisterInfrastructure(
                "sim.start",
                Signature(typeof(Sim), nameof(Sim.Start), typeof(void), true));
            RegisterInfrastructure(
                "climbable-tree.find-target",
                Signature<ClimbableTreeMonitor.Instance>("FindClimbableTree", typeof(void), false));
            RegisterInfrastructure(
                "comet.randomize-initial-state",
                Signature<Comet>(nameof(Comet.RandomizeMassAndTemperature), typeof(void), false));
            RegisterInfrastructure("slime-comet.initialize-disease",
                Signature<SlimeCometConfig>(nameof(SlimeCometConfig.OnSpawn), typeof(void), false,
                    typeof(UnityEngine.GameObject)));
            RegisterInfrastructure("prefab.observe-deserialized",
                Signature<KPrefabID>("OnDeserializedMethod", typeof(void), false));
            RegisterInfrastructure("clothing.apply-spawn-clothes",
                Signature<ClothingWearer>("<OnSpawn>b__6_0", typeof(void), false, typeof(object)));
            RegisterInfrastructure("idle.move-to-new-cell",
                Signature<IdleStates>("MoveToNewCell", typeof(void), true, typeof(IdleStates.Instance)));
            RegisterInfrastructure("idle.get-idle-time",
                Signature<IdleStates>("GetIdleTime", typeof(float), true, typeof(IdleStates.Instance)));
            RegisterInfrastructure("critter-emote.cooldown-delay",
                Signature(typeof(CritterEmoteMonitor).GetNestedType("<>c",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic),
                    "<InitializeStates>b__4_0", typeof(float), false, typeof(CritterEmoteMonitor.Instance)));
            RegisterInfrastructure("cell-change.update",
                Signature<CellChangeMonitor>(nameof(CellChangeMonitor.RenderEveryTick), typeof(void), false));
            RegisterInfrastructure("speech.random-mouth",
                Signature<SpeechMonitor>("GetRandomSpeechAnim", typeof(string), true, typeof(SpeechMonitor.Instance)));
            RegisterInfrastructure("blink.random-delay",
                Signature<BlinkMonitor>("GetRandomBlinkTime", typeof(float), true, typeof(BlinkMonitor.Instance)));
            RegisterInfrastructure("speech.play-voice",
                Signature<VoiceSoundEvent>(nameof(VoiceSoundEvent.PlayVoice), typeof(FMOD.Studio.EventInstance), true,
                    typeof(string), typeof(KBatchedAnimController), typeof(float), typeof(bool), typeof(bool)));
            RegisterInfrastructure("fx.deferred-spawn",
                Signature(typeof(Game).GetNestedType("<>c",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic),
                    "<.cctor>b__234_2", typeof(void), false, typeof(object)));
            RegisterInfrastructure("components.spawn-update",
                Signature<KComponentSpawn>("Update", typeof(void), false));
            RegisterInfrastructure("components.spawn-fixed-update",
                Signature<KComponentSpawn>("FixedUpdate", typeof(void), false));
            RegisterInfrastructure("components.cleanup-update",
                Signature<KComponentCleanUp>("Update", typeof(void), false));
            RegisterInfrastructure("components.cleanup-fixed-update",
                Signature<KComponentCleanUp>("FixedUpdate", typeof(void), false));
            RegisterInfrastructure("dissolving.render-update",
                Signature<DissolvingElementDiseaseEmitter>("Update", typeof(void), false));
            RegisterInfrastructure("dissolving.make-bubbles",
                Signature<DissolvingElementDiseaseEmitter>("MakeDiseaseAndBubbles", typeof(void), false));
            RegisterInfrastructure("substance.activate-resource",
                Signature<Substance>(nameof(Substance.ActivateSubstanceGameObject), typeof(void), false,
                    typeof(UnityEngine.GameObject), typeof(byte), typeof(int)));
            RegisterInfrastructure("preview.factory",
                Signature(typeof(EntityTemplates), nameof(EntityTemplates.CreateAndRegisterPreview), typeof(UnityEngine.GameObject), true,
                    typeof(string), typeof(KAnimFile), typeof(string), typeof(ObjectLayer), typeof(int), typeof(int)));
            RegisterInfrastructure("preview.instantiate",
                Signature(typeof(Util), nameof(Util.KInstantiate), typeof(UnityEngine.GameObject), true,
                    typeof(UnityEngine.GameObject), typeof(UnityEngine.Vector3), typeof(UnityEngine.Quaternion),
                    typeof(UnityEngine.GameObject), typeof(string), typeof(bool), typeof(int)));
            RegisterInfrastructure("thermal.add-element-chunk",
                Signature(typeof(SimMessages), nameof(SimMessages.AddElementChunk), typeof(void), true,
                    typeof(int), typeof(SimHashes), typeof(float), typeof(float), typeof(float),
                    typeof(float), typeof(float), typeof(int)));
            RegisterInfrastructure("trait.flatulence-spawn",
                Signature<Flatulence>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("trait.stinky-spawn",
                Signature<Stinky>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("trait.narcolepsy-spawn",
                Signature<Narcolepsy>("OnSpawn", typeof(void), false));
            RegisterInfrastructure("game.load-settings",
                Signature(typeof(Game), nameof(Game.LoadSettings), typeof(void), true,
                    typeof(KSerialization.Deserializer)));
            RegisterInfrastructure("storage-tile.current-filter",
                Signature<StorageTile.Instance>("GetTreeFilterableCurrentTag", typeof(Tag), false));
            RegisterInfrastructure("sim.new-game-frame",
                Signature(typeof(SimMessages), nameof(SimMessages.NewGameFrame), typeof(void), true,
                    typeof(float), typeof(System.Collections.Generic.List<Game.SimActiveRegion>)));
            // The game copies eligible entombed pickups into a HashSet and
            // destroys them in hash enumeration order. Each destruction can
            // enqueue a native SetElementChunkData write from
            // SimTemperatureTransfer.OnCmpDisable, so the order has to be
            // keyed by the saved prefab identity during canonical execution.
            RegisterInfrastructure("entombed-items.sim-33ms",
                Signature<EntombedItemManager>(nameof(EntombedItemManager.Sim33ms),
                    typeof(void), false, typeof(float)));
            RegisterInfrastructure("thermal.render-update",
                Signature<CreatureSimTemperatureTransfer>("Update", typeof(void), false));
            RegisterInfrastructure("thermal.sim-sample",
                Signature<CreatureSimTemperatureTransfer>(nameof(CreatureSimTemperatureTransfer.Sim200ms),
                    typeof(void), false, typeof(float)));
            RegisterInfrastructure("game.late-update",
                Signature<Game>("LateUpdate", typeof(void), false));
            RegisterInfrastructure("circuit.render-input",
                Signature<CircuitManager>(nameof(CircuitManager.RenderEveryTick), typeof(void), false, typeof(float)));
            RegisterInfrastructure("logic.render-input",
                Signature<LogicCircuitManager>(nameof(LogicCircuitManager.RenderEveryTick), typeof(void), false, typeof(float)));
            RegisterInfrastructure("solid-conduit.render-input",
                Signature<SolidConduitFlow>(nameof(SolidConduitFlow.RenderEveryTick), typeof(void), false, typeof(float)));
            RegisterInfrastructure("logic.refresh",
                Signature<LogicCircuitManager>("Refresh", typeof(void), false, typeof(float)));
            // Its timing is already canonical -- IComponentManager.FixedUpdate,
            // reached from KComponents.Sim33ms, which is a sim rate. What is
            // not canonical is one operand inside it: liquid fall speed is
            // scaled by (transform.GetInstanceID() % 1000) / 1000f * 0.25f, and
            // Unity hands out that id in this process's object creation order.
            // The loop ends in transform.SetPosition, so the disagreement is
            // written straight into the world.
            RegisterInfrastructure(
                "gravity.fixed-update",
                Signature<GravityComponents>(
                    nameof(GravityComponents.FixedUpdate), typeof(void), false,
                    typeof(float)));
            // A SIM_33ms update action that ends in transform.SetPosition, so
            // its cadence is canonical and its effect is a cell. Its guard is
            // not: KBatchedAnimController.IsVisible returns what
            // Grid.GetVisibleCellRangeInActiveWorld -- Camera.main viewport
            // corners -- last decided, and the other half of the guard reads a
            // currentFrame advanced by Time.deltaTime.
            RegisterInfrastructure(
                "flop.flop-forward",
                Signature<FlopStates>(
                    nameof(FlopStates.FlopForward), typeof(void), true,
                    typeof(FlopStates.Instance), typeof(float)));
            // Global.Update calls this, and its game-anim half adds
            // Time.deltaTime to every playing animation's elapsedTime -- then
            // fires TriggerStop, and so GameHashes.AnimQueueComplete, for
            // whichever reached its last frame. TransitionDriver subscribes to
            // that event for every non-looping navigation transition, and spends
            // it from Navigator.SimEveryTick, which is the sim clock.
            RegisterInfrastructure(
                "anim.event-manager-update",
                Signature<AnimEventManager>(
                    nameof(AnimEventManager.Update), typeof(void), false));
            // The second advance of the same elapsedTime, from
            // KBatchedAnimUpdater.LateUpdate, on a copy the controller keeps for
            // itself -- and which it pushes back into the event manager whenever
            // the two drift 0.01s apart.
            RegisterInfrastructure(
                "anim.controller-update",
                Signature<KBatchedAnimController>(
                    nameof(KBatchedAnimController.UpdateAnim), typeof(void), false,
                    typeof(float))
                    .WithParameterNames("dt"));
            // The one funnel through which every animation event fires, and the
            // exposure the clock repair above created: moving
            // AnimEventManager.Update inside the seeded window put this whole
            // surface on the canonical draw stream. AnimEventManager.PlayEvents
            // is its only caller, and AnimEvent's only subclass in
            // Assembly-CSharp is SoundEvent -- so everything reached from here
            // is audio, and three of its descendants draw:
            // VoiceSoundEvent.PlayVoice, UIAnimationVoiceSoundEvent.PlaySound
            // and PhonoboxSoundEvent.PlaySound. Not SoundEvent.OnPlay:
            // VoiceSoundEvent overrides it without calling base, so a patch
            // there never fires for the PlayVoice path that holds the draw.
            RegisterInfrastructure(
                "anim.event-play",
                Signature<AnimEvent>(
                    nameof(AnimEvent.Play), typeof(void), false,
                    typeof(AnimEventManager.EventPlayerData)));
            // The same shape reached from the falling-water driver instead of
            // the animation one. It draws Random.Range over the splash sprite
            // names, throttled by `GetTime() - lastSpawnTime[cell] >=
            // minSpawnDelay` where GetTime() is `Time.time % 360f` -- so two
            // peers landing the same particle in the same cell on the same
            // canonical tick take a different number of draws. Its three call
            // sites are all inside FallingWater.UpdateParticles, which this mod
            // drives once per canonical sub-step. Its body writes nothing but
            // its own throttle table and a SpriteSheetAnimManager play.
            RegisterInfrastructure(
                "water.liquid-splash",
                Signature<FallingWater>(
                    nameof(FallingWater.SpawnLiquidSplash), typeof(void), false,
                    typeof(float), typeof(int), typeof(bool)));
            // Where an off-screen controller's frozen copy is pushed into the
            // event manager the moment the camera reaches it.
            RegisterInfrastructure(
                "anim.controller-set-visibility",
                Signature<KBatchedAnimController>(
                    nameof(KBatchedAnimController.SetVisiblity), typeof(void), false,
                    typeof(bool))
                    .WithParameterNames("is_visible"));
            // Where a state machine instance records that it entered a state,
            // on the canonical clock. The game's own record is
            // `stateEnterTime = Time.time`, written by
            // StateMachine<,,,>.GenericInstance.PushState -- a private method
            // writing a private field on a generic declaring type, so none of
            // it can be reached. PushState calls this through PushTransitions
            // for every transition of the state it is entering, one statement
            // earlier, and BaseTransition is a non-generic nested class of the
            // non-generic outer StateMachine. GameStateMachine's tag and event
            // transitions call base, so this one body covers .TagTransition and
            // .EventTransition. It does not cover parameter transitions, and it
            // does not cover .Transition either -- that builder registers no
            // transition at all. See CanonicalStateDwell for what the assembly
            // actually says, and for the lazy fallback that covers the rest.
            RegisterInfrastructure(
                "state.transition-register",
                Signature<StateMachine.BaseTransition>(
                    nameof(StateMachine.BaseTransition.Register),
                    typeof(StateMachine.BaseTransition.Context), false,
                    typeof(StateMachine.Instance))
                    .WithParameterNames("smi"));
            // The fifth camera read found writing into the simulation, and the
            // first that moves mass rather than a creature. Its one
            // CameraController.IsVisiblePos decides whether mist was made, and
            // FallingWater.AddParticle turns that boolean into the cell the
            // particle starts from -- so a player's viewport picks which cell
            // receives the mass, temperature and disease. Its callers include
            // CreatureCalorieMonitor.Stomach.PoopInStorage and
            // ElementConverter.ConvertMass.
            RegisterInfrastructure(
                "water.liquid-top-decor",
                Signature<FallingWater>("SpawnLiquidTopDecor",
                    typeof(bool), false,
                    typeof(float), typeof(int), typeof(bool), typeof(Element)));
            // The three critter monitors whose first deadline is a draw taken
            // outside any seeded window. Each Instance constructor calls its
            // own Refresh method -- verified in the decompiled assembly -- and
            // construction happens at KPrefabID.OnPrefabInit through
            // CreateSMIS, not at spawn. Each is a non-generic method on a
            // non-generic nested type of a non-generic monitor, which is what
            // makes them patchable at all: the monitors derive from
            // GameStateMachine<,,,>, whose own members Mono shares one code
            // body for across instantiations.
            RegisterInfrastructure(
                "critter.call-adult-refresh",
                Signature(typeof(CallAdultMonitor.Instance),
                    nameof(CallAdultMonitor.Instance.RefreshCallTime),
                    typeof(void), false));
            RegisterInfrastructure(
                "critter.seed-search-refresh",
                Signature(typeof(SeedPlantingMonitor.Instance),
                    nameof(SeedPlantingMonitor.Instance.RefreshSearchTime),
                    typeof(void), false));
            // Named by string and not nameof: this one is private, so there is
            // no accessible member to name. Resolution is still exact -- the
            // signature carries the declaring type, the return type, the
            // staticness and the empty parameter list.
            RegisterInfrastructure(
                "critter.tree-search-refresh",
                Signature(typeof(ClimbableTreeMonitor.Instance),
                    "RefreshSearchTime", typeof(void), false));
            // The two UnityEngine.Random entry points that have managed IL
            // bodies, and so the only two a draw counter can be hung on.
            // Random.value and Random.Range(float, float) are
            // MethodImplOptions.InternalCall with no body; NativeAbiTargetFact
            // refuses them as "native-or-internal-call" and Harmony has nothing
            // to rewrite. Measured over both game assemblies the game calls
            // exactly four entry points -- Range(int,int) 203 times,
            // Range(float,float) 115, value 56 and insideUnitCircle twice -- so
            // these two see 205 of 376 call sites. See CanonicalDrawCount for
            // what that leaves uncovered.
            RegisterInfrastructure(
                "random.range-int",
                Signature(typeof(UnityEngine.Random),
                    nameof(UnityEngine.Random.Range),
                    typeof(int), true, typeof(int), typeof(int))
                    .WithParameterNames("minInclusive", "maxExclusive"));
            // Game's FX callback is separately pinned and bracketed above.
            // Keep observing this entry point for its other call site and for
            // any future unbracketed consumption during canonical work.
            RegisterInfrastructure(
                "random.inside-unit-circle",
                Signature(typeof(UnityEngine.Random), "get_insideUnitCircle",
                    typeof(UnityEngine.Vector2), true)
                    .AsPropertyGetter());
            RegisterInfrastructure(
                "menu.main-prefab-init",
                Signature<MainMenu>(nameof(MainMenu.OnPrefabInit),
                    typeof(void), false));
            RegisterInfrastructure(
                "menu.pause-configure-buttons",
                Signature<PauseScreen>("ConfigureButtonInfos",
                    typeof(void), false));
        }

        private void ResolveAll()
        {
            foreach (KeyValuePair<string, NativeMethodSignature> entry in _signatures)
                _resolved.Add(entry.Key, ResolveExact(entry.Key, entry.Value));
        }

        private static MethodInfo ResolveExact(
            string targetId,
            NativeMethodSignature signature)
        {
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                | (signature.IsStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo[] matches = signature.DeclaringType
                .GetMethods(flags | BindingFlags.DeclaredOnly)
                .Where(signature.Matches)
                .ToArray();
            if (matches.Length != 1)
                throw new MissingMethodException(
                    $"Native Harmony target '{targetId}' resolved {matches.Length} exact matches; "
                    + $"expected one: {signature}");
            return matches[0];
        }

        private static NativeMethodSignature Signature<TDeclaring>(
            string methodName,
            Type returnType,
            bool isStatic,
            params Type[] parameterTypes)
            => new(new NativeMethodContract
            {
                DeclaringType = typeof(TDeclaring),
                MethodName = methodName,
                ParameterTypes = parameterTypes,
                ReturnType = returnType,
                IsStatic = isStatic
            });

        private static NativeMethodSignature Signature(
            Type declaringType,
            string methodName,
            Type returnType,
            bool isStatic,
            params Type[] parameterTypes)
            => new(new NativeMethodContract
            {
                DeclaringType = declaringType,
                MethodName = methodName,
                ParameterTypes = parameterTypes,
                ReturnType = returnType,
                IsStatic = isStatic
            });

        private void ValidateKInstantiateOverloadSet()
        {
            var expected = new HashSet<MethodInfo>
            {
                Get("util.kinstantiate.prefab"),
                Get("util.kinstantiate.position"),
                Get("util.kinstantiate.rotation"),
                Get("util.kinstantiate.parent")
            };
            MethodInfo[] actual = typeof(Util).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == nameof(Util.KInstantiate)
                    && !method.ContainsGenericParameters
                    && method.ReturnType == typeof(UnityEngine.GameObject))
                .ToArray();
            if (actual.Length != expected.Count
                || actual.Any(method => !expected.Contains(method)))
                throw new MissingMethodException(
                    "Native Util.KInstantiate overload set differs from the exact native seam.");
        }

        internal static void ValidateNativeAssemblyFingerprint()
        {
            string path = typeof(Game).Assembly.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "Native Assembly-CSharp location is unavailable.");
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            string actual = string.Concat(
                sha.ComputeHash(stream).Select(value => value.ToString("x2")));
            if (!string.Equals(actual, AssemblySha256, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Native Assembly-CSharp fingerprint mismatch: {actual}.");
        }
    }
}
