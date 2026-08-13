using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.Host.Admission;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

public static class HostDebugRootCauseRegressionTests
{
    public static int RunCli()
    {
        try
        {
            LoadHeadlessGameReferences();
            HostSystemIdentityDoesNotRequirePeerEcho();
            SnapshotLoadDoesNotSetTimeScaleToZero();
            SnapshotCaptureUsesTemporarySavePath();
            PausedZeroDeltaWaitsAndUnrealDeltaFailsClosed();
            ResumeFrameDeltaIsClampedToTheNativeStep();
            PublishedActivationClaimIsAccepted();
            SteamManagerUpdatePumpsClientHandshake();
            HostPlanRearmKeepsClientExactPlanBehavior();
            SessionLoopWiringDoesNotSelfBind();
            SessionSimulationLoopSlotDelegatesAndFailsClosed();
            Console.WriteLine("PASS host debug root cause regression contracts");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host debug root cause regression contracts: " + error);
            return 1;
        }
    }

    private static void LoadHeadlessGameReferences()
    {
        string publicisedAssemblyDirectory = Path.Combine(
            FindRepositoryRoot(), "PublicisedAssembly");
        foreach (string name in new[]
                 { "Assembly-CSharp_public.dll", "Assembly-CSharp-firstpass_public.dll" })
        {
            string path = Path.Combine(publicisedAssemblyDirectory, name);
            if (!File.Exists(path))
                throw new FileNotFoundException(
                    "Publicised game reference is missing: " + path, path);
            Assembly.LoadFrom(path);
        }
    }

    public static void HostSystemIdentityDoesNotRequirePeerEcho()
    {
        ConnectionBinding binding = new(
            "host-connection",
            "host-binding",
            new ConnectionGeneration(7),
            "remote-peer-17");
        var hostIdentity = new TrustedProposalIdentity(
            LogicalPeerId.HostSystem, binding);

        Require(InvokeHostIdentity(hostIdentity),
            "host-system identity was rejected because its authenticated sender "
            + "does not equal SourcePeer.Value");
        Require(!InvokeHostIdentity(new TrustedProposalIdentity(
                new LogicalPeerId("remote-peer-17"), binding)),
            "a remote peer was accepted by the host-system identity predicate");
        Require(!InvokeHostIdentity(null),
            "a missing host identity was accepted");

        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        string hostPredicate = MethodSource(source, "IsHostIdentity");
        string remotePredicate = MethodSource(source, "IsIdentity");
        Require(hostPredicate, "identity.SourcePeer.Equals(LogicalPeerId.HostSystem)");
        Require(hostPredicate, "identity.Binding != null");
        Require(hostPredicate, "!string.IsNullOrWhiteSpace(");
        Require(hostPredicate, "identity.Binding.AuthenticatedSenderId");
        Require(hostPredicate, "identity.Binding.ConnectionGeneration.Value > 0");
        Require(!hostPredicate.Contains("identity.SourcePeer.Value",
            StringComparison.Ordinal),
            "host predicate regained the remote peer echo comparison");
        Require(!hostPredicate.Contains("IsIdentity(", StringComparison.Ordinal),
            "host predicate reused the remote peer identity rule");
        Require(remotePredicate, "identity.SourcePeer.Value");
        Require(remotePredicate, "identity.Binding.AuthenticatedSenderId");
        Require(remotePredicate, "identity.Binding.ConnectionGeneration.Value > 0");
        Require(MethodSource(source, "IsHostActivation"),
            "IsHostIdentity(activation.LocalAuthority)");
    }

    public static void SnapshotLoadDoesNotSetTimeScaleToZero()
    {
        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        string loadSlot = Source(
            "Multiplayer/GameBridge/Native/NativeWorldLoadOperationSlot.cs");
        string simEveryTick = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.SimEveryTick.cs");
        RequireOrdered(owner,
            "NativeWorldLoadKind.SnapshotArtifact",
            "SetState(SessionState.HostLoading",
            "_worldLoads.Load(");
        RequireOrdered(loadSlot,
            "NativeWorldLoadKind.SnapshotArtifact",
            "LoadingOverlay.Load(LoadSnapshotWorld);",
            "SaveLoader.LoadScene();");
        string snapshotLoader = MethodSource(loadSlot, "LoadSnapshotWorld");
        Require(snapshotLoader, "SaveLoader.LoadScene();");
        Require(!snapshotLoader.Contains("timeScale", StringComparison.Ordinal),
            "LoadSnapshotWorld still writes Time.timeScale and can freeze the first tick");
        Require(simEveryTick, "BeginOrdinaryInvocation(dt)");
    }

