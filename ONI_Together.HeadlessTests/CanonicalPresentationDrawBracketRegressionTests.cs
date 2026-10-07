using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the bracket that keeps presentation draws out of the canonical stream,
/// and the per-window observation that would show one getting back in.
/// </summary>
/// <remarks>
/// The mod reseeds UnityEngine.Random once per canonical sub-step, so the draws
/// a sub-step makes are a pure function of canonical coordinates -- provided the
/// same draws happen on both peers, in the same order. Two repairs broke that
/// condition as a side effect of fixing something else. The animation clock
/// moved AnimEventManager.Update inside the seeded window, and that whole
/// surface is audio: AnimEvent's only subclass in Assembly-CSharp is SoundEvent,
/// three of whose descendants draw, and every one of those draws is conditional
/// on a camera position or a Time.time deadline. The falling-water repair drove
/// UpdateParticles from the sub-step, and that reaches
/// FallingWater.SpawnLiquidSplash, whose splash-sprite draw is throttled by
/// `Time.time % 360f`.
///
/// A draw that one peer takes and the other does not shifts every later
/// gameplay draw in that sub-step by one. This suite exists to keep the bracket
/// on the funnel rather than on an override that never fires, to keep its gate
/// off the session window, and to keep the observation that localises a
/// surviving shift out of the desync verdict.
/// </remarks>
internal static class CanonicalPresentationDrawBracketRegressionTests
{
    private const string AnimEventTargetId = "anim.event-play";
    private const string LiquidSplashTargetId = "water.liquid-splash";

    internal static void Verify()
    {
        VerifyPlayIsTheFunnelAndOnPlayIsNot();
        VerifyTheBracketedSurfaceIsEntirelyAudio();
        VerifyTheSplashDrawIsWallClockGatedInsideTheParticlePass();
        VerifyBothSeamsAreCatalogTargetsOfAPatchableShape();
        // The gate before the round trip, so a bracket that swapped its gate
        // for the session window is reported as that rather than as a failed
        // extraction: the probe compiles the gate in and would fail first with
        // an unresolved name.
        VerifyTheGateIsTheSubStepFlagAndNotTheSessionWindow();
        VerifyTheBracketRestoresTheStreamExactly();
        VerifyTheInstallPairsEveryPrefixWithAFinalizer();
        VerifyTheObservationIsPerWindowAndNotPerTick();
        VerifyTheObservationIsReportOnly();
        VerifyTheSealDumpStaysUnderTheControlResponseCap();
        VerifyTheManifestCountsAndNamesBothSeams();
    }

