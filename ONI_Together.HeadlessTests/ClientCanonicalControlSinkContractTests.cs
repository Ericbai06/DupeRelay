using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the client's half of the canonical control plane: the binding that
/// never existed, the release that must exist because this exact slot once
/// outlived its session, and the client reload fence whose lifecycle role was
/// fully plumbed with zero producers.
/// </summary>
/// <remarks>
/// The registry a client uses is the same frozen instance the host uses --
/// ProductionCommandCatalog.Freeze builds one builder and both
/// HostAuthorityConfiguration.Registry and ClientSessionCatalogs.Execution
/// resolve to it. So a client has always held every control registration and
/// has only ever had nothing bound behind them: RequireBound threw, and
/// ClientCommandExecutor turned that into Terminal(HandlerThrew) -- a session
/// stopped with a C# type name for a cause. The Host in the old interface name
/// is why nobody went looking.
/// </remarks>
internal static class ClientCanonicalControlSinkContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS client canonical control sink contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL client canonical control sink contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyTheInterfaceNoLongerClaimsToBeHostOnly();
        VerifyAClientRefusesCutAndRestoreByName();
        VerifyAReplayedJoinPointIsAcceptedAndDoesNothing();
        VerifyAJoinerAlreadyOnTheseBytesIsAcceptedLive();
        VerifyAJoinPointIsCheckedAgainstTheCommandCarryingIt();
        VerifyEveryAcceptedJoinPointMovesTheAnchor();
        VerifyTheBindingIsReleasedOnSessionReset();
        VerifyTheEpochParkDoesNotOpenTheColdJoinLadder();
        VerifyTheClientReloadFenceHasAProducerAndAReset();
    }

    private static void VerifyTheInterfaceNoLongerClaimsToBeHostOnly()
    {
        Require(typeof(ICanonicalControlExecutionSink).IsInterface,
            "ICanonicalControlExecutionSink is gone");
        Require(typeof(ICanonicalControlExecutionSink)
                .IsAssignableFrom(typeof(ClientCanonicalControlExecutionSink)),
            "the client sink does not implement the control-execution sink");
        string registration = Uncommented(Production(
            "Multiplayer/Host/Joining/CanonicalControlRegistrationSource.cs"));
        Require(!registration.Contains("IHostCanonicalControlExecutionSink",
                StringComparison.Ordinal),
            "the control-execution sink still carries Host in its name, which "
            + "is the reason nobody looked for a client binding");
    }

    private static void VerifyAClientRefusesCutAndRestoreByName()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var driver = new StubDriver(new CanonicalEpochGeneration(4));
        var sink = new ClientCanonicalControlExecutionSink(driver);

        CommandExecutionResult cut = sink.ExecuteCut(null!, null!);
        Require(!cut.Succeeded, "a client executed a canonical CUT");
        Require(cut.FailureDetail.Contains("CUT", StringComparison.Ordinal),
            "the client's CUT refusal does not name what it refused");

        CommandExecutionResult restore = sink.ExecuteRestore(null!, null!);
        Require(!restore.Succeeded, "a client executed a canonical RESTORE");
        Require(restore.FailureDetail.Contains("RESTORE", StringComparison.Ordinal),
            "the client's RESTORE refusal does not name what it refused");
        Require(!driver.Began,
            "refusing a CUT or RESTORE started a reload");
    }

    /// <summary>
    /// A joiner replaying the tail is already loading these bytes.
    /// </summary>
    /// <remarks>
    /// Its snapshot anchor is the join-point tick itself, so the join-point
    /// frame is inside the journal tail it replays. Executing it would ask for
    /// a second scene swap for the same instant and would park a client that
    /// has not reached Gameplay. Told apart by execution mode, which is the
    /// only thing that distinguishes the two cases at this seam.
    /// </remarks>
    private static void VerifyAReplayedJoinPointIsAcceptedAndDoesNothing()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var generation = new CanonicalEpochGeneration(4);
        var driver = new StubDriver(generation);
        var sink = new ClientCanonicalControlExecutionSink(driver);
        CanonicalJoinPointIdentity joinPoint = JoinPoint(generation, 900, 1400);

        CommandExecutionResult replayed = sink.ExecuteJoinPoint(
            new CanonicalJoinPointPayload(joinPoint),
            Context(joinPoint, CommandExecutionMode.TailReplay));
        Require(replayed.Succeeded,
            "a replayed join point was refused: " + replayed.FailureDetail);
        Require(!driver.Began,
            "a replayed join point started a second reload of bytes this "
            + "client is already loading");

        CommandExecutionResult live = sink.ExecuteJoinPoint(
            new CanonicalJoinPointPayload(joinPoint),
            Context(joinPoint, CommandExecutionMode.Live));
        Require(driver.Began,
            "a live join point did not reach the reload driver");
        Require(!live.Succeeded,
            "the stub driver's refusal was swallowed");
        Require(live.FailureDetail.Contains("stub refusal", StringComparison.Ordinal),
            "the driver's own reason was replaced: " + live.FailureDetail);
    }

    /// <summary>
    /// The joiner that already loaded these bytes, one moment later.
    /// </summary>
    /// <remarks>
    /// Execution mode alone does not cover the joiner. Whether the join-point
    /// frame lands inside its tail replay or arrives as a live authority frame
    /// after Ready depends only on where the admission's tail target fell --
    /// and in the live case the identical client parks and is then refused,
    /// because ClientSessionSlot.BeginJoinPointReload has no channel that
    /// delivers an artifact to a live peer. That refusal becomes
    /// Freeze(HandlerRejected) and ends the session of the one player the join
    /// point was taken for.
    ///
    /// The snapshot generation settles it and is the only field that can: it is
    /// allocated by the host on the sealed artifact and travels to the client
    /// in the admission's SnapshotTransfer, so both peers name the same bytes
    /// with the same number. A local per-process counter could not.
    /// </remarks>
    private static void VerifyAJoinerAlreadyOnTheseBytesIsAcceptedLive()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var generation = new CanonicalEpochGeneration(4);
        CanonicalJoinPointIdentity joinPoint = JoinPoint(generation, 900, 1400);

        var joiner = new StubDriver(generation, joinPoint.SnapshotGeneration);
        CommandExecutionResult accepted =
            new ClientCanonicalControlExecutionSink(joiner).ExecuteJoinPoint(
                new CanonicalJoinPointPayload(joinPoint),
                Context(joinPoint, CommandExecutionMode.Live));
        Require(accepted.Succeeded,
            "a client already running the join point's own bytes was refused, "
            + "which freezes the joiner the join point was taken for: "
            + accepted.FailureDetail);
        Require(!joiner.Began,
            "a client already running the join point's bytes was sent to "
            + "reload them a second time");

        // And the peer that is genuinely on other bytes still goes to the
        // driver, or the rule would accept every join point for everyone.
        var live = new StubDriver(generation, new SnapshotGeneration(2));
        new ClientCanonicalControlExecutionSink(live).ExecuteJoinPoint(
            new CanonicalJoinPointPayload(joinPoint),
            Context(joinPoint, CommandExecutionMode.Live));
        Require(live.Began,
            "a live peer on other bytes never reached the reload driver, so "
            + "the generation check accepts every join point unconditionally");
    }

    /// <summary>
    /// Every refusal a stale or foreign join point owes.
    /// </summary>
    private static void VerifyAJoinPointIsCheckedAgainstTheCommandCarryingIt()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var generation = new CanonicalEpochGeneration(4);
        CanonicalJoinPointIdentity joinPoint = JoinPoint(generation, 900, 1400);

        // A payload describing a different tick than the command carrying it.
        var driver = new StubDriver(generation);
        var sink = new ClientCanonicalControlExecutionSink(driver);
        CommandExecutionResult mismatched = sink.ExecuteJoinPoint(
            new CanonicalJoinPointPayload(joinPoint),
            Context(JoinPoint(generation, 901, 1401), CommandExecutionMode.Live));
        Require(!mismatched.Succeeded,
            "a join point whose payload describes another tick was executed");
        Require(!driver.Began, "a mismatched join point reached the driver");

        // A join point from another canonical generation.
        var foreign = new StubDriver(new CanonicalEpochGeneration(5));
        CommandExecutionResult crossed =
            new ClientCanonicalControlExecutionSink(foreign).ExecuteJoinPoint(
                new CanonicalJoinPointPayload(joinPoint),
                Context(joinPoint, CommandExecutionMode.Live));
        Require(!crossed.Succeeded,
            "a join point from another canonical generation was executed");
        Require(!foreign.Began, "a foreign-generation join point reached the driver");

        // A client not bound to any generation at all.
        var unbound = new StubDriver(null);
        CommandExecutionResult unboundResult =
            new ClientCanonicalControlExecutionSink(unbound).ExecuteJoinPoint(
                new CanonicalJoinPointPayload(joinPoint),
                Context(joinPoint, CommandExecutionMode.Live));
        Require(!unboundResult.Succeeded,
            "an unbound client executed a join point");
        Require(!unbound.Began, "an unbound client reached the driver");
    }

    /// <summary>
    /// A peer that accepted a join point never reports an anchor of zero.
    /// </summary>
    /// <remarks>
    /// The falsifiable form of the rule, driven rather than asserted about.
    /// CanonicalJoinPointObservation is the one coordinate the two peers can
    /// both name, and every canonical retention budget downstream -- which
    /// evidence seals survive, which of them carry their row payloads, which
    /// tick a burst record may rank -- is measured from it. A peer reading it
    /// back as 0 ranks its window from tick zero while the other ranks from
    /// the join point, and the paired comparison then compares two different
    /// windows and reports the difference as the colony's.
    ///
    /// It has gone wrong three times, each time by the mark being written from
    /// too few places: a per-process snapshot count, then a NoteExecuted with
    /// exactly one caller so the *host* read 0, then the two client branches
    /// that accept a join point and do nothing about it -- which are the
    /// branches a joiner actually takes, so the peer that most needs the anchor
    /// was the one that never had it. A source check pins where the mark is
    /// written; this pins what it is worth, by taking every path that returns
    /// Success and reading the anchor back afterwards.
    ///
    /// Also pins the other half: a refused join point must not move it. An
    /// anchor set by a join point this peer rejected is a window neither peer
    /// is in.
    /// </remarks>
    private static void VerifyEveryAcceptedJoinPointMovesTheAnchor()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var generation = new CanonicalEpochGeneration(4);
        CanonicalJoinPointIdentity joinPoint = JoinPoint(generation, 900, 1400);

        // The joiner replaying the tail. It is already loading these bytes, so
        // it does nothing -- and it is a peer that executed a join point.
        ResetAnchor();
        Require(Anchor(generation) == 0L,
            "the join-point observation did not start clean");
        var replay = new StubDriver(generation);
        Require(new ClientCanonicalControlExecutionSink(replay).ExecuteJoinPoint(
                    new CanonicalJoinPointPayload(joinPoint),
                    Context(joinPoint, CommandExecutionMode.TailReplay))
                .Succeeded,
            "a replayed join point was refused");
        Require(Anchor(generation) == 900L,
            "a joiner that accepted the join point in its tail replay reports "
            + "an anchor of " + Anchor(generation) + ", so it ranks every "
            + "canonical retention budget from tick zero while the host ranks "
            + "from tick 900");

        // The same joiner one moment later, accepted live because it is
        // already running the join point's own bytes.
        ResetAnchor();
        var onTheseBytes = new StubDriver(generation, joinPoint.SnapshotGeneration);
        Require(new ClientCanonicalControlExecutionSink(onTheseBytes)
                .ExecuteJoinPoint(
                    new CanonicalJoinPointPayload(joinPoint),
                    Context(joinPoint, CommandExecutionMode.Live))
                .Succeeded,
            "a client already on the join point's bytes was refused");
        Require(Anchor(generation) == 900L,
            "a joiner accepted live on the join point's own bytes reports an "
            + "anchor of " + Anchor(generation)
            + ". This is the path the rig took, and it is why the paired "
            + "reading compared a host window anchored at the join point "
            + "against a client window anchored at tick zero.");

        // And the live peer that really does reload. It marked before, and it
        // still has to.
        ResetAnchor();
        var reloading = new StubDriver(generation, new SnapshotGeneration(2));
        new ClientCanonicalControlExecutionSink(reloading).ExecuteJoinPoint(
            new CanonicalJoinPointPayload(joinPoint),
            Context(joinPoint, CommandExecutionMode.Live));
        Require(reloading.Began, "the live peer never reached the driver");
        Require(Anchor(generation) == 900L,
            "a live peer sent to reload at the join point reports an anchor of "
            + Anchor(generation));

        // A refusal moves nothing. Every refusal this sink can reach is
        // driven, because each is a different reason and a mark hoisted one
        // line too far up would pass with only one of them checked.
        foreach ((string what, StubDriver driver, CommandExecutionContext context)
                 in new[]
                 {
                     ("a payload describing another tick",
                         new StubDriver(generation),
                         Context(JoinPoint(generation, 901, 1401),
                             CommandExecutionMode.Live)),
                     ("a join point from another canonical generation",
                         new StubDriver(new CanonicalEpochGeneration(5)),
                         Context(joinPoint, CommandExecutionMode.Live)),
                     ("a client bound to no generation at all",
                         new StubDriver(null),
                         Context(joinPoint, CommandExecutionMode.Live)),
                 })
        {
            ResetAnchor();
            Require(!new ClientCanonicalControlExecutionSink(driver)
                    .ExecuteJoinPoint(
                        new CanonicalJoinPointPayload(joinPoint), context)
                    .Succeeded,
                what + " was executed");
            Require(Anchor(generation) == 0L,
                what + " moved the anchor to " + Anchor(generation)
                + " anyway, so this peer ranks its retention window from a "
                + "join point it refused");
        }

        // Left clean, because this is process-lived state and the next check
        // in this run must not inherit a session's anchor.
        ResetAnchor();
    }

    /// <summary>
    /// The join-point observation, reached by reflection because it is
    /// internal to the production assembly and this suite has no
    /// InternalsVisibleTo.
    /// </summary>
    private static readonly Type Observation =
        typeof(ClientCanonicalControlExecutionSink).Assembly.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Simulation"
            + ".CanonicalJoinPointObservation", throwOnError: true)!;

    private static long Anchor(CanonicalEpochGeneration generation)
        => (long)Observation.GetMethod("ExecutedTick",
                BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [generation.Value])!;

    /// <summary>
    /// Clears the mark between the paths driven above.
    /// </summary>
    /// <remarks>
    /// Also the only caller Reset has had. It exists because the mark is
    /// process-lived and keyed by generation, and a check that drove one path
    /// after another without it would read the previous path's anchor and pass
    /// on a sink that recorded nothing.
    /// </remarks>
    private static void ResetAnchor()
        => Observation.GetMethod("Reset",
            BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);

    /// <summary>
    /// A release that is never called is the recorded failure of this slot.
    /// </summary>
    private static void VerifyTheBindingIsReleasedOnSessionReset()
    {
        string binding = Uncommented(Production(
            "Multiplayer/Client/Joining/ClientCanonicalControlExecutionSink.cs"));
        Require(binding.Contains("_slot.Bind(_sink);", StringComparison.Ordinal),
            "the client control binding never takes the slot");
        Require(binding.Contains("_slot.ReleaseExact(_sink)", StringComparison.Ordinal),
            "the client control binding hands the slot back with something "
            + "other than ReleaseExact, so a slot already taken by someone "
            + "else would be cleared");

        string slot = Uncommented(Production(
            "Multiplayer/Client/ClientSessionSlot.cs"));
        RequireOrdered(
            Method(Type(slot, "ClientSessionRuntime"), "Terminate"),
            "_controlBinding.Release();",
            "CommandPlane.TerminateSession(detail);");
        RequireOrdered(
            Method(Type(slot, "ClientSessionSlot"), "Reset"),
            "retired = _runtime;",
            "retired.Terminate(");

        string root = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        Require(Method(root, "ResetSessionCore")
                .Contains("_planes.ClientSessions.Reset();", StringComparison.Ordinal),
            "the process session reset no longer reaches the client session "
            + "slot, so the client control binding would outlive its session");

        string factory = Uncommented(Production(
            "Multiplayer/Client/ClientSessionFactory.cs"));
        RequireOrdered(
            Method(factory, "CreateRuntime"),
            "new ClientCanonicalControlBinding(",
            "CreateBoundRuntime(",
            "catch",
            "controlBinding.Release();",
            "throw;");
        RequireOrdered(
            Method(factory, "CreateBoundRuntime"),
            "new ClientCommandExecutor(",
            "controlBinding);",
            "controlBinding.BindDriver(runtime);");
    }

    /// <summary>
    /// The park is its own epoch state, not a return to Loading.
    /// </summary>
    /// <remarks>
    /// ClientEpochTransaction.IsAllowed has no Gameplay-to-Loading edge and no
    /// Loading-to-Gameplay edge. Adding them so a join-point reload could park
    /// in Loading and come back would also let a cold joiner reach Gameplay
    /// without validating its snapshot, replaying its tail or proving Ready --
    /// the whole admission ladder, bypassable. ReloadingAtJoinPoint has exactly
    /// two edges and touches nothing else.
    /// </remarks>
    private static void VerifyTheEpochParkDoesNotOpenTheColdJoinLadder()
    {
        Require(Enum.IsDefined(typeof(ClientEpochState), "ReloadingAtJoinPoint"),
            "the client epoch has no join-point park state");

        string epoch = Uncommented(Production(
            "Multiplayer/Client/Session/ClientEpochTransaction.cs"));
        string allowed = Method(epoch, "IsAllowed");
        Require(allowed.Contains(
                "(ClientEpochState.Gameplay, ClientEpochState.ReloadingAtJoinPoint)",
                StringComparison.Ordinal),
            "a live client cannot park at a join point");
        Require(allowed.Contains(
                "(ClientEpochState.ReloadingAtJoinPoint, ClientEpochState.Gameplay)",
                StringComparison.Ordinal),
            "a parked client cannot come back");
        Require(!allowed.Contains(
                "(ClientEpochState.Loading, ClientEpochState.Gameplay)",
                StringComparison.Ordinal),
            "the cold-join ladder is bypassable: a client can reach Gameplay "
            + "straight from Loading, without validating its snapshot, "
            + "replaying its tail or proving Ready");
        Require(!allowed.Contains(
                "(ClientEpochState.Gameplay, ClientEpochState.Loading)",
                StringComparison.Ordinal),
            "a join-point park reuses the cold-join Loading state");

        // The park itself needs no new code on the tick path.
        string sessionSlot = Uncommented(Production(
            "Multiplayer/Client/ClientSessionSlot.cs"));
        Require(sessionSlot.Contains(
                "_runtime.Epoch.State != ClientEpochState.Gameplay",
                StringComparison.Ordinal),
            "the client tick loop no longer parks on a non-Gameplay epoch, so "
            + "moving the epoch would not park anything");
    }

    /// <summary>
    /// ClientCanonicalReload had zero producers; it has one now, and a reset.
    /// </summary>
    private static void VerifyTheClientReloadFenceHasAProducerAndAReset()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new ClientWorldReloadFence(lifecycle);
        var snapshots = new SnapshotGenerationAllocator();
        var continuation = new StubContinuation();

        Require(fence.BeginCanonicalReload(snapshots.Next(), continuation).Succeeded,
            "the client reload fence could not begin");
        Require(lifecycle.State.Role
                == WorldLoadLifecycleRole.ClientCanonicalReload,
            "the client reload fence did not take the ClientCanonicalReload role");
        Require(lifecycle.TryMarkWorldLoaded(
                fence.Capability, generatedWorld: false).Succeeded,
            "the client reload could not mark its world loaded");
        Require(lifecycle.TryBeginContinuation(fence.Capability).Succeeded,
            "the client reload could not begin its continuation");
        Require(fence.AdvanceToTailReplay().Succeeded,
            "the client reload could not reach ordered tail replay");
        Require(fence.CompleteCanonicalReload().Succeeded,
            "the client reload could not complete");

        Require(fence.CompleteAndResetForNextReload().Length == 0,
            "a completed client reload could not be recycled");
        Require(lifecycle.State.Phase == WorldLoadLifecyclePhase.Idle,
            "recycling a client reload did not return the lifecycle to Idle");
        // Same reason the host's recycle drops its capability: a fence still
        // holding a finished operation answers the next reload with the
        // previous one, which is how a second host in one process completed as
        // the first and sat in HostLoading for good.
        Require(fence.Capability == null,
            "a recycled client fence still holds the finished reload's "
            + "capability");
        Require(fence.BeginCanonicalReload(snapshots.Next(), continuation).Succeeded,
            "a session cannot take a second join point, which reproduces the "
            + "one-join-per-launch defect per reload");

        string source = Production("Multiplayer/Client/Session/ClientWorldReloadFence.cs");
        string recycle = Method(
            Uncommented(source), "CompleteAndResetForNextReload");
        Require(recycle.Contains("_capability = null;", StringComparison.Ordinal)
                && recycle.Contains("_continuation = null;", StringComparison.Ordinal),
            "the client recycle keeps the finished reload's capability or "
            + "continuation");
        Require(!recycle.Contains("alreadyIdle", StringComparison.Ordinal),
            "the client recycle inherited ResetAfterTeardown's already-Idle "
            + "leniency, which here would hide a fence somebody else reset");
        Require(!source.Contains("Debug.LogError", StringComparison.Ordinal),
            "the client reload fence raises a Unity error, which quits the "
            + "game at the next scene load");
        Require(Uncommented(source).Contains("ProductionLog.LogError",
                StringComparison.Ordinal),
            "a refused client reload transition is silent, which is how the "
            + "last two permanent stalls became rig cycles");
    }

    private sealed class StubDriver : IClientJoinPointReloadDriver
    {
        private readonly CanonicalEpochGeneration? _generation;
        internal bool Began { get; private set; }

        internal StubDriver(CanonicalEpochGeneration? generation)
            : this(generation, new SnapshotGeneration(9))
        {
        }

        internal StubDriver(
            CanonicalEpochGeneration? generation,
            SnapshotGeneration loaded)
        {
            _generation = generation;
            LoadedSnapshotGeneration = loaded;
        }

        public CanonicalEpochGeneration? BoundCanonicalGeneration => _generation;

        public SnapshotGeneration LoadedSnapshotGeneration { get; }

        public string BeginJoinPointReload(CanonicalJoinPointIdentity joinPoint)
        {
            Began = true;
            return "stub refusal";
        }
    }

    private sealed class StubContinuation : IClientWorldReloadContinuation
    {
        public void ContinueAfterWorldReloaded(
            ONI_Together.Multiplayer.GameBridge.Loading.NativeWorldLoadCompletion completion)
        {
        }
    }

    private static CanonicalJoinPointIdentity JoinPoint(
        CanonicalEpochGeneration generation, long tick, long sequence)
        => new("artifact-1", generation, tick, sequence,
            new SnapshotGeneration(3),
            new ImmutableDigest(Enumerable
                .Range(0, ImmutableDigest.Sha256Length)
                .Select(index => (byte)(index + 3)).ToArray()),
            ProtocolCompatibility.Current, "build-id");

    private static CommandExecutionContext Context(
        CanonicalJoinPointIdentity joinPoint, CommandExecutionMode mode)
        => new(
            new ONIScheduledCommand(
                ProtocolCompatibility.Current,
                joinPoint.CanonicalGeneration,
                joinPoint.JoinPointTick,
                joinPoint.JoinPointSequence,
                CommandKind.ControlJoinPoint,
                CommandScope.Global,
                SyncTargetId.Global(),
                LogicalPeerId.HostSystem,
                "control-joinpoint:" + joinPoint.ArtifactId,
                new CanonicalJoinPointPayloadCodec().Encode(
                    new CanonicalJoinPointPayload(joinPoint)),
                ControlCommandContracts.JoinPointRegistrationId),
            new StubRandomScope(),
            mode);

    private sealed class StubRandomScope : ICommandRandomScope
    {
        public RandomStreamId StreamId { get; } = RandomStreamId.Command(
            new CanonicalEpochGeneration(1), 0, 1);
        public ulong NextUInt64() => 0UL;
    }

    private static string Production(string relative)
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together", relative));

    private static string Type(string source, string typeName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName)
            .ToFullString();

    private static string Method(string source, string methodName)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName)
            .ToFullString();

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            Require(current >= 0, "missing or out-of-order token: " + token);
            previous = current;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