    public static void PausedZeroDeltaWaitsAndUnrealDeltaFailsClosed()
    {
        // Vanilla Game.OnSpawn pauses and zeroes Time.timeScale at the end of
        // every world spawn, so zero-delta frames are the base game's normal
        // post-spawn state and must leave the source armed. Only a delta the
        // engine can never legitimately produce still fails closed.
        var paused = ArmedSource();
        Require(Invoke(paused, "BeginOrdinaryInvocation", 0f) == null,
            "a vanilla paused-frame delta produced a native capture");
        Require(paused.State == NativePreGenerationNativeTickFactsState.AwaitingFirstStep,
            "a vanilla paused-frame delta did not leave pre-generation facts armed");
        Require(Invoke(paused, "BeginOrdinaryInvocation", 0.016f) != null,
            "the first unpaused delta after a paused frame did not capture");
        Require(paused.State == NativePreGenerationNativeTickFactsState.Capturing,
            "the first unpaused delta did not begin a native capture");

        foreach (float unreal in new[] { -0.016f, float.NaN, float.PositiveInfinity })
        {
            var source = ArmedSource();
            Exception? deltaError = null;
            try
            {
                Invoke(source, "BeginOrdinaryInvocation", unreal);
            }
            catch (Exception error)
            {
                deltaError = error;
            }
            Require(deltaError is InvalidOperationException,
                "an unreal first-tick delta did not fail closed: " + unreal);
            Require(deltaError!.Message.Contains(
                    "positive finite delta time", StringComparison.Ordinal),
                "an unreal first-tick failure did not identify the invalid tick: "
                + unreal);
            Require(source.State == NativePreGenerationNativeTickFactsState.Terminal,
                "an unreal first-tick delta did not terminalize facts: " + unreal);
        }
    }

    public static void ResumeFrameDeltaIsClampedToTheNativeStep()
    {
        // The SimEveryTick prefix runs before vanilla's opening
        // dt = Mathf.Min(dt, 0.2f), so the frame that resumes a paused world
        // arrives raw and routinely longer than any step the sim takes. The
        // capture must record the clamped step, which is the only value a
        // canonical plan can carry.
        var resumed = ArmedSource();
        float longFrame = CanonicalNativeStepPlan.MaximumDeltaTime * 4f;
        float captured = CapturedDelta(resumed, longFrame);
        Require(captured == CanonicalNativeStepPlan.MaximumDeltaTime,
            "an over-long resume frame was not clamped to the native step: "
            + captured);
        _ = new CanonicalNativeStepPlan(
            PreGenerationNativeTickFacts.SchemaVersion, captured);

        Exception? rawError = null;
        try
        {
            _ = new CanonicalNativeStepPlan(
                PreGenerationNativeTickFacts.SchemaVersion, longFrame);
        }
        catch (Exception error)
        {
            rawError = error;
        }
        Require(rawError is ArgumentOutOfRangeException,
            "an unclamped resume frame was accepted as a canonical step plan");

        float ordinary = CanonicalNativeStepPlan.MaximumDeltaTime / 4f;
        Require(CapturedDelta(ArmedSource(), ordinary) == ordinary,
            "an ordinary frame delta was altered by the native step clamp");
    }

    private static float CapturedDelta(
        NativePreGenerationNativeTickFactsSource source, float deltaTime)
    {
        object capture = Invoke(source, "BeginOrdinaryInvocation", deltaTime)
            ?? throw new InvalidOperationException(
                "a real first-tick delta did not create a native capture: "
                + deltaTime);
        return (float)capture.GetType().GetProperty("DeltaTime",
                    BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic)!
                .GetValue(capture)!;
    }

