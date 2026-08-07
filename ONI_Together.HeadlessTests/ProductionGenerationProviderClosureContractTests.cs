using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ProductionGenerationProviderClosureContractTests
{
    private static readonly (string Id, string Field, string OwnerType, string Property,
        string PropertyType)[] ExpectedProviders =
    [
        ("generation.simulation.factory", "SimulationFactory",
            "ProductionGenerationFactoryProviders", "Simulations",
            "ProductionGenerationSimulationFactory"),
        ("generation.session-control.factory", "SessionControlFactory",
            "ProductionGenerationFactoryProviders", "Controls",
            "ProductionSessionControlFactory"),
        ("generation.command-plane.factory", "CommandPlaneFactory",
            "ProductionGenerationFactoryProviders", "CommandPlanes",
            "IGenerationCommandPlaneFactory"),
        ("generation.publication", "Publication",
            "ProductionGenerationRuntimeProviders", "Publication",
            "IGenerationPublicationPort"),
        ("generation.genesis.executor", "GenesisExecutor",
            "ProductionGenerationRuntimeProviders", "Genesis",
            "FreshHostGenesisBootstrapExecutor"),
        ("generation.native-layout", "NativeLayout",
            "ProductionGenerationRuntimeProviders", "NativeLayout",
            "ICanonicalNativeLayoutPort"),
        ("generation.fresh-host.origins", "FreshHostOrigins",
            "FreshHostActivationPorts", "Origins",
            "IFreshHostGenesisActivationSource"),
        ("generation.fresh-host.random-facts", "FreshHostRandomFacts",
            "FreshHostActivationPorts", "RandomFacts",
            "IFreshHostWorldRandomFactSource"),
        ("generation.fresh-host.control-inputs", "FreshHostControlInputs",
            "SessionActivationSources", "HostControls",
            "IFreshHostControlInputsFactory"),
        ("generation.client.session-start", "ClientSessionStart",
            "SessionActivationSources", "ClientPreloads",
            "IAuthenticatedClientPreloadSource"),
        ("generation.client.control-inputs", "ClientControlInputs",
            "SessionActivationSources", "ClientControls",
            "IClientControlInputsSource")
    ];

    private static readonly (string Id, string OwnerType, string Property,
        string PropertyType)[] ExpectedNestedOwners =
    [
        ("generation.client.session-start", "SessionActivationSources",
            "ClientActivation", "IClientSnapshotActivationFactory")
    ];

    private static readonly (string Property, string Type, string Id)[] InputProperties =
    [
        ("SimulationFactory", "ProductionGenerationSimulationFactory",
            "generation.simulation.factory"),
        ("SessionControlFactory", "ProductionSessionControlFactory",
            "generation.session-control.factory"),
        ("CommandPlaneFactory", "IGenerationCommandPlaneFactory",
            "generation.command-plane.factory"),
        ("Publication", "IGenerationPublicationPort", "generation.publication"),
        ("GenesisExecutor", "FreshHostGenesisBootstrapExecutor",
            "generation.genesis.executor"),
        ("NativeLayout", "ICanonicalNativeLayoutPort", "generation.native-layout"),
        ("FreshHostOrigins", "IFreshHostGenesisActivationSource",
            "generation.fresh-host.origins"),
        ("FreshHostRandomFacts", "IFreshHostWorldRandomFactSource",
            "generation.fresh-host.random-facts"),
        ("FreshHostControlInputs", "IFreshHostControlInputsFactory",
            "generation.fresh-host.control-inputs"),
        ("ClientSessionPreload", "IAuthenticatedClientPreloadSource",
            "generation.client.session-start"),
        ("ClientControlInputs", "IClientControlInputsSource",
            "generation.client.control-inputs"),
        ("ClientActivation", "IClientSnapshotActivationFactory",
            "generation.client.session-start")
    ];

    internal static int RunCli()
    {
        try
        {
            GenerationProviderClosureIsFailClosed();
            Console.WriteLine("PASS generation provider closure contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation provider closure contract: " + error);
            return 1;
        }
    }

    internal static void GenerationProviderClosureIsFailClosed()
    {
        string providers = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationAssemblyProviders.cs");
        string lifecycle = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string preRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        string composer = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs");

        ExactProviderIds(providers);
        UniqueTypedOwners(providers, lifecycle);
        ProviderConstructorsAreFailClosed(providers, lifecycle, composer);
        ComposerInputsAreExact(composer);
        ComposerBindsAllOwnersExactlyOnce(composer);
        ComposerIsAtomicAndFailClosed(composer);
        SlotBindingIsOneShot(preRoot);
        ProductionHasOneCompositionRoot(composer);
        DynamicAndFallbackConstructionIsForbidden(providers, lifecycle, composer);
    }

    private static void ExactProviderIds(string source)
    {
        string ids = Type(source, "ProductionGenerationAssemblyProviderIds");
        FieldDeclarationSyntax[] constants = Parse(ids).DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(modifier => modifier.Text == "const"))
            .ToArray();
        Require(constants.Length == ExpectedProviders.Length,
            "provider id constants must be exactly the 11 frozen ids");

        foreach ((string id, string field, _, _, _) in ExpectedProviders)
        {
            FieldDeclarationSyntax declaration = constants.SingleOrDefault(item =>
                item.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == field))
                ?? throw Failure("missing provider id field " + field);
            VariableDeclaratorSyntax variable = declaration.Declaration.Variables.Single(
                item => item.Identifier.ValueText == field);
            Require(variable.Initializer?.Value is LiteralExpressionSyntax literal
                    && literal.Token.ValueText == id,
                "provider id field " + field + "must equal " + id);
        }

        FieldDeclarationSyntax allIds = Parse(ids).DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(field => field.Declaration.Variables.Any(variable =>
                variable.Identifier.ValueText == "AllIds"));
        InitializerExpressionSyntax array = allIds.DescendantNodes()
            .OfType<InitializerExpressionSyntax>().Single();
        string[] fields = array.Expressions
            .Select(expression => expression.ToString()).ToArray();
        RequireSequence(fields, ExpectedProviders.Select(item => item.Field),
            "provider AllIds order");
    }

    private static void UniqueTypedOwners(string providers, string lifecycle)
    {
        string[] sources = [providers, lifecycle];
        var ownerKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string id, _, string ownerType, string property, string propertyType)
                 in ExpectedProviders)
        {
            string ownerSource = sources.Single(source => HasType(source, ownerType));
            string owner = Type(ownerSource, ownerType);
            PropertyDeclarationSyntax declaration = Parse(owner).DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .SingleOrDefault(item => item.Identifier.ValueText == property)
                ?? throw Failure("provider " + id + "has no typed owner property");
            Require(declaration.Type.ToString() == propertyType,
                "provider " + id + "owner type must be " + propertyType);
            Require(ownerKeys.Add(ownerType + "." + property),
                "provider " + id + "has a duplicate typed owner");
        }
        foreach ((string id, string ownerType, string property, string propertyType)
                 in ExpectedNestedOwners)
        {
            string ownerSource = sources.Single(source => HasType(source, ownerType));
            string owner = Type(ownerSource, ownerType);
            PropertyDeclarationSyntax declaration = Parse(owner).DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .SingleOrDefault(item => item.Identifier.ValueText == property)
                ?? throw Failure("provider " + id + "has no typed nested owner property");
            Require(declaration.Type.ToString() == propertyType,
                "provider " + id + "nested owner type must be " + propertyType);
            Require(ownerKeys.Add(ownerType + "." + property),
                "provider " + id + "has a duplicate nested typed owner");
        }
        Require(ownerKeys.Count == ExpectedProviders.Length + ExpectedNestedOwners.Length,
            "provider owners must be unique across frozen ids and nested activation owners");
    }

    private static void ProviderConstructorsAreFailClosed(
        string providers, string lifecycle, string composer)
    {
        foreach (string ownerType in ExpectedProviders.Select(item => item.OwnerType).Distinct())
        {
            string ownerSource = HasType(providers, ownerType) ? providers : lifecycle;
            string declaration = Type(ownerSource, ownerType);
            ConstructorDeclarationSyntax constructor = Parse(declaration).DescendantNodes()
                .OfType<ConstructorDeclarationSyntax>().Single();
            foreach (ParameterSyntax parameter in constructor.ParameterList.Parameters)
            {
                string name = parameter.Identifier.ValueText;
                string normalized = constructor.ToFullString()
                    .Replace(" ", "", StringComparison.Ordinal)
                    .Replace("\r", "", StringComparison.Ordinal)
                    .Replace("\n", "", StringComparison.Ordinal);
                Require(normalized.Contains(name + "??throw", StringComparison.Ordinal),
                    ownerType + "must reject null " + name);
            }
        }

        string inputs = Type(composer, "ProductionGenerationProviderInputs");
        ConstructorDeclarationSyntax inputConstructor = Parse(inputs).DescendantNodes()
            .OfType<ConstructorDeclarationSyntax>().Single();
        foreach ((string _, string _, string id) in InputProperties)
            Require(inputConstructor.ToFullString().Contains(
                    "ProductionGenerationAssemblyProviderIds." +
                    ExpectedProviders.Single(item => item.Id == id).Field,
                    StringComparison.Ordinal),
                "input constructor must diagnose missing provider " + id);
    }

    private static void ComposerInputsAreExact(string source)
    {
        string inputs = Type(source, "ProductionGenerationProviderInputs");
        PropertyDeclarationSyntax[] properties = Parse(inputs).DescendantNodes()
            .OfType<PropertyDeclarationSyntax>().ToArray();
        const int DirectActivationInputCount = 1;
        Require(properties.Length == InputProperties.Length + DirectActivationInputCount,
            "provider inputs must expose the frozen providers and direct client hello");
        foreach ((string property, string type, _) in InputProperties)
        {
            PropertyDeclarationSyntax declaration = properties.SingleOrDefault(item =>
                item.Identifier.ValueText == property)
                ?? throw Failure("missing typed provider input " + property);
            Require(declaration.Type.ToString() == type,
                "provider input " + property + "must be typed as " + type);
            Require(declaration.AccessorList != null,
                "provider input " + property + "must be an immutable property");
        }
        PropertyDeclarationSyntax clientHello = properties.SingleOrDefault(item =>
            item.Identifier.ValueText == "ClientHello")
            ?? throw Failure("missing typed provider input ClientHello");
        Require(clientHello.Type.ToString() == "IClientHelloSource",
            "provider input ClientHello must be typed as IClientHelloSource");
    }

    private static void ComposerBindsAllOwnersExactlyOnce(string source)
    {
        string composer = Type(source, "ProductionGenerationProviderComposer");
        string compose = Method(composer, "Compose");
        Require(compose.Contains(
                "ProductionGenerationProviderInputs inputs", StringComparison.Ordinal),
            "Compose must accept the typed provider input bundle");
        foreach ((string property, _, _) in InputProperties)
            Require(compose.Contains("inputs." + property, StringComparison.Ordinal),
                "Compose must consume typed owner " + property);
        Require(compose.Contains("inputs.ClientHello", StringComparison.Ordinal),
            "Compose must consume typed owner ClientHello");

        int bindCount = Parse(compose).DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Count(IsBindOperationalAssembly);
        Require(bindCount == 1,
            "provider composer must call the operational bind seam exactly once");
        RequireOrdered(compose,
            "RequireClosedProviderIds();",
            "RequireDistinctOwners(inputs);",
            "new ProductionGenerationAssemblyProviders(",
            "_slots.BindOperationalAssembly(providers)",
            "_slots.RequireOperationalAssemblyBinding()");
        Require(compose.Contains("_composeAttempted", StringComparison.Ordinal)
                && compose.Contains("if (_composeAttempted)", StringComparison.Ordinal)
                && compose.Contains("_composeAttempted = true", StringComparison.Ordinal),
            "provider composition must be one-shot before binding");
        Require(Type(source, "ProductionGenerationProviderComposer")
                .Contains("ProductionGenerationSlots slots", StringComparison.Ordinal),
            "composer must receive the existing generation slots owner");
    }

    private static void ComposerIsAtomicAndFailClosed(string source)
    {
        string composer = Type(source, "ProductionGenerationProviderComposer");
        string compose = Method(composer, "Compose");
        RequireOrdered(compose,
            "if (inputs == null)",
            "RequireClosedProviderIds();",
            "RequireDistinctOwners(inputs);");
        Require(compose.Contains("new ProductionGenerationFactoryProviders(",
                StringComparison.Ordinal), "factory provider group must be explicit");
        Require(compose.Contains("new ProductionGenerationRuntimeProviders(",
                StringComparison.Ordinal), "runtime provider group must be explicit");
        Require(compose.Contains("new ProductionGenerationActivationProviders(",
                StringComparison.Ordinal), "activation provider group must be explicit");
        Require(Method(composer, "RequireDistinctOwners").Contains(
                "OwnerReferenceComparer.Instance", StringComparison.Ordinal),
            "owner uniqueness must use reference identity, not value equality");
        Require(Method(composer, "RequireClosedProviderIds").Contains(
                "ProductionGenerationAssemblyProviderIds.All",
                StringComparison.Ordinal),
            "closed provider check must consume the frozen source-owned id list");
    }

    private static void SlotBindingIsOneShot(string source)
    {
        string slots = Type(source, "ProductionGenerationSlots");
        string bind = Method(slots, "BindOperationalAssembly");
        RequireOrdered(bind,
            "if (providers == null)",
            "lock (_assemblyGate)",
            "if (_assembly != null)",
            "throw new InvalidOperationException(",
            "_assembly = ProductionGenerationAssemblyProviderBinding.Create(");
        Require(bind.Contains("new GenerationProcessSlots(",
                StringComparison.Ordinal),
            "slot binding must construct one process-slot bundle");
        Require(bind.Contains("Termination", StringComparison.Ordinal),
            "slot binding must retain the existing termination owner");
    }

    private static void ProductionHasOneCompositionRoot(string composer)
    {
        string productionRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        IEnumerable<string> files = Directory.EnumerateFiles(
            productionRoot, "*.cs", SearchOption.AllDirectories);
        int declarationCount = 0;
        int invocationCount = 0;
        int providerBundleCount = 0;
        foreach (string file in files)
        {
            CompilationUnitSyntax root = Parse(File.ReadAllText(file));
            declarationCount += root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Count(method => method.Identifier.ValueText == "BindOperationalAssembly");
            invocationCount += root.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Count(IsBindOperationalAssembly);
            providerBundleCount += root.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Count(expression => expression.Type.ToString()
                    == "ProductionGenerationAssemblyProviders");
        }
        Require(declarationCount == 1,
            "there must be one operational assembly bind declaration");
        Require(invocationCount == 1,
            "there must be one operational assembly bind invocation/root");
        Require(providerBundleCount == 1,
            "there must be one provider bundle construction root");
        Require(!composer.Contains("ProductionProcessTopology", StringComparison.Ordinal),
            "provider composer must not construct a second process root");
    }

    private static void DynamicAndFallbackConstructionIsForbidden(
        params string[] sources)
    {
        foreach (string source in sources)
        {
            CompilationUnitSyntax root = Parse(source);
            Require(!root.DescendantTokens().Any(token => token.Text == "dynamic"),
                "provider composition must not use dynamic dispatch");
            Require(!root.DescendantNodes().OfType<DefaultExpressionSyntax>().Any(),
                "provider composition must not use default providers");
            Require(!source.Contains("Activator.CreateInstance", StringComparison.Ordinal)
                    && !source.Contains("Type.GetType", StringComparison.Ordinal)
                    && !source.Contains("GetConstructor(", StringComparison.Ordinal),
                "provider composition must not use reflection or dynamic construction");
            Require(!source.Contains("NoOp", StringComparison.Ordinal)
                    && !source.Contains("Noop", StringComparison.Ordinal)
                    && !source.Contains("Fallback", StringComparison.Ordinal)
                    && !source.Contains("DefaultProvider", StringComparison.Ordinal),
                "provider composition must not use no-op/default/fallback providers");
        }
    }

    private static bool IsBindOperationalAssembly(InvocationExpressionSyntax invocation)
        => invocation.Expression.ToString().EndsWith(
            "BindOperationalAssembly", StringComparison.Ordinal);

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static bool HasType(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Any(type => type.Identifier.ValueText == typeName);

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string type, string methodName)
        => Parse(type).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName).ToFullString();

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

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

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw Failure(message);
    }

    private static void RequireSequence(
        IReadOnlyList<string> actual, IEnumerable<string> expected, string label)
    {
        string[] expectedValues = expected.ToArray();
        Require(actual.Count == expectedValues.Length
                && actual.SequenceEqual(expectedValues, StringComparer.Ordinal),
            label + "is not exact");
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1, StringComparison.Ordinal);
            if (current < 0)
                throw Failure("missing or out-of-order token: " + token);
            previous = current;
        }
    }

    private static InvalidOperationException Failure(string message)
        => new("generation provider closure contract: " + message);
}
