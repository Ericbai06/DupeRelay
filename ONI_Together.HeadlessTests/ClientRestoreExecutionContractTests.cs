using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class ClientRestoreExecutionContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientRestoreExecutionIsFailClosed();
            Console.WriteLine("PASS client restore execution contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client restore execution contract: " + error);
            return 1;
        }
    }

    internal static void ClientRestoreExecutionIsFailClosed()
    {
        FactoryCreateUsesTheValidationExecutor();
        ExecutorReadsAndDispatchesOnce();
        FreshAdmissionIsColdOnly();
        TheExistingWorldRebindPathIsGone();
    }

    private static void FactoryCreateUsesTheValidationExecutor()
    {
        string source = Source("Multiplayer/Client/ClientSessionFactory.cs");
        string factory = Type(source, "ClientSessionRuntimeFactory");
        string create = Method(factory, "Create");

        Require(factory, ": IClientSessionRuntimeFactory");
        RequireOrdered(create,
            "if (start == null) throw new ArgumentNullException(nameof(start));",
            "new ClientRestorePlanExecutor().Execute(",
            "start.RestorePlan,",
            "start,",
            "this,",
            "_ports.CheckpointStore");
        RequireAbsent(create, "CreateColdStart(");
        RequireAbsent(create, "CreateLiveRebind(");
        RequireAbsent(create, "checkpointStore.Read(");
        Require(CountInvocations(create, "Execute") == 1,
            "factory Create must invoke exactly one restore executor");
    }

    private static void ExecutorReadsAndDispatchesOnce()
    {
        string source = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        string execute = Method(Type(source, "ClientRestorePlanExecutor"),
            "Execute");

        RequireOrdered(execute,
            "if (plan == null) throw new ArgumentNullException(nameof(plan));",
            "if (start == null) throw new ArgumentNullException(nameof(start));",
            "if (runtimeFactory == null)",
            "if (!Enum.IsDefined(typeof(AdmissionMode), plan.AdmissionMode))");
        // The plan now arrives with its checkpoint already on it: the store
        // resolution existed for the reconnect source kind, which is gone.
        RequireOrdered(execute,
            "ClientAppliedCheckpoint checkpoint = plan.InitialCheckpoint",
            "var epoch = new ClientEpochTransaction();",
            "epoch.Prepare(",
            "ClientCheckpointRestoreValidator.ValidateForAdmission(",
            "ClientSessionStart initialized = start.WithCheckpoint(",
            "runtimeFactory.CreateCursors(initialized);",
            "return runtimeFactory.CreateColdStart(initialized);");

        Require(CountInvocations(execute, "Read") == 0,
            "restore executor must not read the durable checkpoint itself");
        Require(CountInvocations(execute, "CreateCursors") == 1,
            "restore executor must construct cursor ownership exactly once");
        Require(CountInvocations(execute, "CreateColdStart") == 1,
            "restore executor must have one cold dispatch");
        Require(CountInvocations(execute, "CreateLiveRebind") == 0,
            "the live-rebind dispatch was unreachable and is gone");
        RequireAbsent(execute, "runtimeFactory.Create(");
        RequireAbsent(execute, "new ClientSessionRuntimeFactory(");
    }

    private static void FreshAdmissionIsColdOnly()
    {
        string planSource = Source(
            "Multiplayer/Client/Session/ClientRestorePlan.cs");
        string plan = Type(planSource, "ClientRestorePlan");
        // One shape, asserted unconditionally: the mode that selected any other
        // was unreachable and is gone, so this is no longer a Fresh-only branch.
        RequireOrdered(plan,
            "sourceKind != ClientRestoreSourceKind.AdmissionSnapshot",
            "executionKind != ClientRestoreExecutionKind.ColdNativeSnapshot",
            "initialCheckpoint == null");
        RequireAbsent(plan, "nativeWorldProof");
        RequireAbsent(plan, "reconnectCredentialLineage");

        string factory = Type(planSource, "ClientRestorePlanFactory");
        string fresh = Method(factory, "CreateFresh");
        RequireOrdered(fresh,
            "RequireAdmission(admission, AdmissionMode.Fresh)",
            "if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));",
            "ClientAppliedCheckpoint checkpoint = CreateAdmissionCheckpoint(admission);",
            "if (checkpoint.Revision != 0)",
            "new ClientRestorePlan(");
        RequireAbsent(fresh, "CreateReconnect(");
        RequireAbsent(fresh, "AppliedCheckpointStore");
        RequireAbsent(fresh, "LiveNativeRebind");
        RequireAbsent(fresh, "nativeWorldProof");

        string sessionSource = Source(
            "Multiplayer/Client/ClientSessionFactory.cs");
        string cold = Method(Type(sessionSource,
            "ClientSessionRuntimeFactory"), "CreateColdStart");
        RequireOrdered(cold,
            "if (start == null)",
            "if (start.RestorePlan.ExecutionKind",
            "!= ClientRestoreExecutionKind.ColdNativeSnapshot)",
            "throw new InvalidOperationException(",
            "ValidateCatalogs(start.Epoch.Lease)",
            "runtime.StartNativeLoad();");
        RequireAbsent(cold, "CreateLiveRebind(");
    }

    private static int CountInvocations(string source, string methodName)
        => Parse(source).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(node => node.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == methodName);

    /// <summary>
    /// A joiner used to have a second way in: reuse the already-loaded world
    /// and rebind natively, taken only by a reconnect admission. Nothing ever
    /// produced that admission, so the path could not run; it is gone, along
    /// with the rebind port and proof that existed only to validate it. A cold
    /// load of the admission snapshot is now the only way a client starts.
    /// </summary>
    private static void TheExistingWorldRebindPathIsGone()
    {
        string sessionSource = Source(
            "Multiplayer/Client/ClientSessionFactory.cs");
        foreach (string gone in new[]
                 {
                     "CreateLiveRebind",
                     "ValidateLiveRebind",
                     "NativeWorldRebind",
                     "IClientLiveRebindFactory",
                 })
            RequireAbsent(sessionSource, gone);

        string planSource = Source("Multiplayer/Client/Session/ClientRestorePlan.cs");
        RequireAbsent(planSource, "CreateReconnect");
        RequireAbsent(planSource, "IClientNativeWorldRebindProof");
        RequireAbsent(planSource, "NativeWorldProof");

        // The executor runs one path with no switch and no store resolution.
        string executor = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        Require(executor, "return runtimeFactory.CreateColdStart(initialized);");
        RequireAbsent(executor, "switch (plan.ExecutionKind)");
        RequireAbsent(executor, "ResolveCheckpoint");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together",
            relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "Client restore execution source is missing: " + path);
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

    private static string Constructor(string source, string parameterName)
        => Parse(source).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Identifier.ValueText == parameterName))
            .ToFullString();

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Client restore execution contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Client restore execution contract contains forbidden token: "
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
                    "Client restore execution contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(
                "Client restore execution contract is missing: " + message);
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