    private static NativePreGenerationNativeTickFactsSource ArmedSource()
    {
        var source = new NativePreGenerationNativeTickFactsSource();
        Invoke(source, "BindNativeTimingAbi",
            "sim-every-tick@native", "game-update@native");
        Invoke(source, "Arm", SnapshotCompletion());
        Require(source.State == NativePreGenerationNativeTickFactsState.AwaitingFirstStep,
            "snapshot completion did not arm pre-generation facts");
        return source;
    }

    public static void PublishedActivationClaimIsAccepted()
    {
        NativeWorldLoadCompletion completion = SnapshotCompletion();
        var source = SealedSource(completion);
        var generation = new CanonicalEpochGeneration(41);
        var pump = new PublishingActivationPump(source, completion, generation);
        source.BindActivationPump(pump);

        try
        {
            Invoke(source, "PumpActivationAfterGameUpdate");
        }
        catch (Exception error)
        {
            throw new InvalidOperationException(
                "published activation claim was rejected by the post-pump check.",
                error);
        }

        PreGenerationNativeTickFactsClaimLease claim = pump.Claim
            ?? throw new InvalidOperationException(
                "activation pump did not claim the exact sealed facts");
        Require(claim.State == PreGenerationNativeTickFactsClaimState.Published,
            "activation pump did not publish its exact facts claim");
        Require(source.State == NativePreGenerationNativeTickFactsState.Claimed,
            "a successfully published activation claim terminalized its source");

        string sourceText = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativePreGenerationNativeTickFactsSource.cs");
        string pumpMethod = MethodSource(sourceText, "PumpActivationAfterGameUpdate");
        Require(pumpMethod, "PreGenerationNativeTickFactsClaimState.Published");
    }

    public static void SteamManagerUpdatePumpsClientHandshake()
    {
        string preGeneration = Source(
            "Multiplayer/GameBridge/Simulation/PreGenerationNativeTickFacts.cs");
        Require(!preGeneration.Contains(
                "PumpClientHandshakeBeforeNativeTickCapture",
                StringComparison.Ordinal),
            "pre-generation native tick facts regained a client handshake owner");

        string nativeFacts = Source(
            "Multiplayer/GameBridge/Native/Simulation/NativePreGenerationNativeTickFactsSource.cs");
        Require(!nativeFacts.Contains(
                "PumpClientHandshakeBeforeNativeTickCapture",
                StringComparison.Ordinal),
            "native pre-generation facts regained a client handshake forwarder");

        string root = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs");
        Require(root, "private readonly ProductionSessionLifecycleBridge _sessionLifecycle;");
        RequireOrdered(
            root,
            "ProductionSessionLifecycleBridge sessionLifecycle",
            "_sessionLifecycle = sessionLifecycle",
            "internal void PumpClientHandshakeBeforeNativeTickCapture()",
            "_sessionLifecycle.PumpClientHandshakeBeforeNativeTickCapture();");

        string composition = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        RequireOrdered(
            MethodSource(composition, "Compose"),
            "new MultiplayerPersistentRoot(",
            "owners.SessionLifecycle");

        string bootstrap = Source(
            "Multiplayer/Integration/Bootstrap/MultiplayerRuntimeBootstrap.cs");
        string bootstrapPump = MethodSource(
            bootstrap, "PumpClientHandshakeBeforeNativeTickCapture");
        Require(bootstrapPump, "root?.PumpClientHandshakeBeforeNativeTickCapture();");

        string harmony = Source(
            "Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs");
        string lifecycle = MethodSource(harmony, "PatchLifecycle");
        RequireOrdered(
            lifecycle,
            "nameof(GameUpdatePostfix)",
            "PatchSteamUpdate(harmony, catalog);");
        string steamPatch = MethodSource(harmony, "PatchSteamUpdate");
        RequireOrdered(
            steamPatch,
            "PatchPostfix(",
            "catalog.Get(\"steam.manager-update\")",
            "nameof(SteamManagerUpdatePostfix)");
        Require(
            MethodSource(harmony, "SteamManagerUpdatePostfix"),
            "MultiplayerRuntimeBootstrap.PumpClientHandshakeBeforeNativeTickCapture();");
        string update = MethodSource(harmony, "GameUpdatePostfix");
        Require(update,
            "RequireRuntime().PreGenerationTicks.PumpActivationAfterGameUpdate();");
        Require(!update.Contains(
                "PumpClientHandshakeBeforeNativeTickCapture",
                StringComparison.Ordinal),
            "Game.Update still owns the pre-world client handshake pump");

        string boundary = Source("ProductionSourceBoundary.props");
        Require(boundary, "<Compile Include=\"Multiplayer/**/*.cs\" />");
        Require(boundary, "StartsWith('Patches/')");
        Require(!boundary.Contains(
                "<Compile Include=\"Patches/SteamworksPatch.cs\"",
                StringComparison.Ordinal),
            "the retired Patches Steam patch re-entered the production graph");

        string transport = Source(
            "Networking/Transport/Steamworks/SteamworksNativeTransportLifecycle.cs");
        RequireOrdered(
            PrivateMethodSource(transport, "TryStartHost"),
            "SteamNetworkingUtils.InitRelayNetworkAccess();",
            "SteamNetworkingSockets.CreateListenSocketP2P(");
        RequireOrdered(
            PrivateMethodSource(transport, "TryStartClient"),
            "SteamNetworkingUtils.InitRelayNetworkAccess();",
            "SteamNetworkingSockets.ConnectP2P(");
        string nativePump = PrivateMethodSource(transport, "PumpNative");
        Require(nativePump, "SteamAPI.RunCallbacks();");
        Require(!nativePump.Contains(
                "SteamNetworkingSockets.RunCallbacks",
                StringComparison.Ordinal),
            "Steam transport still pumps the networking-only callback API");
    }

