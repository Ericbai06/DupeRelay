using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class GenerationProviderRootCompositionContractTests
{
    internal static int RunCli()
    {
        try
        {
            RootCompositionBlockersAreTypedAndFailClosed();
            Console.WriteLine("PASS generation provider root composition blocker contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation provider root composition blocker contract: " + error);
            return 1;
        }
    }

    internal static void RootCompositionBlockersAreTypedAndFailClosed()
    {
        ProviderCompositionUsesTypedEvidenceWithoutPartialBinding();
        FullProviderComposerRemainsStrictAndIsCalledOnce();
    }

    private static void ProviderCompositionUsesTypedEvidenceWithoutPartialBinding()
    {
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        string compose = Method(Type(
            composition, "ProductionGenerationProviderComposition"), "Compose");

        RequireOrdered(compose,
            "if (preRoot == null)",
            "if (owners == null)",
            "owners.RequireOwnerOf(preRoot);",
            "ProductionGenerationRootCompositionResult evidenceResult =",
            "ProductionGenerationRootComposition.Compose(",
            "new ProductionGenerationRootEvidence(",
            "if (!evidenceResult.CanBindAtomically)",
            "throw new ProductionGenerationRootCompositionException(evidenceResult);",
            "graph = ProviderGraph.Create(",
            "new ProductionGenerationProviderComposer(",
            ".Compose(graph.Inputs)",
            "BindPreGenerationNativeTickActivationPump(");
        foreach (string forbidden in new[]
                 {
                     "PrepareOwners", "new ProductionGenerationOwnerBundle",
                     "Activator.CreateInstance",
                     "Type.GetType", "GetConstructor(", "GetMethod(",
                     "GetProperty(", "Assembly.Load", ".Invoke(", "NoOp",
                     "Noop", "Fake", "Stub", "Fixture", "Fallback",
                     "DefaultProvider"
                 })
            Require(!composition.Contains(forbidden, StringComparison.Ordinal),
                "provider composition must not fabricate or partially bind: "
                + forbidden);
    }

    private static void FullProviderComposerRemainsStrictAndIsCalledOnce()
    {
        string composerSource = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs");
        string composer = Type(composerSource,
            "ProductionGenerationProviderComposer");
        string compose = Method(composer, "Compose");
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        string[] productionSources = Directory.EnumerateFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToArray();

        Require(composer.Contains("private const int ProviderCount = 11;",
                StringComparison.Ordinal),
            "full provider composer must retain the 11-provider closure");
        RequireOrdered(compose,
            "if (inputs == null)",
            "RequireClosedProviderIds();",
            "RequireDistinctOwners(inputs);",
            "new ProductionGenerationAssemblyProviders(",
            "_slots.BindOperationalAssembly(providers);",
            "_slots.RequireOperationalAssemblyBinding();");
        Require(!Parse(composerSource).DescendantTokens()
                    .Any(token => token.Text == "dynamic")
                && !Parse(composerSource).DescendantNodes()
                    .OfType<DefaultExpressionSyntax>().Any(),
            "full provider composer cannot use dynamic or default providers");
        foreach (string forbidden in new[]
                 {
                     "Activator.CreateInstance", "Type.GetType", "GetConstructor(",
                     "GetMethod(", "GetProperty(", "Assembly.Load", ".Invoke(",
                     "NoOp", "Noop", "Fake", "Stub", "Fixture", "Fallback",
                     "DefaultProvider"
                 })
            Require(!composerSource.Contains(forbidden, StringComparison.Ordinal),
                "full provider composer cannot fabricate a provider: " + forbidden);

        int composerConstructionCount = productionSources.Sum(source => Parse(source)
            .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Count(node => node.Type.ToString()
                == "ProductionGenerationProviderComposer"));
        int inputConstructionCount = productionSources.Sum(source => Parse(source)
            .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Count(node => node.Type.ToString()
                == "ProductionGenerationProviderInputs"));
        int operationalBindInvocationCount = productionSources.Sum(source => Parse(source)
            .DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(node => node.Expression.ToString().EndsWith(
                "BindOperationalAssembly", StringComparison.Ordinal)));
        Require(composerConstructionCount == 1 && inputConstructionCount == 1,
            "the one production composition root must construct the full provider graph");
        Require(operationalBindInvocationCount == 1,
            "partial generation binding must not bypass the strict composer seam");
    }

    private static string Source(string relativePath)
    {
        string sourcePath = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(sourcePath))
            throw Failure("source is missing: " + sourcePath);
        return File.ReadAllText(sourcePath);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order source token: " + token);
            previous = current;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw Failure(message);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory != null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return directory.FullName;
            }
        }
        throw Failure("ONI_Together repository root was not found");
    }

    private static InvalidOperationException Failure(string message)
        => new("generation provider root composition blocker contract: " + message);
}

internal static class GenerationProviderRootWireTerminationContractTests
{
    internal static int RunCli()
    {
        try
        {
            RootWireFallbackAndTerminationOwnerAreSourceBacked();
            Console.WriteLine("PASS generation provider root wire termination contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation provider root wire termination contract: " + error);
            return 1;
        }
    }

