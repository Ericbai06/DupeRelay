using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the canonical draw stream.
/// </summary>
/// <remarks>
/// UnityEngine.Random is one process-global generator that ONI draws from in
/// gameplay code and in render, FX and UI code alike, so its state is a
/// function of this process's frame history and two peers rendering at
/// different rates can never hold the same one. The draws decide falling-water
/// particle mass, comet mass and temperature, which element a geothermal vent
/// emits, whether a critter drops polluted dirt, and the radiation written per
/// ray -- all of which end in SimMessages writes to cells. One extra draw on
/// either side shifts every later gameplay draw by one, permanently.
///
/// The repair reseeds from canonical coordinates at the start of each
/// canonical sub-step. These tests execute the extracted seed rather than
/// reading it: a seed that mixed in a frame count would still contain every
/// string a text assertion could look for.
/// </remarks>
internal static class CanonicalRandomStreamRegressionTests
{
    private const string TargetId = "game.sim-subtick";
    private const string PrefixName = "CanonicalRandomSubTickPrefix";
    private const string SeedName = "SeedCanonicalRandom";

    internal static void Verify()
    {
        VerifySeedIsInstalledAtEveryCanonicalSubStep();
        VerifySeedDependsOnNothingButCanonicalCoordinates();
        VerifySeedIsStablePerPointAndDistinctAcrossPoints();
    }

    private static void VerifySeedIsInstalledAtEveryCanonicalSubStep()
    {
        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        Require(bootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString() == "PatchPrefix"
                    && call.ArgumentList.ToString().Contains(TargetId, StringComparison.Ordinal)
                    && call.ArgumentList.ToString().Contains(PrefixName, StringComparison.Ordinal)),
            "the canonical draw stream is not seeded on the sim sub-step boundary");

        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax start = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "SimEveryTickPrefix");
        string body = start.ToString();
        Require(body.Contains(SeedName + "(NativeFrameSubStep)", StringComparison.Ordinal),
            "the tick's own draws are not seeded before the tick runs");
        // The lease is what supplies the coordinates, so seeding before it is
        // taken silently does nothing. It has to come after the Execute
        // decision and before anything the tick calls.
        Require(body.IndexOf("__state = new NativeSimEveryTickPatchState(execute.Lease",
                    StringComparison.Ordinal)
                < body.IndexOf(SeedName + "(NativeFrameSubStep)", StringComparison.Ordinal),
            "the tick is seeded before its lease exists, which seeds nothing");

        // The sunlight prefix stays a pure reuse of the game's calculation.
        MethodDeclarationSyntax sunlight = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText
                == "RefreshCanonicalEnvironmentPrefix");
        Require(!sunlight.ToString().Contains(SeedName, StringComparison.Ordinal),
            "seeding was folded into the sunlight boundary instead of the tick's");
    }

    private static void VerifySeedDependsOnNothingButCanonicalCoordinates()
    {
        string seed = SeedDeclaration().ToString();
        foreach (string forbidden in new[]
                 {
                     "Time.", "DateTime", "Stopwatch", "frameCount", "Environment.",
                     "Guid", "GetHashCode", "GetInstanceID",
                 })
            Require(!seed.Contains(forbidden, StringComparison.Ordinal),
                "the canonical seed reads a per-process quantity: " + forbidden);
        foreach (string required in new[]
                 { "CanonicalGeneration", "lease.Tick", "subStep" })
            Require(seed.Contains(required, StringComparison.Ordinal),
                "the canonical seed omits a coordinate: " + required);
        // No lease means no canonical point to seed from, and seeding anyway
        // would replace the game's own stream during ordinary single-player.
        Require(seed.Contains("if (lease == null) return;", StringComparison.Ordinal),
            "the seed does not stand down outside canonical execution");
    }

    private static void VerifySeedIsStablePerPointAndDistinctAcrossPoints()
    {
        MethodInfo evaluate = CompileSeed();
        int Seed(long generation, long tick, int subStep)
            => (int)evaluate.Invoke(null, [generation, tick, subStep])!;

        Require(Seed(1, 600, 3) == Seed(1, 600, 3),
            "the same canonical point does not produce the same seed");
        var seen = new HashSet<int>();
        foreach (long generation in new long[] { 1, 2 })
            foreach (long tick in new long[] { 0, 1, 30, 600, 6240 })
                foreach (int subStep in new[] { -1, 0, 1, 5, 11 })
                    Require(seen.Add(Seed(generation, tick, subStep)),
                        "two different canonical points share a seed: "
                        + generation + "/" + tick + "/" + subStep);
        // The native frame's own draws must not share a stream with any of the
        // sub-steps that follow it inside the same tick.
        Require(Seed(1, 600, -1) != Seed(1, 600, 0),
            "the native frame and its first sub-step draw from one stream");
    }

    private static MethodInfo CompileSeed()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax seed = SeedDeclaration();
        MethodDeclarationSyntax mix = tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Mix");
        string source = "using System.Collections.Generic;"
            + "public struct Generation { public long Value; }"
            + "public class SimulationTickLease { public Generation CanonicalGeneration;"
            + " public long Tick; }"
            + "public class Simulation { public bool IsExecutingCanonicalTick;"
            + " public SimulationTickLease ActiveCanonicalLease; }"
            + "public class Runtime { public Simulation Simulation = new(); }"
            + "public static class UnityEngine_Random { public static int Last; }"
            + "public static class CanonicalUtilityRandom { public static void Seed(int seed) {} }"
            + "namespace UnityEngine { public static class Random {"
            + " public static void InitState(int seed) { UnityEngine_Random.Last = seed; } } }"
            + "public class Probe { private static Runtime _runtime;"
            + seed + mix
            + "public static int Evaluate(long generation, long tick, int subStep){"
            + "_runtime = new Runtime();"
            + "_runtime.Simulation.ActiveCanonicalLease = new SimulationTickLease{"
            + "CanonicalGeneration = new Generation{Value = generation}, Tick = tick};"
            + "UnityEngine_Random.Last = 0;"
            + SeedName + "(subStep); return UnityEngine_Random.Last;}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalRandom_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "canonical seed extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Evaluate")!;
    }

    private static MethodDeclarationSyntax SeedDeclaration()
        => Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs").DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == SeedName);

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