    public static void HostPlanRearmKeepsClientExactPlanBehavior()
    {
        var native = new RecordingNativePlanPort();
        var generation = new CanonicalEpochGeneration(52);
        var plan = new CanonicalNativeStepPlan(1, 0.016f);
        object state = Construct(
            ProductionType(
                "ONI_Together.Multiplayer.Integration.Runtime.GenerationNativeStepPlanState"),
            generation, native, true);
        Invoke(state, "Arm", generation, plan);
        var lease = new SimulationTickLease(generation, 0, 0, plan);
        Invoke(state, "BeginLease", lease, plan);
        Invoke(state, "CompleteLease", lease);
        Invoke(state, "RearmAfterNativeExecution", lease);
        Require((bool)(Invoke(state, "IsExactArmed", plan) ?? false),
            "host generation plan was not still armed by exact reference");
        Require(native.ArmCalls.Count == 2,
            "host native plan was not armed again after one execution");
        Require(ReferenceEquals(native.ArmCalls[0], plan)
                && ReferenceEquals(native.ArmCalls[1], plan),
            "host re-arm changed the exact native plan instance");

        string aggregate = Source(
            "Multiplayer/Integration/Runtime/GenerationSimulationAggregate.cs");
        string planState = TypeSource(aggregate, "GenerationNativeStepPlanState");
        string rearm = MethodSource(planState, "RearmAfterNativeExecution");
        Require(rearm, "ReferenceEquals(_armed, lease.NativeStepPlan)");
        Require(HasExactPlanRearm(rearm),
            "host generation plan re-arm does not use the retained exact plan");

        string adapter = Source(
            "Multiplayer/GameBridge/Native/NativeSimulationLoopAdapter.cs");
        string complete = MethodSource(adapter, "CompleteSimEveryTick");
        RequireOrdered(complete,
            "_nativeState.CompleteExecution(lease);",
            "INativeExecutionCompletionPort",
            "completion.CompleteNativeExecution(lease)");

        string factory = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationSimulationFactory.cs");
        Require(MethodSource(factory, "CreateFreshState"), "true");
        Require(MethodSource(factory, "CreateClientState"), "false");

        string client = Source(
            "Multiplayer/Client/Syncing/ClientSimulatorEngine.cs");
        // Arming moved out of AdmitControl: the slot holds one plan, and a
        // joiner replaying a journal backlog admits every start before it
        // executes any of them. The plan still comes from the exact armed tick
        // start -- just one tick at a time, driven by the simulation loop.
        string armNext = MethodSource(client, "ArmNextPendingTick");
        RequireOrdered(armNext,
            "_nativeStepPlans.TryArmIdle(",
            "armed.Start.CanonicalGeneration",
            "armed.Start.NativeStepPlan");
        string begin = MethodSource(client, "BeginTick");
        Require(begin, "ReferenceEquals(nativeStepPlan, armed.Start.NativeStepPlan)");
        Require(begin, "ReferenceEquals(nativeStepPlan, lease.NativeStepPlan)");
    }

