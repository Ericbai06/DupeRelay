using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins liquid fall speed to the entity's own id rather than to Unity's
/// per-process object table.
/// </summary>
/// <remarks>
/// GravityComponents.FixedUpdate scales terminal velocity in liquid by
/// (transform.GetInstanceID() % 1000) / 1000f * 0.25f -- once to widen
/// maxVelocityInLiquid, once as the floor the velocity is lerped toward. The
/// intent is per-entity jitter so a pile of debris does not sink as one rigid
/// block; the only per-entity number in reach was Unity's instance id, which
/// Unity hands out in this process's object creation order. A host that
/// simulated its way to a colony and a joiner that loaded the same colony
/// directly create their objects in different orders, so the same chunk of ore
/// sinks at a different speed on each -- and the same loop ends in
/// transform.SetPosition, which writes that disagreement into the world.
///
/// Only the value was wrong. The loop's timing is already canonical: it is
/// IComponentManager.FixedUpdate, reached from KComponents.Sim33ms, which is a
/// sim rate and not a rendered frame. That is why this repair has no clock in
/// it and no session gate.
/// </remarks>
internal static class CanonicalFallSpeedKeyRegressionTests
{
    private const string TargetId = "gravity.fixed-update";

    internal static void Verify()
    {
        VerifyTheTargetIsTheSimClockedGravityLoop();
        VerifyTheSubstitutionIsExactAndFailsClosed();
        VerifyTheKeyIsTheEntityIdAndTheStandDownIsTheGamesOwn();
        VerifyItIsNotGatedOnTheSessionWindow();
        VerifyTheManifestCountsAndNamesIt();
    }

    private static void VerifyTheTargetIsTheSimClockedGravityLoop()
    {
        SyntaxNode catalog = Read("Harmony/NativeHarmonyTargetCatalog.Abi.cs");
        string body = Uncommented(catalog.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method =>
                method.Identifier.ValueText == "RegisterInfrastructureTargets")
            .ToString());
        Require(body.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && body.Contains(
                    "Signature<GravityComponents>(", StringComparison.Ordinal)
                && body.Contains(
                    "nameof(GravityComponents.FixedUpdate), typeof(void), false,",
                    StringComparison.Ordinal),
            "the gravity loop is not a catalog infrastructure target");

