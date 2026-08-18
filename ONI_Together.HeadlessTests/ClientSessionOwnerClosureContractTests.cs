using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientSessionOwnerClosureContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientSessionOwnerClosureIsFailClosed();
            Console.WriteLine("PASS client session owner closure contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client session owner closure contract: " + error);
            return 1;
        }
    }

    internal static void ClientSessionOwnerClosureIsFailClosed()
    {
        AuthenticatedInputStopsAtPreloadBoundary();
        ClientAssemblyCreatesGenerationBoundLoader();
        PersistentClientSlotIsUniqueAndInjected();
        ClientCompletionBindingIsExactAndTeardownIsOrdered();
    }

    private static void AuthenticatedInputStopsAtPreloadBoundary()
    {
        string projection = Source(
            "Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs");
        string projectionType = Type(projection,
            "AuthenticatedClientSessionProjection");
        string preload = Type(projection, "AuthenticatedClientSessionPreload");
        string createPreload = Method(projectionType, "CreatePreload");

        RequireOrdered(createPreload,
            "if (snapshot == null)",
            "if (snapshotGeneration.Value <= 0)",
            "ValidateSnapshot(snapshot);",
            "SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;",
            "if (snapshotGeneration.Value != transfer.SnapshotGeneration.Value)",
            "return new AuthenticatedClientSessionPreload(");
        RequireOrdered(Method(preload, "CreateStart"),
            "Projection.CreateStart(",
            "loader ?? throw new ArgumentNullException(nameof(loader))",
            "worldLoadFence");

        string source = Source(
            "Multiplayer/Integration/Runtime/SessionMaterializationSources.cs");
        string preloadSource = Type(source, "ClientSessionStartSource");
        string constructor = Constructor(preloadSource,
            "SealedArtifactLifecycle");
        Require(constructor, "IAuthenticatedClientSessionProjectionSource projections");
        RequireAbsent(constructor, "SnapshotLoadCoordinator");
        RequireAbsent(constructor, "ClientWorldLoadFence");
        RequireAbsent(preloadSource, "TryReadAuthenticatedStart");
        RequireOrdered(Method(preloadSource, "TryReadAuthenticatedPreload"),
            "preload = null;",
            "currentness = null;",
            "_artifacts.TryReadPublished(out SealedCanonicalArtifact artifact)",
            "AuthenticatedClientSessionProjection projection;",
            "projection = _projections.Capture();",
            "projection.CreatePreload(",
            "artifact.Snapshot,",
            "artifact.SnapshotGeneration",
            "new ArtifactCurrentness(artifact)",
            "return currentness.IsCurrent;");

        string bridge = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string preloadInterface = Type(bridge, "IClientSessionPreloadSource");
        Require(preloadInterface,
            "bool TryReadAuthenticatedPreload(");
        RequireAbsent(preloadInterface, "SnapshotLoadCoordinator");
        RequireAbsent(preloadInterface, "ClientWorldLoadFence");
    }

    private static void ClientAssemblyCreatesGenerationBoundLoader()
    {
        string simulation = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationSimulationFactory.cs");
        string material = Type(simulation, "ClientSnapshotAssemblyMaterial");
        Require(material, "AuthenticatedClientSessionPreload preload");
        Require(material, "CanonicalEpochGeneration CanonicalGeneration");
        RequireOrdered(Method(Type(simulation,
            "ProductionGenerationSimulationFactory"), "CreateClientOwner"),
            "ClientSnapshotAssemblyMaterial material",
            "RequireCatalogs(",
            "material.Snapshot.DeterministicState.SchedulerState",
            "CreateClientState(",
            "material.CanonicalGeneration",
            "material.Snapshot.DeterministicState.RandomState");
        Require(Method(Type(simulation, "ProductionGenerationSimulationFactory"),
            "CreateClientState"), "ClientSnapshotAssemblyMaterial material");

        string coordinator = Source(
            "Multiplayer/Integration/Runtime/GenerationAssemblyCoordinator.cs");
        string request = Type(Source(
            "Multiplayer/Integration/Runtime/GenerationAssemblyContracts.cs"),
            "ClientAssemblyRequest");
        Require(request, "ClientSnapshotAssemblyMaterial material");
        string client = Method(Type(coordinator,
            "GenerationAssemblyCoordinator"), "AssembleClient",
            "ClientAssemblyRequest", "IClientSnapshotActivationFactory");
        RequireOrdered(client,
            "_simulations.CreateClientOwner(request.Material)",
            "clientActivation.Create(request.Material, simulation)",
            "activation.Start.Epoch.SnapshotGeneration",
            "_controls.PrepareGeneration(",
            "_commandPlanes.Create(");
        RequireOrdered(client,
            "_controls.PrepareGeneration(",
            "_commandPlanes.Create(",
            "_controls.ActivateGeneration(");
        RequireAbsent(client, "new SnapshotLoadCoordinator");
        RequireAbsent(client, "new ClientSessionStartSource");
        RequireAbsent(client, "default(SnapshotLoadCoordinator)");
        RequireAbsent(client, "fallback");
        RequireAbsent(client, "Fallback");

        string loaderFactory = Source(
            "Multiplayer/Integration/Runtime/ProductionClientSnapshotLoaderFactory.cs");
        string create = Method(Type(loaderFactory,
            "ProductionClientSnapshotLoaderFactory"), "Create");
        RequireOrdered(create,
            "if (inputs == null)",
            "inputs.State.DeterministicState",
            "as CanonicalDeterministicStatePort",
            "deterministic.CreatePostNativeRestorePort()",
            "new CanonicalSnapshotRestorePort(",
            "new SnapshotLoadCoordinator(");
        RequireAbsent(create, "default");
        RequireAbsent(create, "fallback");
        RequireAbsent(create, "Fallback");

        string activationFactory = Type(loaderFactory,
            "ProductionClientSnapshotActivationFactory");
        string activation = Method(activationFactory, "Create");
        RequireOrdered(activation,
            "if (material == null)",
            "if (simulation == null)",
            "simulation.CanonicalGeneration != material.CanonicalGeneration",
            "ProductionClientSnapshotLoaderFactory.Create(",
            "simulation.DeterministicState",
            "new ClientWorldLoadFence(",
            "_worldLoads.BindClient(material.CanonicalGeneration, worldLoadFence)",
            "material.Preload.CreateStart(",
            "new ClientSnapshotActivation(");
        RequireOrdered(activation,
            "catch",
            "_worldLoads.ClearClientExact(material.CanonicalGeneration)",
            "throw;");
        RequireAbsent(activation, "default");
        RequireAbsent(activation, "fallback");
        RequireAbsent(activation, "Fallback");
    }

    private static void PersistentClientSlotIsUniqueAndInjected()
    {
        string root = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string planes = Method(Type(root,
            "ProductionPersistentRootComposition"), "CreatePersistentPlanes");
        Require(planes, "var clientSlot = new ClientSessionSlot();");
        Require(planes, "clientSlot,");
        int rootSlotCount = Parse(planes).DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Count(node => node.Type.ToString() == "ClientSessionSlot");
        Require(rootSlotCount == 1,
            "persistent root must be the sole ClientSessionSlot constructor");
        RequireOrdered(planes,
            "var clientSlot = new ClientSessionSlot();",
            "new MultiplayerCommandPlanes(",
            "clientSlot,",
            "clientSlot,",
            "clientSlot,",
            "clientSlot,");

        string factory = Source(
            "Multiplayer/Integration/Runtime/ProductionCommandPlaneFactory.cs");
        string factoryType = Type(factory, "ProductionCommandPlaneFactory");
        string constructor = Constructor(factoryType, "ClientSessionSlot");
        RequireOrdered(constructor,
            "ClientSessionSlot clientSlot",
            "_clientSlot = clientSlot ?? throw new ArgumentNullException(nameof(clientSlot));");
        string create = Method(factoryType, "Create");
        RequireAbsent(create, "new ClientSessionSlot");
        RequireOrdered(create,
            "new MultiplayerCommandPlanes(",
            "_clientSlot,",
            "_clientSlot,",
            "_clientSlot,",
            "_clientSlot,");
    }

    private static void ClientCompletionBindingIsExactAndTeardownIsOrdered()
    {
        string router = Source(
            "Multiplayer/Integration/Runtime/ProductionWorldLoadCompletionRouter.cs");
        string routerType = Type(router, "ProductionWorldLoadCompletionRouter");
        string bind = Method(routerType, "BindClient");
        string clear = Method(routerType, "ClearClientExact");
        // The live-fence check is the whole exclusivity rule: one bound fence at
        // a time, session-scoped. No generation ordering may be layered on top.
        // A canonical generation belongs to the host session that issued it, so
        // a joiner that has already hosted three of its own is legitimately
        // handed generation 1 by somebody else's fresh host. Any high-water mark
        // here refuses that join, which is the defect this pins shut.
        RequireOrdered(bind,
            "if (fence == null)",
            "if (_clientFence != null)",
            "_activeGeneration = generation",
            "_clientFence = fence;");
        RequireAbsent(bind, "_lastGeneration");
        RequireOrdered(clear,
            "if (_clientFence == null || _activeGeneration != generation)",
            "_activeGeneration = default",
            "_clientFence = null;");

        string coordinator = Source(
            "Multiplayer/Integration/Runtime/GenerationAssemblyCoordinator.cs");
        string client = Method(Type(coordinator,
            "GenerationAssemblyCoordinator"), "AssembleClient",
            "ClientAssemblyRequest", "IClientSnapshotActivationFactory");
        RequireOrdered(client,
            "clientActivation.Create(request.Material, simulation)",
            "_sessionFactories.Install(factories)",
            "publication.Commit()");
        string rollback = Method(Type(coordinator,
            "GenerationAssemblyCoordinator"), "RollBackUnpublished");
        RequireOrdered(rollback,
            "rollback.Runtime.ClientActivation?.ClearExact();",
            "_loop.ClearExact(rollback.Generation)",
            "_sessionFactories.ClearExact(rollback.Generation)",
            "rollback.Runtime.Simulation?.Dispose();");
        string terminate = Method(Type(coordinator,
            "GenerationAssemblyCoordinator"), "TerminateSession");
        // Every step from the loop detach onwards runs through Release, so one
        // failing step cannot skip the rest: the two ClearExact calls used to
        // sit outside that chain, and a throw from either left the loop slot
        // detached with a native plan still armed, which no later tick survives.
        RequireOrdered(terminate,
            "active.ClientActivation?.ClearExact();",
            "_loop.BeginTerminating(generation)",
            "Exception primary = null;",
            "Release(ref primary, () => _loop.ClearExact(generation));",
            "Release(ref primary, () => _sessionFactories.ClearExact(generation));",
            "Release(ref primary, () => active.Simulation.Dispose());");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Client session owner source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<TypeDeclarationSyntax>().Single()
            .Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();

    private static string Method(
        string type,
        string methodName,
        params string[] parameterTypes)
        => Parse(type).DescendantNodes().OfType<TypeDeclarationSyntax>().Single()
            .Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName
                && node.ParameterList.Parameters
                    .Select(parameter => parameter.Type?.ToString() ?? string.Empty)
                    .SequenceEqual(parameterTypes, StringComparer.Ordinal))
            .ToFullString();

    private static string Constructor(string type, string parameterType)
        => Parse(type).DescendantNodes().OfType<TypeDeclarationSyntax>().Single()
            .Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString() == parameterType)).ToFullString();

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
                "Client session owner contract is missing: " + token);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(
                "Client session owner contract is missing: " + message);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Client session owner contract contains forbidden token: " + token);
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
                    "Client session owner contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