    public static void SessionLoopWiringDoesNotSelfBind()
    {
        string factory = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationCommandPlaneFactory.cs");
        string create = MethodSource(factory, "Create");
        Require(factory, "GenerationSessionSimulationLoopSlot _sessionSimulationLoop");
        Require(create, "new GenerationSessionFactoryPorts(");
        Require(create, "_sessionSimulationLoop");
        Require(!create.Contains("simulation.RoleLoop", StringComparison.Ordinal),
            "generation command-plane factory still self-binds simulation.RoleLoop");

        string root = Source(
            "Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs");
        RequireOrdered(MethodSource(root, "Compose"),
            "preRoot.Generation.SessionSimulationLoop.Bind(",
            "root.GenerationSimulationLoop");

        string aggregate = Source(
            "Multiplayer/Integration/Runtime/GenerationSimulationAggregate.cs");
        string roleLoop = TypeSource(aggregate, "GenerationRoleSimulationLoopSlot");
        RequireOrdered(MethodSource(roleLoop, "BindRole"),
            "if (ReferenceEquals(this, role))",
            "Generation role loop cannot bind to itself.");
    }

    public static void SessionSimulationLoopSlotDelegatesAndFailsClosed()
    {
        Type slotType = ProductionType(
            "ONI_Together.Multiplayer.Integration.Bootstrap.GenerationSessionSimulationLoopSlot");
        object unbound = Construct(slotType);
        var invocation = new NativeSimulationInvocation.OrdinaryNativeCall();
        var plan = new CanonicalNativeStepPlan(1, 0.016f);
        var lease = new SimulationTickLease(
            new CanonicalEpochGeneration(61), 0, 0, plan);
        var error = new InvalidOperationException("session-loop-regression");
        ExpectThrows<InvalidOperationException>(
            () => Invoke(unbound, "Begin", invocation),
            "unbound session loop accepted Begin");
        ExpectThrows<InvalidOperationException>(
            () => Invoke(unbound, "Complete", lease),
            "unbound session loop accepted Complete");
        ExpectThrows<InvalidOperationException>(
            () => Invoke(unbound, "Abort", lease, error),
            "unbound session loop accepted Abort");

        var target = new RecordingSessionSimulationLoopSink();
        object bound = Construct(slotType);
        Invoke(bound, "Bind", target);
        var begin = (SimulationTickStart)Invoke(bound, "Begin", invocation)!;
        Require(ReferenceEquals(begin, target.BeginResult),
            "session loop did not delegate Begin result");
        Require(ReferenceEquals(invocation, target.BeginInvocation),
            "session loop did not delegate the exact Begin invocation");
        Invoke(bound, "Complete", lease);
        Invoke(bound, "Abort", lease, error);
        Require(ReferenceEquals(lease, target.CompletedLease),
            "session loop did not delegate the exact Complete lease");
        Require(ReferenceEquals(lease, target.AbortedLease)
                && ReferenceEquals(error, target.AbortError),
            "session loop did not delegate the exact Abort arguments");
        ExpectThrows<InvalidOperationException>(
            () => Invoke(bound, "Bind", new RecordingSessionSimulationLoopSink()),
            "session loop accepted a duplicate Bind");
    }

