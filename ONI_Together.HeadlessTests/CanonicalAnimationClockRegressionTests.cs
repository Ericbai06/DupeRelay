using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins world animation time to the canonical clock, and pins UI animation time
/// to the render clock it has to stay on.
/// </summary>
/// <remarks>
/// Animation gates movement. TransitionDriver.BeginTransition subscribes to
/// GameHashes.AnimQueueComplete for every non-looping transition;
/// OnAnimComplete sets isComplete, and UpdateTransition -- driven by
/// Navigator.SimEveryTick, on the sim clock -- then writes
/// transform.SetPosition(targetPos) and calls AdvancePath(). In
/// GameNavGrids.CreateWalkerNavigation only the flat (1,0) step is
/// is_looping: true; the hops, drops and diagonals are not, and neither are
/// Drecko's wall and ceiling transitions. So a critter's sideways step is
/// sim-clocked and its step up waits on a wall clock.
///
/// Two render-clocked things advance that animation, and which one owns a
/// creature depends on whether it is on this player's screen:
/// AnimEventManager.Update from Global.Update, for everything playing, and
/// KBatchedAnimController.UpdateAnim from KBatchedAnimUpdater.LateUpdate, for
/// the visible ones -- which also pushes its own copy of elapsedTime back into
/// the event manager whenever the two drift 0.01s apart.
///
/// The repair keeps one clock: the event manager's game half advances by one
/// sub-step per canonical sub-step and by nothing on a rendered frame, and every
/// controller with an entry there reads that value instead of counting frames.
/// </remarks>
internal static class CanonicalAnimationClockRegressionTests
{
    private const string EventTargetId = "anim.event-manager-update";
    private const string ControllerTargetId = "anim.controller-update";
    private const string VisibilityTargetId = "anim.controller-set-visibility";

    internal static void Verify()
    {
        VerifyTheThreeSeamsAreCatalogTargets();
        VerifyTheClockSubstitutionIsExactAndFailsClosed();
        VerifyTheSimulationHalfIsCanonicalAndThePresentationHalfIsNot();
        VerifyTheControllerStopsKeepingItsOwnCount();
        VerifyTheEventPassRunsFromTheCanonicalSubStep();
        VerifyTheManifestCountsAndNamesThem();
    }

