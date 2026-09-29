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
            VerifySteamInviteFlow(root);
            SteamInviteIdentityRegressionTests.Verify(root);
            SteamInviteLayoutRegressionTests.Verify(Source(
                "Multiplayer/Integration/Presentation/SteamInvitePromptDialog.cs"));
            VerifyInviteNeedsNoPassword(root);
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

    /// <summary>
    /// An accepted invite must become something the player can see and act
    /// on. The old flow auto-joined open lobbies and silently dropped
    /// password-protected ones -- the player accepted an invite and nothing
    /// on screen ever acknowledged it.
    /// </summary>
    private static void VerifySteamInviteFlow(CompilationUnitSyntax root)
    {
        Require(
            "SteamLobby.SetInviteReceivedHandler(HandleSteamInviteFromAnywhere)",
            Method(root, "InstallSteamJoinListener"),
            "the join listener must bind the Steam invite-received handler");

        string received = Method(root, "HandleSteamInviteFromAnywhere");
        RequireOrdered(
            [
                "_pendingInvite = new PendingSteamInvite(",
                "_activeTab = LobbyTab.Join;",
                "if (requiresPassword)",
                "PromptForInvitePassword(string.Empty);",
                "return;",
                "Reopen();",
                "_open?.AcceptPendingInvite();",
            ],
            received,
            "a protected invite must get its own prompt, an open one must join");

        VerifyInvitePasswordPrompt(root);

        string accept = Method(root, "AcceptPendingInvite");
        Require("SteamLobby.TryJoinLobby(", accept,
            "accepting an invite must enter the lobby");
        RequireAbsent("TryBeginClient(", accept,
            "accepting an invite must not activate the client before metadata");

        // The invite path for a game Steam had to launch: the callback never
        // fires, the lobby arrives as a +connect_lobby launch argument.
        string lobbySource = Source(
            "Networking/Transport/Steamworks/SteamLobby.cs");
        CompilationUnitSyntax lobbyRoot = CSharpSyntaxTree.ParseText(lobbySource)
            .GetCompilationUnitRoot();
        string launch = Method(lobbyRoot, "CheckLaunchInvite");
        RequireOrdered(
            [
                "+connect_lobby",
                "RequestLobbyMetadata(",
                "HandleInvitedLobbyMetadata",
            ],
            launch,
            "launch-argument invites must run the invited-lobby metadata flow");

        // Steam can be slower to come up than the main menu; a single install
        // attempt at menu build silently loses every invite of the process.
        string menuSource = Source(
            "Multiplayer/Integration/Presentation/MainMenuEntryPoint.cs");
        Require("SteamJoinListenerRetryDriver", menuSource,
            "the main menu must retry the join-listener install until Steam is up");
        Require("CheckLaunchInvite", menuSource,
            "the main menu must run the launch-invite check once Steam is up");
    }

    /// <summary>
    /// The invited player's password prompt: its own dialog, and a refusal
    /// that comes back as another prompt rather than a dead end.
    /// </summary>
    private static void VerifyInvitePasswordPrompt(CompilationUnitSyntax root)
    {
        string prompt = Source(
            "Multiplayer/Integration/Presentation/SteamInvitePromptDialog.cs");
        CompilationUnitSyntax promptRoot = CSharpSyntaxTree.ParseText(prompt)
            .GetCompilationUnitRoot();
        Require("new PDialog(", Method(promptRoot, "Build"),
            "the invite password prompt must be its own dialog");
        Require("AddPasswordRow(dialog.Body)", Method(promptRoot, "Build"),
            "the invite password prompt must attach its password row");
        Require("PTextField", Method(promptRoot, "AddPasswordRow"),
            "the invite password prompt must have a password field");
        // Dismissing the prompt any other way than JOIN is a decline; a
        // prompt that treated the window close as an answer would begin a
        // join with an empty password the player never offered.
        RequireOrdered(
            [
                "string.Equals(key, JoinKey",
                "_onJoin(_password);",
                "return;",
                "_onCancel();",
            ],
            Method(promptRoot, "Answer"),
            "only the JOIN button may answer the invite prompt");

        string accept = Method(root, "AcceptInviteWithPassword");
        RequireOrdered(
            [
                "_joinPassword = password",
                "_awaitingInvitedJoin = true;",
                "AcceptPendingInvite();",
            ],
            accept,
            "the typed password must become the one the invited join offers");

        // Declining must not leave the process sitting in the host's lobby,
        // where it still counts against the member limit.
        Require("SteamLobby.LeaveLobby()", Method(root, "DiscardPendingInvite"),
            "declining an invite must leave the Steam lobby");

        // The refusal is asynchronous, so it is read from the activation port
        // rather than from the outcome the JOIN button saw. These two live in
        // the refresh partial, so they need the whole lobby, not one file.
        CompilationUnitSyntax lobbyRoot = WholeLobbyRoot();
        string settle = Method(lobbyRoot, "SettlePendingInvite");
        RequireOrdered(
            [
                "status.IsRoleBound",
                "_pendingInvite = null;",
                "_awaitingInvitedJoin = false;",
                "activation.Read()",
                "SessionState.Idle",
                "LastFailure",
                "PromptForInvitePassword(activationStatus.LastFailure);",
            ],
            settle,
            "a refused invited join must re-prompt with the stated failure");
        Require("SettlePendingInvite(status);", Method(lobbyRoot, "RefreshSessionView"),
            "the refresh driver must settle a pending invite");
        // It has to run before the signature early-return: a refused join
        // never binds a role, so nothing the signature is built from moves.
        string refresh = Method(lobbyRoot, "RefreshSessionView");
        Require(refresh.IndexOf("SettlePendingInvite", StringComparison.Ordinal)
                < refresh.IndexOf("_viewSignature", StringComparison.Ordinal),
            "invite settling must run before the view-signature early return");
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw Failure(detail);
    }

    /// <summary>
    /// An invited player into a Steam-gated lobby is never asked for a
    /// password, and that holds by construction rather than by an admission
    /// exemption: a private lobby may not also carry a password, so the
    /// invited joiner offers the empty one and the host's proof comparison
    /// accepts it on the same path every joiner takes.
    /// </summary>
    private static void VerifyInviteNeedsNoPassword(CompilationUnitSyntax root)
    {
        string contracts = Source(
            "Multiplayer/Integration/Runtime/SessionActivationContracts.cs");
        CompilationUnitSyntax contractRoot = CSharpSyntaxTree.ParseText(contracts)
            .GetCompilationUnitRoot();
        ConstructorDeclarationSyntax host = contractRoot.DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Where(constructor =>
                constructor.Identifier.ValueText == "HostActivationRequest"
                && constructor.Body != null)
            .OrderByDescending(constructor =>
                constructor.ParameterList.Parameters.Count)
            .FirstOrDefault()
            ?? throw Failure("HostActivationRequest has no primary constructor");
        RequireOrdered(
            [
                "isPrivateLobby && lobbyPassword.IsRequired",
                "throw new ArgumentException(",
            ],
            host.ToFullString(),
            "a private lobby must be unable to carry a password");

        // The admission path must stay exemption-free: the password is
        // compared for every hello, with no peer, transport, or invite that
        // routes around it.
        string admission = Source(
            "Multiplayer/Host/Joining/SessionAdmissionService.cs");
        Require("_ports.LobbyAccess.Accepts(hello.LobbyPassword)", admission,
            "host admission no longer compares the lobby password");
        foreach (string exemption in new[]
                 { "IsPrivateLobby", "invited", "Invited", "skipPassword" })
        {
            RequireAbsent(exemption, admission,
                "host admission grew a password exemption (" + exemption + ")");
        }

        // The UI must never hand a password to an invite-only lobby, and the
        // mode that has no password must be the default a host lands on.
        string start = Method(root, "StartHosting");
        RequireOrdered(
            [
                "_hostMode == HostMode.InviteOnly",
                "LobbySessionPassword lobbyPassword = LobbySessionPassword.Open",
                "!privateLobby",
                "TryReadLobbyPassword(",
            ],
            start,
            "invite-only hosting must skip the password entirely");
        Require("HostMode _hostMode = HostMode.InviteOnly",
            string.Join(Environment.NewLine, LobbySources()),
            "the default host mode must be the one that needs no password");

        // Visibility is a session input now; reading it back from saved
        // configuration is what let a lobby advertise a gate it did not have.
        string lobby = Source("Networking/Transport/Steamworks/SteamLobby.cs");
        RequireAbsent("Configuration.Instance.Host.Lobby.IsPrivate", lobby,
            "Steam lobby visibility must not be re-read from configuration");
        RequireOrdered(
            [
                "bool isPrivate,",
                "_pendingIsPrivate = isPrivate;",
                "k_ELobbyTypeFriendsOnly",
            ],
            Method(
                CSharpSyntaxTree.ParseText(lobby).GetCompilationUnitRoot(),
                "CreateLobby"),
            "lobby visibility must travel as a stated session input");
    }

    private static CompilationUnitSyntax WholeLobbyRoot()
        => CSharpSyntaxTree
            .ParseText(string.Join(Environment.NewLine, LobbySources()))
            .GetCompilationUnitRoot();

    private static string[] LobbySources()
        => Directory.GetFiles(
                Path.Combine(FindRepositoryRoot(), "ONI_Together",
                    "Multiplayer", "Integration", "Presentation"),
                "MultiplayerLobbyDialog*.cs")
            .Select(File.ReadAllText)
            .ToArray();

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

        // The invited-lobby handoff: the UI handler is consulted first, and
        // only a process with no UI falls back to the old auto-join. A
        // password-protected invite must reach the handler rather than being
        // dropped with a log line.
        string metadataSource = Source(
            "Networking/Transport/Steamworks/SteamLobby.Metadata.cs");
        CompilationUnitSyntax metadataRoot = CSharpSyntaxTree
            .ParseText(metadataSource).GetCompilationUnitRoot();
        string invited = Method(metadataRoot, "HandleInvitedLobbyMetadata");
        RequireOrdered(
            [
                "_inviteReceivedHandler",
                "handler(",
                "requiresPassword",
                "JoinLobby(lobbyId);",
            ],
            invited,
            "invited-lobby metadata must offer the invite to the UI handler first");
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
