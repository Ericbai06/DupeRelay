using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins a flopping fish's movement to something other than where this player
/// happens to be looking.
/// </summary>
/// <remarks>
/// FlopStates.FlopForward is a SIM_33ms update action -- canonical cadence,
/// canonical dt -- that ends in smi.transform.SetPosition. Its guard is not
/// canonical at either end:
///
///     if (!component.IsVisible()
///         || (currentFrame &gt;= def.frameToFlopStart
///             &amp;&amp; currentFrame &lt;= def.frameToFlopEnd))
///
/// KBatchedAnimController.IsVisible returns the flag
/// KBatchedAnimUpdater.UpdateVisibility last wrote from
/// Grid.GetVisibleCellRangeInActiveWorld, whose extents are
/// Camera.main.ViewportToWorldPoint of the viewport corners; currentFrame is
/// advanced by Time.deltaTime. So where a player looks, and how fast their
/// machine draws, decide how far a Pacu moves per canonical tick.
///
/// The canonical answer is "not visible" because it is the only one that
/// removes both terms: the disjunct short-circuits, the render-clocked frame
/// window is never consulted, and the fish advances once per sim update. It is
/// also what almost every fish in the colony already does, since a player looks
/// at one place at a time.
/// </remarks>
internal static class CanonicalFlopVisibilityRegressionTests
{
    private const string TargetId = "flop.flop-forward";

    internal static void Verify()
    {
        VerifyTheTargetIsTheSimClockedFlopAction();
        VerifyTheSubstitutionIsExactAndFailsClosed();
        VerifyTheCanonicalAnswerIsNotVisibleAndFollowsTheSession();
        VerifyTheRendererIsNotPatchedGlobally();
        VerifyTheManifestCountsAndNamesIt();
    }

    private static void VerifyTheTargetIsTheSimClockedFlopAction()
    {
        string body = Uncommented(Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "RegisterInfrastructureTargets")
            .ToString());
        Require(body.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && body.Contains("Signature<FlopStates>(", StringComparison.Ordinal)
                && body.Contains(
                    "nameof(FlopStates.FlopForward), typeof(void), true,",
                    StringComparison.Ordinal)
                && body.Contains("typeof(FlopStates.Instance), typeof(float)",
                    StringComparison.Ordinal),
            "the flop action is not a catalog infrastructure target");

        string install = Uncommented(Read("Harmony/NativeHarmonyBootstrap.cs").ToString());
        Require(install.Contains("PatchCanonicalFlopVisibility(harmony, catalog);",
                    StringComparison.Ordinal)
                && install.Contains("catalog.Get(\"" + TargetId + "\")",
                    StringComparison.Ordinal),
            "the flop visibility substitution is never installed from the catalog");
    }

    private static void VerifyTheSubstitutionIsExactAndFailsClosed()
    {
        SyntaxNode patch = Read("Harmony/NativeFlopVisibilityPatch.cs");
        string source = Uncommented(patch.ToString());
        Require(source.Contains("ExpectedVisibilityCallCount = 1", StringComparison.Ordinal),
            "the substitution no longer requires exactly one visibility read");
        Require(source.Contains("PatchProcessor.GetOriginalInstructions",
                    StringComparison.Ordinal),
            "the callsite count is not read out of the target's own IL");

        MethodDeclarationSyntax target = patch.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "TargetMethod");
        Require(Uncommented(target.ToString())
                .Contains("throw new InvalidOperationException", StringComparison.Ordinal),
            "a drifted callsite count no longer stops the install");

        MethodDeclarationSyntax transpiler = patch.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Transpiler");
        string rewrite = Uncommented(transpiler.ToString());
        Require(rewrite.Contains("instruction.Calls(isVisible)", StringComparison.Ordinal),
            "the rewritten instruction is chosen by position rather than by callee");
        Require(rewrite.Contains("replacements != ExpectedVisibilityCallCount",
                    StringComparison.Ordinal)
                && rewrite.Contains("throw new InvalidOperationException",
                    StringComparison.Ordinal),
            "a transpiler that rewrote the wrong number of reads no longer throws");
        Require(rewrite.Contains("nameof(CanonicalFlopVisibility.Read)",
                    StringComparison.Ordinal)
                && rewrite.Contains("typeof(KBatchedAnimController)",
                    StringComparison.Ordinal),
            "the substitute is not the canonical read off the controller");
    }

    private static void VerifyTheCanonicalAnswerIsNotVisibleAndFollowsTheSession()
    {
        MethodDeclarationSyntax read = Read("Simulation/CanonicalFlopVisibility.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Read");
        Require(Uncommented(read.ToString())
                .Contains("CanonicalSessionWindow.IsOpen", StringComparison.Ordinal),
            "the flop answer no longer follows the session window");

        MethodInfo evaluate = CompileRead(read);
        // Outside a session the game's own flag is returned untouched, both
        // ways round: single player has no second peer to disagree with, and a
        // watching player keeps the flop animation the game shipped.
        Require((bool)evaluate.Invoke(null, [false, true])!,
            "single-player flopping no longer sees the game's own visibility");
        Require(!(bool)evaluate.Invoke(null, [false, false])!,
            "single-player flopping no longer sees the game's own invisibility");
        // Inside one it is always "not visible", which is what makes both the
        // camera term and the render-clocked frame window disappear.
        Require(!(bool)evaluate.Invoke(null, [true, true])!,
            "a session still lets the local camera decide that a fish moves");
        Require(!(bool)evaluate.Invoke(null, [true, false])!,
            "a session no longer answers the flop guard with a constant");
    }

    /// <summary>
    /// The read is substituted at this one call site and nowhere else.
    /// </summary>
    /// <remarks>
    /// Negatively and over comment-stripped source: the prose in these files
    /// names KBatchedAnimController.IsVisible on purpose to explain why it is
    /// left alone, and a match against a comment would pass while the code
    /// patched it. Answering it globally would either stop the game drawing or
    /// make every anim in the world update at once -- it is what the renderer
    /// culls by. Other members of the same controller are targets in their own
    /// right for the animation clock, so the assertion has to name the member
    /// rather than the type.
    /// </remarks>
    private static void VerifyTheRendererIsNotPatchedGlobally()
    {
        foreach (string file in new[]
                 {
                     "Harmony/NativeHarmonyTargetCatalog.Abi.cs",
                     "Harmony/NativeHarmonyBootstrap.cs"
                 })
        {
            string source = Uncommented(Read(file).ToString());
            Require(!source.Contains("KBatchedAnimController.IsVisible",
                        StringComparison.Ordinal)
                    && !source.Contains("\"IsVisible\"", StringComparison.Ordinal),
                "the renderer's own visibility flag is patched globally in " + file);
        }
    }

    private static void VerifyTheManifestCountsAndNamesIt()
    {
        string manifest = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains(
                "ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the flop action");
        Require(manifest.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && manifest.Contains(
                    "Native FlopStates.FlopForward infrastructure target is unavailable.",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check naming the flop action");
    }

    private static MethodInfo CompileRead(MethodDeclarationSyntax read)
    {
        string source =
            "public static class CanonicalSessionWindow { public static bool IsOpen; }"
            + "public class KBatchedAnimController { public bool Visible;"
            + "public bool IsVisible() => Visible; }"
            + "public class Probe {" + read
            + "public static bool Evaluate(bool inSession, bool visible){"
            + "CanonicalSessionWindow.IsOpen = inSession;"
            + "return Read(new KBatchedAnimController { Visible = visible });}}";
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("CanonicalFlop_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success,
            "flop visibility extraction failed: " + string.Join("; ", result.Diagnostics));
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