    public static void SnapshotCaptureUsesTemporarySavePath()
    {
        string source = Source(
            "Multiplayer/GameBridge/Native/NativeSnapshotArtifactAdapter.cs");
        string capture = MethodSource(source, "Capture");
        var root = CSharpSyntaxTree.ParseText(capture).GetRoot();
        var saveCalls = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => invocation.Expression
                is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == "Save")
            .ToArray();
        Require(saveCalls.Length > 0,
            "snapshot capture no longer calls the native save operation");
        Require(saveCalls.Any(call => call.ArgumentList.Arguments.Any(argument =>
                string.Equals(
                    argument.Expression.ToString(),
                    "temporaryPath",
                    StringComparison.Ordinal))),
            "snapshot capture does not save to temporaryPath");
        Require(saveCalls.All(call => call.ArgumentList.Arguments.Count > 0
            && string.Equals(
                call.ArgumentList.Arguments[0].Expression.ToString(),
                "temporaryPath",
                StringComparison.Ordinal)),
            "snapshot capture has a native save that does not use temporaryPath");
        Require(!saveCalls.Any(call => call.ArgumentList.Arguments.Any(argument =>
                string.Equals(
                    argument.Expression.ToString(),
                    "activePath",
                    StringComparison.Ordinal))),
            "snapshot capture writes the user's active save path");
        Require(capture, "string temporaryPath = Path.Combine(");
        Require(capture, "Path.GetTempPath()");
        RequireOrdered(capture,
            "File.ReadAllBytes(temporaryPath)",
            "File.Delete(temporaryPath)");
        FinallyClauseSyntax cleanup = root.DescendantNodes()
            .OfType<FinallyClauseSyntax>()
            .Single();
        Require(cleanup.ToFullString(), "File.Exists(temporaryPath)");
        Require(cleanup.ToFullString(), "File.Delete(temporaryPath)");
    }

    private static NativeWorldLoadCompletion SnapshotCompletion()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        Require(lifecycle.TryBegin(
                WorldLoadLifecycleRole.HostCanonicalReload,
                new SnapshotGeneration(1)).Succeeded,
            "could not create host canonical snapshot capability");
        WorldLoadCapability capability = lifecycle.State.Capability;
        var artifact = new SnapshotArtifactIdentity(
            "host-debug-regression-snapshot",
            new CanonicalEpochGeneration(1),
            StableDigest.Sha256(new byte[] { 1, 2, 3 }));
        var request = new NativeWorldLoadRequest(
            capability, NativeWorldLoadKind.SnapshotArtifact, artifact);
        return (NativeWorldLoadCompletion)Construct(
            typeof(NativeWorldLoadCompletion), request);
    }

    private static NativePreGenerationNativeTickFactsSource SealedSource(
        NativeWorldLoadCompletion completion)
    {
        var source = new NativePreGenerationNativeTickFactsSource();
        Invoke(source, "BindNativeTimingAbi",
            "sim-every-tick@native", "game-update@native");
        Invoke(source, "Arm", completion);
        object capture = Invoke(source, "BeginOrdinaryInvocation", 0.016f)
            ?? throw new InvalidOperationException(
                "published-claim test did not create a native capture");
        Invoke(source, "Commit", capture);
        Require(source.State == NativePreGenerationNativeTickFactsState.Sealed,
            "published-claim test did not seal native facts");
        return source;
    }

    private static bool InvokeHostIdentity(TrustedProposalIdentity? identity)
    {
        MethodInfo method = typeof(ProductionSessionLifecycleBridge).GetMethod(
                "IsHostIdentity",
                BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(
                typeof(ProductionSessionLifecycleBridge).FullName,
                "IsHostIdentity");
        return (bool)(InvokeCore(() => method.Invoke(null, new object?[] { identity }))
            ?? throw new InvalidOperationException(
                "host identity predicate returned no result"));
    }

    private static object? Invoke(
        object target, string methodName, params object?[] arguments)
    {
        MethodInfo method = target.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == methodName
                && ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => method.Invoke(target, arguments));
    }

    private static object Construct(Type type, params object?[] arguments)
    {
        ConstructorInfo constructor = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => constructor.Invoke(arguments))
            ?? throw new InvalidOperationException(
                "constructor returned no instance: " + type.FullName);
    }

    private static bool ParametersMatch(
        IReadOnlyList<ParameterInfo> parameters,
        IReadOnlyList<object?> arguments)
    {
        if (parameters.Count != arguments.Count) return false;
        for (int index = 0; index < parameters.Count; index++)
        {
            object? value = arguments[index];
            if (value != null && !parameters[index].ParameterType.IsInstanceOfType(value))
                return false;
        }
        return true;
    }

    private static object? InvokeCore(Func<object?> action)
    {
        try { return action(); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static T ExpectThrows<T>(Action action, string message)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T error)
        {
            return error;
        }
        catch (Exception error)
        {
            throw new InvalidOperationException(message, error);
        }
        throw new InvalidOperationException(message);
    }

    private static string MethodSource(string source, string methodName)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        MethodDeclarationSyntax method = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(candidate => candidate.Identifier.ValueText == methodName);
        return method.ToFullString();
    }

    private static string PrivateMethodSource(string source, string methodName)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        MethodDeclarationSyntax method = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(candidate => candidate.Identifier.ValueText == methodName
                && candidate.Modifiers.Any(modifier =>
                    modifier.RawKind == (int)SyntaxKind.PrivateKeyword));
        return method.ToFullString();
    }

    private static string TypeSource(string source, string typeName)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        ClassDeclarationSyntax type = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(candidate => candidate.Identifier.ValueText == typeName);
        return type.ToFullString();
    }

    private static bool HasExactPlanRearm(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        bool invocation = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(candidate =>
            {
                if (!(candidate.Expression is MemberAccessExpressionSyntax member))
                    return false;
                string name = member.Name.Identifier.ValueText;
                if (!name.Contains("Arm", StringComparison.OrdinalIgnoreCase))
                    return false;
                return candidate.ArgumentList.Arguments.Any(argument =>
                    argument.Expression.ToString() == "_armed"
                    || argument.Expression.ToString().Contains(
                        "NativeStepPlan", StringComparison.Ordinal));
            });
        bool assignment = root.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Any(candidate =>
                (candidate.Left.ToString() == "_armed"
                    || candidate.Left.ToString() == "_armedPlan")
                && candidate.Right.ToString().Contains(
                    "NativeStepPlan", StringComparison.Ordinal));
        return invocation || assignment;
    }


    private static Type ProductionType(string fullName)
        => typeof(GenerationRuntime).Assembly.GetType(fullName, true)!;

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Shared"))
                    && Directory.Exists(Path.Combine(directory.FullName, "ONI_Together")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw new DirectoryNotFoundException("ONI_Together repository root was not found");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException("Missing regression token: " + token);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int position = -1;
        foreach (string token in tokens)
        {
            int next = source.IndexOf(token, position + 1, StringComparison.Ordinal);
            if (next < 0)
                throw new InvalidOperationException(
                    "Missing ordered regression token: " + token);
            position = next;
        }
    }

    private sealed class PublishingActivationPump
        : IPreGenerationNativeTickActivationPump
    {
        private readonly NativePreGenerationNativeTickFactsSource _source;
        private readonly NativeWorldLoadCompletion _completion;
        private readonly CanonicalEpochGeneration _generation;

        public PreGenerationNativeTickFactsClaimLease? Claim { get; private set; }
        public PublishingActivationPump(
            NativePreGenerationNativeTickFactsSource source,
            NativeWorldLoadCompletion completion,
            CanonicalEpochGeneration generation)
        {
            _source = source;
            _completion = completion;
            _generation = generation;
        }

        public bool PumpAfterNativeTickCapture()
        {
            PreGenerationNativeTickFactsClaimLease claim = _source.Claim(
                _completion, _generation, 41);
            Claim = claim;
            claim.CommitPublished();
            return true;
        }

    }

    private sealed class RecordingNativePlanPort : ICanonicalNativeStepPlanPort
    {
        public List<CanonicalNativeStepPlan> ArmCalls { get; } = new();

        public void Arm(CanonicalNativeStepPlan plan)
            => ArmCalls.Add(plan);

        public void Clear()
            => ArmCalls.Clear();
    }

    private sealed class RecordingSessionSimulationLoopSink : ISimulationLoopSink
    {
        public SimulationTickStart BeginResult { get; } = new SimulationTickStart.PassThrough();
        public NativeSimulationInvocation? BeginInvocation { get; private set; }
        public SimulationTickLease? CompletedLease { get; private set; }
        public SimulationTickLease? AbortedLease { get; private set; }
        public Exception? AbortError { get; private set; }

        public SimulationTickStart Begin(NativeSimulationInvocation invocation)
        {
            BeginInvocation = invocation;
            return BeginResult;
        }

        public void Complete(SimulationTickLease lease)
            => CompletedLease = lease;

        public void Abort(SimulationTickLease lease, Exception error)
        {
            AbortedLease = lease;
            AbortError = error;
        }
    }
}
