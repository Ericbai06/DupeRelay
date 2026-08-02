using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
        SessionTransportSenderFailsClosed();
    }

    private static void CommandPlaneInterfaceKeepsTypedGenerationBoundary()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/P13SessionMaterializationSources.cs");
        string contract = Type(source, "IP13GenerationCommandPlaneFactory");
        string create = Method(contract, "Create");

        Require(contract, "internal interface IP13GenerationCommandPlaneFactory");
        Require(create, "P13GenerationCommandPlane Create(");
        Require(create, "P13AuthenticatedControlBootstrap bootstrap");
        Require(create, "P13CanonicalGenerationInputs inputs");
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
        Require(factory, ": IP13GenerationCommandPlaneFactory");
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
        Require(create, "public P13GenerationCommandPlane Create(");
        Require(create, "P13AuthenticatedControlBootstrap bootstrap");
        Require(create, "P13CanonicalGenerationInputs inputs");
        Require(create, "GenerationSimulationAggregate simulation");
        RequireOrdered(create,
            "if (bootstrap == null)",
            "if (inputs == null)",
            "if (simulation == null)",
            "CanonicalEpochGeneration generation = inputs.CanonicalGeneration",
            "bootstrap.CanonicalGeneration != generation",
            "var authority = new ProductionAuthorityRuntimePorts(",
            "P13SessionAdmissionPorts p13Admissions = CreateP13Admissions(",
            "IHostAuthoritySessionFactory host = CreateHostFactory(",
            "var client = new ClientSessionRuntimeFactory(",
            "var factories = new P13GenerationSessionFactories(",
            "simulation.RoleLoop",
            "HostAuthorityGenerationReservation hostReservation =",
            "_dependencies.HostSession.PrepareGeneration(",
            "return new P13GenerationCommandPlane(");
        Require(create, "throw new ArgumentException(");
        RequireAbsent(create, "new MultiplayerCommandPlanes");
        RequireAbsent(create, "new ClientSessionSlot");
        RequireAbsent(create, "new PersistentSimulationLoop");
        RequireAbsent(create, "DeterministicSimulation");
    }

    private static void NativeTransportFactoryDispatchesOnlyExactConfigurations()
    {
        string source = Source("Networking/Transport/P13NativeTransportFactory.cs");
        string factory = Type(source, "P13NativeTransportFactory");
        string host = Method(factory, "TryCreateHost");
        string client = Method(factory, "TryCreateClient");

        Require(factory, "public sealed class P13NativeTransportFactory");
        Require(factory, ": IP13NativeTransportFactory");
        Require(host,
            "P13NativeIngress ingress,");
        Require(host,
            "IP13NativeHostTransportConfiguration configuration,");
        Require(client,
            "P13NativeIngress ingress,");
        Require(client,
            "IP13NativeClientTransportConfiguration configuration,");

        RequireExactDispatch(host,
            "P13RiptideHostTransportConfiguration",
            "P13RiptideNativeTransportLifecycle",
            "P13SteamworksHostTransportConfiguration",
            "P13SteamworksNativeTransportLifecycle");
        RequireExactDispatch(client,
            "P13RiptideClientTransportConfiguration",
            "P13RiptideNativeTransportLifecycle",
            "P13SteamworksClientTransportConfiguration",
            "P13SteamworksNativeTransportLifecycle");

        foreach (string method in new[] { host, client })
        {
            RequireOrdered(method,
                "lifecycle = null;",
                "if (ingress == null || configuration == null)",
                "return false;");
            Require(method, "return false;");
            RequireAbsent(method, "Activator.CreateInstance");
            RequireAbsent(method, "new P13NativeTransportLifecycle");
            RequireAbsent(method, "return true;\n            }\n            return true;");
        }
    }

    private static void SessionTransportSenderFailsClosed()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/P13SessionTransportLifecycleContracts.cs");
        string lifecycle = Type(source, "P13SessionTransportLifecycle");
        string sender = Method(lifecycle, "TrySend");

        Require(sender, "bool IP13NativeTransportSender.TrySend(");
        Require(sender, "P13NativeTransportCarrier carrier,");
        Require(sender, "P13WirePayload payload)");
        RequireOrdered(sender,
            "if (carrier == null || payload == null)",
            "return false;",
            "IP13NativeTransportLifecycle native = CaptureNative();",
            "if (native == null)",
            "return false;",
            "try",
            "return native.TrySend(carrier, payload);",
            "catch (Exception)",
            "return false;");
        RequireAbsent(sender, "return true;");
        RequireAbsent(sender,
            "return native != null && native.TrySend(carrier, payload);");
    }

    private static void RequireExactDispatch(
        string method,
        string firstConfiguration,
        string firstLifecycle,
        string secondConfiguration,
        string secondLifecycle)
    {
        RequireOrdered(method,
            "if (configuration is " + firstConfiguration + ")",
            "lifecycle = new " + firstLifecycle + "(ingress);",
            "return true;",
            "if (configuration is " + secondConfiguration + ")",
            "lifecycle = new " + secondLifecycle + "(ingress);",
            "return true;",
            "return false;");
    }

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
