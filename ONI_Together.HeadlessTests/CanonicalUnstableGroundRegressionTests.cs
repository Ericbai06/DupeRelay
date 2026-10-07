using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class CanonicalUnstableGroundRegressionTests
{
    internal static void Verify()
    {
        SyntaxNode tick = Read("Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        MethodDeclarationSyntax Method(string name) => tick.DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);
        string Code(SyntaxNode node) => SourceCommentBlanking.Uncommented(node.ToString());

        string catalog = Code(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs"));
        Require(catalog.Contains("\"unstable-ground.update\"", StringComparison.Ordinal)
            && catalog.Contains("Signature<UnstableGroundManager>(\"Update\", typeof(void), false)",
                StringComparison.Ordinal), "landing is not bound to the private non-generic Update");
        string bootstrap = Code(Read("Harmony/NativeHarmonyBootstrap.cs"));
        Require(bootstrap.Contains("catalog.Get(\"unstable-ground.update\")", StringComparison.Ordinal)
            && bootstrap.Contains("nameof(CanonicalUnstableGroundPrefix)", StringComparison.Ordinal)
            && bootstrap.Contains("Method(nameof(ReverseUnstableGroundUpdate))", StringComparison.Ordinal),
            "landing must suppress render calls and install the original-body reverse patch");

        string subStep = Code(Method("CanonicalRandomSubTickPrefix"));
        int guard = subStep.IndexOf("IsExecutingCanonicalTick", StringComparison.Ordinal);
        int seed = subStep.IndexOf("SeedCanonicalRandom(", StringComparison.Ordinal);
        int scheduler = subStep.IndexOf("DriveCanonicalGameScheduler()", StringComparison.Ordinal);
        int landing = subStep.IndexOf("DriveCanonicalUnstableGround()", StringComparison.Ordinal);
        int water = subStep.IndexOf("DriveCanonicalFallingWater()", StringComparison.Ordinal);
        Require(guard >= 0 && seed > guard && scheduler > seed && landing > scheduler && water > landing,
            "landing must run inside canonical execution, after seeding and before LateUpdate drivers");
        Require(Method("CanonicalRandomSubTickPrefix").DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Count(call =>
                call.Expression.ToString() == "DriveCanonicalUnstableGround") == 1,
            "a sub-step must not deposit falling terrain twice");

        string manifest = Code(Read("Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains("ExpectedInfrastructureTargetCount = 90", StringComparison.Ordinal)
            && manifest.Contains("\"unstable-ground.update\"", StringComparison.Ordinal)
            && manifest.Contains("Native UnstableGroundManager.Update infrastructure target is unavailable.",
                StringComparison.Ordinal), "the fail-closed ABI inventory omits falling terrain");

        // Execute the actual gate and world lookup against a recording stand-in
        // for the game's original body. This catches stale-instance caching at
        // join reloads, absent-world access and accidental render execution.
        string source = """
            public static class CanonicalSessionWindow { public static bool IsOpen; }
            public class UnstableGroundManager { public int Calls; }
            public class World {
                public UnstableGroundManager Ground;
                public T GetComponent<T>() where T : class => Ground as T;
            }
            public class Game { public static Game Instance; public World world; }
            public class Probe {
            """
            + Method("CanonicalUnstableGroundPrefix")
            + Method("DriveCanonicalUnstableGround")
            + """
                private static void ReverseUnstableGroundUpdate(UnstableGroundManager instance)
                    { instance.Calls++; }
                public static bool Check() {
                    CanonicalSessionWindow.IsOpen = false;
                    if (!CanonicalUnstableGroundPrefix()) return false;
                    CanonicalSessionWindow.IsOpen = true;
                    if (CanonicalUnstableGroundPrefix()) return false;
                    Game.Instance = null;
                    DriveCanonicalUnstableGround();
                    Game.Instance = new Game();
                    DriveCanonicalUnstableGround();
                    Game.Instance.world = new World();
                    DriveCanonicalUnstableGround();
                    var first = new UnstableGroundManager();
                    Game.Instance.world.Ground = first;
                    DriveCanonicalUnstableGround();
                    var second = new UnstableGroundManager();
                    Game.Instance.world = new World { Ground = second };
                    DriveCanonicalUnstableGround();
                    return first.Calls == 1 && second.Calls == 1;
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalUnstableGround_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "landing driver extraction failed: " + string.Join("; ", result.Diagnostics));
        Require((bool)Assembly.Load(bytes.ToArray()).GetType("Probe")!.GetMethod("Check")!
            .Invoke(null, null)!, "landing gate or current-world lookup failed");
    }

    private static SyntaxNode Read(string relative) => CSharpSyntaxTree.ParseText(File.ReadAllText(
        Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native", relative))).GetRoot();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
