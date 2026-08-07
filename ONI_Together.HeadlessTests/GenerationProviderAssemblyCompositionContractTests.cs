using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class GenerationProviderAssemblyCompositionContractTests
{
    internal static int RunCli()
    {
        try
        {
            ProviderAssemblyBlockerIsRootOwnedAndFailClosed();
            Console.WriteLine("PASS generation provider assembly composition contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation provider assembly composition contract: " + error);
            return 1;
        }
    }

    internal static void ProviderAssemblyBlockerIsRootOwnedAndFailClosed()
    {
        string topology = Source(
            "Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs");
        string persistentRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string ownerBundle = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs");
        string rootComposition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationRootComposition.cs");
        string assembly = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");

        RootCompositionOrderIsExact(topology);
        ProviderAssemblyUsesTheExactOwnerBundle(assembly, ownerBundle);
        UnclosedProvidersThrowTheTypedBlocker(assembly, rootComposition, topology);
        BlockedAssemblyHasNoPartialProviderConstruction(assembly);
        OwnerGraphHasOneConstructionRoot(persistentRoot, assembly);
        DynamicFallbackAndReflectionAreForbidden(assembly, topology, persistentRoot);
    }

    private static void RootCompositionOrderIsExact(string topology)
    {
        string graph = Type(topology, "ProcessCompositionGraph");
        string compose = Method(graph, "Compose");
        string[] calls = Parse(compose).DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(InvocationName)
            .ToArray();

        RequireOrderedInvocation(calls,
            "ComposePreRoot",
            "RequireNativeLayout",
            "PrepareOwners",
            "ProductionGenerationProviderComposition.Compose",
            "RequireGenerationComposition",
            "ProductionPersistentRootComposition.Compose");
        Require(calls.Count(call => InvocationEndsWith(call, "PrepareOwners")) == 1,
            "root topology must prepare exactly one owner bundle");
        Require(calls.Count(call => InvocationEndsWith(call,
                "ProductionGenerationProviderComposition.Compose")) == 1,
            "root topology must compose the provider seam exactly once");
        Require(calls.Count(call => InvocationEndsWith(call,
                "ProductionPersistentRootComposition.Compose")) == 1,
            "root topology must compose the persistent root exactly once");
    }

    private static void ProviderAssemblyUsesTheExactOwnerBundle(
        string assembly, string ownerBundle)
    {
        string composition = Type(assembly, "ProductionGenerationProviderComposition");
        MethodDeclarationSyntax compose = MethodSyntax(composition, "Compose");
        string[] parameters = compose.ParameterList.Parameters
            .Select(parameter => parameter.Type?.ToString() ?? string.Empty)
            .ToArray();

        Require(parameters.SequenceEqual(
                new[]
                {
                    "ProductionPreRootComposition",
                    "ProductionGenerationOwnerBundle"
                },
                StringComparer.Ordinal),
            "provider assembly must accept only the exact pre-root and owner bundle");
        string method = compose.ToFullString();
        RequireOrdered(method,
            "if (preRoot == null)",
            "if (owners == null)",
            "owners.RequireOwnerOf(preRoot);",
            "ProductionGenerationRootComposition.Compose(");
        Require(!method.Contains("PrepareOwners(", StringComparison.Ordinal),
            "provider assembly cannot prepare a second owner bundle");
        Require(!method.Contains("new ProductionGenerationOwnerBundle(",
                StringComparison.Ordinal),
            "provider assembly cannot construct a second owner graph");
        Require(Type(ownerBundle, "ProductionGenerationOwnerBundle")
                .Contains("RequireOwnerOf", StringComparison.Ordinal),
            "owner bundle must retain the exact pre-root ownership guard");
    }

    private static void UnclosedProvidersThrowTheTypedBlocker(
        string assembly, string rootComposition, string topology)
    {
        string composition = Type(assembly, "ProductionGenerationProviderComposition");
        string compose = Method(composition, "Compose");
        string result = Type(rootComposition,
            "ProductionGenerationRootCompositionResult");
        string exception = Type(rootComposition,
            "ProductionGenerationRootCompositionException");
        string graph = Type(topology, "ProcessCompositionGraph");
        string rootCompose = Method(graph, "Compose");

        RequireOrdered(compose,
            "ProductionGenerationRootComposition.Compose(",
            "new ProductionGenerationRootEvidence(",
            "if (!evidenceResult.CanBindAtomically)",
            "throw new ProductionGenerationRootCompositionException(evidenceResult);");
        Require(result.Contains("CanBindAtomically => Blockers.Count == 0",
                StringComparison.Ordinal),
            "provider blockers must be the sole atomic-bind predicate");
        Require(exception.Contains("ProductionGenerationRootCompositionResult result",
                StringComparison.Ordinal),
            "unclosed providers must retain their typed blocker result");
        RequireOrdered(rootCompose,
            "catch (ProductionGenerationRootCompositionException exception)",
            "ProductionCompositionTerminalCode.RootCompositionIncomplete",
            "ProductionGenerationAssemblyCompositionException.CompositionSeam",
            "ProductionGenerationAssemblyCompositionException.CompositionDetailId");
    }

    private static void BlockedAssemblyHasNoPartialProviderConstruction(
        string assembly)
    {
        string compose = Method(Type(assembly,
            "ProductionGenerationProviderComposition"), "Compose");
        RequireOrdered(compose,
            "ProductionGenerationRootComposition.Compose(",
            "if (!evidenceResult.CanBindAtomically)",
            "throw new ProductionGenerationRootCompositionException(evidenceResult);",
            "ProviderGraph graph;", "try", "graph = ProviderGraph.Create(",
            "catch (ArgumentNullException exception)",
            "ProductionGenerationProviderRequirements.TryResolve(",
            "throw new ProductionGenerationRootCompositionException(",
            "ProductionGenerationRootComposition.FromAbsentProvider(",
            "new ProductionGenerationProviderComposer(", ".Compose(graph.Inputs)");
    }

    private static void OwnerGraphHasOneConstructionRoot(
        string persistentRoot, string assembly)
    {
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        int ownerBundleCreations = Directory.EnumerateFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Select(Parse)
            .SelectMany(root => root.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>())
            .Count(creation => creation.Type.ToString()
                == "ProductionGenerationOwnerBundle");

        Require(ownerBundleCreations == 1,
            "persistent root preparation must be the only owner-bundle construction root");
        Require(persistentRoot.Contains("return new ProductionGenerationOwnerBundle(",
                StringComparison.Ordinal),
            "persistent root must own the one allowed owner-bundle construction");
        Require(!assembly.Contains("new ProductionGenerationOwnerBundle(",
                StringComparison.Ordinal),
            "provider assembly cannot construct a second owner graph");
    }

    private static void DynamicFallbackAndReflectionAreForbidden(
        params string[] sources)
    {
        string[] forbidden =
        [
            "Activator.CreateInstance",
            "Type.GetType",
            "GetConstructor(",
            "GetMethod(",
            "GetProperty(",
            "Assembly.Load",
            ".Invoke(",
            "Fallback",
            "fallback",
            "NoOp",
            "Noop",
            "DefaultProvider"
        ];

        foreach (string source in sources)
        {
            CompilationUnitSyntax root = Parse(source);
            Require(!root.DescendantTokens().Any(token => token.Text == "dynamic"),
                "provider assembly must not use dynamic dispatch");
            Require(!root.DescendantNodes().OfType<DefaultExpressionSyntax>().Any(),
                "provider assembly must not use default providers");
            foreach (string token in forbidden)
                Require(!source.Contains(token, StringComparison.Ordinal),
                    "provider assembly must not use fallback or reflection: " + token);
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw Failure("required source is missing: " + relativePath);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => MethodSyntax(type, methodName).ToFullString();

    private static MethodDeclarationSyntax MethodSyntax(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName);

    private static string InvocationName(InvocationExpressionSyntax invocation)
        => invocation.Expression.ToString();

    private static bool InvocationEndsWith(string actual, string expected)
        => actual == expected || actual.EndsWith(
            "." + expected, StringComparison.Ordinal);

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start); current != null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate ONI_Together repository root.");
    }

    private static void RequireOrderedInvocation(
        IReadOnlyList<string> values, params string[] expected)
    {
        int previous = -1;
        foreach (string value in expected)
        {
            int current = -1;
            for (int index = previous + 1; index < values.Count; index++)
            {
                if (InvocationEndsWith(values[index], value))
                {
                    current = index;
                    break;
                }
            }
            Require(current >= 0, "missing or out-of-order root call: " + value);
            previous = current;
        }
    }

    private static void RequireOrdered(string source, params string[] expected)
    {
        int previous = -1;
        foreach (string value in expected)
        {
            int current = source.IndexOf(value, previous + 1, StringComparison.Ordinal);
            Require(current >= 0, "missing or out-of-order source token: " + value);
            previous = current;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw Failure(message);
    }

    private static InvalidOperationException Failure(string message)
        => new("generation provider assembly composition contract: " + message);
}

internal static class ProductionGenerationProviderOperationalOwnerContractTests
{
    private static readonly (string Property, string Marker, string Concrete)[] Owners =
    [
        ("SimulationFactory", "simulationFactory",
            "ProductionGenerationSimulationFactory"),
        ("SessionControlFactory", "owners.SessionControlFactory",
            "ProductionSessionControlFactory"),
        ("CommandPlaneFactory", "commandPlanes",
            "ProductionGenerationCommandPlaneFactory"),
        ("Publication", "publication",
            "ProductionGenerationPublicationPort"),
        ("GenesisExecutor", "genesis",
            "FreshHostGenesisBootstrapExecutor"),
        ("NativeLayout", "preRoot.Protocol.NativeLayout", string.Empty),
        ("FreshHostOrigins", "originFacts",
            "FreshHostGenesisOriginFactsSource"),
        ("FreshHostRandomFacts", "preRoot.Identities.WorldEvents",
            "BootstrapWorldLifecycleEventSink"),
        ("FreshHostControlInputs", "FreshHostControlInputsFactory",
            "FreshHostControlInputsFactory"),
        ("ClientSessionPreload", "clientPreload",
            "AuthenticatedClientPreloadSource"),
        ("ClientControlInputs", "ClientControlInputsSource",
            "ClientControlInputsSource"),
        ("ClientActivation", "clientActivation",
            "ProductionClientSnapshotActivationFactory"),
        ("ClientHello", "ProductionClientHelloSource",
            "ProductionClientHelloSource")
    ];

    internal static int RunCli()
    {
        try
        {
            SourceBackedProviderOwnerGraphIsClosed();
            Console.WriteLine("PASS generation provider operational owner contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "RED generation provider operational owner contract: " + error);
            return 1;
        }
    }

    private static void SourceBackedProviderOwnerGraphIsClosed()
    {
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        (string Path, string Text)[] sources = Directory.EnumerateFiles(
                productionRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("ONI_Together.HeadlessTests",
                StringComparison.Ordinal))
            .Select(path => (path, File.ReadAllText(path)))
            .ToArray();
        ObjectCreationExpressionSyntax[] inputNodes = sources
            .SelectMany(source => Parse(source.Text).DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>())
            .Where(node => node.Type.ToString() == "ProductionGenerationProviderInputs")
            .ToArray();
        Require(inputNodes.Length == 1,
            "exactly one production caller must construct ProductionGenerationProviderInputs");
        ObjectCreationExpressionSyntax input = inputNodes[0];
        MethodDeclarationSyntax caller = input.Ancestors()
            .OfType<MethodDeclarationSyntax>().FirstOrDefault()
            ?? throw Failure("provider input construction has no source-backed caller");
        TypeDeclarationSyntax[] owners = input.Ancestors()
            .OfType<TypeDeclarationSyntax>().ToArray();
        Require(owners.Length > 0,
            "provider input construction has no owner type");
        Require(caller.Identifier.ValueText is "Compose"or "Create"or "Prepare",
            "provider input caller must be a composition/owner method");
        Require(owners.Any(owner => owner.Identifier.ValueText
                    == "ProductionGenerationProviderComposition"),
            "provider input caller must belong to the production composition graph");

        SeparatedSyntaxList<ArgumentSyntax> arguments = input.ArgumentList?.Arguments
            ?? throw Failure("provider input construction has no argument list");
        Require(arguments.Count == Owners.Length,
            "provider input construction must carry all 13 typed owners");
        foreach (int index in Enumerable.Range(0, Owners.Length))
        {
            string expression = arguments[index].Expression.ToString();
            Require(!string.IsNullOrWhiteSpace(expression)
                    && expression != "null" && expression != "default",
                "provider owner " + Owners[index].Property
                    + "cannot be null/default at the production caller");
            Require(expression == Owners[index].Marker
                    || expression.Contains("new " + Owners[index].Marker + "(",
                        StringComparison.Ordinal),
                "provider owner " + Owners[index].Property
                    + "must be source-backed by " + Owners[index].Marker);
        }

        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs");
        string compose = Type(composition, "ProductionGenerationProviderComposition");
        string method = Method(compose, "Compose");
        Require(method.Contains("new ProductionGenerationProviderComposer(",
                StringComparison.Ordinal),
            "provider composition must instantiate the typed production composer");
        Require(method.Contains("ProductionGenerationProviderInputs", StringComparison.Ordinal)
                || method.Contains("inputs", StringComparison.Ordinal),
            "provider composition must pass the source-backed input bundle");
        Require(!method.Contains("providers must be composed by their exact",
                StringComparison.Ordinal),
            "provider composition cannot terminate after root validation");

        ObjectCreationExpressionSyntax[] dependencies = sources
            .SelectMany(source => Parse(source.Text).DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>())
            .Where(node => node.Type.ToString() == "GenerationDependencies")
            .ToArray();
        Require(dependencies.Length == 1,
            "exactly one production caller must construct GenerationDependencies");
        SeparatedSyntaxList<ArgumentSyntax> dependencyArguments =
            dependencies[0].ArgumentList?.Arguments
            ?? throw Failure("GenerationDependencies has no argument list");
        Require(dependencyArguments.Count == 3,
            "GenerationDependencies must bind host/client/boundary inputs");
        Require(dependencyArguments.All(argument =>
                argument.Expression.ToString().Contains("new ", StringComparison.Ordinal)
                || argument.Expression.ToString().Contains("Inputs", StringComparison.Ordinal)),
            "GenerationDependencies arguments must be source-backed input owners");

        foreach ((string _, string _, string concrete) in Owners)
        {
            if (concrete.Length == 0) continue;
            int count = sources.SelectMany(source => Parse(source.Text)
                    .DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                .Count(node => node.Type.ToString() == concrete);
            Require(count == 1,
                concrete + "must have exactly one production construction owner");
        }
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path)) throw Failure("required source is missing: " + relativePath);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName).ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start); current != null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw Failure("could not locate ONI_Together repository root");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw Failure(message);
    }

    private static InvalidOperationException Failure(string message)
        => new("generation provider operational owner contract: " + message);
}
