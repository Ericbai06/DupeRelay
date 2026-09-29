using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;
using ONI_Together.Multiplayer.Integration.Transport.Native.Lan;

namespace ONI_Together.HeadlessTests;

internal static class SessionActivationOwnerContractTests
{
    private const int FrozenSessionStateCount = 8;
    private const long UnassignedSessionEpoch = 0L;
    private const long FirstConnectionGeneration = 1L;
    private const ulong HostCarrierSenderId = 1UL;
    private const int ExpectedNativeWorldLoadCallerCount = 1;

    internal static int RunCli()
    {
        try
        {
            int states = VerifyTransitionTable();
            int tableCells = CountTableCells();
            int ownerParts = VerifyRootOwnedOwner();
            int loopbackGenerations = VerifyLoopbackHostGeneration();
            int adjacentChecks = VerifyArmAndLoadBoundary();
            int hostRouteChecks = VerifyHostExactRoute();
            int steamPortChecks = VerifySteamVirtualPort();
            int hostSaveLoadChecks = VerifyHostSaveLoadCompletionCallback();
            int awaitingStates = VerifyAwaitingClientMaterial();
            Console.WriteLine(
                $"INFO activation contracts states={states}, "
                + $"state-table-cells={tableCells}, owner-parts={ownerParts}, "
                + $"loopback-first-generations={loopbackGenerations}, "
                + $"arm-load-checks={adjacentChecks}, "
                + $"host-route-checks={hostRouteChecks}, "
                + $"steam-virtual-port-checks={steamPortChecks}, "
                + $"host-save-load-checks={hostSaveLoadChecks}, "
                + $"awaiting-client-material={awaitingStates}");
            Console.WriteLine("PASS  session activation owner contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL  session activation owner contract: " + error);
            return 1;
        }
    }

