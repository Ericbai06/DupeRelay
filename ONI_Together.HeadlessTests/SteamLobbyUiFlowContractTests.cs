using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class SteamLobbyUiFlowContractTests
{
    internal static int RunCli()
    {
        try
        {
            string source = Source(
                "Multiplayer/Integration/Presentation/"
                + "MultiplayerLobbyDialog.cs");
            CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
                .GetCompilationUnitRoot();
            VerifySteamHostFlow(root);
            VerifySteamJoinFlow(root);
            VerifySteamLobbyMetadataFlow();
            VerifySteamOverlayEntrances(root);
            Console.WriteLine("PASS Steam lobby UI flow contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam lobby UI flow contract: " + error.Message);
            return 1;
        }
    }

    private static void VerifySteamHostFlow(CompilationUnitSyntax root)
    {
        string start = Method(root, "StartSteamLobby");
        RequireOrdered(
            [
                "SteamLobby.CreateLobby(",
                "virtualPort: request.Port",
                "onSuccess: () => CompleteSteamLobbyHost(request)",
            ],
            start,
            "Steam host lobby creation");
        RequireAbsent("StartHostActivation(", start,
            "Steam lobby creation must not start host activation");
        RequireAbsent("TryLoadHostSave(", start,
            "Steam lobby creation must not load the host save");

        string complete = Method(root, "CompleteSteamLobbyHost");
        Require("StartHostActivation(request);", complete,
            "Steam lobby success must start host activation");
    }

    private static void VerifySteamJoinFlow(CompilationUnitSyntax root)
    {
        string join = Method(root, "JoinSteam");
        Require("SteamLobby.TryJoinLobby(", join,
            "Steam join must enter the lobby before client activation");
        RequireAbsent("TryBeginClient(", join,
            "Steam join must not activate the client before lobby metadata");
        RequireAbsent("new ClientActivationRequest(", join,
            "Steam join must not construct a client request from lobbyId");

        string ready = Method(root, "HandleSteamLobbyReady");
        Require("HandleSteamLobbyReady(ulong hostPlatformId)", ready,
            "Steam lobby-ready handler must receive hostPlatformId");
        // The lobby password the page was shown with travels with the join: a
        // Steam invite is accepted from the main menu, where the only place the
        // player could have typed one is this dialog's own field.
        RequireOrdered(
            [
                "activation.TryBeginClient(",
                "new ClientActivationRequest(hostPlatformId, lobbyPassword)",
            ],
            ready,
            "Steam lobby-ready client activation");
        // Bound by the installer, not by Show: a Steam invite can make the
        // lobby ready while no dialog is open, and binding it from Show meant
        // that join was accepted by Steam and then silently dropped. The
        // forwarder opens the page first so the join has somewhere to report.
        Require("SteamLobby.SetLobbyReadyHandler(HandleSteamLobbyReadyFromAnywhere)",
            Method(root, "InstallSteamJoinListener"),
            "the join listener must bind the Steam lobby-ready handler");
        RequireOrdered(
            [
                "Open();",
                "_open?.HandleSteamLobbyReady(hostPlatformId);",
            ],
            Method(root, "HandleSteamLobbyReadyFromAnywhere"),
            "Steam lobby-ready forwarding opens the page before reporting");
    }

    private static void VerifySteamLobbyMetadataFlow()
    {
        string source = Source(
            "Networking/Transport/Steamworks/SteamLobby.cs");
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        string entered = Method(root, "OnLobbyEntered");
        RequireOrdered(
            [
                "GetLobbyData(lobbyId, \"host\")",
                "ulong.TryParse(host, out ulong hostId)",
                "hostId == 0",
                "Steam lobby host metadata is invalid.",
                "\"virtual_port\"",
                "ushort.TryParse(",
                "out ushort virtualPort",
                "virtualPort == 0",
                "Steam lobby virtual port metadata is invalid.",
                "_activeLobbyHostId = hostId;",
                "_activeVirtualPort = virtualPort;",
                "_lobbyReadyHandler?.Invoke(hostId);",
            ],
            entered,
            "Steam lobby metadata readiness");
    }

    private static void VerifySteamOverlayEntrances(CompilationUnitSyntax root)
    {
        Require("SteamFriends.ActivateGameOverlay(\"friends\")",
            Method(root, "OpenSteamFriends"),
            "idle Steam friends entrance");
        Require(
            "SteamFriends.ActivateGameOverlayInviteDialog("
            + "SteamLobby.CurrentLobby)",
            Method(root, "InviteFriends"),
            "current-lobby invite entrance");
    }

    private static string Method(
        CompilationUnitSyntax root,
        string expectedName)
    {
        MethodDeclarationSyntax[] actual = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == expectedName)
            .ToArray();
        if (actual.Length != 1)
            throw Failure("expected one method `" + expectedName
                + "`, actual count was " + actual.Length);
        return actual[0].ToFullString();
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(),
            "ONI_Together",
            relativePath);
        if (!File.Exists(path))
            throw Failure("expected source, actual source was missing: " + path);
        return File.ReadAllText(path);
    }

    private static void Require(
        string expected,
        string actual,
        string boundary)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw Failure(boundary + ": expected `" + expected
                + "`, actual was missing");
    }

    private static void RequireAbsent(
        string forbidden,
        string actual,
        string boundary)
    {
        if (actual.Contains(forbidden, StringComparison.Ordinal))
            throw Failure(boundary + ": expected absence of `" + forbidden
                + "`, actual source contained it");
    }

    private static void RequireOrdered(
        string[] expected,
        string actual,
        string boundary)
    {
        int previous = -1;
        foreach (string token in expected)
        {
            int current = actual.IndexOf(
                token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw Failure(boundary + ": expected ordered token `"
                    + token + "`, actual was missing or out of order");
            previous = current;
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw Failure("expected repository root, actual root was not found");
    }

    private static InvalidOperationException Failure(string detail)
        => new("Steam lobby UI flow contract violation: " + detail);
}