    private static void VerifyTheThreeSeamsAreCatalogTargets()
    {
        string body = Uncommented(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "RegisterInfrastructureTargets")
            .ToString());
        Require(body.Contains("\"" + EventTargetId + "\"", StringComparison.Ordinal)
                && body.Contains(
                    "nameof(AnimEventManager.Update), typeof(void), false",
                    StringComparison.Ordinal),
            "the animation event pass is not a catalog infrastructure target");
        Require(body.Contains("\"" + ControllerTargetId + "\"", StringComparison.Ordinal)
                && body.Contains(
                    "nameof(KBatchedAnimController.UpdateAnim), typeof(void), false,",
                    StringComparison.Ordinal),
            "the controller's own advance is not a catalog infrastructure target");
        Require(body.Contains("\"" + VisibilityTargetId + "\"", StringComparison.Ordinal)
                && body.Contains(
                    "nameof(KBatchedAnimController.SetVisiblity), typeof(void), false,",
                    StringComparison.Ordinal),
            "the visibility push is not a catalog infrastructure target");
        // Harmony binds a prefix's arguments by name, so both prefixed targets
        // pin the game's own parameter names: a rename then fails at target
        // resolution rather than silently unbinding the argument.
        Require(body.Contains(".WithParameterNames(\"dt\")", StringComparison.Ordinal)
                && body.Contains(".WithParameterNames(\"is_visible\")",
                    StringComparison.Ordinal),
            "the prefixed animation targets no longer pin their parameter names");
    }

    private static void VerifyTheClockSubstitutionIsExactAndFailsClosed()
    {
        SyntaxNode patch = Read("Harmony/NativeAnimationClockPatch.cs");
        string source = Uncommented(patch.ToString());
        Require(source.Contains("ExpectedDeltaTimeCallCount = 1", StringComparison.Ordinal)
                && source.Contains("ExpectedUnscaledDeltaTimeCallCount = 1",
                    StringComparison.Ordinal),
            "the substitution no longer requires exactly one read of each clock");
        Require(source.Contains("PatchProcessor.GetOriginalInstructions",
                    StringComparison.Ordinal),
            "the callsite counts are not read out of the target's own IL");

        MethodDeclarationSyntax transpiler = patch.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Transpiler");
        string rewrite = Uncommented(transpiler.ToString());
        Require(rewrite.Contains("instruction.Calls(delta)", StringComparison.Ordinal)
                && rewrite.Contains("instruction.Calls(unscaled)", StringComparison.Ordinal),
            "the rewritten instructions are chosen by position rather than by callee");
        // The game half and the UI half take different substitutes on purpose;
        // one function for both would move UI animation onto the sim clock.
        Require(rewrite.Contains(
                    "nameof(CanonicalAnimationClock.SimulationDeltaTime)",
                    StringComparison.Ordinal)
                && rewrite.Contains(
                    "nameof(CanonicalAnimationClock.PresentationDeltaTime)",
                    StringComparison.Ordinal),
            "the two halves no longer take separate clocks");
        Require(rewrite.Contains("throw new InvalidOperationException",
                    StringComparison.Ordinal),
            "a transpiler that rewrote the wrong number of reads no longer throws");
    }

    private static void VerifyTheSimulationHalfIsCanonicalAndThePresentationHalfIsNot()
    {
        SyntaxNode clock = Read("Simulation/CanonicalAnimationClock.cs");
        string source = Uncommented(clock.ToString());
        Require(source.Contains("SimSubStepSeconds = 1f / 60f", StringComparison.Ordinal),
            "the canonical animation step is not the sim sub-step quantum");

        MethodInfo evaluate = CompileClocks(clock);
        // Outside a session both halves are the game's own clocks, so single
        // player is untouched.
        Require(Approximately((float)evaluate.Invoke(null, ["sim", false, false])!, 0.5f),
            "single-player game animation no longer reads the render clock");
        Require(Approximately((float)evaluate.Invoke(null, ["ui", false, false])!, 0.25f),
            "single-player UI animation no longer reads the unscaled render clock");
        // Inside one, a rendered frame advances no game animation at all -- the
        // game's own `dt <= 0f` guard turns that into an immediate return -- and
        // the canonical pass advances exactly one sub-step.
        Require(Approximately((float)evaluate.Invoke(null, ["sim", true, false])!, 0f),
            "a rendered frame still advances game animation during a session");
        Require(Approximately(
                (float)evaluate.Invoke(null, ["sim", true, true])!, 1f / 60f),
            "the canonical pass does not advance game animation by one sub-step");
        // The UI half is the exact mirror: real time on every rendered frame,
        // nothing on the canonical pass. That is what keeps a joiner's loading
        // screen animating while no sub-step is running at all.
        Require(Approximately((float)evaluate.Invoke(null, ["ui", true, false])!, 0.25f),
            "UI animation stopped following real time during a session");
        Require(Approximately((float)evaluate.Invoke(null, ["ui", true, true])!, 0f),
            "the canonical pass takes an extra real frame of UI animation");
    }

    private static void VerifyTheControllerStopsKeepingItsOwnCount()
    {
        SyntaxNode clock = Read("Simulation/CanonicalAnimationClock.cs");
        MethodDeclarationSyntax pull = clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "TryPull");
        string body = Uncommented(pull.ToString());
        Require(body.Contains("CanonicalSessionWindow.IsOpen", StringComparison.Ordinal),
            "the controller pull no longer follows the session window");
        // VisibilityType.Always is exactly the set StartAnimEventSequence marks
        // as the event manager's unscaled half, so the two exclusions describe
        // the same controllers and cannot drift apart.
        Require(body.Contains("KAnimControllerBase.VisibilityType.Always",
                    StringComparison.Ordinal),
            "UI controllers are no longer excluded from the canonical clock");
        // A controller with no event-manager entry -- StartAnimEventSequence
        // skips layered ones -- has no canonical time to read, and must keep the
        // game's own advance rather than be frozen by a dt it can never make up.
        Require(body.Contains("eventManagerHandle.IsValid()", StringComparison.Ordinal)
                && body.Contains("events == null", StringComparison.Ordinal),
            "a controller with no event-manager entry is no longer left alone");
        Require(body.Contains("controller.SetElapsedTime(", StringComparison.Ordinal)
                && body.Contains("events.GetElapsedTime(", StringComparison.Ordinal),
            "the controller does not copy the event manager's time in");

        string slave = Uncommented(clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "SlaveToEventManager")
            .ToString());
        Require(slave.Contains("if (TryPull(controller)) dt = 0f;",
                    StringComparison.Ordinal),
            "the controller's own render-clocked advance is not zeroed");

        string visibility = Uncommented(clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "SyncBeforeVisibilityChange")
            .ToString());
        Require(visibility.Contains("if (becomingVisible) TryPull(controller);",
                    StringComparison.Ordinal),
            "a controller coming back on screen can still rewind the clock");

        string bootstrap = Uncommented(Read("Harmony/NativeHarmonyBootstrap.cs").ToString());
        foreach (string wiring in new[]
                 {
                     "catalog.Get(\"" + ControllerTargetId + "\")",
                     "nameof(CanonicalAnimControllerPrefix)",
                     "catalog.Get(\"" + VisibilityTargetId + "\")",
                     "nameof(CanonicalAnimVisibilityPrefix)"
                 })
            Require(bootstrap.Contains(wiring, StringComparison.Ordinal),
                "the animation clock is not installed: " + wiring);
    }

    private static void VerifyTheEventPassRunsFromTheCanonicalSubStep()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        string pass = Uncommented(tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalRandomSubTickPrefix")
            .ToString());
        int guard = pass.IndexOf("IsExecutingCanonicalTick", StringComparison.Ordinal);
        int drive = pass.IndexOf("CanonicalAnimationClock.DriveSubStep()",
            StringComparison.Ordinal);
        Require(drive > 0, "animation events are not driven from the canonical sub-step");
        Require(guard > 0 && guard < drive,
            "animation events are driven outside canonical execution");
        // Ahead of the LateUpdate systems, because Global.Update is where the
        // game itself runs this pass and Unity runs every Update first.
        Require(pass.IndexOf("DriveCanonicalFallingWater()", StringComparison.Ordinal) > drive
                && pass.IndexOf("DriveCanonicalBrains()", StringComparison.Ordinal) > drive,
            "animation events are no longer driven ahead of the LateUpdate systems");

        string driver = Uncommented(Read("Simulation/CanonicalAnimationClock.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "DriveSubStep")
            .ToString());
        Require(driver.Contains("if (events == null) return;", StringComparison.Ordinal),
            "the driver does not stand down without an event manager");
        // A finally, because the pass ends in TriggerStop, which raises
        // AnimQueueComplete into state machines; one that throws must not leave
        // every later rendered frame advancing animation by a sub-step.
        Require(driver.Contains("finally { _driving = false; }", StringComparison.Ordinal),
            "a throwing animation pass can leave the canonical flag latched");
    }

    private static void VerifyTheManifestCountsAndNamesThem()
    {
        string manifest = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains(
                "ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the animation seams");
        foreach (string targetId in
                 new[] { EventTargetId, ControllerTargetId, VisibilityTargetId })
            Require(manifest.Contains("\"" + targetId + "\"", StringComparison.Ordinal),
                "the manifest does not require " + targetId + " by name");
        Require(manifest.Contains(
                "Native animation clock infrastructure target is unavailable: ",
                StringComparison.Ordinal),
            "the manifest has no fail-closed check for the animation seams");
    }

    private static bool Approximately(float actual, float expected)
        => Math.Abs(actual - expected) < 1e-6f;

    /// <summary>
    /// Both clock functions, lifted out of production source and run against a
    /// stand-in UnityEngine.Time.
    /// </summary>
    private static MethodInfo CompileClocks(SyntaxNode clock)
    {
        MethodDeclarationSyntax simulation = clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "SimulationDeltaTime");
        MethodDeclarationSyntax presentation = clock.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PresentationDeltaTime");
        string source =
            "public static class CanonicalSessionWindow { public static bool IsOpen; }"
            + "public static class Time { public static float deltaTime = 0.5f;"
            + "public static float unscaledDeltaTime = 0.25f; }"
            + "public class Probe { private const float SimSubStepSeconds = 1f / 60f;"
            + "private static bool _driving;"
            + simulation + presentation
            + "public static float Evaluate(string half, bool inSession, bool driving){"
            + "CanonicalSessionWindow.IsOpen = inSession; _driving = driving;"
            + "return half == \"sim\" ? SimulationDeltaTime() : PresentationDeltaTime();}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalAnimClock_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "animation clock extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
