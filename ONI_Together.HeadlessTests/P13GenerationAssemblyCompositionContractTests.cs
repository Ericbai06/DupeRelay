using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class P13GenerationAssemblyCompositionContractTests
{
    internal static int RunCli()
    {
        try
        {
            GenerationAssemblyContractsAreFailClosed();
            Console.WriteLine("PASS P13 generation assembly composition contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL P13 generation assembly composition contract: " + error);
            return 1;
        }
    }

    internal static void GenerationAssemblyContractsAreFailClosed()
    {
        GenerationSlotsBindTypedProvidersAtomicallyExactlyOnce();
        RequiredProviderDiagnosticsRemainTypedAndComplete();
        PersistentRootConsumesTheExactPreparedOwnerBundle();
        NativeLayoutAndTransportRemainHardGates();
        FreshAndClientAssemblyPreserveStageOrder();
        AssemblyFailureRollsBackBeforeRethrow();
        TerminationClearsExactGenerationAfterNativeLayoutGate();
        FreshAssemblyRequiresExclusiveJ2Tail();
    }

    private static void GenerationSlotsBindTypedProvidersAtomicallyExactlyOnce()
    {
        string slots = Type(Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs"),
            "ProductionGenerationSlots");
        string bind = Method(slots, "BindOperationalAssembly");

        Require(slots,
            "private ProductionGenerationAssemblyProviderBinding _assembly;");
        Require(bind, "ProductionGenerationAssemblyProviders providers");
        RequireOrdered(bind,
            "if (providers == null)",
            "lock (_assemblyGate)",
            "if (_assembly != null)",
            "_assembly = ProductionGenerationAssemblyProviderBinding.Create(",
            "providers",
            "new P13GenerationProcessSlots(",
            "Termination");
        Require(slots, "return _assembly != null;");

        string providersSource = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationAssemblyProviders.cs");
        string create = Method(Type(providersSource,
            "ProductionGenerationAssemblyProviderBinding"), "Create");
        RequireOrdered(create,
            "new P13GenerationAssemblyCoordinator(",
            "providers.Factories.Simulations",
            "providers.Runtime.Publication",
            "providers.Runtime.NativeLayout",
            "new ProductionSessionLifecycleBridge(",
            "providers.Activation.FreshHost",
            "return new ProductionGenerationAssemblyProviderBinding(");
    }

    private static void RequiredProviderDiagnosticsRemainTypedAndComplete()
    {
        string providers = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationAssemblyProviders.cs");
        string ids = Type(providers, "ProductionGenerationAssemblyProviderIds");
        string missing = Method(Type(providers,
            "ProductionGenerationProviderException"), "Missing");
        string exception = Type(Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs"),
            "ProductionGenerationAssemblyCompositionException");

        foreach (string id in new[]
                 {
                     "generation.simulation.factory",
                     "generation.session-control.factory",
                     "generation.command-plane.factory",
                     "generation.publication",
                     "generation.genesis.executor",
                     "generation.native-layout",
                     "generation.fresh-host.origins",
                     "generation.fresh-host.random-facts",
                     "generation.fresh-host.control-inputs",
                     "generation.client.session-start",
                     "generation.client.control-inputs"
                 })
            Require(ids, "\"" + id + "\"");
        Require(missing, "Required production generation provider is absent:");
        Require(exception, "MissingProviderIds");
        Require(exception, "Missing provider ids:");
    }

    private static void PersistentRootConsumesTheExactPreparedOwnerBundle()
    {
        string compositionSource = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string composition = Type(compositionSource,
            "ProductionPersistentRootComposition");
        string composeWithOwners = MethodWithParameterTypes(composition,
            "Compose", "ProductionPreRootComposition",
            "ProductionGenerationOwnerBundle");
        string prepareOwners = Method(composition, "PrepareOwners");
        string require = Method(composition, "RequireOperationalAssembly");

        Require(Parse(composition).DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Count(method => method.Identifier.ValueText == "Compose") == 1,
            "persistent root must expose only the exact pre-root/owner Compose seam");
        RequireOrdered(composeWithOwners,
            "owners.RequireOwnerOf(preRoot);",
            "RequireOperationalAssembly(preRoot);",
            "MultiplayerPersistentRoot root = new MultiplayerPersistentRoot(",
            "owners.Planes,",
            "owners.Boundaries,",
            "owners.AuthorityTransport,",
            "owners.ClientProposalTransport,",
            "owners.WorldDispatch,",
            "owners.Random,",
            "owners.SnapshotCapture,",
            "owners.InitialCapture);",
            "BindRoot(preRoot, owners, root);",
            "return root;");
        Require(prepareOwners,
            "return new ProductionGenerationOwnerBundle(");
        int ownerBundleCreationCount = Parse(compositionSource)
            .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Count(node => node.Type.ToString() ==
                "ProductionGenerationOwnerBundle");
        Require(ownerBundleCreationCount == 1,
            "PrepareOwners must be the unique owner bundle creation seam");
        foreach (string forbidden in new[]
                 {
                     "Activator.CreateInstance", "Type.GetType", "GetConstructor(",
                     "GetMethod(", "GetProperty(", "Assembly.Load", ".Invoke(",
                     "Fallback", "fallback", "NoOp", "Noop", "DefaultProvider"
                 })
            Require(!compositionSource.Contains(forbidden,
                        StringComparison.Ordinal),
                "persistent root composition cannot use owner fallback/reflection: "
                + forbidden);
        Require(require,
            "preRoot.Generation.RequireOperationalAssemblyBinding();");
    }

    private static void NativeLayoutAndTransportRemainHardGates()
    {
        string topology = Source(
            "Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string requireLayout = Method(Type(topology,
            "ProcessCompositionGraph"), "RequireNativeLayout");
        string prepare = Method(Type(Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs"),
            "ProductionPersistentRootComposition"), "PrepareOwners");

        Require(requireLayout, "if (preRoot.Protocol.NativeLayout == null)");
        Require(requireLayout, "canonical_u59_bucket_cursor_provider_missing");
        RequireOrdered(prepare,
            "new BootstrapBoundaries(",
            "preRoot.Generation.Transport",
            "new BootstrapTransport(",
            "preRoot.Generation.Transport");
    }

    internal static void FreshAndClientAssemblyPreserveStageOrder()
    {
        string coordinator = Type(Source(
            "Multiplayer/Integration/Runtime/P13GenerationAssemblyCoordinator.cs"),
            "P13GenerationAssemblyCoordinator");
        string fresh = Method(coordinator, "AssembleFreshHost");
        string client = MethodWithParameterTypes(
            coordinator,
            "AssembleClient",
            "P13ClientAssemblyRequest",
            "IP13ClientSnapshotActivationFactory");

        RequireOrdered(fresh,
            "_nativeLayout.SealFresh(generation)",
            "_loop.BeginBinding(generation)",
            "_simulations.CreateFreshOwner(",
            "request.Origin, request.NativeTickFacts",
            "_loop.BindGenesis(simulationOwner.Genesis)",
            "_genesis.Prepare(",
            "_genesis.Execute(preparation)",
            "request.ControlInputs.Create(result)",
            "_controls.PrepareGeneration(",
            "_commandPlanes.Create(",
            "_controls.ActivateGeneration(",
            "_publication.PrepareFreshHost(",
            "simulation.BindRoleLoop(factories.Simulation)",
            "_loop.PromoteGenesis(",
            "_sessionFactories.Install(factories)",
            "_controlSlot.InstallForGeneration(control)",
            "publication.Commit()",
            "_active = new P13GenerationRuntime(");
        RequireOrdered(client,
            "_nativeLayout.RequireClientLayout(",
            "_loop.BeginLoading(generation)",
            "_simulations.CreateClientOwner(request.Material)",
            "clientActivation.Create(request.Material, simulation)",
            "activation.Start.Epoch.SnapshotGeneration",
            "_controls.PrepareGeneration(",
            "_commandPlanes.Create(",
            "_controls.ActivateGeneration(",
            "_publication.PrepareClient(",
            "simulation.BindRoleLoop(factories.Simulation)",
            "_loop.BindLoaded(simulation)",
            "_sessionFactories.Install(factories)",
            "_controlSlot.InstallForGeneration(control)",
            "publication.Commit()",
            "_active = new P13GenerationRuntime(");
    }

    internal static void AssemblyFailureRollsBackBeforeRethrow()
    {
        string coordinator = Type(Source(
            "Multiplayer/Integration/Runtime/P13GenerationAssemblyCoordinator.cs"),
            "P13GenerationAssemblyCoordinator");
        string[] clientParameterTypes =
        [
            "P13ClientAssemblyRequest",
            "IP13ClientSnapshotActivationFactory"
        ];
        foreach (string methodName in new[] { "AssembleFreshHost", "AssembleClient" })
        {
            string method = methodName == "AssembleClient"
                ? MethodWithParameterTypes(
                    coordinator, methodName, clientParameterTypes)
                : Method(coordinator, methodName);
            RequireOrdered(method,
                "catch",
                "RollBackUnpublished(new P13GenerationRollbackState(",
                "throw;",
                "finally",
                "publication?.Dispose()");
        }

        string rollback = Method(coordinator, "RollBackUnpublished");
        RequireOrdered(rollback,
            "_loop.BeginTerminating(rollback.Generation)",
            "_loop.ClearExact(rollback.Generation)",
            "_sessionFactories.ClearExact(rollback.Generation)",
            "rollback.Runtime.Control.Release(_controlSlot)",
            "rollback.Runtime.Simulation?.Dispose()");
    }

    internal static void TerminationClearsExactGenerationAfterNativeLayoutGate()
    {
        string coordinator = Type(Source(
            "Multiplayer/Integration/Runtime/P13GenerationAssemblyCoordinator.cs"),
            "P13GenerationAssemblyCoordinator");
        string terminate = Method(coordinator, "TerminateP13Session");

        RequireOrdered(terminate,
            "CanonicalEpochGeneration generation = active.CanonicalGeneration;",
            "_loop.BeginTerminating(generation)",
            "_loop.ClearExact(generation)",
            "_publication.ClearExact(generation)",
            "_sessionFactories.ClearExact(generation)",
            "active.Control.Release(_controlSlot)",
            "active.Simulation.Dispose()",
            "_active = null;");

        string constructor = Constructor(coordinator,
            "P13GenerationAssemblyServices");
        RequireOrdered(constructor,
            "_nativeLayout = services.Guards.NativeLayout;",
            "services.Guards.Termination.Bind(this);");
    }

    private static void FreshAssemblyRequiresExclusiveJ2Tail()
    {
        string coordinator = Type(Source(
            "Multiplayer/Integration/Runtime/P13GenerationAssemblyCoordinator.cs"),
            "P13GenerationAssemblyCoordinator");
        string requireFresh = Method(coordinator, "RequireFreshResult");

        Require(requireFresh,
            "result.RetainedTail?.ExactEnvelopeBytes.Count != 1");
        Require(requireFresh,
            "result.TickCompletionEnvelopeBytes.Equals(");
        Require(requireFresh,
            "result.RetainedTail.ExactEnvelopeBytes[0]");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "P13 generation assembly source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string Method(string type, string methodName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
    }

    private static string MethodWithParameterTypes(
        string type, string methodName, params string[] parameterTypes)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName
                && node.ParameterList.Parameters
                    .Select(parameter => parameter.Type?.ToString() ?? string.Empty)
                    .SequenceEqual(parameterTypes, StringComparer.Ordinal))
            .ToFullString();
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Constructor(string type, string parameterType)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().Single();
        return declaration.Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString() == parameterType)).ToFullString();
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
                "P13 generation assembly contract is missing: " + token);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(
                "P13 generation assembly contract is missing: " + message);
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
                    "P13 generation assembly contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
