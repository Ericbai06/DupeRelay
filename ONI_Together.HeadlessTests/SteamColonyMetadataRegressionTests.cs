using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamColonyMetadataRegressionTests
{
    internal static void Verify()
    {
        VerifyInviteIdentity();
        VerifyLifecycle();
        VerifyRefreshGuards();
        VerifyPublishGate();
    }

    private static void VerifyInviteIdentity()
    {
        MethodDeclarationSyntax invited = Method(ReadSteam("SteamLobby.Metadata.cs"),
            "HandleInvitedLobbyMetadata");
        InvocationExpressionSyntax handler = invited.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Single(call => call.Expression.ToString() == "handler");
        Require(handler.ArgumentList.Arguments[2].DescendantNodes()
                .OfType<LiteralExpressionSyntax>().Any(text =>
                    text.Token.ValueText == "colony_name"),
            "real Steam invitations must carry colony_name, not the generic lobby label");
    }

    private static void VerifyLifecycle()
    {
        SyntaxNode owner = Read("Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        MethodDeclarationSyntax commit = Method(owner, "CommitHostActivation");
        string[] calls = commit.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => call.ToString()).ToArray();
        int live = Array.FindIndex(calls, call => call.StartsWith("SetState(SessionState.HostLive"));
        int publish = Array.FindIndex(calls, call => call.Contains("MarkHostWorldReady("));
        Require(live >= 0 && publish > live, "metadata must publish after HostLive commits");
        Require(Method(ReadSteam("SteamworksNativeTransportLifecycle.cs"), "PumpNative")
                .DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "SteamLobby.RefreshGameInfo"),
            "Steam metadata refresh must remain reachable from the transport pump");
        SyntaxNode lobby = ReadSteam("SteamLobby.cs");
        Require(!Method(lobby, "OnLobbyCreated").DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression.ToString() == "UpdateGameInfo"),
            "colony metadata must not publish the pre-load save as the new colony");
        Require(Method(lobby, "ClearLobbyState").DescendantNodes()
                .OfType<AssignmentExpressionSyntax>().Any(assignment =>
                    assignment.Left.ToString() == "_hostWorldReady"
                    && assignment.Right.IsKind(SyntaxKind.FalseLiteralExpression)),
            "leaving a lobby must clear the loaded-world publication permission");
    }

    private static void VerifyPublishGate()
    {
        Type gate = CompileGate();
        MethodInfo shouldPublish = gate.GetMethod("ShouldPublish",
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        object? instance = shouldPublish.IsStatic ? null : Activator.CreateInstance(gate, true);
        bool Invoke(ulong lobby, string signature, double time)
            => (bool)shouldPublish.Invoke(instance, [lobby, signature, time])!;
        Require(Invoke(1, "colony-A", 0), "first loaded colony never publishes");
        Require(!Invoke(1, "colony-A", 0.5), "unchanged metadata spams Steam");
        Require(!Invoke(1, "colony-B", 1), "changed metadata ignores the interval bound");
        Require(Invoke(1, "colony-B", 2), "deferred metadata change is lost");
        Require(!Invoke(1, "colony-B", 20), "elapsed time alone republishes unchanged metadata");
        Require(Invoke(2, "colony-B", 20.1), "a new lobby inherits another lobby's publication cache");
        Require(!Invoke(2, "colony-C", 21), "new lobby refresh has no rate limit");
        Require(Invoke(2, "colony-C", 22.1), "new lobby's deferred change never publishes");
    }

    private static void VerifyRefreshGuards()
    {
        SyntaxNode browser = ReadSteam("SteamLobby.Browser.cs");
        MethodDeclarationSyntax ready = Method(browser, "MarkHostWorldReady");
        Require(ready.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString() == "RefreshGameInfo"),
            "marking the loaded host must trigger the initial publication");
        MethodDeclarationSyntax refresh = Method(browser, "RefreshGameInfo");
        string guard = refresh.DescendantNodes().OfType<IfStatementSyntax>()
            .First().Condition.ToString();
        foreach (string required in new[]
                 { "!_hostWorldReady", "!IsLocalLobbyOwner()", "Game.Instance == null", "SaveGame.Instance == null" })
            Require(guard.Contains(required, StringComparison.Ordinal),
                "metadata refresh lacks its loaded owner guard: " + required);
        Require(refresh.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(condition => condition.Condition.ToString().Contains("ShouldPublish(")
                    && condition.Statement is ReturnStatementSyntax),
            "the periodic publisher must obey the change and interval gate");
        Require(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression.ToString().EndsWith("Stopwatch.GetTimestamp")),
            "refresh timing must use a monotonic clock");
    }

    private static Type CompileGate()
    {
        ClassDeclarationSyntax declaration = ReadSteam("SteamLobby.GameInfoRefreshGate.cs")
            .DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "LobbyGameInfoRefreshGate")
            .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)));
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("SteamMetadata_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText("using System; " + declaration.NormalizeWhitespace())],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "metadata gate extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("LobbyGameInfoRefreshGate")!;
    }

    private static SyntaxNode ReadSteam(string file)
        => Read("Networking/Transport/Steamworks/" + file);

    private static SyntaxNode Read(string relative)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together", relative))).GetRoot();

    private static MethodDeclarationSyntax Method(SyntaxNode root, string name)
        => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
