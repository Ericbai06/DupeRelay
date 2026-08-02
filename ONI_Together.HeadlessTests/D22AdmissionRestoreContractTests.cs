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
            Console.WriteLine("PASS P13 admission mode and restore plan contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL P13 admission mode and restore plan contract: " + error);
            return 1;
        }
    }

    internal static void AdmissionModeAndRestorePlanContractsAreFailClosed()
    {
        SchemaAndDescriptorContract();
        DescriptorMatrixIsExplicit();
        PendingAdmissionModeCrossCheck();
        FreshAndReconnectConstructionAreExplicit();
        RestorePlanOrderingIsLinearized();
        ProductionCheckpointStoreHasOneConcreteRootOwner();
    }

    private static void SchemaAndDescriptorContract()
    {
        string contracts = Source(
            "Multiplayer/Common/Session/P13SessionControlContracts.cs");
        string protocol = Type(contracts, "P13SessionControlProtocol");
        Require(protocol, "CurrentSchemaVersion = 3");

        string modes = Source(
            "Multiplayer/Common/Session/P13AdmissionMode.cs");
        Require(modes, "enum P13AdmissionMode");
        Require(modes, "Fresh = 1");
        Require(modes, "Reconnect = 2");
        Require(modes, "enum ClientRestoreSourceKind");
        Require(modes, "AdmissionSnapshot = 1");
        Require(modes, "AppliedCheckpointStore = 2");
        Require(modes, "enum ClientRestoreExecutionKind");
        Require(modes, "ColdNativeSnapshot = 1");
        Require(modes, "LiveNativeRebind = 2");

        string descriptorSource = Source(
            "Multiplayer/Common/Session/P13ClientRestoreDescriptor.cs");
        string descriptor = Type(descriptorSource,
            "P13ClientRestoreDescriptor");
        Require(descriptor, "P13AdmissionMode Mode");
        Require(descriptor, "ClientRestoreSourceKind SourceKind");
        Require(descriptor, "ClientRestoreExecutionKind ExecutionKind");
        Require(descriptor, "ExpectedCheckpointIdentity");
        Require(descriptor, "TailReplayTarget");
        Require(descriptor, "ReconnectCredentialLineage");

        string admission = Type(contracts, "P13ClientAdmission");
        Require(admission, "P13AdmissionMode Mode");
        Require(admission, "P13ClientRestoreDescriptor RestoreDescriptor");
        Require(admission, "RestoreDescriptor = restoreDescriptor");
        Require(admission, "ValidateRestoreDescriptor");
        Require(admission, "Mode = mode");

        string codec = Source(
            "Multiplayer/Common/Session/P13SessionControlCodecs.cs");
        string writeAdmission = Method(codec, "WriteAdmission");
        RequireOrdered(writeAdmission,
            "WriteRestoreDescriptor(writer, admission.RestoreDescriptor)",
            "WriteString(writer, admission.Peer.Value)");
        string writeDescriptor = Method(codec, "WriteRestoreDescriptor");
        RequireOrdered(writeDescriptor,
            "writer.Write((int)descriptor.Mode)",
            "writer.Write((int)descriptor.SourceKind)",
            "writer.Write((int)descriptor.ExecutionKind)",
            "WriteCheckpointIdentity(",
            "descriptor.ExpectedCheckpointIdentity",
            "WriteCommitment(writer, descriptor.TailReplayTarget)");
        RequireAbsent(writeAdmission, "writer.Write(P13SessionControlProtocol.CurrentSchemaVersion)");
    }

    private static void DescriptorMatrixIsExplicit()
    {
        string descriptorSource = Source(
            "Multiplayer/Common/Session/P13ClientRestoreDescriptor.cs");
        string descriptor = Type(descriptorSource,
            "P13ClientRestoreDescriptor");

        RequireAny(descriptor,
            "case P13AdmissionMode.Fresh:",
            "if (Mode == P13AdmissionMode.Fresh");
        RequireAny(descriptor,
            "case P13AdmissionMode.Reconnect:",
            "if (Mode == P13AdmissionMode.Reconnect");
        Require(descriptor,
            "ClientRestoreSourceKind.AppliedCheckpointStore");
        Require(descriptor,
            "ClientRestoreExecutionKind.LiveNativeRebind");
        Require(descriptor,
            "ClientRestoreExecutionKind.ColdNativeSnapshot");
        Require(descriptor,
            "ClientRestoreSourceKind.AdmissionSnapshot");

        string validation = Method(descriptor, "Validate");
        Require(validation, "Mode");
        Require(validation, "SourceKind");
        Require(validation, "ExecutionKind");
        Require(validation, "ExpectedCheckpointIdentity");
        Require(validation, "TailReplayTarget");
        RequireOrdered(validation,
            "if (Mode == P13AdmissionMode.Fresh)",
            "else if (Mode == P13AdmissionMode.Reconnect)");
        RequireAny(validation,
            "throw new ArgumentException",
            "throw new InvalidOperationException");
    }

    private static void PendingAdmissionModeCrossCheck()
    {
        string source = Source(
            "Multiplayer/Integration/Transport/P13ClientHandshakeDriver.cs");
        string driver = Type(source, "P13ClientHandshakeDriver");
        string accept = Method(driver, "TryAcceptAdmission");

        RequireOrdered(accept,
            "HelloPending",
            "P13AdmissionMode.Fresh",
            "ReconnectPending",
            "P13AdmissionMode.Reconnect");
        RequireAny(accept,
            "return Terminal(",
            "return P13HandshakeResult.Terminal(",
            "TerminalFailure(");
        RequireAbsent(accept, "mode = P13AdmissionMode.Fresh");
        RequireAbsent(accept, "mode = P13AdmissionMode.Reconnect");
    }

    private static void FreshAndReconnectConstructionAreExplicit()
    {
        string source = Source(
            "Multiplayer/Host/Joining/P13SessionAdmissionService.cs");
        string service = Type(source, "P13SessionAdmissionService");
        string admitEntry = Method(service, "Admit");
        string admit = Method(service, "AttachInitial");
        string reconnect = Method(service, "ReconnectReserved");
        string create = Method(service, "CreateAdmission");

        Require(source, "TryIssueInitial");
        Require(admitEntry, "AttachInitial(");
        RequireOrdered(admit,
            "CreateAdmission(",
            "P13AdmissionMode.Fresh");
        RequireOrdered(reconnect,
            "TryIssueReconnect",
            "CreateAdmission(",
            "P13AdmissionMode.Reconnect");
        Require(create, "P13AdmissionMode mode");
        Require(create, "new P13ClientRestoreDescriptor(");
        Require(create, "mode == P13AdmissionMode.Fresh");
        Require(create, "ClientRestoreSourceKind.AppliedCheckpointStore");
        Require(create, "ClientRestoreExecutionKind.LiveNativeRebind");
        Require(create, "new P13ClientAdmission(");
        RequireAbsent(create, "mode = Guess");
        RequireAbsent(create, "File.Exists");
        RequireAbsent(create, "lease.Stage");
    }

    private static void RestorePlanOrderingIsLinearized()
    {
        string executorSource = Source(
            "Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs");
        string executor = Type(executorSource, "ClientRestorePlanExecutor");
        string execute = Method(executor, "Execute");
        RequireOrdered(execute,
            "plan.AdmissionMode",
            "ResolveCheckpoint(plan, checkpointStore)",
            "ValidateForAdmission(",
            "CreateCursors(",
            "switch (plan.ExecutionKind)");
        RequireAny(execute,
            "case ClientRestoreExecutionKind.ColdNativeSnapshot:",
            "ClientRestoreExecutionKind.ColdNativeSnapshot =>");
        RequireAny(execute,
            "case ClientRestoreExecutionKind.LiveNativeRebind:",
            "ClientRestoreExecutionKind.LiveNativeRebind =>");
        RequireAbsent(execute, "Restore(plan.InitialCheckpoint");
        ResolveCheckpointReadsOnceAndExact(executor);

        string plan = Source(
            "Multiplayer/Client/Session/ClientRestorePlan.cs");
        string factory = Type(plan, "ClientRestorePlanFactory");
        string fresh = Method(factory, "CreateFresh");
        string reconnect = Method(factory, "CreateReconnect");

        RequireOrdered(fresh,
            "RequireAdmission(admission, P13AdmissionMode.Fresh)",
            "CreateAdmissionCheckpoint(admission)",
            "checkpoint.Revision != 0",
            "new ClientRestorePlan(");
        RequireOrdered(reconnect,
            "RequireAdmission(admission, P13AdmissionMode.Reconnect)",
            "nativeWorldProof",
            "new ClientRestorePlan(");
        string checkpoint = Method(factory, "CreateAdmissionCheckpoint");
        RequireOrdered(checkpoint,
            "new ClientPendingJournalTail(",
            "Array.Empty<ImmutablePayload>()",
            "new ClientAppliedCheckpoint(",
            "0");
        RequireAbsent(fresh, "Restore(");
        RequireAbsent(reconnect, "Restore(");

        string sessionFactory = Source("Multiplayer/Client/ClientSessionFactory.cs");
        string cold = Method(Type(sessionFactory, "ClientSessionRuntimeFactory"),
            "CreateColdStart");
        string live = Method(Type(sessionFactory, "ClientSessionRuntimeFactory"),
            "CreateLiveRebind");
        string createRuntime = Method(Type(sessionFactory,
            "ClientSessionRuntimeFactory"), "CreateRuntime");
        RequireOrdered(cold,
            "ValidateCatalogs(start.Epoch.Lease)",
            "epoch.Prepare(",
            "ValidateInitialCheckpoint(",
            "CreateRuntime(start, epoch, binding)",
            "runtime.StartNativeLoad();");
        RequireOrdered(createRuntime,
            "new JournalReceiveCursor(",
            "new ClientAppliedCheckpointCoordinator(",
            "new ClientTailReplayer(",
            "new ClientReadyHandoffService(",
            "new ClientReadyCommittedReceiver(",
            "new ClientSessionRuntime(");
        RequireOrdered(live,
            "ValidateLiveRebind(start);",
            "epoch.Prepare(",
            "_ports.NativeWorldRebind.ValidateExistingWorld(",
            "new ClientNativeWorldRebindRequest(",
            "binding,",
            "start.Epoch.Snapshot,",
            "start.Simulation.InitialCheckpoint",
            "CreateRuntime(start, epoch, binding)",
            "runtime.StartExistingWorldRebind();",
            "return runtime;");
        Require(sessionFactory, "ClientRestoreExecutionKind.LiveNativeRebind");
        RequireAbsent(live, "StartNativeLoad();");
        RequireAbsent(live, "SaveLoader");
        RequireAbsent(live, ".Load(");
        RequireAbsent(live, "CreateColdStart(");
        RequireAbsent(live, "ClientNativeWorldRebindUnavailableException");

        string runtimeSource = Source("Multiplayer/Client/ClientSessionSlot.cs");
        string runtime = Type(runtimeSource, "ClientSessionRuntime");
        string continuation = Method(runtime, "ContinueAfterWorldSpawned");
        RequireOrdered(continuation,
            "CompleteAfterNativeSpawn(",
            "BeginTailReplay()");
        string existing = Method(runtime, "StartExistingWorldRebind");
        RequireOrdered(existing,
            "_worldLoadFence.BeginExistingWorld(",
            "Epoch.CompleteExistingWorldRebind(",
            "BeginTailReplay()",
            "_continuationCompleted = true");
        string beginTail = Method(runtime, "BeginTailReplay");
        RequireOrdered(beginTail,
            "_worldLoadFence.AdvanceToTailReplay()",
            "_tail.BeginReplay()",
            "_tailBuffer.TryBind(");
        RequireAbsent(existing, "StartNativeLoad");
        RequireAbsent(existing, "BeginNativeLoad");
        RequireAbsent(existing, "SaveLoader");
        string ready = Method(runtime, "PrepareReady");
        RequireOrdered(ready,
            "_tail.TryCaptureFinalCheckpoint(",
            "new ClientPreparedProofBody(",
            "_handoff.Prepare(");
    }

    private static void ResolveCheckpointReadsOnceAndExact(string executor)
    {
        string resolve = Method(executor, "ResolveCheckpoint");
        InvocationExpressionSyntax[] reads = Parse(resolve).DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression.ToString()
                == "checkpointStore.Read")
            .ToArray();
        Require(reads.Length == 1,
            "ResolveCheckpoint must own exactly one durable checkpoint read");
        Require(reads[0].ArgumentList.Arguments.Count == 1
                && reads[0].ArgumentList.Arguments[0].Expression.ToString()
                    == "plan.ExpectedCheckpointIdentity",
            "ResolveCheckpoint must read with the exact expected identity");
        RequireOrdered(resolve,
            "if (plan.SourceKind != ClientRestoreSourceKind.AppliedCheckpointStore)",
            "ClientAppliedCheckpoint checkpoint = plan.InitialCheckpoint;",
            "if (checkpoint != null)",
            "checkpoint.Identity.ExactlyEquals(",
            "plan.ExpectedCheckpointIdentity)",
            "return plan;",
            "checkpointStore.Read(",
            "read.Checkpoint.Identity.ExactlyEquals(",
            "return plan.WithCheckpoint(read.Checkpoint);");
    }

    private static void ProductionCheckpointStoreHasOneConcreteRootOwner()
    {
        string ownerSource = Source(
            "Multiplayer/Integration/Runtime/ProductionClientCheckpointStoreOwner.cs");
        string owner = Type(ownerSource,
            "ProductionClientCheckpointStoreOwner");
        Require(owner, "IClientAppliedCheckpointStore Store");
        Require(owner, "new ProductionClientAppliedCheckpointStore(");
        Require(owner, "installScopedPath");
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
        RequireAbsent(prepare, "new ProductionClientAppliedCheckpointStore(");

        string factory = Source(
            "Multiplayer/Integration/Transport/ProductionP13SessionFactory.cs");
        Require(factory, "ClientPorts = dependencies.Client.Ports");
        RequireAbsent(factory, "new ProductionClientAppliedCheckpointStore(");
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
