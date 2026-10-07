using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the two things a peer owes while its world is being replaced: keep the
/// socket alive across the scene swap, and stop proposing actions against a
/// world that is about to stop existing.
/// </summary>
/// <remarks>
/// A canonical join point swaps the scene under every peer at once, for about
/// 13.5 seconds on a small colony. The only full transport pump is a Game.Update
/// postfix and there is no Game across a swap, so without a second pump the
/// socket's callback drain simply stops for the whole reload -- and a join point
/// that dies from transport silence would leave nothing in the log at all.
///
/// The other half is our equivalent of RWMT's reloading flag: no local action
/// may be raised while the world is gone, because an intent names cells and
/// entities that will not exist on the other side of the swap.
/// </remarks>
internal static class CanonicalReloadWindowContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical reload window contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL canonical reload window contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyOnlyTheTransportPumpMovedToTheSceneSurvivingHook();
        VerifySharedReloadDeadlineSurvivesAMissingWorld();
        VerifyTheReloadPumpLeavesATrail();
        VerifyLocalIntentsAreRefusedWhileTheWorldIsGone();
        VerifyTheGateIsTheReloadWindowAndNotTheSessionWindow();
    }

    /// <summary>
    /// The full pump must not follow the transport onto SteamManager.Update.
    /// </summary>
    /// <remarks>
    /// PumpSessionTransportFromUpdate also polls the join admission deadline,
    /// arms the next pending tick and reports client progress. All three need a
    /// world; on SteamManager.Update they would run in the main menu and right
    /// across the swap, which is the "a gate that fired during world loading"
    /// shape that has already stalled this project's host.
    /// </remarks>
    private static void VerifyOnlyTheTransportPumpMovedToTheSceneSurvivingHook()
    {
        string bootstrap = Uncommented(Production(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs"));
        string steam = Method(bootstrap, "SteamManagerUpdatePostfix");
        Require(steam.Contains(
                "MultiplayerRuntimeBootstrap.PumpTransportAcrossWorldLoad();",
                StringComparison.Ordinal),
            "the transport is not pumped from the hook that survives a scene "
            + "swap, so a world reload is a silent gap on every peer");
        Require(!steam.Contains("PumpSessionTransportFromUpdate",
                StringComparison.Ordinal),
            "the full session pump was moved onto SteamManager.Update, where "
            + "its admission deadline, tick arming and progress report would "
            + "run in the main menu and across the whole swap");

        string game = Method(bootstrap, "GameUpdatePostfix");
        Require(game.Contains(
                "MultiplayerRuntimeBootstrap.PumpSessionTransportFromUpdate();",
                StringComparison.Ordinal),
            "the full session pump no longer runs from Game.Update");

        string root = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        string across = Method(root, "PumpTransportAcrossWorldLoad");
        Require(across.Contains("_simulationLoop.PumpTransportFromUpdate()",
                StringComparison.Ordinal),
            "the scene-surviving pump does not poll the transport");
        var deadlineCalls = CSharpSyntaxTree.ParseText(root).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PumpTransportAcrossWorldLoad")
            .DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression.ToString() == "PollJoinAdmissionDeadline").ToArray();
        Require(deadlineCalls.Length == 1 && deadlineCalls[0].Ancestors()
                .OfType<IfStatementSyntax>().Any(statement => statement.Condition.ToString() == "!reloading"),
            "join admission deadlines must stay outside the world reload window");
        foreach (string worldBound in new[]
                 {
                     "ArmNextPendingTick",
                     "PumpClientProgress",
                 })
            Require(!across.Contains(worldBound, StringComparison.Ordinal),
                "the scene-surviving pump also runs " + worldBound
                + ", which needs a world");
    }

    private static void VerifySharedReloadDeadlineSurvivesAMissingWorld()
    {
        string root = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        string across = Method(root, "PumpTransportAcrossWorldLoad");
        int transportAt = across.IndexOf("_simulationLoop.PumpTransportFromUpdate()", StringComparison.Ordinal);
        int barrierAt = across.IndexOf("_roomReload?.Pump()", StringComparison.Ordinal);
        int returnAt = across.IndexOf("if (!reloading) return;", StringComparison.Ordinal);
        Require(transportAt >= 0 && barrierAt > transportAt && returnAt > barrierAt,
            "the shared reload deadline must run after transport and before the reload-window return even when no Game exists");
        var method = CSharpSyntaxTree.ParseText(root).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(node => node.Identifier.ValueText == "PumpTransportAcrossWorldLoad");
        var barrierCalls = method.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
            .Where(call => call.ToString() == "_roomReload?.Pump()").ToArray();
        Require(barrierCalls.Length == 1 && barrierCalls[0].Parent is ExpressionStatementSyntax barrierStatement
                && barrierStatement.Parent == method.Body,
            "shared reload progress and deadlines must be pumped directly, without a world, role, or loading-window condition");
        Require(!method.Body!.Statements.TakeWhile(statement => !statement.ToString().Contains("_roomReload?.Pump()"))
                .Any(statement => statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any()),
            "an early return skips shared reload deadlines when a failed native load leaves no world");
    }

    private static void VerifyTheReloadPumpLeavesATrail()
    {
        string root = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        string across = Method(root, "PumpTransportAcrossWorldLoad");
        Require(across.Contains("NativeWorldReloadWindow.IsOpen",
                StringComparison.Ordinal),
            "the reload pump does not know whether a reload is running, so it "
            + "cannot say so");
        Require(across.Contains("[reload-pump]", StringComparison.Ordinal),
            "a world reload that dies from transport silence would leave no "
            + "trail");
        Require(across.Contains("EverySeconds", StringComparison.Ordinal),
            "the reload pump logs on every frame rather than on a throttle");
        // Quiet unless a reload is running: this hook fires every frame of
        // every session, including in the main menu.
        Require(across.Contains("if (!reloading) return;", StringComparison.Ordinal),
            "the reload pump logs outside a reload");
    }

    private static void VerifyLocalIntentsAreRefusedWhileTheWorldIsGone()
    {
        string port = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/RoleAwareIntentPort.cs"));
        string submit = Method(port, "Submit");
        Require(submit.Contains("NativeWorldReloadWindow.IsOpen",
                StringComparison.Ordinal),
            "a local action can still be proposed while this peer's world is "
            + "being replaced");
        int gate = submit.IndexOf("NativeWorldReloadWindow.IsOpen",
            StringComparison.Ordinal);
        int clientSubmit = submit.IndexOf("_client.Submit(intent)",
            StringComparison.Ordinal);
        int hostDispatch = submit.IndexOf("_dispatch.DispatchProposal(",
            StringComparison.Ordinal);
        Require(gate >= 0 && clientSubmit > gate && hostDispatch > gate,
            "the reload refusal is not ahead of both roles' submission paths, "
            + "so one of them can still raise an intent against a world that "
            + "is about to be replaced");
        Require(submit.Contains(
                "IntentSubmissionDisposition.Unavailable", StringComparison.Ordinal),
            "the refusal is not reported as unavailable");
    }

    /// <summary>
    /// The gate is the reload window, never the session window.
    /// </summary>
    /// <remarks>
    /// CanonicalSessionWindow is open for the whole session. Gating anything
    /// that must behave during a world load on it is one of the two shapes that
    /// has put this project's host into a permanent HostLoading.
    /// </remarks>
    private static void VerifyTheGateIsTheReloadWindowAndNotTheSessionWindow()
    {
        foreach (string relative in new[]
                 {
                     "Multiplayer/Integration/Bootstrap/RoleAwareIntentPort.cs",
                     "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs",
                 })
        {
            string source = Uncommented(Production(relative));
            Require(!source.Contains("CanonicalSessionWindow",
                    StringComparison.Ordinal),
                relative + " gates on the canonical session window, which is "
                + "open for the whole session and cannot say whether the world "
                + "is being replaced");
        }
    }

    private static string Production(string relative)
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together", relative));

    private static string Method(string source, string methodName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