    private static void RootWireFallbackAndTerminationOwnerAreSourceBacked()
    {
        string control = Source("Multiplayer/Integration/Transport/GenerationControl.cs");
        string preRoot = Source("Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        string persistent = Source("Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string sessionFactory = Source("Multiplayer/Integration/Transport/ProductionSessionFactory.cs");
        string bootstrap = Source(
            "Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.cs");
        string bootstrapGeneration = Source(
            "Multiplayer/Integration/Transport/AuthenticatedControlBootstrap.Generation.cs");
        string gate = Source("Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs");
        string root = Source("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        string wire = Type(control, "CanonicalWireIngressSlot");
        Require(wire.Contains(": ICanonicalWireIngress", StringComparison.Ordinal),
            "wire slot must own the canonical ingress interface");
        RequireOrdered(Method(wire, "Receive"),
            "sessionControl.TryReceive(canonicalBytes, source)",
            "case SessionControlIngressStatus.Applied:",
            "case SessionControlIngressStatus.Not:",
            "root?.Receive(canonicalBytes, source)",
            "CanonicalWireIngressResult.Terminal");
        RequireOrdered(Method(wire, "BindRoot"),
            "if (root == null)",
            "ReferenceEquals(this, root)",
            "if (_root != null)",
            "_root = root;");
        string generationSlots = Type(preRoot, "ProductionGenerationSlots");
        Require(generationSlots.Contains(
                "CanonicalWireIngressSlot CanonicalWire { get; } = new();",
                StringComparison.Ordinal),
            "generation slots must own one canonical wire ingress slot");
        Require(generationSlots.Contains(
                "SessionTerminationSlot Termination { get; } = new();",
                StringComparison.Ordinal),
            "generation slots must own one session termination slot");
        RequireOrdered(Method(Type(preRoot, "ProductionPreRootComposition"), "ComposeCore"),
            "var generation = new ProductionGenerationSlots();",
            "generation.CanonicalWire.BindSessionControl(generation.Control);",
            "ProductionGenerationRootComposition.Compose(");
        RequireOrdered(Method(Type(persistent, "ProductionPersistentRootComposition"), "BindRoot"),
            "preRoot.Generation.CanonicalWire.BindRoot(root);",
            "owners.WorldActivation.Bind(root.WorldLoadDispatchGate);");
        string dependencies = Type(sessionFactory, "CanonicalGenerationInputs");
        RequireOrdered(dependencies,
            "WireIngress = dependencies.Boundary.WireIngress;",
            "DispatchTermination = dependencies.Boundary.DispatchTermination;");
        RequireOrdered(
            Constructor(Type(bootstrap, "AuthenticatedControlBootstrap"),
                "AuthenticatedControlBootstrap"),
            "var nativeIngress = new NativeIngress(inputs.WireIngress);",
            "TransportActivation = new NativeTransportActivationPort(");
        string controlFactory = Type(sessionFactory, "ProductionSessionControlFactory");
        RequireOrdered(Method(controlFactory, "ActivateGeneration"),
            "var components = new GenerationControlComponents",
            "var control = new ProductionSessionControl(",
            "inputs, _termination, components);",
            "bootstrap.CompleteGenerationActivation(",
            "return control;");
        string termination = Type(control, "SessionTerminationSlot");
        RequireOrdered(Method(termination, "Bind"),
            "if (target == null)",
            "if (_target != null)",
            "_target = target;");
        string sessionControl = Type(control, "ProductionSessionControl");
        RequireOrdered(Method(sessionControl, "Terminate"),
            "_dispatch.TerminateDispatch();",
            "Bootstrap.ReleaseGeneration(CanonicalGeneration, this);",
            "_termination.TerminateSession();");
        Require(!sessionControl.Contains("TransportLifecycle.TryStop()",
                StringComparison.Ordinal),
            "session control must delegate transport stop to its bootstrap owner");
        RequireOrdered(
            Method(Type(bootstrapGeneration, "AuthenticatedControlBootstrap"),
                "ReleaseGeneration"),
            "ClientActivation.Terminate();",
            "ClientProjections.Terminate();",
            "if (TransportLifecycle.TryStop() == TransportStopResult.Faulted)",
            "throw new InvalidOperationException(");
        Require(gate.Contains("ISessionDispatchTerminationPort", StringComparison.Ordinal),
            "world dispatch gate must own the dispatch termination interface");
        RequireOrdered(Method(Type(gate, "WorldLoadDispatchGate"), "TerminateDispatch"),
            "=> FailClosed();");
        RequireOrdered(Method(Type(gate, "WorldLoadDispatchGate"), "FailClosed"),
            "lock (_gate)", "_phase = WorldLoadDispatchPhase.Terminal;");
        Require(root.Contains("ICanonicalWireIngress", StringComparison.Ordinal),
            "persistent root must be the post-construction wire ingress owner");
    }
    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        return File.ReadAllText(path);
    }
    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();
    private static string Method(string type, string methodName)
    {
        MethodDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == methodName
                && method.Ancestors().OfType<TypeDeclarationSyntax>().Count() == 1)
            .ToArray();
        if (candidates.Length != 1)
            throw Failure($"expected one direct {methodName} method, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static string Constructor(string type, string typeName)
    {
        ConstructorDeclarationSyntax[] candidates = Parse(type).DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>()
            .Where(constructor => constructor.Identifier.ValueText == typeName
                && constructor.Ancestors().OfType<TypeDeclarationSyntax>().Count() == 1)
            .ToArray();
        if (candidates.Length != 1)
            throw Failure($"expected one direct {typeName} constructor, found {candidates.Length}");
        return candidates[0].ToFullString();
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0) throw Failure("missing or out-of-order token: " + token);
            previous = current;
        }
    }

    private static void Require(bool condition, string message)
        { if (!condition) throw Failure(message); }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (DirectoryInfo? directory = new(start); directory != null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "ONI_Together/ONI_Together.csproj")))
                    return directory.FullName;
        throw Failure("ONI_Together repository root was not found");
    }

    private static InvalidOperationException Failure(string message)
        => new("generation provider root wire termination contract: " + message);
}
