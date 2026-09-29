using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the game-time scheduler's pump onto the canonical clock, and pins the
/// real-time one to the render clock it belongs on.
/// </summary>
/// <remarks>
/// GameScheduler.Update is a Unity Update and the only pump for the queue that
/// GameScheduler.OnPrefabInit also hands to
/// StateMachineManager.RegisterScheduler; that manager never pumps, it only
/// schedules. The queue's own clock is already canonical -- GameSchedulerClock
/// returns GameClock.Instance.GetTime() -- so what a rendered frame decides is
/// not whether a callback is due but when this process notices it, and the
/// callback then runs outside the mod's per-sub-step Random.InitState window.
///
/// IdleStates is the measured consequence. Its loop state carries
/// ToggleScheduleCallback("IdleMove", GetIdleTime, GoMove), which schedules on
/// GameScheduler.Instance; GoMove enters the move state, whose enter action
/// MoveToNewCell calls MoveCellQuery.Instance.Reset, and Reset draws
/// maxIterations = Random.Range(5, 25). IsMatch returns `--maxIterations &lt;= 0`,
/// so the draw is literally how many cells the flood fill visits before it
/// calls the last one the destination. MoveCellQuery.Instance is a process-wide
/// static, so every critter's idle wander interleaves in the same stream.
/// Duplicants never reach it -- IdleChore moves to smi.GetIdleCell() instead --
/// which is the asymmetry that was measured at the same canonical tick: 21 of
/// 39 Navigators in different cells, every diverging one a critter.
///
/// UIScheduler is the second Scheduler in the game and must stay where it is:
/// its UISchedulerClock reads Time.unscaledTime so that screen callbacks keep
/// running while the simulation is stopped, and nothing it dispatches writes to
/// the simulation.
/// </remarks>
internal static class CanonicalGameSchedulerRegressionTests
{
    private const string TargetId = "scheduler.game-update";
    private const string PrefixName = "CanonicalGameSchedulerPrefix";
    private const string ReverseName = "ReverseGameSchedulerUpdate";
    private const string DriverName = "DriveCanonicalGameScheduler";

    internal static void Verify()
    {
        VerifyTheTargetIsTheGameTimePumpAndOnlyThatOne();
        VerifyTheRenderClockedPumpIsReplaced();
        VerifyTheDriverRunsFromTheCanonicalSubStep();
        VerifyTheRefusalFollowsTheSessionAlone();
        VerifyTheManifestCountsAndNamesIt();
    }

    private static void VerifyTheTargetIsTheGameTimePumpAndOnlyThatOne()
    {
        SyntaxNode catalog = Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        MethodDeclarationSyntax registrations = catalog.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "RegisterInfrastructureTargets");
        string body = Uncommented(registrations.ToString());
        Require(body.Contains("RegisterInfrastructure(", StringComparison.Ordinal)
                && body.Contains("\"" + TargetId + "\"", StringComparison.Ordinal),
            "the game-time scheduler pump is not a catalog infrastructure target");
        Require(body.Contains(
                    "Signature<GameScheduler>(\"Update\", typeof(void), false)",
                    StringComparison.Ordinal),
            "the scheduler target is not GameScheduler's own private Update");

