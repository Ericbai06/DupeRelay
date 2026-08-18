using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class D22AdmissionRestoreContractTests
{
    internal static int RunCli()
    {
        try
        {
            AdmissionModeAndRestorePlanContractsAreFailClosed();
            Console.WriteLine("PASS  admission mode and restore plan contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL  admission mode and restore plan contract: " + error);
            return 1;
        }
    }

    internal static void AdmissionModeAndRestorePlanContractsAreFailClosed()
    {
        OneAdmissionModeSurvives();
        ProductionCheckpointStoreHasOneConcreteRootOwner();
    }

    /// <summary>
    /// The admission/restore matrix used to have two columns. The reconnect one
    /// was unreachable -- nothing built the ClientReconnect that produced it --
    /// so the mode, both restore kinds it selected, and the whole live-rebind
    /// client path it fed are gone. What is pinned now is that they stay gone:
    /// a single reachable value per axis, and no branch anywhere that selects
    /// another. An older peer's wire value fails Enum.IsDefined at decode.
    /// </summary>
    private static void OneAdmissionModeSurvives()
    {
        string modes = Source("Multiplayer/Common/Session/AdmissionMode.cs");
        Require(modes, "Fresh = 1");
        Require(modes, "AdmissionSnapshot = 1");
        Require(modes, "ColdNativeSnapshot = 1");
        foreach (string gone in new[]
                 { "Reconnect = 2", "AppliedCheckpointStore = 2", "LiveNativeRebind = 2" })
            RequireAbsent(modes, gone);

        // Nothing may name the removed members anywhere in the mod.
        foreach (string file in new[]
                 {
                     "Multiplayer/Common/Session/ClientRestoreDescriptor.cs",
                     "Multiplayer/Common/Session/SessionControlContracts.cs",
                     "Multiplayer/Common/Session/SessionControlCodecs.cs",
                     "Multiplayer/Host/Joining/SessionAdmissionService.cs",
                     "Multiplayer/Client/Session/ClientRestorePlan.cs",
                     "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs",
                     "Multiplayer/Integration/Transport/ClientHandshakeDriver.cs",
                     "Multiplayer/Integration/Transport/SessionControlIngress.cs",
                 })
        {
            string source = Source(file);
            RequireAbsent(source, "AdmissionMode.Reconnect");
            RequireAbsent(source, "ClientReconnect");
            RequireAbsent(source, "ReconnectCredential");
        }

        // The descriptor carries no credential lineage and admits one shape.
        string descriptor = Source(
            "Multiplayer/Common/Session/ClientRestoreDescriptor.cs");
        RequireAbsent(descriptor, "ReconnectCredentialLineage");
        Require(descriptor,
            "if (SourceKind != ClientRestoreSourceKind.AdmissionSnapshot");

        // And the restore executor has one execution path, not a switch.
        string executor = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        Require(executor, "return runtimeFactory.CreateColdStart(initialized);");
        RequireAbsent(executor, "CreateLiveRebind");
        RequireAbsent(executor, "ResolveCheckpoint");
    }

    private static void ProductionCheckpointStoreHasOneConcreteRootOwner()
    {
        string ownerSource = Source(
            "Multiplayer/Integration/Runtime/ProductionClientCheckpointStoreOwner.cs");
        string owner = Type(ownerSource,
            "ProductionClientCheckpointStoreOwner");
        Require(owner, "IClientAppliedCheckpointStore Store");
        Require(owner, "new InMemoryClientAppliedCheckpointStore(");
        RequireAbsent(owner, "NoOp");
        RequireAbsent(owner, "default(IClientAppliedCheckpointStore)");

        string rootSource = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string prepare = Method(Type(rootSource,
            "ProductionPersistentRootComposition"), "PrepareOwners");
        RequireOrdered(prepare,
            "var checkpointStoreOwner = new ProductionClientCheckpointStoreOwner(",
            "checkpointStoreOwner.Store",
            "ClientSessionPorts(");
        int ownerCount = Parse(prepare).DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Count(node => node.Type.ToString()
                == "ProductionClientCheckpointStoreOwner");
        Require(ownerCount == 1,
            "persistent root must construct one checkpoint store owner");
        RequireAbsent(prepare, "new NoOpClientAppliedCheckpointStore");
        RequireAbsent(prepare, "new InMemoryClientAppliedCheckpointStore(");

        string factory = Source(
            "Multiplayer/Integration/Transport/ProductionSessionFactory.cs");
        Require(factory, "ClientPorts = dependencies.Client.Ports");
        RequireAbsent(factory, "new InMemoryClientAppliedCheckpointStore(");
        RequireAbsent(factory, "new ClientSessionPorts(");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "D22 admission/restore source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Type(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();

    private static string Method(string source, string methodName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .SelectMany(type => type.Members.OfType<MethodDeclarationSyntax>())
            .Single(node => node.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Constructor(string source, string parameterType)
        => Parse(source).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString() == parameterType))
            .ToFullString();

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "D22 admission/restore contract is missing: " + token);
    }

    private static void RequireAny(string source, params string[] tokens)
    {
        if (!tokens.Any(token => source.Contains(token, StringComparison.Ordinal)))
            throw new InvalidOperationException(
                "D22 admission/restore contract is missing any of: "
                + string.Join(", ", tokens));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(
                "D22 admission/restore contract is missing: " + message);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "D22 admission/restore contract contains forbidden token: " + token);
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
                    "D22 admission/restore contract is missing or out of order: "
                    + token);
            previous = current;
        }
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
}