    /// <summary>
    /// The reason the target is AnimEvent.Play and not SoundEvent.OnPlay.
    /// </summary>
    /// <remarks>
    /// VoiceSoundEvent overrides OnPlay and calls PlayVoice directly without
    /// calling base, and PlayVoice holds the `Random.Range(0, 100)` behind the
    /// `name:NN` probability suffix. A patch on SoundEvent.OnPlay would
    /// therefore never fire for the one path in this hierarchy that draws most
    /// often. Play is above the virtual dispatch and cannot be stepped around.
    /// </remarks>
    private static void VerifyPlayIsTheFunnelAndOnPlayIsNot()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        TypeDefinition animEvent = Type(game, "AnimEvent");
        MethodDefinition play = Method(animEvent, "Play");
        RequirePatchableShape(play);
        Require(play.Parameters.Count == 1
                && play.Parameters[0].ParameterType.FullName
                    == "AnimEventManager/EventPlayerData",
            "AnimEvent.Play no longer takes one EventPlayerData");
        Require(play.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "OnPlay"),
            "AnimEvent.Play no longer dispatches to OnPlay, so bracketing it "
            + "no longer covers the sound events");

        MethodDefinition voiceOnPlay = Method(
            Type(game, "VoiceSoundEvent"), "OnPlay");
        Require(!voiceOnPlay.Body.Instructions.Any(instruction =>
                instruction.OpCode == Mono.Cecil.Cil.OpCodes.Call
                && instruction.Operand is MethodReference callee
                && callee.Name == "OnPlay"),
            "VoiceSoundEvent.OnPlay now calls base, so SoundEvent.OnPlay would "
            + "be a valid seam and this indirection could go");
        Require(voiceOnPlay.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "PlayVoice"),
            "VoiceSoundEvent.OnPlay no longer reaches PlayVoice");
        Require(DrawCount(Method(Type(game, "VoiceSoundEvent"), "PlayVoice")) == 1,
            "VoiceSoundEvent.PlayVoice no longer holds exactly one draw");

        // Its own gates, named because they are why the draw is conditional
        // rather than merely present: one is this process's uptime and the
        // other is this player's viewport.
        Require(Method(Type(game, "VoiceSoundEvent"), "PlayVoice")
                .Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference callee
                    && callee.DeclaringType.FullName == "UnityEngine.Time"
                    && callee.Name == "get_time"),
            "VoiceSoundEvent.PlayVoice no longer gates on wall-clock time");
        Require(Method(Type(game, "SoundEvent"), "ShouldPlaySound", 5)
                .Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference callee
                    && callee.DeclaringType.FullName == "CameraController"),
            "SoundEvent.ShouldPlaySound no longer asks the local camera");
    }

    /// <summary>
    /// Everything the bracket covers is audio, and nothing it covers is a
    /// simulation write.
    /// </summary>
    /// <remarks>
    /// This is the assertion that makes the bracket safe. A bracketed method
    /// still draws and still gets a value; what it loses is the advance of the
    /// cursor, so two bracketed draws in one sub-step would return the same
    /// number. That is fine for a sound and catastrophic for a chore roll, so
    /// the covered set has to stay presentation. It does so because AnimEvent
    /// has exactly one subclass in the game assembly and it is SoundEvent.
    ///
    /// The other half is that AnimEventManager reaches three virtuals, not one.
    /// Play covers OnPlay; OnUpdate and Stop are dispatched separately from the
    /// same loop and are deliberately not bracketed, which is only correct
    /// while no override of either draws.
    /// </remarks>
    private static void VerifyTheBracketedSurfaceIsEntirelyAudio()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        TypeDefinition[] all = game.MainModule.Types.SelectMany(AllTypes).ToArray();
        string[] direct = all
            .Where(type => type.BaseType?.FullName == "AnimEvent")
            .Select(type => type.FullName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Require(direct.Length == 1 && direct[0] == "SoundEvent",
            "AnimEvent gained a subclass outside the sound hierarchy, so the "
            + "bracket may now cover something that writes to the simulation: "
            + string.Join(", ", direct));

        // The three that draw, named. If one of them stops drawing the bracket
        // is merely unnecessary there; if a fourth appears, this says so.
        TypeDefinition[] hierarchy = AnimEventHierarchy(all);
        string[] drawing = hierarchy
            .SelectMany(type => type.Methods
                .Where(method => DrawCount(method) > 0)
                .Select(method => type.FullName + "::" + method.Name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Require(drawing.SequenceEqual(new[]
            {
                "PhonoboxSoundEvent::PlaySound",
                "UIAnimationVoiceSoundEvent::PlaySound",
                "VoiceSoundEvent::PlayVoice"
            }),
            "the drawing set inside the AnimEvent hierarchy changed: "
            + string.Join(", ", drawing));

        // Every one of them is reached through OnPlay, which is what Play
        // covers. An override of Stop or OnUpdate that drew would be dispatched
        // from AnimEventManager's own loop and would miss the bracket entirely.
        foreach (TypeDefinition type in hierarchy)
        foreach (string virtualName in new[] { "Stop", "OnUpdate" })
        {
            MethodDefinition? overriding = type.Methods.SingleOrDefault(
                method => method.Name == virtualName && method.HasBody);
            if (overriding == null) continue;
            Require(DrawCount(overriding) == 0,
                type.FullName + "::" + virtualName + " now draws, and "
                + "AnimEventManager dispatches it outside AnimEvent.Play");
        }

        // TriggerStop must stay outside the bracket: it is raised from
        // AnimEventManager.Update after the event loop, and it is what fires
        // GameHashes.AnimQueueComplete into state machines. Those are
        // simulation and must keep consuming the canonical stream.
        MethodDefinition update = Method(Type(game, "AnimEventManager"), "Update", 0);
        Require(update.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "TriggerStop"),
            "AnimEventManager.Update no longer raises TriggerStop, so the "
            + "reasoning about what the bracket must not cover is stale");
        Require(!update.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "Play"
                && callee.DeclaringType.FullName == "AnimEvent"),
            "AnimEventManager.Update now calls AnimEvent.Play directly rather "
            + "than through PlayEvents");
        Require(Method(Type(game, "AnimEventManager"), "PlayEvents")
                .Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference callee
                    && callee.Name == "Play"),
            "AnimEventManager.PlayEvents is no longer the caller of "
            + "AnimEvent.Play");
    }

    /// <summary>
    /// The splash draw is one draw, behind a wall clock, inside the pass this
    /// mod drives.
    /// </summary>
    private static void VerifyTheSplashDrawIsWallClockGatedInsideTheParticlePass()
    {
        using AssemblyDefinition game = ReadGameAssembly();
        TypeDefinition water = Type(game, "FallingWater");
        MethodDefinition splash = Method(water, "SpawnLiquidSplash");
        RequirePatchableShape(splash);
        Require(DrawCount(splash) == 1,
            "FallingWater.SpawnLiquidSplash no longer holds exactly one draw: "
            + DrawCount(splash));
        // Its throttle. GetTime() is `Time.time % 360f`, so two peers reaching
        // the same particle on the same canonical tick answer it differently.
        Require(splash.Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.Name == "GetTime"
                && callee.DeclaringType.FullName == "FallingWater"),
            "SpawnLiquidSplash no longer reads the throttle clock, so its draw "
            + "may no longer be peer-dependent");
        Require(Method(water, "GetTime").Body.Instructions.Any(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "UnityEngine.Time"),
            "FallingWater.GetTime no longer reads a render clock");

        // Every call site is inside the pass the canonical driver runs. If one
        // appeared elsewhere the bracket would silently stop covering it.
        string[] callers = water.Methods
            .Where(method => method.HasBody
                && method.Body.Instructions.Any(instruction =>
                    instruction.Operand is MethodReference callee
                    && callee.Name == "SpawnLiquidSplash"))
            .Select(method => method.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Require(callers.SequenceEqual(new[] { "UpdateParticles" }),
            "SpawnLiquidSplash is now reached from outside UpdateParticles: "
            + string.Join(", ", callers));
    }

    /// <summary>
    /// Both seams are catalog targets, and both are shapes Mono can patch.
    /// </summary>
    /// <remarks>
    /// A generic method and a method on a generic declaring type are the same
    /// hazard: Mono shares one native body across reference-type
    /// instantiations, so patching one fires the prefix for all of them with
    /// mismatched arguments. That threw out of Game.OnSpawn once and left the
    /// host in HostLoading forever.
    /// </remarks>
    private static void VerifyBothSeamsAreCatalogTargetsOfAPatchableShape()
    {
        string catalog = Uncommented(
            Native("Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        foreach (string fragment in new[]
                 {
                     "\"" + AnimEventTargetId + "\"",
                     "Signature<AnimEvent>(",
                     "nameof(AnimEvent.Play)",
                     "typeof(AnimEventManager.EventPlayerData)",
                     "\"" + LiquidSplashTargetId + "\"",
                     "nameof(FallingWater.SpawnLiquidSplash)"
                 })
            Require(catalog.Contains(fragment, StringComparison.Ordinal),
                "the presentation draw catalog entry lost " + fragment);
        // RegisterInfrastructure and not Register: an ingress target is a
        // player command that has to be proposed and validated against a
        // descriptor, and a sound is not one.
        foreach (string targetId in new[] { AnimEventTargetId, LiquidSplashTargetId })
            Require(!catalog.Contains("Register(\"" + targetId + "\"",
                        StringComparison.Ordinal)
                    && !catalog.Contains("RegisterNative(\"" + targetId + "\"",
                        StringComparison.Ordinal),
                targetId + " is registered as a Harmony ingress rather than as "
                + "runtime infrastructure");
    }

    /// <summary>
    /// The bracket, lifted out of production source and executed: it borrows
    /// the stream and gives back exactly what it took.
    /// </summary>
    /// <remarks>
    /// Executed rather than asserted about, because the whole property is what
    /// the code does with the state and not what it says. A bracket that saved
    /// the state and then restored a default would still contain every string a
    /// text assertion could look for.
    /// </remarks>
    private static void VerifyTheBracketRestoresTheStreamExactly()
    {
        MethodInfo probe = CompileBracket();
        // Inside a canonical sub-step: the original's draws are undone.
        int[] driving = (int[])probe.Invoke(null, [true, 5])!;
        Require(driving[0] == 100 && driving[1] == 100,
            "the bracket does not hand the stream back where it found it: "
            + "before=" + driving[0] + " after=" + driving[1]);
        // The original still saw a real stream while it ran, so the sound is
        // still varied; only the cursor is rewound.
        Require(driving[2] == 105,
            "the bracketed original no longer draws at all, so the bracket is "
            + "suppressing the sound rather than rewinding the cursor: "
            + driving[2]);
        // Outside one, the game's own stream is untouched -- neither borrowed
        // nor rewound. Bracketing there would rewind the render-frame stream
        // once per animation event.
        int[] idle = (int[])probe.Invoke(null, [false, 5])!;
        Require(idle[0] == 100 && idle[1] == 105,
            "the bracket now rewinds the game's own stream outside a canonical "
            + "sub-step: before=" + idle[0] + " after=" + idle[1]);
        // Nesting: the inner restore must not overwrite the outer's saved
        // state. Depths beyond the bound decline rather than restore an entry
        // they never made, because an unbalanced restore rewinds further than
        // the bracket ever advanced.
        int[] nested = (int[])probe.Invoke(null, [true, -1])!;
        Require(nested[0] == 100 && nested[1] == 100,
            "a nested bracket loses the outer saved state: before=" + nested[0]
            + " after=" + nested[1]);
    }

    /// <summary>
    /// The gate is the sub-step driving flag, and never the session window.
    /// </summary>
    /// <remarks>
    /// The session window is recomputed from live session status every
    /// SteamManager.Update, so it is true from the moment a session is under way
    /// -- through the whole of a joiner's world load, when the game is
    /// animating a loading screen from its own stream and no canonical sub-step
    /// exists. A gate that answered yes there has already stalled this
    /// project's host permanently once.
    ///
    /// Read over comment-stripped source: the remarks in both production files
    /// name CanonicalSessionWindow repeatedly to explain why it is refused, and
    /// a test in this suite's neighbourhood once matched a doc comment and
    /// passed while the code said the opposite.
    /// </remarks>
    private static void VerifyTheGateIsTheSubStepFlagAndNotTheSessionWindow()
    {
        string bracket = Uncommented(
            Native("Simulation/CanonicalPresentationDrawBracket.cs"));
        Require(bracket.Contains("CanonicalSubStepWindow.IsDriving",
                    StringComparison.Ordinal),
            "the bracket is no longer gated on the canonical sub-step flag");
        Require(!bracket.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the bracket is gated on the session window, which is true "
            + "throughout world loading");
        Require(!bracket.Contains("Time.", StringComparison.Ordinal),
            "the bracket reads a render clock");

        string window = Uncommented(Native("Simulation/CanonicalSubStepWindow.cs"));
        Require(!window.Contains("CanonicalSessionWindow", StringComparison.Ordinal)
                && !window.Contains("Time.", StringComparison.Ordinal),
            "the sub-step flag is derived from the session window or a clock "
            + "rather than from actually driving a sub-step");

        // Opened and closed around the driver block, with a finally: a driver
        // that throws must not leave every later rendered frame believing it is
        // inside a canonical sub-step.
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax subStep = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "CanonicalRandomSubTickPrefix");
        string body = Uncommented(subStep.ToString());
        int guard = body.IndexOf("IsExecutingCanonicalTick", StringComparison.Ordinal);
        int open = body.IndexOf("CanonicalSubStepWindow.Open()", StringComparison.Ordinal);
        Require(guard >= 0 && open > guard,
            "the sub-step flag is opened outside canonical execution");
        Require(body.Contains("finally", StringComparison.Ordinal)
                && body.Contains("CanonicalSubStepWindow.Close()",
                    StringComparison.Ordinal),
            "a throwing driver can leave the sub-step flag latched");
        // Every driver inside the flag, because two of them reach a bracketed
        // method and a third could tomorrow.
        foreach (string driver in new[]
                 {
                     "CanonicalAnimationClock.DriveSubStep()",
                     "DriveCanonicalGameScheduler()",
                     "DriveCanonicalFallingWater()",
                     "CanonicalPathProbeScheduler.RunSubStep()",
                     "DriveCanonicalBrains()"
                 })
        {
            int at = body.IndexOf(driver, StringComparison.Ordinal);
            Require(at > open,
                driver + " runs outside the canonical sub-step flag");
        }
    }

    private static void VerifyTheInstallPairsEveryPrefixWithAFinalizer()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        string source = Uncommented(bootstrap.ToString());
        Require(source.Contains("PatchCanonicalPresentationDraws(harmony, catalog);",
                    StringComparison.Ordinal),
            "the presentation draw bracket is never installed");

        MethodDeclarationSyntax install = bootstrap.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "PatchCanonicalPresentationDraws");
        string body = Uncommented(install.ToString());
        foreach ((string targetId, string prefix, string finalizer) in new[]
                 {
                     (AnimEventTargetId, "CanonicalAnimEventDrawPrefix",
                         "CanonicalAnimEventDrawFinalizer"),
                     (LiquidSplashTargetId, "CanonicalLiquidSplashDrawPrefix",
                         "CanonicalLiquidSplashDrawFinalizer")
                 })
        {
            Require(body.Contains("catalog.Get(\"" + targetId + "\")",
                        StringComparison.Ordinal),
                "the bracket install no longer names " + targetId);
            Require(body.Contains("prefix: Method(nameof(" + prefix + "))",
                        StringComparison.Ordinal),
                "the bracket install lost the prefix for " + targetId);
            // A finalizer and not a postfix: VoiceSoundEvent.PlayVoice
            // dereferences a WorkerBase it never null-checks and parses the
            // `name:NN` suffix with float.Parse. A postfix would skip the
            // restore on either and leave the sub-step's stream advanced.
            Require(body.Contains("finalizer: Method(nameof(" + finalizer + "))",
                        StringComparison.Ordinal),
                "the bracket install uses a postfix for " + targetId
                + ", so a throwing draw leaks the stream");
            Require(!body.Contains("postfix", StringComparison.Ordinal),
                "the bracket install grew a postfix, which does not run on a "
                + "throw");
        }
        Require(!body.Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the bracket install grew a session gate, which would install or "
            + "skip the bracket on an edge the game crosses mid-world");
    }

    /// <summary>
    /// One entry per seeded window, not one per tick, and every draw inside a
    /// tick belongs to exactly one of them.
    /// </summary>
    private static void VerifyTheObservationIsPerWindowAndNotPerTick()
    {
        string source = Uncommented(
            Native("Simulation/CanonicalRandomWindowObservation.cs"));
        Require(source.Contains("MaxWindowsPerTick = 13", StringComparison.Ordinal),
            "the observation no longer covers the tick's thirteen seeded "
            + "windows -- one native frame plus at most twelve sub-steps");
        Require(source.Contains("UnityEngine.Random.state", StringComparison.Ordinal),
            "the observation no longer records the draw state");
        Require(!source.Contains("Time.", StringComparison.Ordinal)
                && !source.Contains("DateTime", StringComparison.Ordinal),
            "the observation records a per-process clock");

        MethodInfo ids = CompileContributorIds();
        var seen = (string[])ids.Invoke(null, null)!;
        Require(seen.Length == 13,
            "the observation no longer builds one contributor per window: "
            + seen.Length);
        Require(seen.Distinct(StringComparer.Ordinal).Count() == seen.Length,
            "two windows share a contributor id");
        // Zero-padded, so the collector's ordinal sort is also window order and
        // a diff reads top to bottom.
        Require(seen.SequenceEqual(seen.OrderBy(id => id, StringComparer.Ordinal)),
            "window ids no longer sort into window order: "
            + string.Join(", ", seen));

        // The three call sites, and their order relative to the reseed. The
        // close has to come first or it would record the *next* window's seed
        // rather than this window's result.
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        string subStep = Uncommented(tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "CanonicalRandomSubTickPrefix")
            .ToString());
        int close = subStep.IndexOf(
            "CanonicalRandomWindowObservation.CloseWindow()", StringComparison.Ordinal);
        int seed = subStep.IndexOf("SeedCanonicalRandom(", StringComparison.Ordinal);
        Require(close > 0 && seed > close,
            "the seeded window is closed after it has already been reseeded, "
            + "so every entry records a seed rather than a result");

        string start = Uncommented(tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "SimEveryTickPrefix")
            .ToString());
        Require(start.Contains("CanonicalRandomWindowObservation.BeginTick()",
                    StringComparison.Ordinal),
            "the window buffer is never dropped, so a seal can carry a "
            + "previous tick's windows");

        string bootstrap = Uncommented(Read("Harmony/NativeHarmonyBootstrap.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "SimEveryTickPostfix")
            .ToString());
        int final = bootstrap.IndexOf(
            "CloseFinalCanonicalRandomWindow()", StringComparison.Ordinal);
        int complete = bootstrap.IndexOf(
            "CompleteSimEveryTick(lease)", StringComparison.Ordinal);
        Require(final > 0 && complete > final,
            "the tick's last window is closed after the tick has already been "
            + "sealed, so it is never observed");

        // Process-wide statics holding session-scoped facts is this
        // repository's recurring defect, and every canonical neighbour gives
        // them back on the world-spawn boundary.
        string lifecycle = Uncommented(
            Native("NativeWorldLifecycleAdapter.cs"));
        foreach (string reset in new[]
                 {
                     "CanonicalRandomWindowObservation.Reset()",
                     "CanonicalPresentationDrawBracket.Reset()"
                 })
            Require(lifecycle.Contains(reset, StringComparison.Ordinal),
                "a canonical static is not reset on world spawn: " + reset);
    }

    /// <summary>
    /// Report-only. It goes in the seal's observation channel, never in the
    /// combined digest.
    /// </summary>
    /// <remarks>
    /// A client whose combined digest does not match the authority's fails the
    /// tick with ClientFailureCode.StateHashMismatch and the session ends.
    /// Presentation draws inside the seeded window that this repository has
    /// found and cannot patch -- Game's FX spawner is a compiler-generated
    /// lambda with no seam -- would make every camera pan a terminated session.
    /// </remarks>
    private static void VerifyTheObservationIsReportOnly()
    {
        SyntaxNode port = Read("Simulation/NativeCanonicalSimulationStatePort.cs");
        PropertyDeclarationSyntax observations = port.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .Single(property =>
                property.Identifier.ValueText == "ObservationContributors");
        Require(Uncommented(observations.ToString())
                .Contains("CanonicalRandomWindowObservation.Contributors",
                    StringComparison.Ordinal),
            "the per-window draw states are not in the observation channel");

        PropertyDeclarationSyntax split = port.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .Single(property => property.Identifier.ValueText == "SplitContributors");
        Require(!Uncommented(split.ToString())
                .Contains("CanonicalRandomWindowObservation",
                    StringComparison.Ordinal),
            "the per-window draw states entered the combined digest, where a "
            + "single unbracketed presentation draw terminates the session");

        // And the channel itself still is what its name says.
        string collector = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Simulation/StateHashCollector.cs")));
        Require(collector.Contains("seal.AttachObservations(observed)",
                    StringComparison.Ordinal),
            "observations are no longer attached separately from the entries");
        // Structural, because the property is an ordering rather than a
        // string: the combined digest is sealed from `entries` alone, and the
        // observers are read afterwards and attached to the finished seal.
        int combined = collector.IndexOf(
            "StableDigest.Sha256(canonical.ToArray())", StringComparison.Ordinal);
        int observed = collector.IndexOf(
            "var observed = new List<StateHashEntry>", StringComparison.Ordinal);
        Require(combined > 0 && observed > combined,
            "observations are now read before the combined digest is sealed, "
            + "which is the one edit that would put them in the verdict");
    }

    /// <summary>
    /// The seal dump still fits inside the control CLI's 1 MiB response.
    /// </summary>
    /// <remarks>
    /// This is the constraint that decided the id length and the observation
    /// digest width, so it is pinned rather than left to be rediscovered on a
    /// live capture -- where it fails as a refused response with no seals at
    /// all, on the one run that took two machines and ten minutes to produce.
    ///
    /// The 548-byte figure is measured, not modelled: it is the mean compact
    /// JSON length of the 474 seals in a captured host/client pair, with eight
    /// contributors at 16 hex characters and one observation. Everything added
    /// since is counted from the declared constants.
    /// </remarks>
    private static void VerifyTheSealDumpStaysUnderTheControlResponseCap()
    {
        const int MeasuredSealBytes = 548;
        const int RingCapacity = 1024;
        const int ResponseCapBytes = 1024 * 1024;

        string queries = Uncommented(DebugTool("DebugMenu.AgentQueries.cs"));
        Require(queries.Contains("const int ObservationDigestPrefix = 8",
                    StringComparison.Ordinal),
            "the observation digest width is no longer pinned at 8 hex "
            + "characters, which is what the response budget was computed from");
        Require(queries.Contains(
                    "entry.Digest.ToHex().Substring(0, ObservationDigestPrefix)",
                    StringComparison.Ordinal),
            "observations are no longer rendered at the narrower width");

        string collectorSource = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Simulation/StateHashCollector.cs"));
        Require(collectorSource.Contains("RecentSealCapacity = " + RingCapacity,
                    StringComparison.Ordinal),
            "the seal ring capacity moved, so the response budget below is "
            + "computed from the wrong number of seals");

        // `"rng/NN":"01234567",` -- id, two quotes, colon, quoted digest, comma.
        MethodInfo ids = CompileContributorIds();
        var windows = (string[])ids.Invoke(null, null)!;
        int addedPerSeal = windows.Sum(id => id.Length + 2 + 1 + 8 + 2 + 1);
        // Plus the draw-count vector, on the same rendering. It is one entry
        // and not thirteen because thirteen would not fit: the windows already
        // spend 260 of the 356 bytes per seal this channel has, and thirteen
        // more at this id length would cost 247. The count is still per-window
        // -- the payload is the whole vector -- and only its rendering is one
        // digest. Taken from the production id rather than restated, so a
        // rename that lengthened it is priced here.
        string countId = CountVectorContributorId();
        addedPerSeal += countId.Length + 2 + 1 + 8 + 2 + 1;
        // The single pre-existing observation shrinks from 16 hex to 8.
        int projected = (MeasuredSealBytes - 8 + addedPerSeal) * RingCapacity;
        Require(projected < ResponseCapBytes,
            "the state_hash_seals response would exceed the control CLI's 1 MiB "
            + "cap at a full ring: " + projected + " bytes. The evidence "
            + "pipeline refuses the whole response, so this fails here rather "
            + "than on a two-machine run.");
        // And with room to spare, because the next contributor added anywhere
        // pays the same 1024x multiplier.
        Require(projected < ResponseCapBytes - 128 * 1024,
            "the state_hash_seals response is within 128 KiB of the cap: "
            + projected + " bytes, leaving no room for another contributor");
    }

    private static void VerifyTheManifestCountsAndNamesBothSeams()
    {
        string manifest = File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains("ExpectedInfrastructureTargetCount = 90",
                    StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count both bracketed "
            + "draws");
        foreach (string targetId in new[] { AnimEventTargetId, LiquidSplashTargetId })
            Require(manifest.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                "the manifest does not require " + targetId + " by name");
        Require(manifest.Contains(
                    "Native presentation draw infrastructure target is ",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check for the bracketed draws");
    }

    /// <summary>
    /// The bracket's own TryEnter/Exit, run against a stand-in
    /// UnityEngine.Random whose state is one counter.
    /// </summary>
    /// <remarks>
    /// The stand-in makes "the stream was handed back" a comparison of two
    /// integers rather than of two opaque structs, and it makes "the original
    /// still drew" visible at the same time -- which is the property that
    /// distinguishes a bracket from simply refusing the draw.
    /// </remarks>
    private static MethodInfo CompileBracket()
    {
        SyntaxNode bracket = Read(
            "Simulation/CanonicalPresentationDrawBracket.cs");
        string depth = bracket.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "MaxDepth"))
            .ToString();
        string saved = bracket.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "Saved"))
            .ToString();
        string counter = bracket.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "_depth"))
            .ToString();
        string enter = Member(bracket, "TryEnter") + Member(bracket, "TryEnterForCanonicalTick");
        string exit = Member(bracket, "Exit");
        string source =
            "using UnityEngine;"
            + "namespace UnityEngine { public static class Random {"
            + " public struct State { public int Value; }"
            + " public static int Cursor = 100;"
            + " public static State state {"
            + "  get { return new State { Value = Cursor }; }"
            + "  set { Cursor = value.Value; } }"
            + " public static int Draw() { return Cursor++; } } }"
            + "public static class CanonicalSubStepWindow { public static bool IsDriving; }"
            + "public static class Probe {"
            + depth + saved + counter
            + Public(enter) + Public(exit)
            // depth -1 asks for a nested pair around one original; any other
            // value is a single bracket. Returns the cursor before, the cursor
            // after, and what the original drew.
            + " public static int[] Sample(bool driving, int nesting){"
            + "  UnityEngine.Random.Cursor = 100; _depth = 0;"
            + "  CanonicalSubStepWindow.IsDriving = driving;"
            + "  int before = UnityEngine.Random.Cursor;"
            + "  bool outer = TryEnter();"
            + "  bool inner = nesting == -1 && TryEnter();"
            + "  UnityEngine.Random.Draw(); UnityEngine.Random.Draw();"
            + "  UnityEngine.Random.Draw(); UnityEngine.Random.Draw();"
            + "  UnityEngine.Random.Draw();"
            + "  int during = UnityEngine.Random.Cursor;"
            + "  if (nesting == -1) Exit(inner);"
            + "  Exit(outer);"
            + "  return new[]{ before, UnityEngine.Random.Cursor, during }; } }";
        return Emit(source, "Sample");
    }

    /// <summary>
    /// The draw-count contributor's id, read out of the production source.
    /// </summary>
    /// <remarks>
    /// A syntax read rather than a constant here, for the same reason the
    /// window ids are compiled rather than restated: the response budget is
    /// computed from the id length, so a rename has to move the projection.
    /// </remarks>
    private static string CountVectorContributorId()
    {
        SyntaxNode observation = Read(
            "Simulation/CanonicalRandomWindowObservation.cs");
        ClassDeclarationSyntax counts = observation.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(declaration =>
                declaration.Identifier.ValueText == "CountVectorContributor");
        PropertyDeclarationSyntax id = counts.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .Single(property => property.Identifier.ValueText == "ContributorId");
        LiteralExpressionSyntax literal = id.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .Single();
        return (string)literal.Token.Value!;
    }

    /// <summary>
    /// The observation's own id construction, run for every slot.
    /// </summary>
    private static MethodInfo CompileContributorIds()
    {
        SyntaxNode observation = Read(
            "Simulation/CanonicalRandomWindowObservation.cs");
        string max = observation.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables
                .Any(variable => variable.Identifier.ValueText == "MaxWindowsPerTick"))
            .ToString();
        // Taken from the production constructor rather than restated, so an id
        // scheme that changed here would change the projected response size
        // this suite budgets against.
        ConstructorDeclarationSyntax constructor = observation.DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText
                == "WindowContributor");
        string assignment = constructor.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Single(node => node.Left.ToString() == "ContributorId")
            .Right.ToString();
        string source =
            "using System.Globalization;"
            + "public static class Probe {"
            + Public(max)
            + " public static string[] Ids(){"
            + "  var ids = new string[MaxWindowsPerTick];"
            + "  for (int slot = 0; slot < MaxWindowsPerTick; slot++)"
            + "   ids[slot] = " + assignment + ";"
            + "  return ids; } }";
        return Emit(source, "Ids");
    }

    private static string Member(SyntaxNode node, string name)
        => node.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name)
            .ToString();

    private static string Public(string member)
        => member.Replace("private const", "public const", StringComparison.Ordinal)
            .Replace("private static", "public static", StringComparison.Ordinal)
            .Replace("internal const", "public const", StringComparison.Ordinal)
            .Replace("internal static", "public static", StringComparison.Ordinal);

    private static MethodInfo Emit(string source, string entryPoint)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create(
            "CanonicalPresentationDraw_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "presentation draw extraction failed: "
            + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod(entryPoint)!;
    }

    /// <summary>
    /// How many UnityEngine.Random draws a method's IL makes.
    /// </summary>
    private static int DrawCount(MethodDefinition method)
        => !method.HasBody
            ? 0
            : method.Body.Instructions.Count(instruction =>
                instruction.Operand is MethodReference callee
                && callee.DeclaringType.FullName == "UnityEngine.Random");

    /// <summary>
    /// AnimEvent and everything under it, closed over base-type names.
    /// </summary>
    /// <remarks>
    /// By name rather than through Cecil's resolver: every type in this
    /// hierarchy lives in Assembly-CSharp, and asking the resolver to walk
    /// four thousand types' base chains would drag in the Unity assemblies for
    /// no answer this needs.
    /// </remarks>
    private static TypeDefinition[] AnimEventHierarchy(TypeDefinition[] all)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { "AnimEvent" };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (TypeDefinition type in all)
            {
                string? baseName = type.BaseType?.FullName;
                if (baseName != null
                    && names.Contains(baseName)
                    && names.Add(type.FullName))
                    grew = true;
            }
        }
        return all.Where(type => names.Contains(type.FullName)).ToArray();
    }

    /// <summary>
    /// Refuses the two shapes Mono shares one native code body across.
    /// </summary>
    private static void RequirePatchableShape(MethodDefinition method)
    {
        Require(method.HasBody, method.FullName + " has no IL to patch");
        Require(!method.HasGenericParameters,
            method.FullName + " is a generic method, which Mono shares one "
            + "code body for across instantiations");
        for (TypeDefinition? declaring = method.DeclaringType;
             declaring != null;
             declaring = declaring.DeclaringType)
            Require(!declaring.HasGenericParameters,
                method.FullName + " is declared on generic " + declaring.FullName);
    }

    private static AssemblyDefinition ReadGameAssembly()
    {
        string path = Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll");
        Require(File.Exists(path),
            "the installed game assembly is not at " + path
            + "; point ONI_GAME_LIBS at the game's Managed folder");
        return AssemblyDefinition.ReadAssembly(path);
    }

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type)
        => new[] { type }.Concat(type.NestedTypes.SelectMany(AllTypes));

    private static TypeDefinition Type(AssemblyDefinition assembly, string name)
        => assembly.MainModule.GetType(name)
            ?? throw new InvalidOperationException(
                name + " is gone from " + assembly.Name.Name);

    private static MethodDefinition Method(TypeDefinition type, string name)
        => type.Methods.SingleOrDefault(method => method.Name == name)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name);

    private static MethodDefinition Method(
        TypeDefinition type, string name, int parameterCount)
        => type.Methods.SingleOrDefault(method =>
                method.Name == name && method.Parameters.Count == parameterCount)
            ?? throw new InvalidOperationException(
                type.FullName + " no longer declares exactly one " + name
                + " taking " + parameterCount + " argument(s)");

    private static string Native(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative));

    private static string DebugTool(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools", relative));

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(Native(relative)).GetRoot();

    /// <summary>
    /// The same source with every comment blanked.
    /// </summary>
    /// <remarks>
    /// One entry point for both the native files and the agent-control queries
    /// now that the shared stripper always parses with <c>DEBUG</c> defined.
    /// The separate <c>UncommentedDebug</c> this file used to carry existed
    /// only for that symbol -- Roslyn treats an inactive branch as disabled
    /// text, so without it every declaration in a <c>#if DEBUG</c> file simply
    /// is not there and every assertion about one passes vacuously.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