    private static int VerifyTransitionTable()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        int states = Enum.GetValues<SessionState>().Length;
        Require(states == FrozenSessionStateCount,
            "session state set is not the frozen eight-state set.");
        Require(source, "private readonly SessionStateHandler[,] _handlers;");
        Require(source, "_handlers = CreateStateHandlerTable(this);");
        Require(source, "return state >= _handlers.GetLowerBound(0)");
        Require(source, "&& actionIndex >= _handlers.GetLowerBound(1)");
        Require(source, "return handler == null");
        Require(source,
            "new SessionStateHandler[\n                SessionStateCount, SessionActionCount]");
        Require(source, "SessionAction.Host");
        Require(source, "SessionAction.Join");
        Require(source, "SessionAction.Terminate");
        Require(source, "Owner?.Rejected(\"host is not accepted in this state\")");
        Require(source, "Owner?.Rejected(\"join is not accepted in this state\")");
        Require(source, "private SessionActivationOutcome DispatchHost(");
        Require(source, "private SessionActivationOutcome DispatchClient(");
        Require(source, "SessionState.ClientLoading");
        Require(source, "IClientSessionActivationObserver.OnClientReadyCommitted");
        return states;
    }

    private static int CountTableCells()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        int cells = Count(source, "handlers[(int)SessionState.Idle");
        cells += Count(source, "AddTerminate(handlers");
        Require(source, "public override SessionActivationOutcome HandleClient(");
        return cells + 1;
    }

    private static int VerifyRootOwnedOwner()
    {
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        Require(composition, "var activation = new ProductionSessionActivationOwner(");
        Require(composition, "root.BindSessionActivation(activation);");
        Require(root, "internal ISessionActivationPort SessionActivation");
        Require(root, "internal void BindSessionActivation(ISessionActivationPort activation)");
        string[] ownerParts =
        {
            "_root", "_sessions", "_nativeRuntime", "_worldLoadLifecycle",
            "_hostReloadFence", "_snapshotGenerations", "_snapshotArtifacts",
            "_worldLoads", "_runtime"
        };
        foreach (string part in ownerParts)
        {
            if (part == "_runtime")
            {
                Require(owner, "private GenerationRuntime _runtime");
                continue;
            }
            Require(owner, "private readonly " + TypeForField(part, owner));
        }
        RequireOrdered(composition,
            "root,\n                owners.SessionLifecycle",
            "preRoot.Protocol.NativeRuntime",
            "owners.WorldLoadLifecycle",
            "owners.HostReloadFence",
            "owners.SnapshotGenerations",
            "preRoot.Identities.WorldLoadCompletions",
            "preRoot.Protocol.NativeRuntime.SnapshotArtifacts",
            "preRoot.Protocol.NativeRuntime.WorldLoads");
        return ownerParts.Length;
    }

    private static string TypeForField(string field, string source)
    {
        int index = source.IndexOf("private readonly ", StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = source.IndexOf(';', index);
            string declaration = end < 0
                ? source[index..]
                : source[index..end];
            if (declaration.Contains(field, StringComparison.Ordinal))
                return declaration.Replace("private readonly ", string.Empty,
                    StringComparison.Ordinal).Trim();
            index = source.IndexOf("private readonly ", index + 1,
                StringComparison.Ordinal);
        }
        throw new InvalidOperationException("Missing owner field: " + field);
    }

    private static int VerifyLoopbackHostGeneration()
    {
        var directory = new NetworkSessionTransportDirectory();
        var ingress = new NativeIngress(new NoopWireIngress());
        var factory = new NativeTransportFactory();
        Require(factory.TryCreateHost(
                ingress,
                new LoopbackHostTransportConfiguration(UnassignedSessionEpoch),
                out INativeTransportLifecycle lifecycle),
            "Loopback host factory branch did not produce a lifecycle.");
        Require(lifecycle.TryStartHost(
                new LoopbackHostTransportConfiguration(
                    UnassignedSessionEpoch), directory),
            "Loopback host lifecycle did not start.");
        Require(directory.TryResolveClientHostCarrier(
                out NativeTransportCarrier carrier),
            "Loopback host did not register a local carrier.");
        Require(carrier.Identity.ConnectionGeneration
                == FirstConnectionGeneration,
            "Loopback host did not receive the first positive generation.");
        Require(carrier.Identity.SenderIsHost
                && carrier.Identity.AuthenticatedSenderId == HostCarrierSenderId,
            "Loopback host identity shape is not canonical.");
        lifecycle.Stop();
        return 1;
    }

    private static int VerifyArmAndLoadBoundary()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string slot = Source(
            "Multiplayer/GameBridge/Native/NativeWorldLoadOperationSlot.cs");
        Require(owner, "_worldLoads.Load(");
        RequireOrdered(slot,
            "Arm(request);",
            "succeeded = InvokeNativeLoad(request, artifacts);");
        RequireOrdered(slot,
            "if (request.Kind == NativeWorldLoadKind.GeneratedWorld)",
            "RequireCompletedLoad(request);");
        // The session world goes to a folder the session owns. Writing it to
        // the active save path took the host's chosen colony, and on a joiner
        // took whichever colony that player had last opened.
        RequireOrdered(slot,
            "byte[] bytes = artifacts.ReadAllBytes(request.Artifact);",
            "string path = ResolveSessionSavePath();",
            "File.WriteAllBytes(path, bytes);",
            "SaveLoader.SetActiveSaveFilePath(path);",
            "LoadingOverlay.Load(LoadSnapshotWorld);",
            "private static void LoadSnapshotWorld()",
            "SaveLoader.LoadScene();");
        RequireAbsent(slot, "SaveLoader.GetActiveSaveFilePath()",
            "Snapshot loading must not write over the player's active save.");
        RequireAbsent(slot, "Time.timeScale = 0f;",
            "Snapshot loading must not freeze the first simulation tick.");
        RequireAbsent(slot, "SaveLoader.Instance.Load(path)",
            "Snapshot loading must not create a nested public file-load world.");
        Require(CountProductionToken("_worldLoads.Load(")
                == ExpectedNativeWorldLoadCallerCount,
            "A second production world-load caller was introduced.");
        return 3;
    }

    private static int VerifyHostExactRoute()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string transportSelection = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.Support.cs");
        RequireOrdered(owner,
            "SetState(SessionState.HostArming",
            "_bootstrap.TryActivateHost(",
            "CreateHostTransportConfiguration(",
            "request, canonicalGeneration));",
            "CaptureLocalHostAuthority",
            "_snapshotArtifacts.Capture(",
            "SnapshotGeneration snapshotGeneration",
            "_hostReloadFence.Begin(",
            "NativeWorldLoadKind.SnapshotArtifact",
            "SetState(SessionState.HostLoading",
            "_worldLoads.Load(");
        RequireOrdered(owner,
            "WorldLoadLifecycleRole.HostCanonicalReload",
            "_hostReloadFence.MarkWorldLoaded()",
            "_hostReloadFence.BeginContinuation()",
            "_hostReloadFence.AdvanceToReloadQuorum()",
            "_hostReloadFence.AdvanceToTailReplay()",
            "_hostReloadFence.CompleteCanonicalReload()",
            "_sessions.PrepareFreshHostActivation(");
        RequireOrdered(owner,
            "_sessions.ActiveRuntime",
            "_root.TryCommitHostWorldActivation()",
            "SetState(SessionState.HostLive");
        RequireOrdered(owner,
            "CanonicalEpochGeneration canonicalGeneration =",
            "_hostCanonicalGeneration = canonicalGeneration;",
            "_bootstrap = _sessions.PrepareAuthenticatedBootstrap();",
            "_bootstrap.TryActivateHost(",
            "CreateHostTransportConfiguration(",
            "request, canonicalGeneration));",
            "_hostArtifact = _snapshotArtifacts.Capture(");
        RequireOrdered(transportSelection,
            "if (request.Transport == SessionTransportKind.Steam)",
            "return new SteamCompositeHostTransportConfiguration(",
            "new LoopbackHostTransportConfiguration(generation.Value)",
            "new SteamworksHostTransportConfiguration(",
            "generation.Value));",
            "return new CompositeHostTransportConfiguration(",
            "new LoopbackHostTransportConfiguration(generation.Value)",
            "new LiteNetHostTransportConfiguration(",
            "generation.Value));");
        Require(transportSelection,
            "private static INativeHostTransportConfiguration");
        Require(transportSelection, "SessionTransportKind.Steam");
        Require(transportSelection, "SteamCompositeHostTransportConfiguration");
        Require(transportSelection, "CompositeHostTransportConfiguration");
        Require(owner, "new NativeWorldLoadRequest(");
        Require(owner, "NativeWorldLoadKind.SnapshotArtifact");
        return 17;
    }

    private static int VerifySteamVirtualPort()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.Support.cs");
        string lobby = Source(
            "Networking/Transport/Steamworks/SteamLobby.cs");
        string debugSession = Source("DebugTools/DebugMenu.AgentSessionActions.cs");
        string presentation = Source(
            "Multiplayer/Integration/Presentation/MultiplayerLobbyDialog.cs");

        RequireOrdered(owner,
            "ushort virtualPort = SteamLobby.CurrentVirtualPort;",
            "if (virtualPort == 0)",
            "Steam lobby virtual port is unavailable.",
            "new SteamworksClientTransportConfiguration(",
            "request.SteamHostPlatformId,",
            "virtualPort,");
        RequireAbsent(owner, "virtualPort: 0",
            "Steam client configuration must not use the unspecified virtual port.");
        Require(lobby, "using System.Globalization;");
        Require(lobby,
            "public static ushort CurrentVirtualPort => _activeVirtualPort;");
        RequireOrdered(lobby,
            "public static void CreateLobby(\n            ushort virtualPort,",
            "if (virtualPort == 0)",
            "_pendingVirtualPort = virtualPort;");
        RequireOrdered(lobby,
            "WriteHostLobbyMetadata(_activeVirtualPort);",
            "private static void WriteHostLobbyMetadata(ushort virtualPort)",
            "\"virtual_port\"",
            "virtualPort.ToString(CultureInfo.InvariantCulture));");
        int joinStart = lobby.IndexOf(
            "private static void OnLobbyEntered(", StringComparison.Ordinal);
        int joinEnd = lobby.IndexOf(
            "private static bool Succeeded", joinStart, StringComparison.Ordinal);
        Require(joinStart >= 0 && joinEnd > joinStart,
            "Steam lobby join callback body was not found.");
        string join = lobby[joinStart..joinEnd];
        RequireOrdered(join,
            "\"virtual_port\"",
            "NumberStyles.None",
            "CultureInfo.InvariantCulture",
            "out ushort virtualPort",
            "virtualPort == 0",
            "Steam lobby virtual port metadata is invalid.",
            "_activeVirtualPort = virtualPort;");
        Require(debugSession, "virtualPort: request.Port");
        Require(presentation, "virtualPort: request.Port");
        return 12;
    }

    private static int VerifyHostSaveLoadCompletionCallback()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        int callbackStart = owner.IndexOf(
            "private void OnUnclaimedWorldSpawned()", StringComparison.Ordinal);
        int callbackEnd = owner.IndexOf(
            "private void CommitHostActivation()", callbackStart,
            StringComparison.Ordinal);
        Require(callbackStart >= 0 && callbackEnd > callbackStart,
            "OnUnclaimedWorldSpawned callback body was not found.");
        string callback = owner[callbackStart..callbackEnd];

        RequireOrdered(callback,
            "HostActivationRequest request;",
            "request = _pendingHostSaveLoad;",
            "_pendingHostSaveLoad = null;",
            "Game game = Game.Instance;",
            "if (game == null)",
            "SetState(SessionState.Terminated,",
            "host activation scheduler is unavailable",
            "game.StartCoroutine(",
            "BeginPendingHostAfterUnclaimedLoadNextFrame(request));");
        RequireAbsent(callback, "DebugTools.DebugMenu",
            "Release host save-load completion must not depend on DebugTools");
        RequireAbsent(callback, "DispatchHost(request)",
            "Host save-load completion must re-enter TryBeginHost");
        // The deferred activation reads the state under the gate and releases
        // it before TryBeginHost, which takes the gate itself. Holding it
        // across the call made the owner's lock reentrant over a path that can
        // end by resetting the root, inverting the order TryTerminate fixes.
        RequireOrdered(owner,
            "private IEnumerator BeginPendingHostAfterUnclaimedLoadNextFrame(",
            "yield return null;",
            "BeginPendingHostAfterUnclaimedLoad(request);",
            "private void BeginPendingHostAfterUnclaimedLoad(",
            "lock (_gate)",
            "if (_state != SessionState.Idle)",
            "SessionActivationOutcome outcome = TryBeginHost(request);",
            "if (outcome.Code != SessionActivationOutcomeCode.Rejected) return;",
            "lock (_gate) _detail = outcome.Detail;");
        return 3;
    }

    private static int VerifyAwaitingClientMaterial()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        Require(owner, "RuntimeSessionActivationResult.AwaitingClientMaterial");
        Require(owner, "SessionActivationOutcomeCode.AwaitingClientMaterial");
        Require(owner,
            "return Awaiting(\n                    SessionActivationOutcomeCode.AwaitingClientMaterial,");
        Require(bridge, "return RuntimeSessionActivationResult.AwaitingClientMaterial;");
        RequireAbsent(owner, "return FailSession(\"client material is unavailable\")",
            "AwaitingClientMaterial must not be folded into failure");
        return 1;
    }

    private static int CountProductionToken(string token)
    {
        int count = 0;
        string root = Path.Combine(FindRepositoryRoot(), "ONI_Together/Multiplayer");
        foreach (string path in Directory.EnumerateFiles(root, "*.cs",
                     SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(path);
            count += Count(source, token);
        }
        return count;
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

    private sealed class NoopWireIngress : ICanonicalWireIngress
    {
        public CanonicalWireIngressResult Receive(
            ImmutablePayload canonicalBytes,
            TrustedTransportIdentity source)
            => CanonicalWireIngressResult.Rejected;
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing production source: " + path);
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

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Activation owner contract is missing: " + token);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void RequireAbsent(
        string source, string token, string detail)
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
                    "Activation owner contract is missing or out of order: " + token);
            previous = current;
        }
    }
}
