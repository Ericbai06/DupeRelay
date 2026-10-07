using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    public sealed class NativeGameAbiManifest
    {
        // Research effects, priority selection and spawn defaults added five
        // targets to the 94 remaining after unbound DLC ingress retired.
        // Ordered skill mastery adds the hundredth player proposal target.
        // Outer planting orders and the two recipe queue intent methods add three.
        // Plant menu cancellation adds one exact player ingress.
        public const int ExpectedProtocolTargetCount = 112;
        // 18 since StateMachine.BaseTransition.Register and
        // FallingWater.SpawnLiquidTopDecor joined it -- the state-entry stamp
        // the canonical timeinstate is measured from, and the fifth camera read
        // found writing into the simulation. Both are non-generic methods on
        // non-generic declaring types, which is the only shape Mono lets us
        // patch; the timeinstate readers those two serve are found by scanning
        // for the callee and so are not targets in their own right.
        //
        // It was 16 when StateMachineUpdater.GetFrameCount and
        // BucketGroup.AddBucket joined. Those two are what the five retired
        // instantiations of SimAndRenderScheduler.Schedule were reaching for,
        // taken from the far side.
        //
        // It is 20 since AnimEvent.Play and FallingWater.SpawnLiquidSplash
        // joined it. Those two are not clock repairs but their inverse: the
        // presentation draws that the clock repairs pulled inside the seeded
        // window, bracketed so they stop moving the cursor the simulation
        // reads from.
        //
        // It was 25 when the three critter search-timer refreshes and the two
        // patchable UnityEngine.Random entry points joined it. The refreshes
        // are where a per-entity deadline was offset by a draw taken outside
        // any seeded window; the Random pair is the per-window draw counter,
        // which is the only thing that can say whether two peers took a
        // different *number* of draws or the same number of different kinds.
        // Falling terrain's Unity Update adds one more direct cell writer.
        // Sim.Start supplies the pre-thread boundary for its missing RNG state.
        // Native preview factory and its exact instantiation boundary add two targets.
        // OxygenBreather owns one exact air-delay timer callsite boundary.
        // Five exact receptacle lifecycle callbacks and two local UI write
        // boundaries plus one deferred presentation refresh preserve native effects without speculative player mutations.
        // Exact saved-uproot and automatic construction mark callsites add two.
        public const int ExpectedInfrastructureTargetCount = 90;
        public const string AssemblyCSharpFullName =
            "Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string AssemblyCSharpSha256 =
            "9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095";
        public const string FirstPassFullName =
            "Assembly-CSharp-firstpass, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string FirstPassSha256 =
            "a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397";
        public const string UnityCoreFullName =
            "UnityEngine.CoreModule, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string UnityCoreSha256 =
            "cdfa1d46931ab9ab6074bef5700b415691a0ce801c0e43c5d3a4865c4c891abd";

        private static readonly Guid AssemblyCSharpMvid =
            new("20cdadc4-12bf-48a5-b773-8fca8b598338");
        private static readonly Guid FirstPassMvid =
            new("d1331fd2-ec41-4db9-aebd-95f197063e59");
        private static readonly Guid UnityCoreMvid =
            new("9a777389-c899-4bc1-849d-78eaee164e3d");

        private readonly ReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity>
            _assemblies;
        private readonly ReadOnlyDictionary<string, NativeAbiTargetFact> _targets;

        public IReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity> Assemblies
            => _assemblies;
        public IReadOnlyDictionary<string, NativeAbiTargetFact> Targets => _targets;
        public string Fingerprint { get; }

        private NativeGameAbiManifest(
            IDictionary<NativeAssemblyRole, NativeAssemblyIdentity> assemblies,
            IDictionary<string, NativeAbiTargetFact> targets)
        {
            _assemblies = new ReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity>(
                new Dictionary<NativeAssemblyRole, NativeAssemblyIdentity>(assemblies));
            _targets = new ReadOnlyDictionary<string, NativeAbiTargetFact>(
                new Dictionary<string, NativeAbiTargetFact>(targets, StringComparer.Ordinal));
            Fingerprint = "native-game-abi-v1:"
                + NativeAbiFingerprint.Compute(
                    "native-game-abi-v1",
                    _assemblies.Values
                        .OrderBy(identity => identity.Role)
                        .Select(identity => identity.CanonicalIdentity())
                        .Concat(_targets.Values
                            .OrderBy(target => target.TargetId, StringComparer.Ordinal)
                            .Select(target => target.CanonicalManifestEntry())));
        }

        public NativeAbiTargetFact GetTarget(string targetId)
        {
            if (!_targets.TryGetValue(targetId, out NativeAbiTargetFact target))
                throw new InvalidOperationException(
                    $"Native ABI target '{targetId}' is not registered.");
            return target;
        }

        internal static NativeGameAbiManifest Create(
            NativeGameAbiManifestSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (source.Methods == null || source.Inventories == null)
                throw new ArgumentException(
                    "Native ABI manifest source is incomplete.", nameof(source));
            var assemblies = CaptureAssemblies(
                source.GameAssembly,
                source.FirstPassAssembly,
                source.UnityCoreAssembly);
            var assemblyRoles = assemblies.Values.ToDictionary(
                identity => identity.FullName,
                identity => identity.Role,
                StringComparer.Ordinal);
            var targets = new Dictionary<string, NativeAbiTargetFact>(
                StringComparer.Ordinal);
            foreach (KeyValuePair<string, MethodInfo> entry in source.Methods)
            {
                if (!source.Inventories.TryGetValue(
                        entry.Key, out NativeAbiTargetInventory inventory))
                    throw new InvalidOperationException(
                        $"Native ABI target '{entry.Key}' has no inventory classification.");
                string fullName = entry.Value.DeclaringType.Assembly.GetName().FullName;
                if (!assemblyRoles.TryGetValue(fullName, out NativeAssemblyRole role))
                    throw new InvalidOperationException(
                        $"Native ABI target '{entry.Key}' belongs to unsupported assembly "
                        + $"'{fullName}'.");
                targets.Add(entry.Key, new NativeAbiTargetFact(
                    entry, inventory, assemblies[role]));
            }
            ValidateInventory(targets);
            return new NativeGameAbiManifest(assemblies, targets);
        }

        private static Dictionary<NativeAssemblyRole, NativeAssemblyIdentity>
            CaptureAssemblies(
                Assembly gameAssembly,
                Assembly firstPassAssembly,
                Assembly unityCoreAssembly)
            => new()
            {
                [NativeAssemblyRole.Game] = NativeAssemblyIdentity.Capture(
                    gameAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.Game,
                        FullName = AssemblyCSharpFullName,
                        ModuleVersionId = AssemblyCSharpMvid,
                        Sha256 = AssemblyCSharpSha256
                    }),
                [NativeAssemblyRole.FirstPass] = NativeAssemblyIdentity.Capture(
                    firstPassAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.FirstPass,
                        FullName = FirstPassFullName,
                        ModuleVersionId = FirstPassMvid,
                        Sha256 = FirstPassSha256
                    }),
                [NativeAssemblyRole.UnityCore] = NativeAssemblyIdentity.Capture(
                    unityCoreAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.UnityCore,
                        FullName = UnityCoreFullName,
                        ModuleVersionId = UnityCoreMvid,
                        Sha256 = UnityCoreSha256
                    })
            };

        private static void ValidateInventory(
            IReadOnlyDictionary<string, NativeAbiTargetFact> targets)
        {
            int protocolCount = targets.Values.Count(
                target => target.Inventory == NativeAbiTargetInventory.ProtocolSurface);
            int infrastructureCount = targets.Values.Count(
                target => target.Inventory == NativeAbiTargetInventory.RuntimeInfrastructure);
            if (protocolCount != ExpectedProtocolTargetCount
                || infrastructureCount != ExpectedInfrastructureTargetCount
                || targets.Count != protocolCount + infrastructureCount)
            {
                throw new InvalidOperationException(
                    $"Native ABI inventory mismatch: protocol={protocolCount}/"
                    + $"{ExpectedProtocolTargetCount}, infrastructure={infrastructureCount}/"
                    + $"{ExpectedInfrastructureTargetCount}, total={targets.Count}.");
            }
            if (!targets.TryGetValue("game.update", out NativeAbiTargetFact update)
                || update.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native Game.Update infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "diggable.periodic-unstable-recheck",
                    out NativeAbiTargetFact unstableDigRecheck)
                || unstableDigRecheck.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                || !unstableDigRecheck.IsPatchable)
                throw new InvalidOperationException(
                    "Native Diggable.PeriodicUnstableFallingRecheck target is unavailable or unpatchable.");
            if (!targets.TryGetValue(
                    "sleepable.on-work-tick",
                    out NativeAbiTargetFact sleepableWakeClock)
                || sleepableWakeClock.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                || !sleepableWakeClock.IsPatchable)
                throw new InvalidOperationException(
                    "Native Sleepable.OnWorkTick target is unavailable or unpatchable.");
            foreach (string fetchTarget in new[]
                     { "fetch.pickup-compare-including-priority", "fetch.pickup-compare-no-priority", "fetch.update-pickups" })
                if (!targets.TryGetValue(fetchTarget, out NativeAbiTargetFact fetchCompare)
                    || fetchCompare.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                    || !fetchCompare.IsPatchable)
                    throw new InvalidOperationException("Native fetch comparer is unavailable or unpatchable: " + fetchTarget);
            if (!targets.TryGetValue("critter-emote.cooldown-delay", out NativeAbiTargetFact emoteDelay)
                || emoteDelay.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                || !emoteDelay.IsPatchable)
                throw new InvalidOperationException(
                    "Native critter emote cooldown callback is unavailable or unpatchable.");
            if (!targets.TryGetValue("cell-change.update", out NativeAbiTargetFact cellChanges)
                || cellChanges.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                || !cellChanges.IsPatchable)
                throw new InvalidOperationException(
                    "Native cell-change callback pump is unavailable or unpatchable.");
            foreach (string thermal in new[] { "thermal.render-update", "thermal.sim-sample", "thermal.add-element-chunk", "sim.new-game-frame", "substance.activate-resource", "dissolving.render-update", "dissolving.make-bubbles" })
                if (!targets.TryGetValue(thermal, out NativeAbiTargetFact sample)
                    || sample.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure
                    || !sample.IsPatchable)
                    throw new InvalidOperationException("Native thermal sampling target is unavailable: " + thermal + ".");
            foreach (string input in new[] { "game.late-update", "circuit.render-input", "logic.render-input",
                         "solid-conduit.render-input", "logic.refresh", "components.spawn-update", "components.spawn-fixed-update",
                "carried-tracker.add-item", "carried-tracker.remove-item", "carried-tracker.start", "carried-tracker.set-controllers", "carried-tracker.destroy", "carried-tracker.late-update",
                "components.cleanup-update", "components.cleanup-fixed-update", "preview.factory", "preview.instantiate", "oxygen.sim-200ms", "speech.random-mouth", "speech.play-voice", "fx.deferred-spawn", "blink.random-delay",
                "trait.flatulence-spawn", "trait.stinky-spawn", "trait.narcolepsy-spawn", "game.load-settings", "storage-tile.current-filter" })
                if (!targets.TryGetValue(input, out NativeAbiTargetFact pump)
                    || pump.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure || !pump.IsPatchable)
                    throw new InvalidOperationException("Native world input target is unavailable: " + input + ".");
            if (!targets.TryGetValue("game.unsafe-sim-200ms", out NativeAbiTargetFact physics)
                || physics.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native Game.UnsafeSim200ms infrastructure target is unavailable.");
            if (!targets.TryGetValue("menu.main-prefab-init", out NativeAbiTargetFact mainMenu)
                || mainMenu.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native MainMenu.OnPrefabInit infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "menu.pause-configure-buttons",
                    out NativeAbiTargetFact pauseMenu)
                || pauseMenu.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native PauseScreen.ConfigureButtonInfos infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "pathing.tick-frame",
                    out NativeAbiTargetFact pathing)
                || pathing.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native AsyncPathProber.Manager.TickFrame infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "brain.render-every-tick",
                    out NativeAbiTargetFact brains)
                || brains.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native BrainScheduler.RenderEveryTick infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "scheduler.frame-time",
                    out NativeAbiTargetFact schedulerFrameTime)
                || schedulerFrameTime.Inventory
                    != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native StateMachineUpdater.GetFrameTime infrastructure target is unavailable.");
            // Named together and checked together because they are one repair
            // and only work as a pair. The frame count alone collapses every
            // load-balanced name onto whichever slot a per-process counter had
            // reached; the slot hash alone leaves the entity-to-bucket choice
            // inside the generic bodies. Losing either would leave the other in
            // place and quietly wrong, which is exactly what a fail-closed
            // check is for.
            foreach (string bucketAxis in new[]
                     {
                         "scheduler.frame-count",
                         "scheduler.bucket-slot"
                     })
            {
                if (!targets.TryGetValue(bucketAxis, out NativeAbiTargetFact axis)
                    || axis.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                    throw new InvalidOperationException(
                        "Native canonical bucket axis infrastructure target is "
                        + "unavailable: " + bucketAxis + ".");
            }
            if (!targets.TryGetValue(
                    "scheduler.game-update",
                    out NativeAbiTargetFact gameScheduler)
                || gameScheduler.Inventory
                    != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native GameScheduler.Update infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "unstable-ground.update",
                    out NativeAbiTargetFact unstableGround)
                || unstableGround.Inventory
                    != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native UnstableGroundManager.Update infrastructure target is unavailable.");
            if (!targets.TryGetValue("sim.start", out NativeAbiTargetFact simStart)
                || simStart.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native Sim.Start infrastructure target is unavailable.");
            if (!targets.TryGetValue("climbable-tree.find-target", out NativeAbiTargetFact treeSelection)
                || treeSelection.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native ClimbableTreeMonitor.FindClimbableTree infrastructure target is unavailable.");
            if (!targets.TryGetValue("comet.randomize-initial-state", out NativeAbiTargetFact cometInitialization)
                || cometInitialization.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native Comet.RandomizeMassAndTemperature infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "gravity.fixed-update",
                    out NativeAbiTargetFact gravity)
                || gravity.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native GravityComponents.FixedUpdate infrastructure target is unavailable.");
            if (!targets.TryGetValue("flop.flop-forward", out NativeAbiTargetFact flop)
                || flop.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native FlopStates.FlopForward infrastructure target is unavailable.");
            // Named on its own because losing it is worse than not having had
            // it. The 23 timeinstate readers are rewritten to measure from a
            // stamp only this target writes; without the stamp every one of
            // them falls back to noticing a state change at its next read, so
            // every authored dwell threshold silently runs a bucket period
            // short. A missing target has to stop the install, not degrade it.
            if (!targets.TryGetValue(
                    "state.transition-register",
                    out NativeAbiTargetFact stateEntry)
                || stateEntry.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native StateMachine.BaseTransition.Register infrastructure target "
                    + "is unavailable.");
            if (!targets.TryGetValue(
                    "water.liquid-top-decor",
                    out NativeAbiTargetFact liquidDecor)
                || liquidDecor.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native FallingWater.SpawnLiquidTopDecor infrastructure target "
                    + "is unavailable.");
            // Named one by one rather than counted, because the three carry one
            // repair between them: the event manager holds the canonical
            // animation clock, and the other two are what stop a controller
            // writing a rendered frame's time back over it. Losing any one of
            // them would leave the other two in place and quietly wrong.
            foreach (string animation in new[]
                     {
                         "anim.event-manager-update",
                         "anim.controller-update",
                         "anim.controller-set-visibility"
                     })
            {
                if (!targets.TryGetValue(animation, out NativeAbiTargetFact anim)
                    || anim.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                    throw new InvalidOperationException(
                        "Native animation clock infrastructure target is unavailable: "
                        + animation + ".");
            }
            // Named one by one rather than counted, because each carries a
            // different critter's timer and losing one is invisible: the other
            // two keep working, the third silently keeps a per-process draw,
            // and the only symptom is that one species' behaviour drifts apart
            // over minutes on a two-machine run.
            foreach (string timer in new[]
                     {
                         "critter.call-adult-refresh",
                         "critter.seed-search-refresh",
                         "critter.tree-search-refresh"
                     })
            {
                if (!targets.TryGetValue(timer, out NativeAbiTargetFact refresh)
                    || refresh.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                    throw new InvalidOperationException(
                        "Native critter search-timer infrastructure target is "
                        + "unavailable: " + timer + ".");
                if (!refresh.IsPatchable)
                    throw new InvalidOperationException(
                        "Native critter search-timer target " + timer
                        + " is unpatchable: " + refresh.UnpatchableReason + ".");
            }
            // Named together and checked for patchability by name, because
            // these two are the whole of what the draw counter can see. Every
            // other UnityEngine.Random entry point the game calls is an
            // internal call with no IL body. A target here that silently became
            // unpatchable would leave a counter that reported zero rather than
            // one that reported less, and zero reads as agreement.
            foreach (string draw in new[]
                     {
                         "random.range-int",
                         "random.inside-unit-circle"
                     })
            {
                if (!targets.TryGetValue(draw, out NativeAbiTargetFact counted)
                    || counted.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                    throw new InvalidOperationException(
                        "Native counted draw infrastructure target is "
                        + "unavailable: " + draw + ".");
                if (!counted.IsPatchable)
                    throw new InvalidOperationException(
                        "Native counted draw target " + draw
                        + " is unpatchable: " + counted.UnpatchableReason + ".");
            }
            // Named together for the same reason, and separately from the three
            // above because they are the opposite repair. The clock seams pull
            // work into the canonical window; these two are the presentation
            // draws that came in with it, and losing either leaves that surface
            // consuming the stream the simulation reads from -- silently, and
            // only when a peer's camera or uptime differs, which is exactly the
            // condition no single-machine run reproduces.
            foreach (string bracketed in new[]
                     {
                         "anim.event-play",
                         "water.liquid-splash"
                     })
            {
                if (!targets.TryGetValue(bracketed, out NativeAbiTargetFact draw)
                    || draw.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                    throw new InvalidOperationException(
                        "Native presentation draw infrastructure target is "
                        + "unavailable: " + bracketed + ".");
            }
        }
    }
}
