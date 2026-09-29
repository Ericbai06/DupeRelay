using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the two render-clocked systems that write to the simulation onto the
/// canonical clock: falling water, and the brain scheduler.
/// </summary>
/// <remarks>
/// World.LateUpdate drives FallingWater.UpdateParticles(Time.deltaTime), and
/// FallingWater.AddToSim writes SimMessages.AddRemoveSubstance -- mass,
/// temperature and disease -- into whatever cell a particle has reached. Two
/// peers rendering at different rates move the same particle by different
/// amounts per canonical tick. It was the largest surviving cell-state input
/// after the clock and scheduler repairs: across eight consecutive paired
/// canonical seals the live particle counts were 0,2,3,1,2,1 on the host
/// against 3,4,1,0,0,0 on the joiner, while duplicant positions matched
/// exactly at every one of those seals.
/// </remarks>
internal static class CanonicalFallingWaterRegressionTests
{
    private const string TargetId = "falling-water.update-particles";
    private const string PrefixName = "CanonicalFallingWaterPrefix";
    private const string ReverseName = "ReverseUpdateFallingWaterParticles";
    private const string DriverName = "DriveCanonicalFallingWater";

    internal static void Verify()
    {
        VerifyTheRenderClockedCallIsReplaced();
        VerifyTheDriverStepsOneSubStepThroughTheReversePatch();
        VerifyTheRefusalFollowsTheSessionAndTheReloadWindow();
        VerifyBrainsMovedOntoTheSameClock();
    }

