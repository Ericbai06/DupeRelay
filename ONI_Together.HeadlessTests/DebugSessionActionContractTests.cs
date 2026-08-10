namespace ONI_Together.HeadlessTests;

internal static class DebugSessionActionContractTests
{
    private static readonly string[] ForbiddenDebugTypeNames =
    {
        "WorldLoadCapability",
        "TrustedProposalIdentity",
        "HostAuthoritySeed",
        "ClientSessionStart",
        "LiteNetHostTransportConfiguration",
        "LiteNetClientTransportConfiguration"
    };

    internal static int RunCli()
    {
        try
        {
            string debugRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together/DebugTools");
            int forbidden = CountForbiddenNames(debugRoot);
            int actions = VerifyActionRouting(debugRoot);
            int typedBoundaries = VerifyTypedBoundary(debugRoot);
            int controlBoundaries = VerifyFullControlBoundaries(debugRoot);
            Console.WriteLine(
                $"INFO debug session contract actions={actions}, "
                + $"forbidden-type-name-occurrences={forbidden}, "
                + $"typed-boundaries={typedBoundaries + controlBoundaries}, action-prefixes=1, "
                + "replay-safe-actions=0");
            Console.WriteLine("PASS Debug action.session control contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Debug action.session control contract: " + error);
            return 1;
        }
    }

    private static int VerifyActionRouting(string debugRoot)
    {
        string operations = Read(debugRoot, "AgentControl/AgentControlOperations.cs");
        string menu = Read(debugRoot, "../DebugTools/DebugMenu.AgentControl.cs");
        Require(operations, "internal const string ActionPrefix = \"action.\";");
        RequireOrdered(operations,
            "request.Operation.StartsWith(ActionPrefix",
            "Action(request, request.Operation.Substring(ActionPrefix.Length))");
        Require(menu, "\"session.host\"");
        Require(menu, "\"session.join\"");
        Require(menu, "\"session.terminate\"");
        Require(menu, "SessionActionNames.Contains(name, StringComparer.Ordinal)");
        Require(menu, "SessionActivationOutcomeCode.AwaitingNativeSpawn");
        Require(menu, "SessionActivationOutcomeCode.AwaitingClientMaterial");
        RequireAbsent(menu, "operationPrefix", "Debug action routing must reuse ActionPrefix.");
        Require(!AgentControlOperationsSourceSaysActionReplaySafe(operations),
            "Action operations must not be replay-safe.");
        return 3;
    }

    private static int VerifyTypedBoundary(string debugRoot)
    {
        string menu = Read(debugRoot, "../DebugTools/DebugMenu.AgentControl.cs");
        string session = Read(debugRoot, "../DebugTools/DebugMenu.AgentSessionActions.cs");
        string dependencies = Read(debugRoot, "DebugRuntimeDependencies.cs");
        string bootstrap = Read(
            debugRoot, "../Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");
        Require(menu, "ISessionActivationPort activation");
        Require(session, "activation.TryBeginHost(");
        Require(session, "activation.TryBeginClient(");
        Require(session, "activation.TryTerminate()");
        Require(dependencies, "ISessionActivationPort _sessionActivation");
        Require(dependencies, "TryGetSessionActivation(");
        Require(bootstrap, "ISessionActivationPort sessionActivation");
        return 7;
    }

    private static int VerifyFullControlBoundaries(string debugRoot)
    {
        string menu = Read(debugRoot, "../DebugTools/DebugMenu.AgentControl.cs");
        string session = Read(debugRoot, "../DebugTools/DebugMenu.AgentSessionActions.cs");
        string queries = Read(debugRoot, "../DebugTools/DebugMenu.AgentQueries.cs");
        string contracts = Read(
            debugRoot,
            "../Multiplayer/Integration/Runtime/SessionActivationContracts.cs");
        Require(session, "MultiplayerRuntimeBootstrap.TryLoadHostSave(");
        Require(session, "SteamLobby.CreateLobby(");
        Require(session, "SteamLobby.TryJoinLobby(");
        Require(session, "artifactId");
        Require(session, "SessionTransportKind.Steam");
        Require(session, "args.artifactId is required when args.transport is 'steam'.");
        Require(session, "AgentSessionOperationState.Cancel();");
        Require(queries, "\"save_artifacts\"");
        Require(queries, "MultiplayerRuntimeBootstrap.TryReadSessionActivation(");
        Require(queries, "MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(");
        Require(queries, "MultiplayerRuntimeBootstrap.TryReadSaveArtifactCatalog(");
        Require(queries, "activationState");
        Require(queries, "artifactId");
        RequireOrdered(queries,
            "[\"transport\"] = TransportName(status.Transport)",
            "[\"lobbyCode\"] = CurrentLobbyCode()",
            "[\"worldLoadPhase\"] = runtime.WorldLoad.Phase.ToString()");
        Require(queries, "using ONI_Together.Multiplayer.Integration.Transport.Steamworks;");
        Require(queries, "private static JToken CurrentLobbyCode()");
        Require(queries, "SteamLobby.InLobby");
        Require(queries, "SteamLobby.CurrentLobby.m_SteamID");
        Require(queries, "CultureInfo.InvariantCulture");
        Require(queries, "JValue.CreateNull()");
        Require(queries, "[\"failed\"]");
        Require(contracts, "AwaitingSteamLobby");
        return 15;
    }

    private static bool AgentControlOperationsSourceSaysActionReplaySafe(
        string source)
    {
        int index = source.IndexOf("internal static bool IsReplaySafe",
            StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException(
            "Agent control replay-safety method is missing.");
        int end = source.IndexOf("private AgentControlResponse Capabilities",
            index, StringComparison.Ordinal);
        string method = end < 0 ? source[index..] : source[index..end];
        return method.Contains("ActionPrefix", StringComparison.Ordinal)
            || method.Contains("action.", StringComparison.Ordinal);
    }

    private static int CountForbiddenNames(string debugRoot)
    {
        int count = 0;
        foreach (string path in Directory.EnumerateFiles(
                     debugRoot, "*", SearchOption.AllDirectories))
        {
            if (!File.Exists(path)) continue;
            string source = File.ReadAllText(path);
            foreach (string name in ForbiddenDebugTypeNames)
                count += Count(source, name);
        }
        if (count != 0)
            throw new InvalidOperationException(
                "DebugTools contains forbidden production type names.");
        return count;
    }

    private static string Read(string debugRoot, string relativePath)
    {
        string path = Path.GetFullPath(Path.Combine(debugRoot, relativePath));
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static int Count(string source, string token)
    {
        int count = 0;
        for (int offset = 0; ; )
        {
            int index = source.IndexOf(token, offset, StringComparison.Ordinal);
            if (index < 0) return count;
            count++;
            offset = index + token.Length;
        }
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Debug action contract is missing: " + token);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void RequireAbsent(string source, string token, string detail)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(detail + ": " + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "Debug action contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