        // Negatively, and over source with comments stripped: the remarks above
        // name UIScheduler on purpose, and an assertion that matched a doc
        // comment would pass while the code did the opposite.
        Require(!Uncommented(catalog.ToString())
                    .Contains("UIScheduler", StringComparison.Ordinal),
            "the real-time UIScheduler pump was pulled onto the canonical clock");
        Require(!Uncommented(Read("Harmony/NativeHarmonyBootstrap.cs").ToString())
                    .Contains("UIScheduler", StringComparison.Ordinal),
            "the real-time UIScheduler pump is patched by the bootstrap");
    }

    private static void VerifyTheRenderClockedPumpIsReplaced()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        string source = bootstrap.ToString();
        Require(source.Contains("catalog.Get(\"" + TargetId + "\")",
                    StringComparison.Ordinal)
                && source.Contains("nameof(" + PrefixName + ")", StringComparison.Ordinal),
            "the render-clocked scheduler pump is not refused during a session");
        Require(bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString().EndsWith("CreateReversePatcher",
                        StringComparison.Ordinal)
                    && call.ArgumentList.ToString()
                        .Contains(ReverseName, StringComparison.Ordinal)),
            "the canonical scheduler driver has no reverse patch to reach the original");
    }

    private static void VerifyTheDriverRunsFromTheCanonicalSubStep()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax driver = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == DriverName);
        string body = Uncommented(driver.ToString());
        Require(body.Contains(ReverseName + "(scheduler)", StringComparison.Ordinal),
            "the driver does not pump the scheduler through the reverse patch");
        Require(body.Contains("if (scheduler == null) return;", StringComparison.Ordinal),
            "the driver does not stand down without a scheduler instance");
        Require(!body.Contains("Time.", StringComparison.Ordinal),
            "the driver reads a render clock");

        MethodDeclarationSyntax subStep = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalRandomSubTickPrefix");
        string pass = Uncommented(subStep.ToString());
        int guard = pass.IndexOf("IsExecutingCanonicalTick", StringComparison.Ordinal);
        int seed = pass.IndexOf("SeedCanonicalRandom(", StringComparison.Ordinal);
        int pump = pass.IndexOf(DriverName + "()", StringComparison.Ordinal);
        int water = pass.IndexOf("DriveCanonicalFallingWater()", StringComparison.Ordinal);
        int brains = pass.IndexOf("DriveCanonicalBrains()", StringComparison.Ordinal);
        Require(pump > 0, "the scheduler is not pumped from the canonical sub-step");
        Require(guard > 0 && guard < pump,
            "the scheduler is pumped outside canonical execution");
        // After the seed because the whole point is that the draws a dispatched
        // callback makes land inside the canonical stream; before the two
        // LateUpdate systems because Unity runs every Update ahead of every
        // LateUpdate, and that is the order the game itself gives them.
        Require(seed > 0 && seed < pump,
            "the scheduler is pumped before the canonical draw stream is seeded");
        Require(water > pump && brains > pump,
            "the scheduler is no longer pumped ahead of the LateUpdate systems");
    }

    private static void VerifyTheRefusalFollowsTheSessionAlone()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax prefix = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == PrefixName);
        // A world reload term would be a second, unrelated reason for the queue
        // to stop; the scheduler is not a Grid reader and has no reason to be
        // quiesced for one.
        Require(!Uncommented(prefix.ToString())
                    .Contains("NativeWorldReloadWindow", StringComparison.Ordinal),
            "the scheduler refusal took on a reload term nothing needs");

        MethodInfo evaluate = CompilePrefix(prefix);
        Require((bool)evaluate.Invoke(null, [false])!,
            "single-player scheduling no longer reaches the game's own pump");
        Require(!(bool)evaluate.Invoke(null, [true])!,
            "a session still lets a rendered frame dispatch scheduled callbacks");
    }

    private static void VerifyTheManifestCountsAndNamesIt()
    {
        string manifest = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains(
                "ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the scheduler pump");
        Require(manifest.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && manifest.Contains(
                    "Native GameScheduler.Update infrastructure target is unavailable.",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check naming the scheduler pump");
    }

    private static MethodInfo CompilePrefix(MethodDeclarationSyntax prefix)
    {
        string source =
            "public static class CanonicalSessionWindow { public static bool IsOpen; }"
            + "public class Probe {" + prefix
            + "public static bool Evaluate(bool inSession){"
            + "CanonicalSessionWindow.IsOpen = inSession;"
            + "return " + PrefixName + "();}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalGameScheduler_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "scheduler prefix extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    /// <summary>
    /// The same source with every comment replaced by whitespace, for the
    /// assertions that have to be negative.
    /// </summary>
    /// <remarks>
    /// A test here once matched an identifier inside a doc comment that quoted
    /// the very thing it was asserting absent, and passed while the code said
    /// the opposite.
    /// </remarks>
    /// <summary>
    /// Blanks every comment, leaving the rest of the file at its own offsets.
    /// </summary>
    /// <remarks>
    /// One line, so this suite cannot drift away from the others: the stripper
    /// itself lives in <see cref="SourceCommentBlanking"/>, which records why
    /// blanking by span rather than by text is the whole point.
    /// </remarks>
    internal static string Uncommented(string source)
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
