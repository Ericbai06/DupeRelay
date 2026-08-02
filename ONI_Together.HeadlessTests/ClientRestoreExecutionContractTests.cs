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
        ReconnectUsesExistingWorldWithoutNativeLoad();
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
            "if (!Enum.IsDefined(typeof(P13AdmissionMode), plan.AdmissionMode))",
            "ClientRestorePlan resolved = ResolveCheckpoint(plan, checkpointStore);");
        RequireOrdered(execute,
            "ClientAppliedCheckpoint checkpoint = resolved.InitialCheckpoint",
            "var epoch = new ClientEpochTransaction();",
            "epoch.Prepare(",
            "ClientCheckpointRestoreValidator.ValidateForAdmission(",
            "ClientCheckpointRestoreValidator.ValidateForPlan(",
            "ClientSessionStart initialized = start.WithCheckpoint(",
            "runtimeFactory.CreateCursors(initialized);",
            "switch (plan.ExecutionKind)",
            "return runtimeFactory.CreateColdStart(initialized);",
            "return runtimeFactory.CreateLiveRebind(initialized);");

        Require(CountInvocations(execute, "Read") == 0,
            "restore executor must delegate checkpoint reading to one resolver");
        string resolve = Method(Type(source, "ClientRestorePlanExecutor"),
            "ResolveCheckpoint");
        RequireOrdered(resolve,
            "if (plan.SourceKind != ClientRestoreSourceKind.AppliedCheckpointStore)",
            "ClientAppliedCheckpoint checkpoint = plan.InitialCheckpoint;",
            "if (checkpoint != null)",
            "checkpoint.Identity.ExactlyEquals(",
            "plan.ExpectedCheckpointIdentity)",
            "return plan;",
            "checkpointStore.Read(",
            "plan.ExpectedCheckpointIdentity)",
            "read.Checkpoint.Identity.ExactlyEquals(",
            "return plan.WithCheckpoint(read.Checkpoint);");
        Require(CountInvocations(resolve, "Read") == 1,
            "checkpoint resolver must read the durable checkpoint exactly once");
        Require(CountInvocations(execute, "CreateCursors") == 1,
            "restore executor must construct cursor ownership exactly once");
        Require(CountInvocations(execute, "CreateColdStart") == 1,
            "restore executor must have one cold dispatch");
        Require(CountInvocations(execute, "CreateLiveRebind") == 1,
            "restore executor must have one live dispatch");
        RequireAbsent(execute, "runtimeFactory.Create(");
        RequireAbsent(execute, "new ClientSessionRuntimeFactory(");
    }

    private static void FreshAdmissionIsColdOnly()
    {
        string planSource = Source(
            "Multiplayer/Client/Session/ClientRestorePlan.cs");
        string plan = Type(planSource, "ClientRestorePlan");
        string constructor = Constructor(plan, "nativeWorldProof");
        RequireOrdered(constructor,
            "if (admissionMode == P13AdmissionMode.Fresh",
            "sourceKind != ClientRestoreSourceKind.AdmissionSnapshot",
            "executionKind != ClientRestoreExecutionKind.ColdNativeSnapshot",
            "initialCheckpoint == null",
            "reconnectCredentialLineage != null");

        string factory = Type(planSource, "ClientRestorePlanFactory");
        string fresh = Method(factory, "CreateFresh");
        RequireOrdered(fresh,
            "RequireAdmission(admission, P13AdmissionMode.Fresh)",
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

    private static void ReconnectUsesExistingWorldWithoutNativeLoad()
    {
        string source = Source(
            "Multiplayer/Client/Session/ClientRestorePlan.cs");
        string factory = Type(source, "ClientRestorePlanFactory");
        string reconnect = Method(factory, "CreateReconnect");
        RequireOrdered(reconnect,
            "RequireAdmission(admission, P13AdmissionMode.Reconnect)",
            "if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));",
            "if (nativeWorldProof == null)",
            "new ClientRestorePlan(");

        string sessionSource = Source(
            "Multiplayer/Client/ClientSessionFactory.cs");
        string live = Method(Type(sessionSource,
            "ClientSessionRuntimeFactory"), "CreateLiveRebind");
        RequireOrdered(live,
            "if (start == null)",
            "ValidateLiveRebind(start);",
            "ClientEpochBinding binding",
            "_ports.NativeWorldRebind.ValidateExistingWorld(",
            "new ClientNativeWorldRebindRequest(",
            "binding,",
            "start.Epoch.Snapshot,",
            "start.Simulation.InitialCheckpoint",
            "runtime.StartExistingWorldRebind();",
            "return runtime;");
        RequireAbsent(live, "StartNativeLoad();");
        RequireAbsent(live, "SaveLoader");
        RequireAbsent(live, ".Load(");
        RequireAbsent(live, "CreateColdStart(");
        RequireAbsent(live, "ClientNativeWorldRebindUnavailableException");

        string runtimeSource = Source(
            "Multiplayer/Client/ClientSessionSlot.cs");
        string existing = Method(Type(runtimeSource,
            "ClientSessionRuntime"), "StartExistingWorldRebind");
        RequireOrdered(existing,
            "_worldLoadFence.BeginExistingWorld(",
            "Epoch.CompleteExistingWorldRebind(",
            "BeginTailReplay()",
            "_continuationCompleted = true");
        string beginTail = Method(Type(runtimeSource,
            "ClientSessionRuntime"), "BeginTailReplay");
        RequireOrdered(beginTail,
            "_worldLoadFence.AdvanceToTailReplay()",
            "_tail.BeginReplay()",
            "_tailBuffer.TryBind(");
        RequireAbsent(existing, "StartNativeLoad");
        RequireAbsent(existing, "BeginNativeLoad");
        RequireAbsent(existing, "SaveLoader");
        RequireAbsent(existing, ".Load(");

        string fenceSource = Source(
            "Multiplayer/Client/Session/ClientWorldLoadFence.cs");
        string beginExisting = Method(Type(fenceSource,
            "ClientWorldLoadFence"), "BeginExistingWorld");
        RequireOrdered(beginExisting,
            "_lifecycle.TryBegin(",
            "WorldLoadLifecycleRole.ClientSnapshot",
            "_lifecycle.TryMarkWorldLoaded(",
            "generatedWorld: false",
            "_lifecycle.TryBeginContinuation(");
        RequireAbsent(beginExisting, "BeginNativeLoad");

        string epochSource = Source(
            "Multiplayer/Client/Session/ClientEpochTransaction.cs");
        string completeExisting = Method(Type(epochSource,
            "ClientEpochTransaction"), "CompleteExistingWorldRebind");
        RequireOrdered(completeExisting,
            "if (binding == null)",
            "ReferenceEquals(_binding, binding)",
            "_state != ClientEpochState.Loading",
            "_state = ClientEpochState.SnapshotValidated",
            "ClientStepStatus.Applied");
        RequireAbsent(completeExisting, "CompleteAfterNativeSpawn");
        RequireAbsent(completeExisting, "BeginNativeLoad");

        string executorSource = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        string execute = Method(Type(executorSource,
            "ClientRestorePlanExecutor"), "Execute");
        RequireOrdered(execute,
            "case ClientRestoreExecutionKind.LiveNativeRebind:",
            "return runtimeFactory.CreateLiveRebind(initialized);");
    }

    private static int CountInvocations(string source, string methodName)
        => Parse(source).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(node => node.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == methodName);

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