        SyntaxNode bootstrap = Read("Harmony/NativeHarmonyBootstrap.cs");
        string install = Uncommented(bootstrap.ToString());
        Require(install.Contains("PatchCanonicalFallSpeedKey(harmony, catalog);",
                    StringComparison.Ordinal),
            "the fall-speed key substitution is never installed");
        Require(install.Contains("catalog.Get(\"" + TargetId + "\")",
                    StringComparison.Ordinal),
            "the substitution does not take its target from the catalog");
    }

    private static void VerifyTheSubstitutionIsExactAndFailsClosed()
    {
        SyntaxNode patch = Read("Harmony/NativeGravityFallSpeedPatch.cs");
        string source = Uncommented(patch.ToString());
        Require(source.Contains("ExpectedInstanceIdCallCount = 1", StringComparison.Ordinal),
            "the substitution no longer requires exactly one instance-id read");
        MethodDeclarationSyntax target = patch.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "TargetMethod");
        string bind = Uncommented(target.ToString());
        Require(bind.Contains("PatchProcessor.GetOriginalInstructions", StringComparison.Ordinal)
                || Uncommented(patch.ToString())
                    .Contains("PatchProcessor.GetOriginalInstructions",
                        StringComparison.Ordinal),
            "the callsite count is not read out of the target's own IL");
        Require(bind.Contains("throw new InvalidOperationException", StringComparison.Ordinal),
            "a drifted callsite count no longer stops the install");

        MethodDeclarationSyntax transpiler = patch.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Transpiler");
        string rewrite = Uncommented(transpiler.ToString());
        Require(rewrite.Contains("instruction.Calls(instanceId)", StringComparison.Ordinal),
            "the rewritten instruction is chosen by position rather than by callee");
        Require(rewrite.Contains(
                    "replacements != ExpectedInstanceIdCallCount",
                    StringComparison.Ordinal)
                && rewrite.Contains("throw new InvalidOperationException",
                    StringComparison.Ordinal),
            "a transpiler that rewrote the wrong number of reads no longer throws");
        // The surrounding `% 1000 / 1000f * 0.25f` is the game's own arithmetic
        // and stays untouched, so the substitute has to be the same shape as
        // what it replaces: one value in, one int out.
        Require(rewrite.Contains(
                    "nameof(CanonicalFallSpeedKey.Read)", StringComparison.Ordinal)
                && rewrite.Contains("typeof(Transform)", StringComparison.Ordinal),
            "the substitute is not the canonical key read off the Transform");
    }

    private static void VerifyTheKeyIsTheEntityIdAndTheStandDownIsTheGamesOwn()
    {
        SyntaxNode key = Read("Simulation/CanonicalFallSpeedKey.cs");
        MethodDeclarationSyntax read = key.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Read");
        string body = Uncommented(read.ToString());
        Require(body.Contains("TryGetComponent(out KPrefabID prefab)",
                    StringComparison.Ordinal)
                && body.Contains("prefab.InstanceID", StringComparison.Ordinal),
            "the fall-speed key is not KPrefabID.InstanceID");
        // -1 is the game's own invalid sentinel and an unassigned field reads 0.
        // Neither names an entity.
        Require(body.Contains("KPrefabID.InvalidInstanceID", StringComparison.Ordinal)
                && body.Contains("!= 0", StringComparison.Ordinal),
            "the invalid sentinel and the unassigned zero are no longer refused");
        // Standing down to the game's own key, never to a constant: a substitute
        // would make every unkeyed entity sink at exactly the same speed, which
        // is a quieter version of the defect this removes.
        Require(body.Contains("transform.GetInstanceID()", StringComparison.Ordinal),
            "an entity with no id no longer keeps the game's own key");
        Require(body.Contains("Report(transform);", StringComparison.Ordinal),
            "an entity with no id is substituted silently");

        string file = Uncommented(key.ToString());
        Require(file.Contains("_unkeyedReports >= 8", StringComparison.Ordinal),
            "the unkeyed report is unbounded");
        Require(file.Contains("internal static void Reset()", StringComparison.Ordinal),
            "the report budget cannot be reset per world");
        string lifecycle = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/NativeWorldLifecycleAdapter.cs")));
        Require(lifecycle.Contains("CanonicalFallSpeedKey.Reset();",
                    StringComparison.Ordinal),
            "the report budget is not reset on world spawn");
    }

    /// <summary>
    /// The one item of this batch with no clock in it, and so the one with no
    /// session gate.
    /// </summary>
    /// <remarks>
    /// Asserted negatively and over comment-stripped source, because the prose
    /// above says "CanonicalSessionWindow" out loud and a match against the
    /// comment would pass while the code did the opposite. Gating would mean
    /// debris already in flight changed speed at the instant a host opened a
    /// session, for no gain: the replacement is a per-entity constant in single
    /// player exactly as the original was.
    /// </remarks>
    private static void VerifyItIsNotGatedOnTheSessionWindow()
    {
        Require(!Uncommented(Read("Simulation/CanonicalFallSpeedKey.cs").ToString())
                    .Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the fall-speed key took a session gate it has no clock to need");
        MethodDeclarationSyntax install = Read("Harmony/NativeHarmonyBootstrap.cs")
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PatchCanonicalFallSpeedKey");
        Require(!Uncommented(install.ToString())
                    .Contains("CanonicalSessionWindow", StringComparison.Ordinal),
            "the fall-speed substitution is installed behind a session gate");
    }

    private static void VerifyTheManifestCountsAndNamesIt()
    {
        string manifest = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/GameBridge/Native/Abi/NativeGameAbiManifest.cs"));
        Require(manifest.Contains(
                "ExpectedInfrastructureTargetCount = 64", StringComparison.Ordinal),
            "the ABI infrastructure inventory does not count the gravity loop");
        Require(manifest.Contains("\"" + TargetId + "\"", StringComparison.Ordinal)
                && manifest.Contains(
                    "Native GravityComponents.FixedUpdate infrastructure target is unavailable.",
                    StringComparison.Ordinal),
            "the manifest has no fail-closed check naming the gravity loop");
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
