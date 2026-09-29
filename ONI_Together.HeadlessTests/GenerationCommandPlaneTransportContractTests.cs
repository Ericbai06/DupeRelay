using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

namespace ONI_Together.HeadlessTests;

internal static class GenerationCommandPlaneTransportContractTests
{
    internal static int RunCli()
    {
        try
        {
            GenerationCommandPlaneAndNativeTransportContractsAreFailClosed();
            Console.WriteLine(
                "PASS generation command-plane/native transport contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL generation command-plane/native transport contract: "
                + error);
            return 1;
        }
    }

    internal static void
        GenerationCommandPlaneAndNativeTransportContractsAreFailClosed()
    {
        CommandPlaneInterfaceKeepsTypedGenerationBoundary();
        CommandPlaneFactoryBindsHostClientAndRoleLoop();
        NativeTransportFactoryDispatchesOnlyExactConfigurations();
        SteamProductionBoundaryOwnsMigratedSources();
        SessionTransportSenderFailsClosed();
    }

    private static void CommandPlaneInterfaceKeepsTypedGenerationBoundary()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/SessionMaterializationSources.cs");
        string contract = Type(source, "IGenerationCommandPlaneFactory");
        string create = Method(contract, "Create");

        Require(contract, "internal interface IGenerationCommandPlaneFactory");
        Require(create, "GenerationCommandPlane Create(");
        Require(create, "AuthenticatedControlBootstrap bootstrap");
        Require(create, "CanonicalGenerationInputs inputs");
        Require(create, "GenerationSimulationAggregate simulation");
        RequireAbsent(create, "object control");
        RequireAbsent(create, "dynamic");
    }

    private static void CommandPlaneFactoryBindsHostClientAndRoleLoop()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationCommandPlaneFactory.cs");
        string factory = Type(source, "ProductionGenerationCommandPlaneFactory");
        string dependencies = Type(
            source, "ProductionGenerationCommandPlaneDependencies");
        string constructor = Constructor(
            factory, "ProductionGenerationCommandPlaneDependencies");
        string create = Method(factory, "Create");

        Require(factory,
            "internal sealed class ProductionGenerationCommandPlaneFactory");
        Require(factory, ": IGenerationCommandPlaneFactory");
        foreach (string typeName in new[]
                 {
                     "ProductionCommandPlaneDependencies",
                     "ProductionProtocolCodecs",
                     "SyncRegistry",
                     "ProposalRegistry",
                     "HostCommandPlannerRegistry",
                     "IHostAuthorityLifecycleBindingProjection",
                     "HostAuthoritySessionSlot",
                     "TypedHostSimulatorPort",
                     "HostWorldActivationPortSlot",
                     "IHostNativeCapturePlanner",
                     "string GameBuildId"
                 })
            Require(dependencies, typeName);

        Require(constructor,
            "ProductionGenerationCommandPlaneDependencies dependencies");
        Require(constructor, "_dependencies = dependencies");
        Require(create, "public GenerationCommandPlane Create(");
        Require(create, "AuthenticatedControlBootstrap bootstrap");
        Require(create, "CanonicalGenerationInputs inputs");
        Require(create, "GenerationSimulationAggregate simulation");
        RequireOrdered(create,
            "if (bootstrap == null)",
            "if (inputs == null)",
            "if (simulation == null)",
            "CanonicalEpochGeneration generation = inputs.CanonicalGeneration",
            "bootstrap.CanonicalGeneration != generation",
            "var authority = new ProductionAuthorityRuntimePorts(",
            "SessionAdmissionPorts sessionAdmissions = CreateAdmissions(",
            "IHostAuthoritySessionFactory host = CreateHostFactory(",
            "var client = new ClientSessionRuntimeFactory(",
            "var factories = new GenerationSessionFactories(",
            "_sessionSimulationLoop",
            "HostAuthorityGenerationReservation hostReservation =",
            "_dependencies.HostSession.PrepareGeneration(",
            "return new GenerationCommandPlane(");
        Require(create, "throw new ArgumentException(");
        RequireAbsent(create, "new MultiplayerCommandPlanes");
        RequireAbsent(create, "new ClientSessionSlot");
        RequireAbsent(create, "new PersistentSimulationLoop");
        RequireAbsent(create, "DeterministicSimulation");
    }

    private static void NativeTransportFactoryDispatchesOnlyExactConfigurations()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/NativeTransportFactory.cs");
        string factory = Type(source, "NativeTransportFactory");
        string host = Method(factory, "TryCreateHost");
        string client = Method(factory, "TryCreateClient");

        Require(factory, "public sealed class NativeTransportFactory");
        Require(factory, ": INativeTransportFactory");
        Require(host,
            "NativeIngress ingress,");
        Require(host,
            "INativeHostTransportConfiguration configuration,");
        Require(client,
            "NativeIngress ingress,");
        Require(client,
            "INativeClientTransportConfiguration configuration,");

        RequireExactDispatch(host,
            ("CompositeHostTransportConfiguration",
                "CompositeNativeTransportLifecycle"),
            ("SteamCompositeHostTransportConfiguration",
                "CompositeSteamNativeTransportLifecycle"),
            ("LiteNetHostTransportConfiguration",
                "LiteNetNativeTransportLifecycle"),
            ("LoopbackHostTransportConfiguration",
                "LoopbackNativeTransportLifecycle"),
            ("SteamworksHostTransportConfiguration",
                "SteamworksNativeTransportLifecycle"));
        RequireExactDispatch(client,
            ("LiteNetClientTransportConfiguration",
                "LiteNetNativeTransportLifecycle"),
            ("LoopbackClientTransportConfiguration",
                "LoopbackNativeTransportLifecycle"),
            ("SteamworksClientTransportConfiguration",
                "SteamworksNativeTransportLifecycle"));

        foreach (string method in new[] { host, client })
        {
            RequireOrdered(method,
                "lifecycle = null;",
                "if (ingress == null || configuration == null)",
                "return false;");
            Require(method, "return false;");
            RequireAbsent(method, "Activator.CreateInstance");
            RequireAbsent(method, "new NativeTransportLifecycle");
            RequireAbsent(method, "return true;\n            }\n            return true;");
        }
        Require(factory, "return false;");
        RequireAbsent(factory, "ONI_Together.Networking");
    }

    private static void SteamProductionBoundaryOwnsMigratedSources()
    {
        string boundary = Source("ProductionSourceBoundary.props");
        Require(boundary,
            "<Compile Include=\"Networking/Transport/Steamworks/SteamLobby*.cs\" />");
        Require(boundary,
            "<Compile Include=\"Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle*.cs\" />");

        string steamRoot = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            "Networking", "Transport", "Steamworks");
        string[] lifecycleSources = Directory.GetFiles(
            steamRoot, "SteamworksNativeTransportLifecycle*.cs");
        string[] lobbySources = Directory.GetFiles(steamRoot, "SteamLobby*.cs");
        if (lifecycleSources.Length == 0 || lobbySources.Length == 0)
            throw new InvalidOperationException(
                "Steam lifecycle/lobby production sources are missing.");

        RequireMigratedNamespace(lifecycleSources,
            "namespace ONI_Together.Multiplayer.Integration.Transport.Native.Steam");
        RequireMigratedNamespace(lobbySources,
            "namespace ONI_Together.Multiplayer.Integration.Transport.Steamworks");
    }

    private static void RequireMigratedNamespace(
        IEnumerable<string> paths,
        string expectedNamespace)
    {
        foreach (string path in paths)
        {
            string source = File.ReadAllText(path);
            Require(source, expectedNamespace);
            RequireAbsent(source, "namespace ONI_Together.Networking");
        }
    }

    private static void SessionTransportSenderFailsClosed()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs");
        string lifecycle = Type(source, "SessionTransportLifecycle");
        string sender = Method(lifecycle, "TrySend");

        Require(sender, "NativeTransportSendResult INativeTransportSender.TrySend(");
        Require(sender, "NativeTransportCarrier carrier,");
        Require(sender, "WirePayload payload)");
        RequireOrdered(sender,
            "if (carrier == null || payload == null)",
            "return NativeTransportSendResult.Rejected;",
            "INativeTransportLifecycle native = CaptureNative();",
            "if (native == null)",
            "return NativeTransportSendResult.Rejected;",
            "try",
            "return native.TrySend(carrier, payload);",
            "catch (Exception)",
            "return NativeTransportSendResult.Rejected;");
        RequireAbsent(sender, "return true;");
        RequireAbsent(sender,
            "return native != null && native.TrySend(carrier, payload);");
    }

    private static void RequireExactDispatch(
        string method,
        params (string Configuration, string Lifecycle)[] dispatches)
    {
        var tokens = new List<string>();
        foreach ((string configuration, string lifecycle) in dispatches)
        {
            tokens.Add("if (configuration is " + configuration + ")");
            tokens.Add("lifecycle = new " + lifecycle + "(");
            tokens.Add("ingress, new NativeConnectionGenerationAllocator());");
            tokens.Add("return true;");
        }
        tokens.Add("return false;");
        RequireOrdered(method, tokens.ToArray());

        int actualBranches = Count(method, "if (configuration is ");
        if (actualBranches != dispatches.Length)
            throw new InvalidOperationException(
                $"Native transport dispatch branch count expected "
                + $"{dispatches.Length}, actual {actualBranches}.");
    }

    private static int Count(string source, string token)
        => source.Split(token, StringSplitOptions.None).Length - 1;

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Generation command-plane/transport source is missing: " + path);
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
                "Generation command-plane/transport contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Generation command-plane/transport contract contains forbidden token: "
                + token);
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
                    "Generation command-plane/transport contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