    /// <summary>
    /// The brain scheduler is the other render-clocked writer, and it moves on
    /// the same terms.
    /// </summary>
    /// <remarks>
    /// BrainScheduler is an IRenderEveryTick updater; each pass advances a
    /// round-robin cursor, drains a priority queue, flips a per-call flag that
    /// decides which supplies the next brain, and calls Brain.UpdateBrain --
    /// where a chore is chosen. Chores move duplicants, whose positions were
    /// measured to agree over short windows and diverge over long ones.
    ///
    /// Unlike falling water it takes no reload-quiesce term: brains are not a
    /// Grid reader, so a reload does not have to silence them, and adding a
    /// term nothing needs would be a second reason for them to stop.
    /// </remarks>
    private static void VerifyBrainsMovedOntoTheSameClock()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        string source = bootstrap.ToString();
        Require(source.Contains("catalog.Get(\"brain.render-every-tick\")", StringComparison.Ordinal)
                && source.Contains("nameof(CanonicalBrainSchedulerPrefix)", StringComparison.Ordinal),
            "the render-clocked brain pass is not refused during a session");
        Require(bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString().EndsWith("CreateReversePatcher",
                        StringComparison.Ordinal)
                    && call.ArgumentList.ToString()
                        .Contains("ReverseRenderBrainScheduler", StringComparison.Ordinal)),
            "the canonical brain driver has no reverse patch");

        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax driver = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "DriveCanonicalBrains");
        Require(driver.ToString().Contains(
                    "ReverseRenderBrainScheduler(brains, SimSubStepSeconds)",
                    StringComparison.Ordinal),
            "brains are not stepped one sub-step through the reverse patch");
        Require(driver.ToString().Contains("if (brains == null) return;", StringComparison.Ordinal),
            "the brain driver does not stand down without a scheduler");
        MethodDeclarationSyntax subStep = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalRandomSubTickPrefix");
        Require(subStep.ToString().Contains("DriveCanonicalBrains()", StringComparison.Ordinal),
            "brains are not driven from the canonical sub-step");

        MethodDeclarationSyntax prefix = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalBrainSchedulerPrefix");
        Require(prefix.ToString().Contains("!CanonicalSessionWindow.IsOpen", StringComparison.Ordinal)
                && !prefix.ToString().Contains("NativeWorldReloadWindow", StringComparison.Ordinal),
            "the brain refusal does not follow the session, and only the session");
    }

    private static void VerifyTheRenderClockedCallIsReplaced()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        string source = bootstrap.ToString();
        Require(source.Contains("PatchPrefix(harmony, fallingWater,", StringComparison.Ordinal)
                && source.Contains("nameof(" + PrefixName + ")", StringComparison.Ordinal),
            "falling water is not refused through its own prefix");
        Require(bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString().EndsWith("CreateReversePatcher",
                        StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(ReverseName, StringComparison.Ordinal)),
            "the canonical driver has no reverse patch to reach the original through");

        // Ambience and the hover card are presentation and must keep running
        // during a session; only falling water moves onto the canonical clock.
        foreach (string presentation in new[]
                 { "ambience.late-update", "interface-tool.late-update" })
        {
            int at = source.IndexOf(presentation, StringComparison.Ordinal);
            Require(at > 0, "a quiesced presentation target disappeared: " + presentation);
            Require(source.IndexOf("WorldReloadQuiesceLateUpdatePrefix", at,
                    StringComparison.Ordinal) > 0,
                presentation + " no longer uses the shared reload-quiesce prefix");
        }
        Require(!source.Contains(TargetId + "\"),\n                nameof(WorldReloadQuiesce",
                    StringComparison.Ordinal),
            "falling water still uses the shared reload-quiesce prefix");
    }

    private static void VerifyTheDriverStepsOneSubStepThroughTheReversePatch()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        string source = tick.ToString();
        // 1/60s is StateMachineUpdater's own sub-step quantum -- every sim
        // bucket group is built as CreateBucketGroup(n, 1f/60f, ...). Stepping
        // a whole 0.2s native frame at once would change the Euler integration
        // the game was tuned for.
        Require(source.Contains("SimSubStepSeconds = 1f / 60f", StringComparison.Ordinal),
            "the canonical step is not the sim sub-step quantum");

        MethodDeclarationSyntax driver = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == DriverName);
        string body = driver.ToString();
        Require(body.Contains(ReverseName + "(water, SimSubStepSeconds)",
                    StringComparison.Ordinal),
            "the driver does not step one sub-step through the reverse patch");
        Require(body.Contains("if (water == null) return;", StringComparison.Ordinal),
            "the driver does not stand down without a falling-water instance");
        Require(!body.Contains("Time.", StringComparison.Ordinal),
            "the driver reads a render clock");

        MethodDeclarationSyntax subStep = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "CanonicalRandomSubTickPrefix");
        Require(subStep.ToString().Contains(DriverName + "()", StringComparison.Ordinal),
            "falling water is not driven from the canonical sub-step");
        Require(subStep.ToString().IndexOf("IsExecutingCanonicalTick", StringComparison.Ordinal)
                < subStep.ToString().IndexOf(DriverName + "()", StringComparison.Ordinal),
            "falling water is driven outside canonical execution");
    }

    private static void VerifyTheRefusalFollowsTheSessionAndTheReloadWindow()
    {
        MethodInfo evaluate = CompilePrefix();
        Require((bool)evaluate.Invoke(null, [false, false])!,
            "single-player falling water no longer reaches the game's own update");
        Require(!(bool)evaluate.Invoke(null, [true, false])!,
            "a session still lets the render clock advance falling water");
        Require(!(bool)evaluate.Invoke(null, [false, true])!,
            "a world reload no longer quiesces falling water");
        Require(!(bool)evaluate.Invoke(null, [true, true])!,
            "a reload during a session no longer quiesces falling water");
    }

    private static MethodInfo CompilePrefix()
    {
        MethodDeclarationSyntax prefix = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == PrefixName);
        string source =
            "public static class CanonicalSessionWindow { public static bool IsOpen; }"
            + "public static class NativeWorldReloadWindow { public static bool IsOpen; }"
            + "public class Probe {" + prefix
            + "public static bool Evaluate(bool inSession, bool reloading){"
            + "CanonicalSessionWindow.IsOpen = inSession;"
            + "NativeWorldReloadWindow.IsOpen = reloading;"
            + "return " + PrefixName + "();}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalFallingWater_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "falling-water prefix extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
