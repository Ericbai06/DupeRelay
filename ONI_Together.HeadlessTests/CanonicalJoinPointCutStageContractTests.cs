using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the three join-point stages on the canonical cut coordinator, and the
/// per-reload recycle that lets one session reload its world more than once.
/// </summary>
/// <remarks>
/// Two failure shapes this project has already paid for are what these
/// assertions are aimed at.
///
/// The first is a state that is in the enum but in none of the three methods
/// that read it. AuthorizeTickStart returns early and permits every tick in
/// Idle and Live, so a new state that nobody added a branch for is not refused
/// -- it either falls through to the loud failure or, if somebody "helpfully"
/// widens the early return, silently permits a tick across a boundary that was
/// supposed to hold. The enumeration below makes a fourth state impossible to
/// add without deciding which of the three it belongs to.
///
/// The second is the fence with no way back. WorldLoadLifecycleStateMachine
/// refuses TryBegin unless the phase is Idle, and every path to Idle before
/// this work was teardown-scoped, so a session could reload exactly once --
/// the same shape as the recorded "one join per launch" defect, moved from per
/// launch to per session.
/// </remarks>
internal static class CanonicalJoinPointCutStageContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical join point cut stage contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL canonical join point cut stage contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyEveryCutStateIsReadByAtLeastOneGate();
        VerifyTheScheduledStageStillGetsItsOwnTick();
        VerifyTheReloadHappensBeforeTheJoinPointTick();
        VerifyTheHostExecutionChecksTheArtifactItNames();
        VerifyTheJoinPointDoesNotReuseTheRestoreGuards();
        VerifyASessionCanRecycleItsReloadFence();
        VerifyProductionPreparationAfterARecycledJoinPoint();
        VerifyTheRecycleRefusesEverythingButACompletedHostReload();
        VerifyTheFenceNamesEveryPhaseItMovesThrough();
        VerifyBothPeersMarkTheJoinPointAtTheSameCanonicalTick();
    }

    /// <summary>
    /// The host records the join point it executed, at the tick it executed it,
    /// exactly as the joiner does.
    /// </summary>
    /// <remarks>
    /// CanonicalJoinPointObservation is the only coordinate the two peers can
    /// both name, and every canonical budget downstream is measured from it:
    /// which evidence seals a probe retains, and which of them carry their
    /// expensive row payloads. Only the client wrote it. So on the host the
    /// anchor read back as zero and every one of those budgets was spent from
    /// tick zero instead of from the join point, while the joiner spent its own
    /// from the join point -- and the two peers therefore kept their rows for
    /// different seals, which is a difference in the instrument that reads as a
    /// difference in the colony.
    ///
    /// At the tick, not at the arming, and that is the load-bearing half. The
    /// value is the same number either way; the instant is not. A host that
    /// marked the join point when it armed the reload would start ranking by
    /// the new anchor several ticks before the joiner did, and the two would
    /// keep and drop different seals across that window. OnTickCompleted with
    /// the coordinator in JoinPointExecuting is the host's copy of the moment
    /// the client executes the join-point command.
    /// </remarks>
    private static void VerifyBothPeersMarkTheJoinPointAtTheSameCanonicalTick()
    {
        string completed = Body("OnTickCompleted");
        int joinPointBranch = completed.IndexOf(
            "CanonicalCutState.JoinPointExecuting", StringComparison.Ordinal);
        Require(joinPointBranch >= 0,
            "OnTickCompleted no longer has a join-point branch");
        int mark = completed.IndexOf(
            "CanonicalJoinPointObservation.NoteExecuted",
            StringComparison.Ordinal);
        Require(mark > joinPointBranch,
            "the host does not record the join point at the tick it completes "
            + "it, so the anchor every canonical evidence budget is measured "
            + "from reads back as zero on the host and as the join point on "
            + "the joiner");
        Require(completed.Contains("_joinPointExecution.CanonicalGeneration.Value",
                    StringComparison.Ordinal)
                && completed.Contains("_joinPointExecution.Tick",
                    StringComparison.Ordinal),
            "the host marks something other than the join point it just ran");
        Require(!Body("MarkJoinPointArmed").Contains(
                "CanonicalJoinPointObservation", StringComparison.Ordinal),
            "the host marks the join point when it arms the reload, which is "
            + "several ticks before the joiner marks it -- the two peers then "
            + "rank the same seals differently across that window");

        // Two writers, one on each side, and no third. A third would be a
        // second definition of when the anchor moves.
        string[] writers = Directory
            .GetFiles(Path.Combine(Directory.GetCurrentDirectory(),
                "ONI_Together"), "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains(
                "CanonicalJoinPointObservation.NoteExecuted",
                StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray()!;
        Require(writers.SequenceEqual(new[]
            {
                "CanonicalCutCoordinator.cs",
                "ClientCanonicalControlExecutionSink.cs",
            }),
            "the join-point mark is written from " + string.Join(", ", writers)
            + ", not from exactly the host coordinator and the client sink");

        VerifyTheClientMarksAboveEveryBranchThatAccepts();
    }

    /// <summary>
    /// On the client the mark sits above every path that accepts, not on one.
    /// </summary>
    /// <remarks>
    /// The third appearance of one defect, and the reason this check is
    /// positional rather than a mere "the call is present". It was present:
    /// it sat on the branch that reloads, which is the branch a *live* peer
    /// takes. The two branches above it accept and do nothing -- a joiner
    /// replaying the tail, and a joiner already running the join point's own
    /// bytes -- and those are the branches a joiner takes, so the peer the
    /// join point exists for was the one peer whose anchor stayed at zero.
    ///
    /// Written once, above every branch, so a branch added later cannot forget
    /// it: there is nowhere below the mark for a new accept to hide, and a new
    /// accept placed above it fails here. The companion check is driven rather
    /// than textual -- ClientCanonicalControlSinkContractTests takes every path
    /// that returns Success and reads the anchor back -- because a text check
    /// pins where the call is and only a driven one pins what it is worth.
    /// </remarks>
    private static void VerifyTheClientMarksAboveEveryBranchThatAccepts()
    {
        string sink = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Client/Joining"
            + "/ClientCanonicalControlExecutionSink.cs")));
        string execute = Body(sink, "ExecuteJoinPoint");
        int mark = execute.IndexOf("CanonicalJoinPointObservation.NoteExecuted",
            StringComparison.Ordinal);
        Require(mark >= 0,
            "the client no longer records the join point it accepted, so its "
            + "anchor reads back as zero and every canonical retention budget "
            + "on that peer is ranked from tick zero");
        Require(execute.IndexOf("CanonicalJoinPointObservation.NoteExecuted",
                    mark + 1, StringComparison.Ordinal) < 0,
            "the client records the join point from more than one place, and "
            + "one mark per accepting branch is the shape that has already "
            + "left a branch unmarked three times");
        // Every acceptance is below it. A refusal above it is fine and is what
        // Mismatch is: it is the accepting returns that must not precede it.
        for (int accept = execute.IndexOf("return CommandExecutionResult.Success",
                 StringComparison.Ordinal);
             accept >= 0;
             accept = execute.IndexOf("return CommandExecutionResult.Success",
                 accept + 1, StringComparison.Ordinal))
            Require(accept > mark,
                "a client branch accepts a join point before recording it. "
                + "That branch's peer reports an anchor of zero while the "
                + "host reports the join-point tick, and the two then rank "
                + "their retention windows from different coordinates -- "
                + "which is this defect's third appearance, not its first.");
        // And the mark is above the validation's own refusal, never below it:
        // a payload this client rejected must not move the anchor.
        int mismatch = execute.IndexOf("if (mismatch.Length != 0) return Refuse",
            StringComparison.Ordinal);
        Require(mismatch >= 0 && mismatch < mark,
            "the client records the join point before deciding whether it may "
            + "execute it, so a refused or foreign join point moves the anchor");
    }

    /// <summary>
    /// No CanonicalCutState may be invisible to all three gates.
    /// </summary>
    private static void VerifyEveryCutStateIsReadByAtLeastOneGate()
    {
        string hold = Body("ShouldHoldTicks");
        string authorize = Body("AuthorizeTickStart");
        string completed = Body("OnTickCompleted");

        foreach (CanonicalCutState state in
                 Enum.GetValues(typeof(CanonicalCutState)))
        {
            string token = "CanonicalCutState." + state;
            Require(hold.Contains(token, StringComparison.Ordinal)
                    || authorize.Contains(token, StringComparison.Ordinal)
                    || completed.Contains(token, StringComparison.Ordinal),
                state + " is a canonical cut state no tick gate reads, so a "
                + "tick crossing it is decided by a default rather than by a "
                + "decision");
        }

        foreach (string state in new[]
                 { "JoinPointScheduled", "JoinPointExecuting", "AwaitingReloadQuorum" })
            Require(Enum.IsDefined(typeof(CanonicalCutState), state),
                "the canonical cut has no " + state + " stage");
    }

    /// <summary>
    /// Held from the moment the join point is armed until its tick is due.
    /// </summary>
    /// <remarks>
    /// The asymmetry -- held in AwaitingReloadQuorum and JoinPointExecuting,
    /// not held in JoinPointScheduled -- is the same one RestoreScheduled has:
    /// a scheduled control command still needs the tick that carries it.
    /// Holding on JoinPointScheduled would stop the tick that executes the
    /// join point and freeze the host on its own command.
    ///
    /// What this assertion pinned before, and must never pin again, is the
    /// *order* those stages come in. The stages used to run
    /// Live -> JoinPointScheduled -> JoinPointExecuting -> AwaitingReloadQuorum,
    /// i.e. tick first and reload afterwards, and that order is wrong by
    /// construction rather than by accident. See
    /// VerifyTheReloadHappensBeforeTheJoinPointTick for why.
    /// </remarks>
    private static void VerifyTheScheduledStageStillGetsItsOwnTick()
    {
        string hold = Body("ShouldHoldTicks");
        Require(hold.Contains("CanonicalCutState.JoinPointExecuting",
                StringComparison.Ordinal),
            "the host does not hold its ticks while a join point executes");
        Require(hold.Contains("CanonicalCutState.AwaitingReloadQuorum",
                StringComparison.Ordinal),
            "the host does not hold its ticks while the reload quorum is open");
        Require(!hold.Contains("CanonicalCutState.JoinPointScheduled",
                StringComparison.Ordinal),
            "the host holds its ticks while a join point is merely scheduled, "
            + "so the tick that would execute it can never run");

        string authorize = Body("AuthorizeTickStart");
        Require(authorize.Contains("RequireJoinPointTick(execution);",
                StringComparison.Ordinal),
            "a scheduled join point authorizes any tick at all");
        // The early return is Idle and Live only. A widened early return would
        // permit a tick across every held boundary at once.
        Require(authorize.Contains(
                    "if (_state == CanonicalCutState.Idle\n"
                    + "                    || _state == CanonicalCutState.Live)",
                StringComparison.Ordinal)
                || authorize.Replace(" ", "").Replace("\n", "").Contains(
                    "if(_state==CanonicalCutState.Idle||_state==CanonicalCutState.Live)return;",
                    StringComparison.Ordinal),
            "the tick-start early return is no longer exactly Idle and Live");
    }

    /// <summary>
    /// The reload is taken before the join-point tick runs, never after it.
    /// </summary>
    /// <remarks>
    /// This assertion replaces one that pinned the opposite, and the reason it
    /// was wrong is worth keeping written down, because the wrong order is the
    /// one that looks natural.
    ///
    /// The artifact a join point names is anchored at the host's *last
    /// completed* tick: HostAuthorityCoordinator.ReadSnapshotRefreshPoint
    /// builds its CommandPrefixAnchor from receipt.CompletedTick, and the
    /// artifact must exist before the frame can name its digest, because
    /// CanonicalJoinPointIdentity requires an ArtifactDigest at construction
    /// and a journalled frame's payload is fixed when the frame is created.
    /// So with the host at T0, the artifact is A@T0 and the command rides
    /// T0+1 -- the earliest tick the sequencer will admit.
    ///
    /// Reload after T0+1, and the host restores A@T0 and resumes at T0+2,
    /// throwing T0+1's simulation away -- while the joiner, whose tail replay
    /// begins at anchor+1 = T0+1, applies it. The two peers then differ by an
    /// entire tick of simulation, which is worse than taking no join point at
    /// all. Reload before T0+1 and both peers run T0+1 on the same bytes,
    /// which is the entire point.
    ///
    /// Concretely: MarkJoinPointArmed goes to AwaitingReloadQuorum (held),
    /// ReloadQuorumClosed goes to JoinPointScheduled (not held, so T0+1 may
    /// start), ExecuteJoinPoint goes to JoinPointExecuting (held), and
    /// OnTickCompleted goes back to Live.
    /// </remarks>
    private static void VerifyTheReloadHappensBeforeTheJoinPointTick()
    {
        string armed = Body("MarkJoinPointArmed");
        Require(armed.Contains("Transition(CanonicalCutState.AwaitingReloadQuorum)",
                StringComparison.Ordinal),
            "arming a join point does not open the reload quorum, so the host "
            + "would run the join-point tick before reloading and then restore "
            + "a world one tick staler than the one it was in");
        Require(!armed.Contains("Transition(CanonicalCutState.JoinPointScheduled)",
                StringComparison.Ordinal),
            "arming a join point schedules its tick directly, which is the "
            + "reload-after-tick order this project already measured as worse "
            + "than no join point");

        string closed = Body("ReloadQuorumClosed");
        Require(closed.Contains("_state != CanonicalCutState.AwaitingReloadQuorum",
                StringComparison.Ordinal),
            "a reload quorum may close from a stage that never opened one");
        Require(closed.Contains("Transition(CanonicalCutState.JoinPointScheduled)",
                StringComparison.Ordinal),
            "closing the reload quorum does not release the tick that carries "
            + "the join-point command, so the command would never execute");
        Require(!closed.Contains("Transition(CanonicalCutState.Live)",
                StringComparison.Ordinal),
            "closing the reload quorum goes straight to Live, abandoning the "
            + "journalled join-point command on a tick nothing will authorize");

        MethodDeclarationSyntax completed = Declaration("OnTickCompleted");
        IfStatementSyntax branch = completed.DescendantNodes()
            .OfType<IfStatementSyntax>()
            .Single(statement => statement.Condition.ToString().Contains(
                "CanonicalCutState.JoinPointExecuting", StringComparison.Ordinal));
        string body = branch.Statement.ToString();
        Require(body.Contains("Transition(CanonicalCutState.Live)",
                StringComparison.Ordinal),
            "a completed join-point tick does not return the host to Live, so "
            + "the session stops on a stage whose work is already done");
        Require(!body.Contains("Transition(CanonicalCutState.AwaitingReloadQuorum)",
                StringComparison.Ordinal),
            "a completed join-point tick opens a reload quorum after its tick "
            + "has run, which is the stale-by-one-tick order");
        Require(body.Contains("_joinPointExecution", StringComparison.Ordinal),
            "a completed join point is not checked against its own execution "
            + "identity");
    }

    /// <summary>
    /// The host's own execution checks the bytes, not just the stage.
    /// </summary>
    /// <remarks>
    /// A journalled frame that names an artifact the host did not reload is
    /// the one lie this mechanism cannot survive, and it is silent: every
    /// stage transition would still succeed. So the payload is compared
    /// against the published manifest by digest -- not by snapshot generation,
    /// which is a per-process counter and identifies a load rather than a file.
    /// </remarks>
    private static void VerifyTheHostExecutionChecksTheArtifactItNames()
    {
        string source = Uncommented(ValidationSource());
        string execute = Body(source, "ExecuteJoinPoint");
        Require(execute.Contains("_state != CanonicalCutState.JoinPointScheduled",
                StringComparison.Ordinal),
            "the host executes a join point from any stage at all");
        Require(execute.Contains("MatchesPublishedArtifact", StringComparison.Ordinal),
            "the host executes a join point without checking that it names the "
            + "artifact the host published");
        string matches = Body(source, "MatchesPublishedArtifact");
        Require(matches.Contains("NativeSaveDigest", StringComparison.Ordinal),
            "the artifact check does not compare the bytes' digest, so a frame "
            + "naming different bytes would pass");
        Require(!matches.Contains("SnapshotGeneration", StringComparison.Ordinal),
            "the artifact check compares the snapshot generation, which is a "
            + "per-process counter and can never agree between two peers");
    }

    /// <summary>
    /// MarkJoinPointArmed is not MarkRestoreScheduled with a new name.
    /// </summary>
    /// <remarks>
    /// MarkRestoreScheduled refuses unless the stage is Published and the tick
    /// is exactly CutTick + 1. A mid-session join point is by construction not
    /// the first post-CUT tick, so reusing it could only ever terminalize the
    /// session. What transfers is the shape, not the guards.
    /// </remarks>
    private static void VerifyTheJoinPointDoesNotReuseTheRestoreGuards()
    {
        string mark = Body("MarkJoinPointArmed");
        Require(mark.Contains("_state != CanonicalCutState.Live",
                StringComparison.Ordinal),
            "a join point may be scheduled outside a live canonical generation");
        Require(mark.Contains("ReferenceEquals(snapshot, _snapshot)",
                StringComparison.Ordinal),
            "a join point may name bytes other than the published artifact");
        Require(mark.Contains("tick <= _restoreExecution.Tick",
                StringComparison.Ordinal),
            "a join point may be scheduled at or before the RESTORE that "
            + "opened its generation");
        Require(mark.Contains("tick <= _lastJoinPointTick",
                StringComparison.Ordinal),
            "a second join point may be scheduled at or before the first");
        Require(!mark.Contains("CanonicalCutState.Published",
                StringComparison.Ordinal),
            "MarkJoinPointArmed inherited the RESTORE stage guard");
        Require(!mark.Contains("_plan.Identity.CutTick + 1",
                StringComparison.Ordinal),
            "MarkJoinPointArmed inherited the first-post-CUT-tick guard");
        Require(mark.Contains("CommandKind.ControlJoinPoint",
                StringComparison.Ordinal),
            "a scheduled join point is not stamped with its own command kind");
    }

    /// <summary>
    /// One session, two reloads. Behavioural, through the public fence.
    /// </summary>
    private static void VerifyASessionCanRecycleItsReloadFence()
    {
        // The fence now names every phase it moves through, and ProductionLog
        // reaches PLib, which reaches the game assemblies. Reflecting into it
        // standalone therefore needs the resolver the default run only gets by
        // ordering luck.
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new HostWorldReloadFence(lifecycle);
        var snapshots = new SnapshotGenerationAllocator();

        WorldLoadOperationGeneration first = DriveOneReload(fence, snapshots.Next());
        Require(fence.CompleteAndResetForNextReload().Length == 0,
            "a completed host reload could not be recycled for the next one");
        Require(lifecycle.State.Phase == WorldLoadLifecyclePhase.Idle,
            "recycling a host reload did not return the shared lifecycle to Idle");
        Require(fence.Capability == null,
            "a recycled fence still holds the finished reload's capability, so "
            + "the next reload would be answered with the previous one");

        WorldLoadOperationGeneration second = DriveOneReload(fence, snapshots.Next());
        Require(first != second,
            "two reloads of one session shared a world-load operation generation");
    }

    private static void VerifyProductionPreparationAfterARecycledJoinPoint()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/Integration/Runtime/ProductionHostJoinPointReload.cs"));
        var begin = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == "TryBegin");
        var statements = ((BlockSyntax)begin.DescendantNodes().OfType<LockStatementSyntax>().Single().Statement)
            .Statements.ToList();
        int first = statements.FindIndex(statement => statement.ToString().Contains("CompleteAndResetForNextReload", StringComparison.Ordinal));
        int last = statements.FindIndex(statement => statement is IfStatementSyntax condition
            && condition.Condition.ToString() == "!begun.Succeeded");
        Require(first >= 0 && last > first, "production reload preparation boundary is missing");
        // Execute the production caller's preparation, with the real lifecycle
        // and fence. Stop before native loading, which needs a running game.
        string body = string.Join("\n", statements.Skip(first).Take(last - first + 1));
        string probe = """
            using System;
            using ONI_Together.Multiplayer.Common.Session;
            using ONI_Together.Multiplayer.Host.Joining;
            public static class ReloadPreparationProbe {
                static string Refuse(string detail) => detail;
                public static string Prepare(HostWorldReloadFence _fence, SnapshotGeneration snapshotGeneration) {
            """ + body + "\nreturn string.Empty; } }";
        var files = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(HostWorldReloadFence).Assembly.Location).Distinct();
        var compilation = CSharpCompilation.Create("ReloadPreparation_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(probe) }, files.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream(); var emitted = compilation.Emit(stream);
        Require(emitted.Success, string.Join("; ", emitted.Diagnostics));
        var prepare = (Func<HostWorldReloadFence, SnapshotGeneration, string>)Assembly.Load(stream.ToArray())
            .GetType("ReloadPreparationProbe")!.GetMethod("Prepare")!.CreateDelegate(
                typeof(Func<HostWorldReloadFence, SnapshotGeneration, string>));
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new HostWorldReloadFence(lifecycle);
        var snapshots = new SnapshotGenerationAllocator();
        WorldLoadOperationGeneration previous = DriveOneReload(fence, snapshots.Next());
        for (int reload = 0; reload < 3; reload++)
        {
            Require(prepare(fence, snapshots.Next()).Length == 0, "production preparation refused join point " + reload);
            var active = fence.Capability;
            Require(prepare(fence, snapshots.Next()).Length != 0 && ReferenceEquals(active, fence.Capability),
                "production preparation reset an unfinished operation");
            Require(fence.MarkWorldLoaded().Succeeded && fence.BeginContinuation().Succeeded
                && fence.AdvanceToReloadQuorum().Succeeded && fence.AdvanceToTailReplay().Succeeded, "reload did not complete");
            var completed = fence.CompleteCanonicalReload();
            Require(completed.OperationGeneration != previous, "reload reused a previous operation identity");
            previous = completed.OperationGeneration;
            Require(fence.CompleteAndResetForNextReload().Length == 0, "completion did not recycle the fence");
        }
        var other = lifecycle.TryBegin(WorldLoadLifecycleRole.ClientCanonicalReload, snapshots.Next());
        Require(other.Succeeded, "foreign operation fixture did not begin");
        Require(prepare(fence, snapshots.Next()).Length != 0 && ReferenceEquals(lifecycle.State.Capability, other.Capability),
            "idle host fence took over another owner's world load");
    }

    /// <summary>
    /// Every refusal the recycle owes, and the leniency it must not have.
    /// </summary>
    private static void VerifyTheRecycleRefusesEverythingButACompletedHostReload()
    {
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new HostWorldReloadFence(lifecycle);
        Require(fence.CompleteAndResetForNextReload().Length != 0,
            "a fence holding no capability reported a successful recycle");

        Require(fence.Begin(new SnapshotGenerationAllocator().Next()).Succeeded,
            "the reload fence could not begin");
        string midFlight = fence.CompleteAndResetForNextReload();
        Require(midFlight.Length != 0,
            "a running reload was recycled out from under itself");
        Require(midFlight.Contains("Loading", StringComparison.Ordinal),
            "the refusal does not name the phase it refused in: " + midFlight);

        string source = Uncommented(FenceSource());
        string recycle = Body(source, "CompleteAndResetForNextReload");
        Require(!recycle.Contains("alreadyIdle", StringComparison.Ordinal),
            "the per-reload recycle inherited ResetAfterTeardown's "
            + "already-Idle leniency, which here would hide a fence somebody "
            + "else reset");
        Require(recycle.Contains("_capability = null;", StringComparison.Ordinal)
                && recycle.Contains("_completion = null;", StringComparison.Ordinal),
            "the per-reload recycle keeps the finished reload's capability or "
            + "completion");
    }

    /// <summary>
    /// A stall must name the phase it stalled in.
    /// </summary>
    /// <remarks>
    /// The last two permanent HostLoading stalls were silent because this fence
    /// logged nothing at all. One line per transition is the difference between
    /// a five-minute diagnosis and a rig cycle.
    /// </remarks>
    private static void VerifyTheFenceNamesEveryPhaseItMovesThrough()
    {
        string source = Uncommented(FenceSource());
        foreach (string transition in new[]
                 {
                     "Begin", "MarkWorldLoaded", "BeginContinuation",
                     "AdvanceToReloadQuorum", "AdvanceToTailReplay"
                 })
            Require(source.Contains("Report(\"" + transition + "\"",
                    StringComparison.Ordinal),
                "the host reload fence does not report its " + transition
                + " transition, so a stall there would be silent");

        string report = Body(source, "Report");
        Require(report.Contains("result.State.Phase", StringComparison.Ordinal)
                || report.Contains("Describe(result)", StringComparison.Ordinal),
            "the fence's transition report carries no phase");
        Require(report.Contains("ProductionLog.LogError", StringComparison.Ordinal),
            "a refused fence transition is not reported at error level");
        // ProductionLog.LogError routes to PUtil.LogWarning, so it cannot arm
        // the Klei crash dialog. UnityEngine.Debug.LogError would.
        Require(!source.Contains("Debug.LogError", StringComparison.Ordinal),
            "the reload fence raises a Unity error, which quits the game at "
            + "the next scene load");
    }

    private static WorldLoadOperationGeneration DriveOneReload(
        HostWorldReloadFence fence,
        SnapshotGeneration snapshot)
    {
        Require(fence.Begin(snapshot).Succeeded, "reload begin failed");
        Require(fence.MarkWorldLoaded().Succeeded, "reload spawn mark failed");
        Require(fence.BeginContinuation().Succeeded, "reload continuation failed");
        Require(fence.AdvanceToReloadQuorum().Succeeded, "reload quorum failed");
        Require(fence.AdvanceToTailReplay().Succeeded, "reload tail failed");
        return fence.CompleteCanonicalReload().OperationGeneration;
    }

    private static string CoordinatorSource()
        => Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Host/Joining/CanonicalCutCoordinator.cs")));

    private static string ValidationSource()
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Host/Joining/CanonicalCutCoordinator.Validation.cs"));

    private static string FenceSource()
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Host/Joining/HostWorldReloadFence.cs"));

    private static MethodDeclarationSyntax Declaration(string member)
        => CSharpSyntaxTree.ParseText(CoordinatorSource()).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == member);

    private static string Body(string member)
    {
        string source = CoordinatorSource();
        MemberDeclarationSyntax? declaration = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(node =>
                (node as MethodDeclarationSyntax)?.Identifier.ValueText == member
                || (node as PropertyDeclarationSyntax)?.Identifier.ValueText == member);
        Require(declaration != null,
            "the canonical cut coordinator no longer declares " + member);
        return declaration!.ToFullString();
    }

    private static string Body(string source, string member)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == member)
            .ToFullString();

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
