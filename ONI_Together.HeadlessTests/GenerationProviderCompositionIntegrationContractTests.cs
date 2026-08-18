using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class GenerationProviderCompositionIntegrationContractTests
{
    private static readonly (string Id, string Owner, string Detail)[] RequiredBlockers =
    [
        ("ProductionGenerationAssemblyProviderIds.SimulationFactory",
            "IFreshGenesisNativeStepPlanSource and generation state owners",
            "fresh_generation_plan_and_state_owners_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.CommandPlaneFactory",
            "persistent-root command-plane owners",
            "persistent_root_command_plane_owners_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.GenesisExecutor",
            "persistent-root capture and control owners",
            "persistent_root_genesis_owners_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.FreshHostOrigins",
            "generation tick and state-hash owners",
            "fresh_origin_generation_owners_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.FreshHostControlInputs",
            "GenerationDependencies",
            "generation_dependencies_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.ClientSessionStart",
            "generation projection and root load owners",
            "client_start_generation_owners_unavailable"),
        ("ProductionGenerationAssemblyProviderIds.ClientControlInputs",
            "GenerationDependencies",
            "generation_dependencies_unavailable")
    ];

    private static readonly (string Id, string Owner, string Detail)[] OptionalBlockers =
    [
        ("ProductionGenerationAssemblyProviderIds.NativeLayout",
            "ICanonicalNativeLayoutPort",
            "canonical_native_layout_owner_unavailable")
    ];

    private static readonly string[] ProviderProperties =
    [
        "SimulationFactory", "SessionControlFactory", "CommandPlaneFactory",
        "Publication", "GenesisExecutor", "NativeLayout", "FreshHostOrigins",
        "FreshHostRandomFacts", "FreshHostControlInputs", "ClientSessionPreload",
        "ClientControlInputs", "ClientActivation", "ClientHello"
    ];

    internal static int RunCli()
    {
        try
        {
            bool operational = GenerationProviderCompositionIsFailClosed();
            Console.WriteLine(operational
                ? "PASS generation provider composition integration contract "
                    + "(operational assembly source verified)"
                : "PASS generation provider composition integration contract "
                    + "(BLOCKED: typed root blocker remains fail-closed; "
                    + "operational assembly is not claimed)");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation provider composition integration contract: " + error);
            return 1;
        }
    }

    internal static bool GenerationProviderCompositionIsFailClosed()
    {
        string root = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationRootComposition.cs");
        string topology = Source(
            "Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string composer = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs");
        string slots = Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        string lifecycle = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string coordinator = Source(
            "Multiplayer/Integration/Runtime/GenerationAssemblyCoordinator.cs");
        string binding = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationAssemblyProviders.cs");
        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        AssertBlockersHaveOwnersAndTypedTerminal(root, topology);
        AssertSingleOperationalBindAndTeardown(topology, slots, lifecycle, coordinator);
        AssertNoDynamicOrFallback(root, topology, composer, slots, lifecycle,
            coordinator, binding, composition);
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        string[] productionSources = Directory.EnumerateFiles(productionRoot, "*.cs",
                SearchOption.AllDirectories).Select(File.ReadAllText).ToArray();
        CompositionFacts facts = ReadCompositionFacts(productionSources);
        AssertProviderComposerContract(composer, topology);
        if (!facts.HasAnyCompositionAttempt)
        {
            AssertBlockedComposition(facts, composition);
            return false;
        }
        AssertOperationalComposition(facts, composition);
        return true;
    }
    private static void AssertBlockersHaveOwnersAndTypedTerminal(
        string root, string topology)
    {
        string providerIds = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationAssemblyProviders.cs");
        string requirements = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderRequirements.cs");
        RequirementFact[] registry = ReadRequirementFacts(requirements);
        Require(registry.Length == 8,
            "root requirement registry must contain 8 typed requirements");
        Require(registry.Select(item => item.Id)
                    .Distinct(StringComparer.Ordinal).Count() == registry.Length,
            "root requirement ids must be unique");
        Require(registry.Count(item => !item.NativeLayoutMaySatisfy) == 7,
            "root requirement registry must retain exactly 7 unconditional blockers");
        Require(registry.Count(item => item.NativeLayoutMaySatisfy) == 1
                && registry.Single(item => item.NativeLayoutMaySatisfy).Id
                    == "ProductionGenerationAssemblyProviderIds.NativeLayout",
            "native layout must be the sole conditional root requirement");
        string[] rootBlockerIds = ReadIdentifierList(Type(providerIds,
            "ProductionGenerationAssemblyProviderIds"), "RootBlockerIds");
        RequireSequence(rootBlockerIds.Select(field =>
                "ProductionGenerationAssemblyProviderIds." + field),
            registry.Select(item => item.Id), "root blocker registry order");
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (RequirementFact requirement in registry)
        {
            Require(actual.Add(requirement.Id),
                "generation requirement provider ids must be unique");
            (string Id, string Owner, string Detail) expected = RequiredBlockers
                .Concat(OptionalBlockers)
                .SingleOrDefault(item => item.Id == requirement.Id);
            Require(expected != default,
                "unknown generation requirement provider id: " + requirement.Id);
            Require(requirement.Owner == expected.Owner
                    && requirement.Detail == expected.Detail,
                "requirement " + requirement.Id
                    + "must name its exact owner and detail");
            Require(requirement.NativeLayoutMaySatisfy
                    == (requirement.Id
                        == "ProductionGenerationAssemblyProviderIds.NativeLayout"),
                "only native layout may be conditionally satisfied");
        }
        foreach ((string id, _, _) in RequiredBlockers)
            Require(actual.Contains(id), "missing typed generation requirement: " + id);
        string compose = Method(Type(root,
            "ProductionGenerationRootComposition"), "Compose");
        RequireOrdered(compose,
            "foreach (ProductionGenerationProviderRequirement requirement",
            "in ProductionGenerationProviderRequirements.All)",
            "if (!requirement.IsSatisfiedByEvidence(evidence))",
            "Blocked(",
            "requirement.ProviderId",
            "requirement.RequiredOwnerType",
            "requirement.DetailId");
        Require(!compose.Contains(
                "ProductionGenerationAssemblyProviderIds.SimulationFactory",
                StringComparison.Ordinal),
            "root composition must consume the typed registry, not a hardcoded table");

        string result = Type(root, "ProductionGenerationRootCompositionResult");
        RequireOrdered(result,
            "internal bool CanBindAtomically => Blockers.Count == 0;",
            "if (!ids.Add(blocker.ProviderId))",
            "Blockers = Array.AsReadOnly(copy);");

        string require = Method(Type(topology, "ProcessCompositionGraph"),
            "RequireGenerationComposition");
        RequireOrdered(require,
            "ProductionGenerationRootCompositionResult result =",
            "ProductionGenerationRootComposition.Compose(",
            "new ProductionGenerationRootEvidence(",
            "preRoot.Generation",
            "if (result.CanBindAtomically)",
            "return;",
            "throw ProductionCompositionTerminal.Create(",
            "ProductionCompositionTerminalCode.RootCompositionIncomplete",
            "ProductionGenerationAssemblyCompositionException.CompositionSeam",
            "ProductionGenerationAssemblyCompositionException.CompositionDetailId",
            "new ProductionGenerationRootCompositionException(result)");
        Require(!require.Contains("preRoot.GenerationComposition",
                    StringComparison.Ordinal),
            "generation composition must read the current slots, not a cached "
                + "pre-root result");
    }

    private static void AssertSingleOperationalBindAndTeardown(
        string topology, string slots, string lifecycle, string coordinator)
    {
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        string[] sources = Directory.EnumerateFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToArray();
        int bindCount = sources.Sum(source => Parse(source).DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Count(node => node.Expression.ToString().EndsWith(
                "BindOperationalAssembly", StringComparison.Ordinal)));
        Require(bindCount == 1,
            "operational generation assembly must have one bind invocation");

        string graph = Type(topology, "ProcessCompositionGraph");
        string topTeardown = Method(Type(topology, "ProductionProcessTopology"),
            "Teardown");
        string graphTeardown = Method(graph, "Teardown");
        RequireOrdered(topTeardown,
            "if (_tornDown)", "_tornDown = true", "_graph.Teardown();");
        RequireOrdered(graphTeardown,
            "if (!_installed)", "_nativeRuntime.Teardown();", "_installed = false;");

        string terminate = Method(Type(lifecycle, "ProductionSessionLifecycleBridge"),
            "TerminateSession");
        RequireOrdered(terminate,
            "lock (_gate)", "_coordinator.TerminateSession();");
        Require(!Type(lifecycle, "ProductionSessionLifecycleBridge")
                .Contains("_activeRole", StringComparison.Ordinal),
            "only the generation coordinator may own active role state");
        string coordinatorTerminate = Method(
            Type(coordinator, "GenerationAssemblyCoordinator"),
            "TerminateSession");
        // Every release after the detach runs through Release, so one failing
        // step cannot skip the rest and strand the loop slot detached with a
        // native plan still armed.
        RequireOrdered(coordinatorTerminate,
            "lock (_gate)", "_loop.BeginTerminating(generation);",
            "Release(ref primary, () => _loop.ClearExact(generation));",
            "Release(ref primary, () => _publication.ClearExact(generation));",
            "Release(ref primary, () => _sessionFactories.ClearExact(generation));",
            "Release(ref primary, () => active.Simulation.Dispose());",
            "_active = null;");

        string slotType = Type(slots, "ProductionGenerationSlots");
        RequireOrdered(slotType,
            "private readonly object _assemblyGate",
            "lock (_assemblyGate)",
            "internal void BindOperationalAssembly(",
            "if (_assembly != null)",
            "_assembly = ProductionGenerationAssemblyProviderBinding.Create(");
    }

    private static void AssertProviderComposerContract(
        string composerSource, string topologySource)
    {
        string inputs = Type(composerSource, "ProductionGenerationProviderInputs");
        PropertyDeclarationSyntax[] properties = Parse(inputs).DescendantNodes()
            .OfType<PropertyDeclarationSyntax>().ToArray();
        Require(properties.Length == ProviderProperties.Length,
            "provider inputs must expose the complete typed owner surface");
        foreach (string property in ProviderProperties)
            Require(properties.Count(item => item.Identifier.ValueText == property) == 1,
                "provider input is missing or duplicated: " + property);

        string compose = Method(Type(composerSource,
            "ProductionGenerationProviderComposer"), "Compose");
        RequireOrdered(compose, "if (inputs == null)", "if (_composeAttempted)",
            "_composeAttempted = true", "RequireClosedProviderIds();",
            "RequireDistinctOwners(inputs);", "new ProductionGenerationAssemblyProviders(",
            "_slots.BindOperationalAssembly(providers);",
            "return _slots.RequireOperationalAssemblyBinding();");
        foreach (string property in ProviderProperties)
            Require(compose.Contains("inputs." + property, StringComparison.Ordinal),
                "composer must consume typed provider input " + property);
        Require(Type(composerSource, "ProductionGenerationProviderComposer")
                    .Contains("OwnerReferenceComparer.Instance", StringComparison.Ordinal),
            "composer owner uniqueness must use reference identity");

        string processCompose = Method(Type(topologySource, "ProcessCompositionGraph"), "Compose");
        InvocationExpressionSyntax[] processInvocations = Parse(processCompose)
            .DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
        RequireOrderedInvocations(processInvocations,
            "ComposePreRoot", "RequireNativeLayout",
            "ProductionPersistentRootComposition.PrepareOwners",
            "ProductionGenerationProviderComposition.Compose",
            "RequireGenerationComposition",
            "ProductionPersistentRootComposition.Compose");
        InvocationExpressionSyntax prepareOwners = processInvocations.Single(
            invocation => invocation.Expression.ToString()
                == "ProductionPersistentRootComposition.PrepareOwners");
        Require(prepareOwners.ArgumentList.Arguments.Select(argument =>
                    argument.Expression.ToString()).SequenceEqual(
                    new[] { "preRoot", "durableStorage" }, StringComparer.Ordinal),
            "owner preparation must consume pre-root and durable storage");
        Require(!processCompose.Contains("ProductionPersistentRootComposition.Compose(preRoot)",
                StringComparison.Ordinal),
            "persistent root must consume the root-owned owner bundle");
    }

    private static void AssertBlockedComposition(CompositionFacts facts, string composition)
    {
        Require(!facts.HasAnyCompositionAttempt
                && !Parse(composition).DescendantNodes()
                    .OfType<InvocationExpressionSyntax>().Any(node => node.Expression
                        .ToString().EndsWith("BindOperationalAssembly",
                            StringComparison.Ordinal)),
            "blocked composition must not construct providers or bind assembly");
    }

    private static void AssertOperationalComposition(
        CompositionFacts facts, string compositionSource)
    {
        Require(facts.InputConstructionCount == 1 && facts.ComposerConstructionCount == 1
                && facts.ComposeCallCount == 1,
            "operational composition must construct one input/composer and call it once");
        string compose = Method(Type(compositionSource,
            "ProductionGenerationProviderComposition"), "Compose");
        string providerGraph = Type(compositionSource, "ProviderGraph");
        string create = Method(providerGraph, "Create");
        RequireOrdered(compose,
            "ProductionGenerationRootComposition.Compose(",
            "if (!evidenceResult.CanBindAtomically)",
            "throw new ProductionGenerationRootCompositionException(evidenceResult);",
            "ProviderGraph graph;", "try", "graph = ProviderGraph.Create(",
            "catch (ArgumentNullException exception)",
            "ProductionGenerationProviderRequirements.TryResolve(",
            "throw new ProductionGenerationRootCompositionException(",
            "ProductionGenerationRootComposition.FromAbsentProvider(",
            "new ProductionGenerationProviderComposer(", ".Compose(");
        Require(create.Contains("new ProductionGenerationProviderInputs(",
                StringComparison.Ordinal),
            "provider graph must construct the complete typed input bundle");
        Require(!compose.Contains("providers must be composed by their exact",
                StringComparison.Ordinal),
            "operational composition cannot retain the unconditional terminal");
        Require(ProductionGenerationProviderOperationalOwnerContractTests.RunCli() == 0,
            "operational composition must satisfy the typed 13-owner source contract");
    }

    private static CompositionFacts ReadCompositionFacts(IEnumerable<string> sources)
    {
        int inputs = 0;
        int composers = 0;
        int composeCalls = 0;
        foreach (string source in sources)
        {
            CompilationUnitSyntax root = Parse(source);
            ObjectCreationExpressionSyntax[] inputNodes = root.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Where(node => node.Type.ToString() == "ProductionGenerationProviderInputs")
                .ToArray();
            inputs += inputNodes.Length;
            composers += root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Count(node => node.Type.ToString() == "ProductionGenerationProviderComposer");
            composeCalls += root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(IsProviderComposeCall);
        }
        return new CompositionFacts(inputs, composers, composeCalls);
    }
    private static bool IsProviderComposeCall(InvocationExpressionSyntax invocation)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax member
            || member.Name.Identifier.ValueText != "Compose"
            || invocation.ArgumentList.Arguments.Count != 1)
            return false;
        string owner = invocation.Ancestors().OfType<TypeDeclarationSyntax>()
            .Select(type => type.Identifier.ValueText).FirstOrDefault() ?? string.Empty;
        if (owner != "ProductionGenerationProviderComposition") return false;
        if (member.Expression.ToString() == "ProductionGenerationRootComposition") return false;
        return member.Expression is IdentifierNameSyntax
            || member.Expression is ObjectCreationExpressionSyntax creation
                && creation.Type.ToString() == "ProductionGenerationProviderComposer";
    }

    private sealed record CompositionFacts(
        int InputConstructionCount,
        int ComposerConstructionCount,
        int ComposeCallCount)
    {
        internal bool HasAnyCompositionAttempt
            => InputConstructionCount != 0
                || ComposerConstructionCount != 0
                || ComposeCallCount != 0;
    }

    private static RequirementFact[] ReadRequirementFacts(string source)
    {
        string registry = Type(source, "ProductionGenerationProviderRequirements");
        string create = Method(registry, "Create");
        CompilationUnitSyntax createRoot = Parse(create);
        var facts = new List<(int Position, RequirementFact Fact)>();
        foreach (InvocationExpressionSyntax invocation in createRoot
                     .DescendantNodes().OfType<InvocationExpressionSyntax>()
                     .Where(item => item.Expression.ToString() == "Required"))
        {
            SeparatedSyntaxList<ArgumentSyntax> arguments =
                invocation.ArgumentList.Arguments;
            Require(arguments.Count == 3,
                "required root requirement must carry id, owner, and detail");
            facts.Add((invocation.SpanStart, new RequirementFact(
                arguments[0].Expression.ToString(),
                Literal(arguments[1].Expression),
                Literal(arguments[2].Expression),
                false)));
        }
        foreach (ObjectCreationExpressionSyntax creation in createRoot
                     .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                     .Where(item => item.Type.ToString()
                         == "ProductionGenerationProviderRequirement"
                         && item.ArgumentList?.Arguments.Count == 4))
        {
            SeparatedSyntaxList<ArgumentSyntax> arguments =
                creation.ArgumentList?.Arguments
                ?? throw Failure("typed root requirement has no argument list");
            Require(arguments.Count == 4,
                "conditional root requirement must carry id, owner, detail, and gate");
            bool nativeLayout = arguments[3].Expression.ToString()
                == "ProductionGenerationProviderProof.Evidence";
            Require(nativeLayout,
                "direct root requirement must use the evidence proof gate");
            facts.Add((creation.SpanStart, new RequirementFact(
                arguments[0].Expression.ToString(),
                Literal(arguments[1].Expression),
                Literal(arguments[2].Expression),
                nativeLayout)));
        }
        return facts.OrderBy(item => item.Position)
            .Select(item => item.Fact).ToArray();
    }

    private static string[] ReadIdentifierList(string type, string fieldName)
    {
        FieldDeclarationSyntax field = Parse(type).DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(item => item.Declaration.Variables.Any(variable =>
                variable.Identifier.ValueText == fieldName));
        InitializerExpressionSyntax array = field.DescendantNodes()
            .OfType<InitializerExpressionSyntax>()
            .Single(item => item.IsKind(SyntaxKind.ArrayInitializerExpression));
        return array.Expressions.Select(expression => expression.ToString()).ToArray();
    }

    private static void RequireSequence(
        IEnumerable<string> actual, IEnumerable<string> expected, string label)
    {
        string[] left = actual.ToArray();
        string[] right = expected.ToArray();
        Require(left.SequenceEqual(right, StringComparer.Ordinal),
            label + "changed: [" + string.Join(", ", left) + "]");
    }

    private sealed record RequirementFact(
        string Id, string Owner, string Detail, bool NativeLayoutMaySatisfy);
    private static string Literal(ExpressionSyntax expression)
        => expression is LiteralExpressionSyntax literal
            ? literal.Token.ValueText
            : throw Failure("generation blocker owner/detail must be a string literal");

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => method.Ancestors().OfType<TypeDeclarationSyntax>().Count() == 1)
            .Single(method => method.Identifier.ValueText == methodName).ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void AssertNoDynamicOrFallback(params string[] sources)
    {
        foreach (string source in sources)
        {
            CompilationUnitSyntax root = Parse(source);
            Require(!root.DescendantTokens().Any(token => token.Text == "dynamic"),
                "generation composition cannot use dynamic dispatch");
            Require(!root.DescendantNodes().OfType<DefaultExpressionSyntax>().Any(),
                "generation composition cannot use default providers");
            foreach (string forbidden in new[]
                     {
                         "Activator.CreateInstance", "Type.GetType", "GetConstructor(",
                         "GetMethod(", "GetProperty(", "Assembly.Load", "NoOp", "Noop",
                         "Fake", "Stub", "Fixture", "Fallback", "DefaultProvider"
                     })
                Require(!source.Contains(forbidden, StringComparison.Ordinal),
                    "generation composition cannot use " + forbidden);
        }
    }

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

    private static void RequireOrderedInvocations(
        IReadOnlyList<InvocationExpressionSyntax> invocations,
        params string[] expected)
    {
        int previous = -1;
        foreach (string name in expected)
        {
            int current = Enumerable.Range(previous + 1,
                    invocations.Count - previous - 1)
                .FirstOrDefault(index => InvocationMatches(
                    invocations[index].Expression.ToString(), name), -1);
            Require(current >= 0,
                "missing or out-of-order composition invocation: " + name);
            previous = current;
        }
    }

    private static bool InvocationMatches(string actual, string expected)
        => actual == expected
            || actual.EndsWith("." + expected, StringComparison.Ordinal);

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
        => new("generation provider composition integration contract: " + message);
}
