using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class ClientNativeWorldRebindContractTests
{
    internal static int RunCli()
    {
        try
        {
            ClientNativeWorldRebindIsOperationalAndFailClosed();
            Console.WriteLine("PASS client native-world rebind contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client native-world rebind contract: " + error);
            return 1;
        }
    }

    internal static void ClientNativeWorldRebindIsOperationalAndFailClosed()
    {
        string planSource = Source("Multiplayer/Client/Session/ClientRestorePlan.cs");
        string plan = Type(planSource, "ClientRestorePlan");
        string factory = Type(planSource, "ClientRestorePlanFactory");
        string projectionSource = Source(
            "Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs");
        string projection = Type(projectionSource,
            "AuthenticatedClientSessionProjection");
        string runtimeSource = Source("Multiplayer/Client/ClientSessionFactory.cs");
        string runtimeFactory = Type(runtimeSource, "ClientSessionRuntimeFactory");
        string unavailableSource = Source(
            "Multiplayer/Client/ClientNativeWorldRebindPort.cs");
        string executorSource = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        string executor = Type(executorSource, "ClientRestorePlanExecutor");
        string validatorSource = Source(
            "Multiplayer/Client/Joining/ClientCheckpointRestoreValidator.cs");
        string validator = Type(validatorSource,
            "ClientCheckpointRestoreValidator");

        PlanRequiresNativeProofAndGenerationIdentity(planSource, plan);
        ReconnectFactoryRequiresProof(factory);
        ProjectionReadsAndValidatesExactCheckpoint(projection);
        TypedRebindPortIsInjected(
            unavailableSource, runtimeSource, runtimeFactory);
        ProductionRootInjectsTypedRebindPort();
        ProductionPortValidatesExactExistingWorld();
        RuntimeFactoryUsesTypedPortWithoutNativeLoad(runtimeFactory);
        RebindValidationCarriesGenerationAndProof(runtimeFactory);
        RebindPortCarriesStrictObservedWorldEvidence(unavailableSource);
        ExecutorDispatchesLivePathWithoutColdFallback(executor);
        ExecutorReadsCheckpointOnlyWhenPlanDoesNotCarryOne(executor);
        ValidatorRequiresExactGenerationAndIdentity(validator);
        ReleaseBoundaryIsClean(planSource, projectionSource, runtimeSource,
            unavailableSource, executorSource, validatorSource);
        ProductionActivationUsesOneReconnectProjectionThenLiveDispatch();
        ProductionReconnectOwnerWiringIsTypedAndClosed();
    }

    private static void ProductionRootInjectsTypedRebindPort()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        string prepare = Method(source, "PrepareOwners");
        RequireOrdered(prepare,
            "var clientSessionPorts = new ClientSessionPorts(",
            "checkpointStore,",
            "new ProductionClientNativeWorldRebindPort(",
            "preRoot.Protocol.NativeRuntime.NativeSaveObservations",
            "preRoot.Protocol.NativeRuntime.ActiveWorlds",
            "state));");
        RequireAbsent(prepare, "null /* nativeWorldRebind */");
    }

    private static void ProductionPortValidatesExactExistingWorld()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionClientNativeWorldRebindPort.cs");
        string port = Type(source, "ProductionClientNativeWorldRebindPort");
        Require(port, ": IClientNativeWorldRebindPort");
        RequireOrdered(Constructor(port),
            "ICanonicalNativeSaveObservationSource nativeSaves",
            "IActiveSimulationWorldSource activeWorlds",
            "IClientStateHashPortFactory stateHashes",
            "_nativeSaves = nativeSaves",
            "_activeWorlds = activeWorlds",
            "_stateHashes = stateHashes");
        string validate = Method(port, "ValidateExistingWorld");
        RequireOrdered(validate,
            "_nativeSaves.ObserveNativeSaveDigest().Equals(",
            "request.Snapshot.Manifest.NativeSaveDigest",
            "RequireExactActiveWorldSet(_activeWorlds.CaptureActiveWorldIds())",
            "_stateHashes.Create(request.Binding)",
            "request.Checkpoint.AppliedReceipt",
            "stateHash.Compute(",
            "request.Binding.CanonicalGeneration",
            "receipt.CompletedTick",
            "receipt.LastExecutedSequence",
            "observed == null",
            "!observed.Succeeded",
            "!observed.StateHash.Equals(receipt.StateHash)");
        string worlds = Method(port, "RequireExactActiveWorldSet");
        RequireOrdered(worlds,
            "activeWorldIds == null",
            "activeWorldIds.Count == 0",
            "worldId => worldId < 0",
            "activeWorldIds.Distinct().Count() != activeWorldIds.Count");
        RequireAbsent(source, "SaveLoader");
        RequireAbsent(source, "StartNativeLoad");
        RequireAbsent(source, "fallback");
        RequireAbsent(source, "Fallback");
    }

    private static void TypedRebindPortIsInjected(
        string portSource, string runtimeSource, string runtimeFactory)
    {
        CompilationUnitSyntax root = Parse(portSource);
        InterfaceDeclarationSyntax port = root.DescendantNodes()
            .OfType<InterfaceDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText.Contains(
                "NativeWorldRebindPort", StringComparison.Ordinal));
        string portType = port.Identifier.ValueText;
        MethodDeclarationSyntax operation = port.Members
            .OfType<MethodDeclarationSyntax>().Single();
        Require(operation.Identifier.ValueText == "ValidateExistingWorld",
            "typed rebind port must expose ValidateExistingWorld");
        Require(operation.ReturnType.ToString() == "void",
            "typed rebind port must fail by exception, not an ignorable result");
        Require(operation.ParameterList.Parameters.Count == 1,
            "typed rebind operation must accept one typed request");

        string ports = Type(runtimeSource, "ClientSessionPorts");
        Require(ports, "public " + portType + " NativeWorldRebind { get; }");
        RequireOrdered(Constructor(ports),
            portType + " nativeWorldRebind",
            "NativeWorldRebind = nativeWorldRebind",
            "throw new ArgumentNullException(nameof(nativeWorldRebind))");
        Require(runtimeFactory, "_ports.NativeWorldRebind");
    }

    private static void PlanRequiresNativeProofAndGenerationIdentity(
        string planSource, string plan)
    {
        Require(planSource, "public interface IClientNativeWorldRebindProof");
        Require(planSource,
            "bool Matches(ClientEpochLease lease, CanonicalSnapshot snapshot);");
        Require(plan, "public IClientNativeWorldRebindProof NativeWorldProof { get; }");
        string constructor = Constructor(plan);
        RequireOrdered(constructor,
            "Admission = admission",
            "ExpectedCheckpointIdentity = expectedCheckpointIdentity",
            "TailReplayTarget = tailReplayTarget",
            "Admission.Mode != admissionMode",
            "ExpectedCheckpointIdentity.CanonicalGeneration",
            "TailReplayTarget.CanonicalGeneration",
            "executionKind == ClientRestoreExecutionKind.LiveNativeRebind",
            "nativeWorldProof == null",
            "throw new ArgumentNullException(nameof(nativeWorldProof))",
            "initialCheckpoint.Identity.ExactlyEquals(ExpectedCheckpointIdentity)");
    }

    private static void ReconnectFactoryRequiresProof(string factory)
    {
        string create = Method(factory, "CreateReconnect");
        RequireOrdered(create,
            "RequireAdmission(admission, P13AdmissionMode.Reconnect)",
            "if (snapshot == null)",
            "if (nativeWorldProof == null)",
            "throw new ArgumentNullException(nameof(nativeWorldProof))",
            "descriptor.ExpectedCheckpointIdentity",
            "nativeWorldProof");
        RequireAbsent(create, "new ClientAppliedCheckpoint(");
    }

    private static void ProjectionReadsAndValidatesExactCheckpoint(string projection)
    {
        string reconnect = Method(projection, "CreateReconnectRebindStart");
        RequireOrdered(reconnect,
            "if (Admission.Mode != P13AdmissionMode.Reconnect)",
            "ValidateSnapshotIdentity(snapshot)",
            ".CreateReconnect(Admission, snapshot, nativeWorldProof)",
            "checkpointStore.Read(",
            "plan.ExpectedCheckpointIdentity)",
            "if (read == null || !read.Found || read.Checkpoint == null)",
            "plan = plan.WithCheckpoint(read.Checkpoint)",
            "epoch.Prepare(Lease, snapshot)",
            "ClientCheckpointRestoreValidator.ValidateForPlan(",
            "return new ClientSessionStart(");
        Require(reconnect, "nativeWorldProof");
        Require(reconnect, "Admission.SnapshotTransfer.Manifest.SnapshotGeneration");
    }

    private static void RuntimeFactoryUsesTypedPortWithoutNativeLoad(string factory)
    {
        string live = Method(factory, "CreateLiveRebind");
        RequireOrdered(live,
            "if (start == null)",
            "ValidateLiveRebind(start)",
            "ClientEpochBinding binding",
            "_ports.NativeWorldRebind.ValidateExistingWorld(",
            "binding",
            "start.Epoch.Snapshot",
            "start.Simulation.InitialCheckpoint",
            "runtime.StartExistingWorldRebind()");
        Require(Parse(live).DescendantNodes()
                .OfType<ThrowStatementSyntax>()
                .All(statement => !statement.Expression!.ToString().Contains(
                    "ClientNativeWorldRebindUnavailableException",
                    StringComparison.Ordinal)),
            "operational rebind must not retain the terminal unavailable throw");
        RequireAbsent(live, "runtime.StartNativeLoad");
        RequireAbsent(live, "SaveLoader");
        RequireAbsent(live, ".Load(");
        RequireAbsent(live, "CreateColdStart(");
        RequireAbsent(live, "fallback");
        RequireAbsent(live, "Fallback");
    }

    private static void RebindValidationCarriesGenerationAndProof(string factory)
    {
        string validate = Method(factory, "ValidateLiveRebind");
        RequireOrdered(validate,
            "plan.AdmissionMode != P13AdmissionMode.Reconnect",
            "plan.SourceKind != ClientRestoreSourceKind.AppliedCheckpointStore",
            "plan.ExecutionKind != ClientRestoreExecutionKind.LiveNativeRebind",
            "checkpoint.Identity.ExactlyEquals(plan.ExpectedCheckpointIdentity)",
            "ClientAppliedCheckpointIdentity.CommitmentsEqual(",
            "start.TailReplayTarget",
            "plan.TailReplayTarget",
            "snapshot.Manifest.PrefixAnchor",
            ".CanonicalGeneration;",
            "generation != checkpoint.Identity.CanonicalGeneration",
            "start.Epoch.Lease.RegistryFingerprint.Equals(",
            "ValidateCatalogs(start.Epoch.Lease)",
            "plan.NativeWorldProof.Matches(start.Epoch.Lease, snapshot)");
        RequireAbsent(validate, "StartNativeLoad");
        RequireAbsent(validate, "CreateColdStart");
    }

    private static void RebindPortCarriesStrictObservedWorldEvidence(string source)
    {
        CompilationUnitSyntax root = Parse(source);
        InterfaceDeclarationSyntax port = root.DescendantNodes()
            .OfType<InterfaceDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText.Contains(
                "NativeWorldRebindPort", StringComparison.Ordinal));
        MethodDeclarationSyntax operation = port.Members
            .OfType<MethodDeclarationSyntax>().Single();
        string requestType = operation.ParameterList.Parameters.Single()
            .Type!.ToString();
        string request = Type(source, requestType);
        Require(request, "ClientEpochBinding");
        Require(request, "CanonicalSnapshot");
        Require(request, "ClientAppliedCheckpoint");
        RequireOrdered(Constructor(request),
            "Binding.Matches(Snapshot.Manifest)",
            "Binding.CanonicalGeneration",
            "Checkpoint.Identity.CanonicalGeneration",
            "Binding.SnapshotId",
            "Checkpoint.Identity.SnapshotId",
            "Binding.SnapshotCommitment",
            "Checkpoint.Identity.SnapshotCommitment");
        RequireAbsent(source, "SaveLoader");
    }


    private static void ExecutorDispatchesLivePathWithoutColdFallback(string executor)
    {
        string execute = Method(executor, "Execute");
        RequireOrdered(execute,
            "ClientRestorePlan resolved = ResolveCheckpoint(plan, checkpointStore);",
            "ClientAppliedCheckpoint checkpoint = resolved.InitialCheckpoint",
            "ClientCheckpointRestoreValidator.ValidateForPlan(",
            "runtimeFactory.CreateCursors(initialized)",
            "case ClientRestoreExecutionKind.LiveNativeRebind:",
            "return runtimeFactory.CreateLiveRebind(initialized);");
        RequireAbsent(execute, "StartNativeLoad");
    }

    private static void ExecutorReadsCheckpointOnlyWhenPlanDoesNotCarryOne(
        string executor)
    {
        string execute = Method(executor, "Execute");
        string resolve = Method(executor, "ResolveCheckpoint");
        Require(Parse(execute).DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Count(invocation => invocation.Expression.ToString()
                    == "checkpointStore.Read") == 0,
            "Execute must not duplicate a checkpoint-store read");
        InvocationExpressionSyntax[] reads = Parse(resolve).DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString()
                == "checkpointStore.Read")
            .ToArray();
        Require(reads.Length == 1,
            "reconnect execution must have one checkpoint-store read seam");
        Require(reads[0].ArgumentList.Arguments.Count == 1
                && reads[0].ArgumentList.Arguments[0].Expression.ToString()
                    == "plan.ExpectedCheckpointIdentity",
            "checkpoint read must use the plan's exact expected identity");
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
            "plan.ExpectedCheckpointIdentity)",
            "return plan.WithCheckpoint(read.Checkpoint);");
    }

    private static void ValidatorRequiresExactGenerationAndIdentity(string validator)
    {
        string validate = Method(validator, "ValidateForPlan");
        RequireOrdered(validate,
            "ClientRestoreSourceKind.AdmissionSnapshot",
            "ClientRestoreExecutionKind.ColdNativeSnapshot",
            "ValidateCommon(checkpoint, epoch, tailReplayTarget)",
            "sourceKind != ClientRestoreSourceKind.AppliedCheckpointStore",
            "executionKind != ClientRestoreExecutionKind.LiveNativeRebind");
        string common = Method(validator, "ValidateCommon");
        RequireOrdered(common,
            "identity.CanonicalGeneration != epoch.CanonicalGeneration",
            "identity.SnapshotId",
            "checkpoint.AppliedReceipt.CanonicalGeneration",
            "checkpoint.ReceivedCommitment.CanonicalGeneration",
            "tailReplayTarget.CanonicalGeneration",
            "checkpoint.PendingJournalTail.BaseCommitment",
            "checkpoint.PendingJournalTail.EndCommitment");
    }

    private static void ReleaseBoundaryIsClean(params string[] sources)
    {
        foreach (string source in sources)
        {
            RequireAbsent(source, "AgentBridge");
            RequireAbsent(source, "DebugTools");
            RequireAbsent(source, "#if DEBUG");
            RequireAbsent(source, "default(");
        }
    }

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
            .Single(method => method.Identifier.ValueText == methodName).ToFullString();

    private static string Constructor(string type)
        => Parse(type).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single().ToFullString();

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw Failure("missing source token: " + token);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw Failure(message);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw Failure("forbidden source token: " + token);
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
        => new("client native-world rebind contract: " + message);
}
