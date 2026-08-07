using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class ClientNativeWorldRebindContractTests
{
    private static void ProductionReconnectOwnerWiringIsTypedAndClosed()
    {
        string activationSource = Source(
            "Multiplayer/Integration/Runtime/ProductionClientReconnectActivation.cs");
        string controlFactorySource = Source(
            "Multiplayer/Integration/Transport/ProductionSessionFactory.cs");
        string ownerSource = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs");
        string compositionSource = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string bridgeSource = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string controlSource = Source(
            "Multiplayer/Integration/Transport/GenerationControl.cs");
        string rootSource = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");

        RequireActivationSlotWiring(activationSource);
        RequireReconnectInputsFactoryWiring(activationSource);
        RequireControlFactoryWiring(controlFactorySource);
        RequireOwnerSlotAndPublicationWiring(ownerSource, compositionSource);
        RequireControlPublicationRoute(
            controlFactorySource, controlSource, bridgeSource, rootSource);
        RequireProductionFactoryConstructionIsReal();
        ReconnectOwnerReleaseGateIsTypedAndFailClosed();
    }

    private static void RequireActivationSlotWiring(string source)
    {
        string activationSlot = Type(
            source, "ProductionClientReconnectActivationSlot");
        Require(activationSlot, ": IClientReconnectActivation");
        string bind = Method(activationSlot, "Bind");
        RequireOrdered(bind,
            "IClientReconnectActivation activation",
            "if (activation == null)",
            "lock (_gate)",
            "if (_active != null)",
            "throw new InvalidOperationException(",
            "_active = activation");
        string activate = Method(activationSlot, "TryActivate");
        RequireOrdered(activate,
            "IClientReconnectActivation active",
            "lock (_gate) active = _active",
            "return active != null && active.TryActivate();");

        string publicationSlot = Type(
            source, "ProductionClientSessionRuntimePublicationSlot");
        Require(publicationSlot, ": IClientSessionRuntimePublication");
        string publicationBind = Method(publicationSlot, "Bind");
        RequireOrdered(publicationBind,
            "IClientSessionRuntimePublication publication",
            "if (publication == null)",
            "lock (_gate)",
            "if (_active != null)",
            "throw new InvalidOperationException(",
            "_active = publication");
        string publish = Method(publicationSlot, "Publish");
        RequireOrdered(publish,
            "ClientSessionStart start",
            "ClientSessionRuntime runtime",
            "IClientSessionRuntimePublication active",
            "lock (_gate) active = _active",
            "if (active == null)",
            "active.Publish(start, runtime);");
    }

    private static void RequireReconnectInputsFactoryWiring(string source)
    {
        string factory = Type(
            source, "ProductionClientReconnectActivationInputsFactory");
        Require(factory, ": IClientReconnectActivationInputsFactory");
        string constructor = Constructor(factory);
        RequireOrdered(constructor,
            "SealedArtifactLifecycle artifacts",
            "IProductionNativeRuntime nativeRuntime",
            "LifecycleRegistry lifecycles",
            "ICanonicalDeterministicStatePort deterministicState",
            "SyncRegistry executions",
            "ProposalRegistry proposals",
            "IClientNativeWorldRebindProof nativeWorldProof",
            "IClientAppliedCheckpointStore checkpointStore",
            "_artifacts = artifacts",
            "_nativeRuntime = nativeRuntime",
            "_lifecycles = lifecycles",
            "_deterministicState = deterministicState",
            "_executions = executions",
            "_proposals = proposals",
            "_nativeWorldProof = nativeWorldProof",
            "_checkpointStore = checkpointStore");
        string create = Method(factory, "Create");
        RequireOrdered(create,
            "IClientReconnectActivationInputs Create(",
            "AuthenticatedClientSessionProjectionSlot projections",
            "IClientLiveRebindFactory runtimeFactory",
            "return new ProductionClientReconnectActivationInputs(",
            "_artifacts",
            "_nativeRuntime",
            "_lifecycles",
            "_deterministicState",
            "_executions",
            "_proposals",
            "_nativeWorldProof",
            "_checkpointStore",
            "runtimeFactory");

        string inputs = Type(
            source, "ProductionClientReconnectActivationInputs");
        Require(inputs, ": IClientReconnectActivationInputs");
        string read = Method(inputs, "TryRead");
        RequireOrdered(read,
            "out AuthenticatedClientSessionProjection projection",
            "out CanonicalSnapshot snapshot",
            "out SnapshotLoadCoordinator loader",
            "out ClientWorldLoadFence worldLoadFence",
            "out IClientNativeWorldRebindProof nativeWorldProof",
            "out IClientAppliedCheckpointStore checkpointStore",
            "out IClientLiveRebindFactory runtimeFactory");
        RequireOrdered(read,
            "_projections.TryCapture(out projection)",
            "projection.Admission.Mode != AdmissionMode.Reconnect",
            "_artifacts.TryReadPublished(",
            "snapshot = artifact.Snapshot",
            "nativeWorldProof = _nativeWorldProof",
            "checkpointStore = _checkpointStore",
            "runtimeFactory = _runtimeFactory");
    }

    private static void RequireControlFactoryWiring(string source)
    {
        string factory = Type(source, "ProductionSessionControlFactory");
        Require(factory,
            "private readonly ProductionClientReconnectActivationSlot "
                + "_reconnectActivation;");
        Require(factory,
            "private readonly IClientReconnectActivationInputsFactory "
                + "_reconnectInputs;");
        Require(factory,
            "private readonly IClientSessionRuntimePublication _publication;");

        string constructor = Constructor(factory);
        RequireOrdered(constructor,
            "ProductionClientReconnectActivationSlot reconnectActivation",
            "IClientReconnectActivationInputsFactory reconnectInputs",
            "IClientSessionRuntimePublication publication",
            "_reconnectActivation = reconnectActivation",
            "_reconnectInputs = reconnectInputs",
            "_publication = publication");
        string bootstrap = Method(factory, "PrepareBootstrap");
        RequireOrdered(bootstrap,
            "new AuthenticatedControlBootstrap(",
            "inputs ?? throw new ArgumentNullException(nameof(inputs))",
            "_nativeTransports");

        string activate = Method(factory, "ActivateGeneration");
        RequireOrdered(activate,
            "var clientFactory = commandPlane.SessionFactories.Client",
            "var reconnectActivation = new ProductionClientReconnectActivation(",
            "_reconnectInputs.Create(bootstrap.ClientProjections, clientFactory)",
            "_publication);",
            "_reconnectActivation.Bind(reconnectActivation)",
            "ReconnectActivation = _reconnectActivation",
            "ReconnectActivationInstance = reconnectActivation",
            "catch",
            "reconnectActivation.Close();",
            "_reconnectActivation.ClearExact(reconnectActivation);",
            "commandPlane.ReleaseUnpublished();",
            "bootstrap.AbortPreparedGeneration(inputs.CanonicalGeneration);");
        RequireAbsent(activate,
            "new ProductionClientReconnectActivationInputsFactory(");
    }

    private static void RequireOwnerSlotAndPublicationWiring(
        string ownerSource, string compositionSource)
    {
        string owner = Type(ownerSource, "ProductionGenerationOwnerBundle");
        Require(owner,
            "internal ProductionClientReconnectActivationSlot "
                + "ClientReconnectActivation");
        Require(owner,
            "internal ProductionClientSessionRuntimePublicationSlot "
                + "ClientPublication");
        Require(owner,
            "internal IClientReconnectActivationInputsFactory "
                + "ClientReconnectInputsFactory");
        Require(owner,
            "internal ProductionSessionControlFactory SessionControlFactory");
        string constructor = Constructor(owner);
        RequireOrdered(constructor,
            "ClientSessionPorts clientPorts",
            "ProductionClientReconnectActivationSlot clientReconnectActivation",
            "ProductionClientSessionRuntimePublicationSlot clientPublication",
            "IClientReconnectActivationInputsFactory clientReconnectInputsFactory",
            "ProductionSessionControlFactory sessionControlFactory",
            "ClientPorts = clientPorts",
            "ClientReconnectActivation = clientReconnectActivation",
            "ClientPublication = clientPublication",
            "ClientReconnectInputsFactory = clientReconnectInputsFactory",
            "SessionControlFactory = sessionControlFactory");

        string prepare = Method(compositionSource, "PrepareOwners");
        RequireOrdered(prepare,
            "var clientSessionPorts = new ClientSessionPorts(",
            "new ProductionClientNativeWorldRebindPort(",
            "new ProductionGenerationOwnerBundle(",
            "clientSessionPorts",
            "clientReconnectActivation",
            "clientPublication",
            "clientReconnectInputsFactory",
            "sessionControlFactory");
        RequireOrdered(prepare,
            "var clientReconnectActivation =",
            "new ProductionClientReconnectActivationSlot();",
            "var clientPublication =",
            "new ProductionClientSessionRuntimePublicationSlot();",
            "var clientReconnectInputsFactory =",
            "new ProductionClientReconnectActivationInputsFactory(",
            "preRoot.Generation.Artifacts",
            "preRoot.Protocol.NativeRuntime",
            "preRoot.Identities.Lifecycles",
            "state",
            "preRoot.Protocol.Catalogs.Executions",
            "preRoot.Protocol.Catalogs.Proposals",
            "clientSessionPorts.NativeWorldRebind",
            "checkpointStore",
            "worldLoadLifecycle);");
        RequireOrdered(prepare,
            "var sessionControlFactory = new ProductionSessionControlFactory(",
            "preRoot.Generation.Termination",
            "new NativeTransportFactory()",
            "clientReconnectActivation",
            "clientReconnectInputsFactory",
            "clientPublication);");
        string bindRoot = Method(compositionSource, "BindRoot");
        RequireOrdered(bindRoot,
            "preRoot.Generation.CanonicalWire.BindRoot(root)",
            "owners.WorldActivation.Bind(root.WorldLoadDispatchGate)",
            "owners.ClientPublication.Bind(root)");
    }

    private static void RequireControlPublicationRoute(
        string controlFactorySource,
        string controlSource,
        string bridgeSource,
        string rootSource)
    {
        string control = Type(controlSource, "ProductionSessionControl");
        Require(control, "internal IClientReconnectActivation ReconnectActivation");
        string advance = Method(control, "AdvanceClientAfterPump");
        RequireOrdered(advance,
            "ClientSessionActivationAdvanceResult result = ClientActivation.Advance();",
            "if (!activationReady)",
            "return ReconnectActivation.TryActivate() || activationReady;");

        string bridge = Type(bridgeSource, "ProductionSessionLifecycleBridge");
        string activate = Method(bridge, "TryActivateClient");
        RequireOrdered(activate,
            "if (!IsClientIdentity(localAuthority))",
            "lock (_gate)",
            "if (_clientPreloads.HasActiveSession)",
            "AuthenticatedControlBootstrap bootstrap = _pendingClientBootstrap",
            "?? _clientPreloads.PrepareBootstrap();",
            "if (!_clientPreloads.TryReadAuthenticatedPreload(",
            "out AuthenticatedClientSessionPreload preload",
            "out IArtifactCurrentness currentness)",
            "currentness?.IsCurrent != true",
            "var material = new ClientSnapshotAssemblyMaterial(",
            "CanonicalGenerationInputs controlInputs =",
            "_clientControls.Create(preload);",
            "var request = new ClientAssemblyRequest(",
            "_activeRuntime = _coordinator.AssembleClient(",
            "request, _clientActivation);",
            "_pendingClientBootstrap = null;",
            "return RuntimeSessionActivationResult.Applied;");
        RequireAbsent(activate, "_clientReconnect");

        string root = Type(rootSource, "MultiplayerPersistentRoot");
        Require(root, "IClientSessionRuntimePublication");
        string publish = Method(root, "Publish");
        RequireOrdered(publish,
            "ClientSessionStart start",
            "ClientSessionRuntime runtime",
            "_random.RestoreCanonicalSnapshotState(",
            "WorldLoadDispatchGate.BindClientGeneration(",
            "_planes.ClientSessions.Bind(runtime)");
        RequireAbsent(publish, "ClientSessionRuntimeFactory");
    }

    private static void RequireProductionFactoryConstructionIsReal()
    {
        string repositoryRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        var files = Directory.EnumerateFiles(repositoryRoot, "*.cs",
                SearchOption.AllDirectories)
            .Where(path => !path.Contains("HeadlessTests", StringComparison.Ordinal))
            .ToArray();

        var inputFactoryCreates = files
            .SelectMany(path => Parse(File.ReadAllText(path))
                .DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Where(create => create.Type.ToString()
                    == "ProductionClientReconnectActivationInputsFactory")
                .Select(create => (Path: path, Create: create)))
            .ToArray();
        Require(inputFactoryCreates.Length == 1,
            "production must construct exactly one typed reconnect input source "
                + "factory; found " + inputFactoryCreates.Length);
        string inputFactoryArguments = inputFactoryCreates[0].Create.ArgumentList
            ?.ToString() ?? string.Empty;
        ArgumentListSyntax? inputFactoryArgumentList =
            inputFactoryCreates[0].Create.ArgumentList;
        Require(inputFactoryArgumentList != null
                && inputFactoryArgumentList.Arguments.Count == 9,
            "typed reconnect input source factory must receive all nine "
                + "production dependencies");
        foreach (string keyword in new[]
                 { "artifact", "native", "lifecycle", "state", "execution",
                   "proposal", "proof", "checkpoint", "world" })
        {
            Require(inputFactoryArguments.Contains(keyword,
                    StringComparison.OrdinalIgnoreCase),
                "typed reconnect input source factory wiring lost dependency: "
                    + keyword);
        }

        var controlFactoryCreates = files
            .SelectMany(path => Parse(File.ReadAllText(path))
                .DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Where(create => create.Type.ToString()
                    == "ProductionSessionControlFactory")
                .Select(create => (Path: path, Create: create)))
            .ToArray();
        Require(controlFactoryCreates.Length == 1,

            "production must construct exactly one typed  session control "
                + "factory; found " + controlFactoryCreates.Length);
        var controlFactoryCreate = controlFactoryCreates[0].Create;
        ArgumentListSyntax? controlFactoryArgumentList =
            controlFactoryCreate.ArgumentList;
        Require(controlFactoryArgumentList != null
                && controlFactoryArgumentList.Arguments.Count == 5,
            "typed  session control factory must receive termination, native "
                + "transport, activation slot, input factory, and publication");
        string controlFactoryArguments = controlFactoryArgumentList!.ToString();
        foreach (string keyword in new[]
                 { "termination", "native", "reconnect", "publication" })
        {
            Require(controlFactoryArguments.Contains(keyword,
                    StringComparison.OrdinalIgnoreCase),
                "typed  session control factory wiring lost dependency: "
                    + keyword);
        }
    }

    private static void ProductionActivationUsesOneReconnectProjectionThenLiveDispatch()
    {
        string root = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        var calls = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("HeadlessTests", StringComparison.Ordinal))
            .SelectMany(path => Parse(File.ReadAllText(path))
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call => IsInvocationNamed(call, "CreateReconnectRebindStart"))
                .Select(call => (Path: path, Call: call)))
            .ToArray();
        if (calls.Length == 0)
            throw Failure(
                "BLOCKED: typed rebind seam exists but no production activation "
                + "calls CreateReconnectRebindStart");
        Require(calls.Length == 1,
            "production must call CreateReconnectRebindStart exactly once; "
                + "found " + calls.Length);

        InvocationExpressionSyntax reconnect = calls[0].Call;
        MethodDeclarationSyntax caller = reconnect.Ancestors().OfType<MethodDeclarationSyntax>()
            .FirstOrDefault()
            ?? throw Failure(
                "CreateReconnectRebindStart must be owned by a production method");
        string callerSource = caller.ToFullString();
        InvocationExpressionSyntax[] liveCalls = caller.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(call => IsInvocationNamed(call, "CreateLiveRebind"))
            .ToArray();
        Require(liveCalls.Length == 1,
            "the reconnect production caller must dispatch CreateLiveRebind "
                + "exactly once; found " + liveCalls.Length);
        Require(callerSource.IndexOf("CreateReconnectRebindStart", StringComparison.Ordinal)
                < callerSource.IndexOf("CreateLiveRebind", StringComparison.Ordinal),
            "production reconnect caller must create the rebind start before "
                + "dispatching CreateLiveRebind");

        string reconnectText = reconnect.ToFullString();
        string reconnectReceiver = reconnect.Expression is MemberAccessExpressionSyntax member
            ? member.Expression.ToString() : string.Empty;
        Require(reconnectReceiver.Contains("projection", StringComparison.OrdinalIgnoreCase),
            "reconnect start must be created from the authenticated projection");
        Require(reconnect.ArgumentList.Arguments.Count == 5,
            "reconnect projection caller must pass snapshot, loader, fence, "
                + "native proof, and checkpoint store");
        Require(reconnectText.Contains("proof", StringComparison.OrdinalIgnoreCase),
            "reconnect projection caller must pass the native-world proof");
        Require(reconnectText.Contains("checkpoint", StringComparison.OrdinalIgnoreCase),
            "reconnect projection caller must pass the persisted checkpoint store");

        VariableDeclaratorSyntax? start = reconnect.Ancestors()
            .OfType<VariableDeclaratorSyntax>().FirstOrDefault();
        Require(start != null,
            "reconnect start must be retained in a named ClientSessionStart "
                + "before live dispatch");
        Require(liveCalls[0].ArgumentList.Arguments.Count == 1,
            "CreateLiveRebind must consume the exact reconnect start");
        Require(liveCalls[0].ArgumentList.Arguments[0].Expression.ToString()
                == start!.Identifier.ValueText,
            "CreateLiveRebind must consume the same projection-produced start");

        foreach (string forbidden in new[] { "ClientSnapshotAssemblyMaterial",
            "CreatePreload(", "CreateStart(", "AssembleClient(", "AssembeClient(",
            "BeginNativeLoad", "SaveLoader", "fallback", "Fallback" })
            RequireAbsent(callerSource, forbidden);
    }

    private static bool IsInvocationNamed(InvocationExpressionSyntax invocation,
        string methodName)
    {
        return invocation.Expression switch
        {
            MemberAccessExpressionSyntax member
                => member.Name.Identifier.ValueText == methodName,
            IdentifierNameSyntax identifier
                => identifier.Identifier.ValueText == methodName,
            _ => false
        };
    }
}
