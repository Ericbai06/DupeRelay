using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class EntityLifecycleOwnerGraphContractTests
{
    internal static int RunCli()
    {
        try
        {
            OwnerGraphIsFailClosed();
            Console.WriteLine("PASS entity lifecycle owner graph contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("RED entity lifecycle owner graph contract: " + error);
            return 1;
        }
    }

    internal static void OwnerGraphIsFailClosed()
    {
        ProductionRootOwnsTheOnlyLifecycleRegistry();
        NativeRuntimeOwnsTheOnlyEntityComposition();
        PersistentResetAndReleaseNeverRebuildEntityOwners();
        RealIngressAndExecutionCallerAreWired();
        TickJournalAndPersistenceRetainTheSameLifecycleOwner();
        ReconnectUsesTheExistingOwnerAndRollsBackBeforePublication();
        NativeLifecycleIngressUsesProducerAuthority();
        MissingNativeOwnerDoesNotSilentlyDisappear();
    }

    private static void ProductionRootOwnsTheOnlyLifecycleRegistry()
    {
        string preRoot = Source("Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        TypeDeclarationSyntax graph = Type(preRoot, "ProductionProcessIdentityGraph");
        MethodDeclarationSyntax create = Method(graph, "Create");
        RequireCount(ObjectCreations(create, "LifecycleRegistry"), 1,
            "pre-root must construct exactly one lifecycle registry");
        RequireInvocationArgument(
            Method(graph, "CreateNativeInputs"),
            "ProductionNativeRuntimeInputs", "Lifecycles");
        RequireProperty(graph, "LifecycleRegistry Lifecycles");

        int productionRegistryCreations = ProductionSources()
            .SelectMany(source => ObjectCreations(Parse(source), "LifecycleRegistry"))
            .Count();
        RequireEqual(1, productionRegistryCreations,
            "production has more than one LifecycleRegistry owner");
        RequireAbsent(
            Source("Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs"),
            "new LifecycleRegistry");
    }

    private static void NativeRuntimeOwnsTheOnlyEntityComposition()
    {
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        ConstructorDeclarationSyntax constructor = Constructor(
            Type(runtime, "NativeProductionNativeRuntime"), "NativeProductionNativeRuntime");
        RequireCount(ObjectCreations(constructor, "NativeEntityMaterializationComposition"), 1,
            "Native runtime must construct one entity materialization composition");
        VariableDeclaratorSyntax entities = constructor.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .SingleOrDefault(node => node.Identifier.ValueText == "entities")
            ?? throw new InvalidOperationException(
                "Native runtime does not retain the canonical entity composition local.");
        RequireEqual("NativeEntityMaterializationComposition",
            LastType(entities.Initializer?.Value as ObjectCreationExpressionSyntax),
            "Native runtime entity composition type");

        ObjectCreationExpressionSyntax source = constructor.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Single(node => LastType(node.Type) == "NativeEntityLifecycleExecutionSource");
        RequireEqual("entities.EntityLifecycles",
            source.ArgumentList?.Arguments.Single().Expression.ToString(),
            "execution source must receive the composition-owned catalog");

        int compositionCreations = ProductionSources()
            .SelectMany(sourceText => ObjectCreations(Parse(sourceText),
                "NativeEntityMaterializationComposition"))
            .Count();
        RequireEqual(1, compositionCreations,
            "production has more than one entity materialization composition owner");

        string composition = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeEntityMaterializationComposition.cs");
        ConstructorDeclarationSyntax compositionConstructor = Constructor(
            Type(composition, "NativeEntityMaterializationComposition"),
            "NativeEntityMaterializationComposition");
        ObjectCreationExpressionSyntax catalog = compositionConstructor.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Single(node => LastType(node.Type) == "EntityLifecycleExecutionCatalog");
        RequireSequence(catalog.ArgumentList?.Arguments.Select(
                argument => argument.Expression.ToString()).ToArray() ?? Array.Empty<string>(),
            new[] { "Lifecycles", "NativeTargets", "Materializers", "MutationGate", "destruction" },
            "entity execution catalog must be bound to the composition's exact seams");
    }

    private static void PersistentResetAndReleaseNeverRebuildEntityOwners()
    {
        string root = Source("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        TypeDeclarationSyntax rootType = Type(root, "MultiplayerPersistentRoot");
        foreach (string methodName in new[] { "ResetSession", "ResetSessionCore", "ReleaseSessionCheckpoint" })
        {
            MethodDeclarationSyntax method = Method(rootType, methodName);
            foreach (string typeName in new[]
            {
                "LifecycleRegistry", "EntityIdAllocator", "EntityMaterializerRegistry",
                "EntityLifecycleExecutionCatalog", "NativeEntityMaterializationComposition"
            })
                RequireCount(ObjectCreations(method, typeName), 0,
                    methodName + "must not reconstruct " + typeName);
        }

        RequireInvocationOrder(Method(rootType, "ReleaseSessionCheckpoint"),
            "_planes.ClientSessions.ReleaseCheckpoint", "ResetSessionCore");
        RequireInvocationOrder(Method(rootType, "ResetSessionCore"),
            "WorldLoadDispatchGate.ResetSession", "_simulationLoop.ResetSession",
            "_planes.ClientSessions.Reset", "_planes.Host.Reset", "bindingSink.Reset",
            "_random.ResetSessionBinding", "_sessionArtifacts.TryInvalidate", "_roles.Reset");
    }

    private static void RealIngressAndExecutionCallerAreWired()
    {
        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        MethodDeclarationSyntax bind = Method(
            Type(runtime, "NativeProductionNativeRuntime"), "BindProposalIngress");
        RequireCount(ObjectCreations(bind, "HarmonySyncBridge"), 1,
            "runtime must create the one typed Harmony bridge for native ingress");
        RequireInvocationOrder(bind,
            "BindProposalIngress", "BindNativeObservationIngress");
        RequireInvocationArgument(bind, "BindProposalIngress", "bridge");
        RequireInvocationArgument(bind, "BindNativeObservationIngress", "bridge");

        string harmony = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        MethodDeclarationSyntax install = Method(
            Type(harmony, "NativeHarmonyBootstrap"), "InstallPrepared");
        RequireInvocationOrder(install,
            "Install", "Install", "Install", "PatchLifecycle");
        RequireInvocation(install, "entityLifecycle.Install");
        RequireInvocationArgument(install, "PatchLifecycle", "catalog");

        string simulator = Source("Multiplayer/Integration/Bootstrap/TypedHostSimulatorPort.cs");
        TypeDeclarationSyntax simulatorType = Type(simulator, "TypedHostSimulatorPort");
        MethodDeclarationSyntax executeCommands = Method(simulatorType, "ExecuteCommands");
        RequireInvocation(executeCommands, "ExecuteCommand");
        MethodDeclarationSyntax executeCommand = Method(simulatorType, "ExecuteCommand");
        RequireInvocationOrder(executeCommand,
            "TryGet", "DecodePayload", "ResolveTarget", "Create", "EnterExecution", "Execute");
        RequireInvocation(executeCommand, "registration.Execute");
    }

    private static void TickJournalAndPersistenceRetainTheSameLifecycleOwner()
    {
        string tick = Source("Multiplayer/Host/HostAuthorityTickLifecycle.cs");
        MethodDeclarationSyntax begin = Method(
            Type(tick, "HostAuthorityCoordinator"), "BeginTick");
        RequireInvocationOrder(begin, "PublishTickStart", "ExecuteCommands");
        MethodDeclarationSyntax complete = Method(
            Type(tick, "HostAuthorityCoordinator"), "CompleteTick");
        RequireInvocationOrder(complete, "ComputeStateHash", "PublishTickCompletion");

        string state = Source("Multiplayer/Integration/Runtime/ProductionGenerationStateSlot.cs");
        MethodDeclarationSyntax bind = Method(
            Type(state, "ProductionGenerationStateSlot"), "Bind");
        ObjectCreationExpressionSyntax lifecycleHash = bind.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .SingleOrDefault(node => LastType(node.Type) == "LifecycleStateHashContributor")
            ?? throw new InvalidOperationException(
                "generation state slot does not hash lifecycle state");
        RequireEqual("_lifecycles",
            lifecycleHash.ArgumentList?.Arguments.Single().Expression.ToString(),
            "lifecycle hash contributor must use the pre-root owner");

        string loader = Source(
            "Multiplayer/Integration/Runtime/ProductionClientSnapshotLoaderFactory.cs");
        MethodDeclarationSyntax create = Method(
            Type(loader, "ProductionClientSnapshotLoaderFactory"), "Create");
        RequireInvocationArgument(create,
            "ProductionLifecycleSnapshotRestorePort", "inputs.State.Lifecycles");
        RequireInvocationArgument(create,
            "CanonicalSnapshotRestorePort", "inputs.State.NativeRuntime.WorldLoads");
        string restore = Source(
            "Multiplayer/GameBridge/Loading/ProductionLifecycleSnapshotRestorePort.cs");
        MethodDeclarationSyntax restoreAfterNative = Method(
            Type(restore, "ProductionLifecycleSnapshotRestorePort"), "RestoreAfterNativeLoad");
        RequireInvocationOrder(restoreAfterNative, "RequirePending", "RestoreWithoutLifecycleAfterNativeLoad");
        RequireInvocationAbsent(restoreAfterNative, "RestoreSnapshot");
    }

    private static void ReconnectUsesTheExistingOwnerAndRollsBackBeforePublication()
    {
        string root = Source("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        MethodDeclarationSyntax bindClient = Method(
            Type(root, "MultiplayerPersistentRoot"), "BindClientSession");
        RequireInvocationOrder(bindClient,
            "EnsureNoSessionRole", "_random.RestoreCanonicalSnapshotState", "Create",
            "WorldLoadDispatchGate.BindClientGeneration", "_roles.Bind",
            "_planes.ClientSessions.Bind");
        RequireInvocationOrder(bindClient,
            "Terminate", "failedBinding.Reset", "WorldLoadDispatchGate.ResetSession",
            "_random.ResetSessionBinding", "_roles.Reset");
        foreach (string typeName in new[]
        {
            "LifecycleRegistry", "EntityMaterializerRegistry", "EntityLifecycleExecutionCatalog",
            "NativeEntityMaterializationComposition"
        })
            RequireCount(ObjectCreations(bindClient, typeName), 0,
                "reconnect must reuse, not reconstruct, " + typeName);
    }

    private static void MissingNativeOwnerDoesNotSilentlyDisappear()
    {
        string source = Source("Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        MethodDeclarationSyntax observe = Method(
            Type(source, "NativeLifecyclePatchAdapter"), "Observe");
        IfStatementSyntax missingIdentity = observe.DescendantNodes()
            .OfType<IfStatementSyntax>()
            .FirstOrDefault(statement => statement.Condition.ToString()
                .Contains("!TryGetExactIdentity", StringComparison.Ordinal)
                && statement.Statement.ToString().Contains(
                    "Native spawn callback has no exact admitted lifecycle identity.",
                    StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                "native lifecycle observation has no fail-closed spawn guard");
        bool silentlyReturnsNull = missingIdentity.Statement.DescendantNodesAndSelf()
            .OfType<ReturnStatementSyntax>()
            .Any(returnStatement => returnStatement.Expression?.ToString() == "null");
        if (silentlyReturnsNull)
            throw new InvalidOperationException(
                "NativeLifecyclePatchAdapter.Observe silently returns null when the native entity has no admitted owner.");
    }

    private static void NativeLifecycleIngressUsesProducerAuthority()
    {
        NativeLifecycleAdapterRemainsMaterializationOnly();
        NativeSpawnUsesNativeObservationCapture();
        NativeIncubationUsesNativeObservationCapture();
        NativeObservationCaptureUsesProductionBoundary();
        HostAuthorityCreatesNativeProofBeforeObservation();
    }

    private static void NativeLifecycleAdapterRemainsMaterializationOnly()
    {
        string source = Source("Multiplayer/GameBridge/Native/NativeLifecyclePatchAdapter.cs");
        TypeDeclarationSyntax adapter = Type(source, "NativeLifecyclePatchAdapter");
        string[] authorityTypes =
        {
            "HostNativeAuthorityProof", "HostCausalTicket", "RandomStreamId", "ImmutablePayload"
        };
        foreach (string authorityType in authorityTypes)
            RequireAbsent(adapter.ToFullString(), authorityType);
    }

    private static void NativeSpawnUsesNativeObservationCapture()
    {
        string source = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeSpawnOrePatches.cs");
        MethodDeclarationSyntax capture = Method(
            Type(source, "DeterministicNativeSpawnOreBridge"),
            "CaptureHostObservation");
        RequireCount(ObjectCreations(capture, "HostNativeObservationCapture"), 1,
            "native spawn producer must create one HostNativeObservationCapture");
        RequireInvocation(capture, "NativeObservationIngress.Capture");
    }

    private static void NativeIncubationUsesNativeObservationCapture()
    {
        string source = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeIncubationIngressPatches.cs");
        TypeDeclarationSyntax patch = Type(source, "DeterministicIncubationTransitionPatch");
        MethodDeclarationSyntax capture = Method(patch, "CaptureHostObservation");
        MethodDeclarationSyntax create = Method(patch, "TryCreateCapture");
        RequireInvocation(capture, "NativeObservationIngress.EnterIncubation");
        RequireCount(ObjectCreations(create, "HostNativeObservationCapture"), 1,
            "native incubation producer must create one HostNativeObservationCapture");
    }

    private static void NativeObservationCaptureUsesProductionBoundary()
    {
        string ingress = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeObservationIngress.cs");
        RequireOrdered(
            Constructor(Type(ingress, "NativeObservationIngressBindings"),
                "NativeObservationIngressBindings").ToFullString(),
            "IHostNativeObservationCapturePort capture,",
            "Capture = capture");
        RequireOrdered(
            Method(Type(ingress, "NativeObservationIngress"), "Capture").ToFullString(),
            "RequireBindings().Capture.Capture(");

        string boundary = Source("Multiplayer/GameBridge/Native/NativeProductionBoundary.cs");
        MethodDeclarationSyntax bind = Method(
            Type(boundary, "NativeProductionBoundary"),
            "BindNativeObservationIngress");
        RequireCount(ObjectCreations(bind, "NativeObservationIngressBindings"), 1,
            "production boundary must create one native observation binding");
        RequireInvocationArgument(
            bind, "NativeObservationIngressBindings", "_nativeObservationCapture");

        string runtime = Source(
            "Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs");
        ConstructorDeclarationSyntax constructor = Constructor(
            Type(runtime, "NativeProductionNativeRuntime"),
            "NativeProductionNativeRuntime");
        RequireInvocationArgument(
            constructor, "NativeProductionBoundaryDependencies", "inputs.NativeObservations");

        string preRoot = Source(
            "Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs");
        RequireInvocationArgument(
            Method(Type(preRoot, "ProductionProcessIdentityGraph"), "CreateNativeInputs"),
            "ProductionNativeRuntimeInputs", "HostSession");
    }

    private static void HostAuthorityCreatesNativeProofBeforeObservation()
    {
        string slot = Source(
            "Multiplayer/Integration/Bootstrap/HostAuthoritySessionSlot.cs");
        TypeDeclarationSyntax slotType = Type(slot, "HostAuthoritySessionSlot");
        RequireInvocation(Method(slotType, "Capture"), "RequireBound().Capture");
        RequireOrdered(
            Method(slotType, "Bind").ToFullString(),
            "IHostNativeObservationPort observations = new HostNativeObservationPort(",
            "coordinator,",
            "coordinator);");

        string gateway = Source("Multiplayer/Host/HostNativeAuthorityGateway.cs");
        TypeDeclarationSyntax coordinator = Type(gateway, "HostAuthorityCoordinator");
        RequireInvocationOrder(Method(coordinator, "Capture"),
            "CaptureLocked", "DispatchOutsideGate");
        RequireInvocationOrder(Method(coordinator, "CaptureLocked"),
            "EnsureNativeCaptureWindow", "PrepareNativeCapture", "CompleteNativeCapture");
        RequireOrdered(Method(coordinator, "CreateNativeAuthority").ToFullString(),
            "new HostNativeAuthorityProof(",
            "new HostCausalTicket(",
            "RandomStreamId stream = RandomStreamId.Command(",
            "return new HostNativeAuthorityContext(");
        RequireOrdered(Method(coordinator, "CompleteNativeCapture").ToFullString(),
            "grant.Evidence.CreateObservation(grant.Authority, grant.Plan)",
            "if (!outcome.IsAccepted || !grant.IsPublished)");
    }

    private static IEnumerable<string> ProductionSources()
    {
        string root = Path.Combine(FindRepositoryRoot(), "ONI_Together");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("ONI_Together.HeadlessTests", StringComparison.Ordinal))
            .Select(File.ReadAllText);
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path)) throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, "ONI_Together.sln")))
                    return current.FullName;
                if (File.Exists(Path.Combine(current.FullName, "ONI_Together/ONI_Together.sln")))
                    return Path.Combine(current.FullName, "ONI_Together");
            }
        }
        throw new DirectoryNotFoundException("ONI_Together repository root not found");
    }

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static TypeDeclarationSyntax Type(string source, string name)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == name);

    private static MethodDeclarationSyntax Method(TypeDeclarationSyntax type, string name)
        => type.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == name);

    private static ConstructorDeclarationSyntax Constructor(
        TypeDeclarationSyntax type, string name)
        => type.Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == name);

    private static IEnumerable<ObjectCreationExpressionSyntax> ObjectCreations(
        SyntaxNode node, string typeName)
        => node.DescendantNodesAndSelf().OfType<ObjectCreationExpressionSyntax>()
            .Where(expression => LastType(expression.Type) == typeName);

    private static string LastType(ObjectCreationExpressionSyntax? expression)
        => expression == null ? string.Empty : LastType(expression.Type);

    private static string LastType(TypeSyntax type)
    {
        string text = type.ToString();
        int generic = text.IndexOf('<');
        if (generic >= 0)
            text = text[..generic];
        int dot = text.LastIndexOf('.');
        return dot >= 0 ? text[(dot + 1)..] : text;
    }

    private static void RequireProperty(TypeDeclarationSyntax type, string signature)
        => Require(type.Members.OfType<PropertyDeclarationSyntax>()
            .Any(property => property.Type + " " + property.Identifier == signature), signature);

    private static void RequireInvocation(MethodDeclarationSyntax method, string expression)
        => Require(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(invocation => NormalizeInvocation(invocation) == expression), expression);

    private static void RequireInvocationArgument(
        SyntaxNode method, string constructorName, string argument)
    {
        bool found = method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(creation => LastType(creation.Type) == constructorName)
            .SelectMany(creation => creation.ArgumentList?.Arguments
                ?? Enumerable.Empty<ArgumentSyntax>())
            .Any(value => value.Expression.ToString() == argument)
            || method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(invocation => NormalizeInvocation(invocation) == constructorName
                    || NormalizeInvocation(invocation).EndsWith(
                        "." + constructorName, StringComparison.Ordinal))
                .SelectMany(invocation => invocation.ArgumentList?.Arguments
                    ?? Enumerable.Empty<ArgumentSyntax>())
                .Any(value => value.Expression.ToString() == argument);
        Require(found, constructorName + "(" + argument + ")");
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int offset = 0;
        foreach (string token in tokens)
        {
            int index = source.IndexOf(token, offset, StringComparison.Ordinal);
            if (index < 0)
                throw new InvalidOperationException(
                    "missing or reordered source contract: " + token);
            offset = index + token.Length;
        }
    }

    private static void RequireInvocationOrder(
        MethodDeclarationSyntax method, params string[] names)
    {
        string[] calls = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(NormalizeInvocation)
            .ToArray();
        int previous = -1;
        foreach (string name in names)
        {
            int index = Array.FindIndex(calls, previous + 1,
                call => call == name || call.EndsWith("." + name, StringComparison.Ordinal));
            if (index < 0)
                throw new InvalidOperationException(
                    "missing or reordered invocation: " + name);
            previous = index;
        }
    }

    private static void RequireInvocationAbsent(MethodDeclarationSyntax method, string name)
    {
        if (method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(invocation => NormalizeInvocation(invocation) == name
                || NormalizeInvocation(invocation).EndsWith("." + name, StringComparison.Ordinal)))
            throw new InvalidOperationException("forbidden invocation: " + name);
    }

    private static string NormalizeInvocation(InvocationExpressionSyntax invocation)
        => invocation.Expression.ToString().Replace("?.", ".", StringComparison.Ordinal);

    private static void RequireSequence(
        IReadOnlyList<string> actual, IReadOnlyList<string> expected, string message)
    {
        if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
            throw new InvalidOperationException(
                message + "; expected [" + string.Join(", ", expected)
                + "] but found [" + string.Join(", ", actual) + "]");
    }

    private static void RequireCount<T>(IEnumerable<T> values, int expected, string message)
    {
        int actual = values.Count();
        if (actual != expected)
            throw new InvalidOperationException(message + "; expected " + expected + ", found " + actual);
    }

    private static void RequireEqual<T>(T expected, T? actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                message + "; expected " + expected + ", found " + actual);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("missing source contract: " + message);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("forbidden source contract: " + token);
    }

}
