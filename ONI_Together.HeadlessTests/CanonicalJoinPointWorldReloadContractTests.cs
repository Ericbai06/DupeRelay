using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins what tells a mid-session world reload apart from a session's first
/// world load, and what the host owes on the reload path that it does not owe
/// at genesis.
/// </summary>
/// <remarks>
/// A join point reloads a world in the middle of a live session. Every
/// once-per-session fact the first load arms is therefore reached a second
/// time, and each of them refuses -- loudly, and fatally for the session:
///
/// - NativePreGenerationNativeTickFactsSource.Arm requires the Unarmed state,
///   and the frame it seals calls NativeCanonicalSimulationStatePort's
///   SeedCompletedPlan, which throws whenever a plan already exists. Commit
///   latches Terminal on the way out of that throw.
/// - BootstrapWorldLifecycleEventSink captures a fresh-host random state for a
///   genesis that has already happened and that nobody will claim.
///
/// The discriminator is a purpose on the request, never the lifecycle role.
/// HostCanonicalReload *is* the genesis role: HostWorldReloadFence.Begin passes
/// it, ScheduleRestoreAfterCompletedReload requires it, and
/// ProductionSessionActivationOwner.OnHostWorldSpawned requires it to arm the
/// genesis pump. Diverting completions away from those on the strength of the
/// role would leave nothing armed and the host in HostLoading for good, which
/// is the exact stall this project has already paid for twice.
/// </remarks>
internal static class CanonicalJoinPointWorldReloadContractTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS canonical join point world reload contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL canonical join point world reload contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyTheRequestCarriesAPurposeAndDefaultsToGenesis();
        VerifyAJoinPointCannotLoadAGeneratedWorld();
        VerifyBothArmingSitesReadThePurposeRatherThanTheRole();
        VerifyTheHostRestoresTheSameDeterministicStateAJoinerDoes();
        VerifyEveryReloadStillReportsWhatTheWorldDidNotHandBack();
        VerifyTheMidSessionRegistryOriginKeepsItsFrontier();
        VerifyTheJoinPointIsArmedBeforeTheHostReloads();
        VerifyLivePeersRequireTheAuthenticatedSharedReload();
        VerifyAShortGapStillRequiresTheCommonReload();
        VerifyAMidSessionSpawnNeverReachesTheGenesisPath();
        VerifyTheReloadReleasesTheArmedNativePlanAsOneStep();
        VerifyEveryExitFromTheReloadArmsThePlanAgain();
        VerifyTheRollbackDoesNotReEnterTheGuardTheRestoreFailed();
    }

    /// <summary>
    /// The armed native step plan is released for the reload, beside the
    /// lifecycle entries and in the same operation.
    /// </summary>
    /// <remarks>
    /// NativeCanonicalSimulationStatePort.Restore refuses while a plan is armed
    /// or a lease is executing. On a joiner that guard is always satisfied --
    /// nothing has armed before its first world load. On a host taking a join
    /// point it never is: the host retains one plan object and re-arms it after
    /// every native step, so a plan is armed between every pair of ticks. The
    /// first host that reloaded its own world failed its post-load restore on
    /// exactly that, with "Canonical native state cannot restore over armed
    /// execution" and no other clue.
    ///
    /// The guard itself is right and stays. What was missing is the release,
    /// and the release belongs beside the lifecycle registry's: both are the
    /// same fact -- the world this session is running on is about to be
    /// destroyed, so anything naming a piece of it lets go first. Two separate
    /// releases at two call sites is how one of them ends up missing from a
    /// path the other covers, so TryBegin performs neither directly.
    ///
    /// A lease cannot be live at this point and the abandon must not pretend
    /// otherwise. The join point is armed from the transport pump in
    /// Game.Update's postfix, strictly outside the Game.SimEveryTick bracket
    /// that owns the lease, and the cut stage holds every tick from the arm. If
    /// a lease is somehow live, that is a different and more serious defect
    /// than the one this exists for, and it must throw rather than take a plan
    /// out from under a tick running on it.
    /// </remarks>
    private static void VerifyTheReloadReleasesTheArmedNativePlanAsOneStep()
    {
        string port = Uncommented(Production(
            "Multiplayer/GameBridge/Native/Simulation/"
            + "NativeCanonicalSimulationStatePort.cs"));
        // The guard is deliberate. The repair is to release before restoring,
        // never to widen what a restore will run over.
        Require(Body(port, "Restore").Contains(
                "if (_activeLease != null || _armedPlan != null)",
                StringComparison.Ordinal),
            "the canonical native restore no longer refuses over an armed plan "
            + "or a live lease, so a world load can restore into a tick that is "
            + "still executing");
        string abandon = Body(port, "AbandonArmedPlanForWorldLoad");
        Require(abandon.Contains("if (_activeLease != null)", StringComparison.Ordinal)
                && abandon.Contains("throw new InvalidOperationException",
                    StringComparison.Ordinal),
            "the world-load abandon takes an executing lease's plan out from "
            + "under it instead of refusing, which is a more serious defect "
            + "than the one it exists for");
        Require(abandon.Contains("_armedPlan = null;", StringComparison.Ordinal),
            "the world-load abandon does not release the arm, so the restore "
            + "after the load still refuses");
        // _currentPlan is the last plan that completed, and Capture reads it to
        // build the rollback point the restore is measured against. Clearing it
        // here removes that point at the one moment it is needed.
        Require(!abandon.Contains("_currentPlan = null", StringComparison.Ordinal),
            "the world-load abandon clears the completed plan as well, so the "
            + "post-load restore has no rollback point to capture");
        Require(abandon.Contains("return abandoned;", StringComparison.Ordinal),
            "the world-load abandon discards the plan instead of handing it "
            + "back, so nothing can arm it again and the host skips every tick "
            + "in silence");

        string flow = Uncommented(Production(
            "Multiplayer/Integration/Runtime/ProductionHostJoinPointReload.cs"));
        string release = Body(flow, "ReleaseForReload");
        Require(release.Contains("_origin.ResetBeforeHostJoinPointReload()",
                    StringComparison.Ordinal)
                && release.Contains("AbandonArmedPlanForWorldLoad()",
                    StringComparison.Ordinal),
            "the reload's release does not cover both the lifecycle entries "
            + "and the armed native plan, so the two can drift apart");
        string begin = Body(flow, "TryBegin");
        Require(begin.Contains("ReleaseForReload();", StringComparison.Ordinal),
            "the host's reload no longer releases what the world load makes "
            + "unreachable");
        Require(!begin.Contains("ResetBeforeHostJoinPointReload",
                    StringComparison.Ordinal)
                && !begin.Contains("AbandonArmedPlanForWorldLoad",
                    StringComparison.Ordinal),
            "the host's reload releases one half directly, so the two halves "
            + "are two operations that can drift apart rather than one");
    }

    /// <summary>
    /// Every way out of the reload arms the plan again.
    /// </summary>
    /// <remarks>
    /// A host left with no armed plan does not fail. GenerationRuntime.Begin
    /// returns Skip for an invocation carrying no plan -- deliberately, because
    /// throwing there once escaped Game.Update and killed the transport pump --
    /// so the host would simply stop executing ticks, in silence, which is the
    /// shape this project has already paid for twice.
    ///
    /// So the re-arm hangs off Clear, the one path every outcome takes: the
    /// reload completed, the load was refused, the post-load restore threw, the
    /// join point was abandoned in flight. Arming on the success path alone
    /// would leave every failure path stalled instead of terminal.
    /// </remarks>
    private static void VerifyEveryExitFromTheReloadArmsThePlanAgain()
    {
        string flow = Uncommented(Production(
            "Multiplayer/Integration/Runtime/ProductionHostJoinPointReload.cs"));
        Require(Body(flow, "Clear").Contains("RearmAfterReload();",
                StringComparison.Ordinal),
            "the reload's single exit path does not arm the released plan "
            + "again, so a host that took a join point skips every tick "
            + "afterwards without reporting anything");
        string rearm = Body(flow, "RearmAfterReload");
        Require(rearm.Contains("_nativeSimulation.Arm(plan)", StringComparison.Ordinal),
            "nothing arms the plan the reload released");
        Require(rearm.Contains("ProductionLog.LogError", StringComparison.Ordinal),
            "a re-arm that fails leaves the host skipping every tick and says "
            + "nothing, which is indistinguishable from a hang");
        // The held plan is consumed, not merely read. A mutation run showed
        // this unpinned: keeping it made the next Clear arm the same object a
        // second time, which Arm refuses, so an ordinary later exit reported a
        // re-arm failure that had not happened.
        Require(rearm.Contains("_releasedPlan = null;", StringComparison.Ordinal),
            "the re-arm does not consume the plan it holds, so the next exit "
            + "arms the same plan again and reports a failure that is its own");
        // And every path really does go through Clear. The same mutation run
        // showed that the refused-load path could stop calling it -- clearing
        // its own fields directly instead -- with every assertion above still
        // green, and a host that refused a reload would then skip every tick.
        foreach (string exit in new[] { "Abandon", "AbandonInFlight" })
        {
            Require(Body(flow, exit).Contains("Clear();", StringComparison.Ordinal),
                exit + " no longer leaves through the reload's single exit "
                + "path, so it does not arm the released plan again");
        }
        // Order matters on the success path: the deterministic restore is what
        // refuses over an armed plan, so the re-arm has to follow it.
        string complete = Body(flow, "CompleteAfterWorldSpawned");
        int restoreAt = complete.IndexOf(
            "RestoreDeterministicState", StringComparison.Ordinal);
        int clearAt = complete.IndexOf("Clear();", StringComparison.Ordinal);
        Require(restoreAt > 0 && clearAt > restoreAt,
            "the host arms its plan again before the deterministic restore "
            + "runs, so the restore refuses over the arm it just replaced");
    }

    /// <summary>
    /// A rollback must be able to run where the restore could not.
    /// </summary>
    /// <remarks>
    /// The measured failure carried the same sentence twice -- once for the
    /// restore and once for the rollback -- because the rollback re-entered the
    /// guard the restore had just failed. A rollback that can only run when the
    /// restore would have succeeded reports nothing and hides the real cause
    /// behind a duplicate of the symptom.
    /// </remarks>
    private static void VerifyTheRollbackDoesNotReEnterTheGuardTheRestoreFailed()
    {
        string port = Uncommented(Production(
            "Multiplayer/GameBridge/Loading/"
            + "CanonicalPostNativeDeterministicRestorePort.cs"));
        string rollback = Body(port, "RollBack");
        int releaseAt = rollback.IndexOf(
            "ReleaseArmBeforeRollingBackNativeState();", StringComparison.Ordinal);
        int restoreAt = rollback.IndexOf(
            "RestoreNativeSimulationState(", StringComparison.Ordinal);
        Require(releaseAt > 0 && restoreAt > releaseAt,
            "the rollback restores native state without releasing the arm "
            + "first, so it fails on the same guard the restore did and the "
            + "chain says the same thing twice instead of saying the cause");
        string release = Body(port, "ReleaseArmBeforeRollingBackNativeState");
        Require(release.Contains("AbandonArmedPlanForWorldLoad()",
                StringComparison.Ordinal),
            "the rollback's release does not release anything");
        Require(release.Contains("ProductionLog.LogError", StringComparison.Ordinal),
            "the rollback drops an armed plan without saying so, so a host "
            + "that survived it would skip every tick unexplained");
        Require(!release.Contains("Debug.LogError", StringComparison.Ordinal),
            "the rollback raises a Unity error, which arms the Klei crash "
            + "dialog on a path whose next act is a scene load");
    }

    /// <summary>
    /// Two purposes, and the one every existing call site means.
    /// </summary>
    private static void VerifyTheRequestCarriesAPurposeAndDefaultsToGenesis()
    {
        Require(Enum.GetNames(typeof(NativeWorldLoadPurpose)).Length == 2,
            "the world-load purpose grew a third value nobody decided the "
            + "arming sites' behaviour for");
        Require(Enum.IsDefined(typeof(NativeWorldLoadPurpose), "Genesis")
                && Enum.IsDefined(typeof(NativeWorldLoadPurpose), "JoinPoint"),
            "the world-load purpose does not name both of the two things a "
            + "process loads a world for");

        WorldLoadCapability capability = SnapshotCapability();
        var request = new NativeWorldLoadRequest(
            capability, NativeWorldLoadKind.SnapshotArtifact, Artifact());
        Require(request.Purpose == NativeWorldLoadPurpose.Genesis,
            "a world load that does not state a purpose is not a genesis load, "
            + "so every existing call site silently became a join point");

        var joinPoint = new NativeWorldLoadRequest(
            capability,
            NativeWorldLoadKind.SnapshotArtifact,
            Artifact(),
            NativeWorldLoadPurpose.JoinPoint);
        Require(joinPoint.Purpose == NativeWorldLoadPurpose.JoinPoint,
            "a join-point world load does not carry its purpose");
    }

    /// <summary>
    /// A join point is a round trip of one sealed save, so there is no such
    /// thing as one over a generated world.
    /// </summary>
    /// <remarks>
    /// Refused at construction rather than discovered at an arming site, where
    /// the symptom would be a host that armed nothing and stalled.
    /// </remarks>
    private static void VerifyAJoinPointCannotLoadAGeneratedWorld()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        WorldLoadTransitionResult begun = lifecycle.TryBegin(
            WorldLoadLifecycleRole.HostBootstrap, null);
        Require(begun.Succeeded, "a generated-world capability could not begin");
        RequireThrows(
            () => new NativeWorldLoadRequest(
                begun.Capability,
                NativeWorldLoadKind.GeneratedWorld,
                null,
                NativeWorldLoadPurpose.JoinPoint),
            "a join point may be taken over a generated world, which has no "
            + "sealed bytes for the peers to agree on");
    }

    /// <summary>
    /// Neither arming site may decide this on the lifecycle role.
    /// </summary>
    private static void VerifyBothArmingSitesReadThePurposeRatherThanTheRole()
    {
        string adapter = Uncommented(Production(
            "Multiplayer/GameBridge/Native/NativeWorldLifecycleAdapter.cs"));
        Require(adapter.Contains("NativeWorldLoadPurpose.JoinPoint",
                StringComparison.Ordinal),
            "the world lifecycle adapter arms the genesis tick facts on every "
            + "host reload, so a mid-session one reaches Arm's Unarmed guard "
            + "and then SeedCompletedPlan's already-has-a-plan throw");
        int purposeAt = adapter.IndexOf("NativeWorldLoadPurpose.JoinPoint",
            StringComparison.Ordinal);
        int armAt = adapter.IndexOf("_tickFacts.Arm(", StringComparison.Ordinal);
        Require(armAt > 0 && purposeAt > 0 && purposeAt < armAt,
            "the genesis tick facts are armed before the purpose is read, so "
            + "the check cannot prevent the arming it exists to prevent");

        string sink = Uncommented(Production(
            "Multiplayer/Integration/Runtime/BootstrapWorldLifecycleEventSink.cs"));
        Require(sink.Contains("NativeWorldLoadPurpose.JoinPoint",
                StringComparison.Ordinal),
            "the bootstrap lifecycle sink captures a fresh-host random state "
            + "for a mid-session reload, recording a genesis fact nobody will "
            + "claim");
        string advance = Body(sink, "Advance");
        Require(advance.Contains("NativeWorldLoadPurpose.JoinPoint",
                StringComparison.Ordinal),
            "the purpose is read somewhere other than Advance, which is the "
            + "one gate every completion passes through");
        int bookkeepingAt = advance.IndexOf("_lastOperationGeneration = operation;",
            StringComparison.Ordinal);
        int refusalAt = advance.IndexOf("NativeWorldLoadPurpose.JoinPoint",
            StringComparison.Ordinal);
        Require(bookkeepingAt > 0 && refusalAt > bookkeepingAt,
            "the join-point branch returns before the operation-generation "
            + "bookkeeping, so the next genuine genesis is refused as stale");
    }

    /// <summary>
    /// The host runs the joiner's procedure on the joiner's bytes.
    /// </summary>
    /// <remarks>
    /// Every asymmetry left between the two peers at a join point is a place
    /// for divergence to re-enter, and the deterministic state is the one that
    /// is not optional. native.cursor-index/-framecount/-time.v7 read the live
    /// StateMachineUpdater bucket groups, which
    /// Game.OnDestroy -> DestroyInstances -> StateMachineUpdater.Clear() zeroes
    /// on every scene swap, and native.sim-step.v6 reads Game's own sim-step
    /// scalars. A host that reloads without restoring them resumes on zeros
    /// while the joiner resumes on the sealed values, so the first tick after
    /// the join point diverges by construction -- which is worse than taking no
    /// join point at all.
    ///
    /// So the host uses CanonicalSnapshotRestorePort over
    /// ProductionLifecycleSnapshotRestorePort, the exact pair
    /// ProductionClientSnapshotLoaderFactory builds for a joiner -- not the
    /// narrower ICanonicalPostNativeDeterministicRestorePort, which would leave
    /// the lifecycle registry as the one thing the two peers still did
    /// differently.
    /// </remarks>
    private static void VerifyTheHostRestoresTheSameDeterministicStateAJoinerDoes()
    {
        string flow = Uncommented(Production(
            "Multiplayer/Integration/Runtime/ProductionHostJoinPointReload.cs"));
        Require(flow.Contains("new CanonicalSnapshotRestorePort(",
                StringComparison.Ordinal),
            "the host's join-point reload does not build the port the joiner "
            + "uses, so the two peers do different things to the same bytes");
        Require(flow.Contains("new ProductionLifecycleSnapshotRestorePort(",
                StringComparison.Ordinal),
            "the host's reload skips the lifecycle preload restore, leaving "
            + "the entity registry as an asymmetry between the two peers");
        Require(flow.Contains("RestoreDeterministicState", StringComparison.Ordinal),
            "the host reloads its world and never restores the deterministic "
            + "state, so its cursor and sim-step hashes come back zeroed and "
            + "the first tick after the join point diverges by construction");
        Require(flow.Contains("NativeWorldLoadPurpose.JoinPoint",
                StringComparison.Ordinal),
            "the host's own reload is not marked as a join point, so it arms "
            + "the genesis tick facts a second time");
        Require(!flow.Contains("RestoreWithoutLifecycleAfterNativeLoad",
                StringComparison.Ordinal),
            "the host takes the narrower post-native restore, leaving the "
            + "lifecycle registry as an asymmetry between the two peers");
        // Restoring the host's own registry over itself is the one step of
        // this procedure no joiner performs, so it is the one nobody has
        // evidence about. The count either side of the reload is the cheapest
        // way to find out, and a difference has to speak rather than be
        // absorbed.
        // The comparison itself, not the words around it. Asserting only that
        // the field and the sentence appear left the check killable by
        // replacing its condition with a constant -- the assignment and the log
        // string both survive that, and the assertion stayed green while the
        // check did nothing. A mutation run found exactly this.
        Require(flow.Contains("if (after != _entriesBefore)",
                StringComparison.Ordinal),
            "nothing compares the host's lifecycle entry count either side of "
            + "its reload, so a self-restore that is not idempotent -- the one "
            + "step of this procedure no joiner performs -- would be silent");
        Require(flow.Contains("is not idempotent", StringComparison.Ordinal),
            "the registry difference is not reported as what it is");
        // And the refused reload must put back what it took. The restore port
        // captures its own rollback point inside PrepareBeforeNativeLoad, which
        // runs after the release, so its rollback would restore the emptied
        // registry rather than the running colony's.
        Require(flow.Contains("_lifecycles.RestoreSnapshot(before)",
                StringComparison.Ordinal),
            "a refused host reload leaves the live session's lifecycle registry "
            + "emptied, so the host stops describing its own colony");
        // Every failure path, not one of them. A mutation that swapped a single
        // Abandon for a bare Clear left the other call site behind and a
        // contains-check green, so what is pinned is the absence of the bare
        // form: after the release there is no correct way out of TryBegin that
        // does not put the registry back.
        string begin = Body(flow, "TryBegin");
        Require(!begin.Contains("Clear();", StringComparison.Ordinal),
            "a failure path in the host's reload clears its own state without "
            + "putting back the lifecycle entries it released, so the live "
            + "session carries on with an emptied registry");
        Require(begin.Contains("Abandon(before)", StringComparison.Ordinal),
            "the host's reload has no path that puts the registry back");
        // ProductionLog.LogError routes to PLib's warning channel; a Unity
        // Debug.LogError arms the Klei crash dialog and quits the game at the
        // next scene load, which on this path is the reload itself.
        Require(!flow.Contains("Debug.LogError", StringComparison.Ordinal),
            "the host's reload raises a Unity error on a path whose next act "
            + "is a scene load");
    }

    /// <summary>
    /// The one report that can name a missing entry must run on every reload.
    /// </summary>
    /// <remarks>
    /// NativeLifecyclePatchAdapter.ReportEntitiesTheWorldDidNotHandBack is
    /// called from the world lifecycle adapter's settle coroutine, immediately
    /// before the completion is handed on. It is the only place that can turn
    /// "entity.lifecycle/v1 moved" into the name of the entry that moved, and a
    /// host reload is precisely the case where nobody has evidence yet -- so it
    /// must not sit inside a branch that only genesis takes.
    /// </remarks>
    private static void VerifyEveryReloadStillReportsWhatTheWorldDidNotHandBack()
    {
        string adapter = Uncommented(Production(
            "Multiplayer/GameBridge/Native/NativeWorldLifecycleAdapter.cs"));
        string settle = Body(adapter, "ContinueWhenBucketGraphSettles");
        Require(settle.Contains("ReportEntitiesTheWorldDidNotHandBack()",
                StringComparison.Ordinal),
            "the settle coroutine no longer reports the entities a reloaded "
            + "world failed to hand back, so a lifecycle seal mismatch can only "
            + "say that one happened");
        Require(!settle.Contains("NativeWorldLoadPurpose", StringComparison.Ordinal)
                && !settle.Contains("IsHostGenesisOrigin", StringComparison.Ordinal),
            "the hand-back report was put behind a purpose or role branch, so "
            + "the reload nobody has evidence about is the one it skips");
    }

    /// <summary>
    /// Resetting the id frontier is right at session start and wrong here.
    /// </summary>
    /// <remarks>
    /// ResetBeforeHostWorldLoad drops the frontier to 1 and re-derives it by
    /// adoption, which is correct when the registry is about to be filled by
    /// the only world this session will have. Mid-session the registry already
    /// describes the running colony and the allocator has already handed out
    /// ids the live journal refers to, so the frontier must survive: adoption
    /// from the reloaded world would set it to the highest id the *save*
    /// carries, which is behind any id allocated after the save was cut.
    /// </remarks>
    private static void VerifyTheMidSessionRegistryOriginKeepsItsFrontier()
    {
        string origin = Uncommented(Production(
            "Multiplayer/Integration/Runtime/ProductionHostLifecycleRegistryOrigin.cs"));
        Require(origin.Contains("ResetBeforeHostJoinPointReload",
                StringComparison.Ordinal),
            "there is no mid-session variant of the host registry origin, so a "
            + "join point either resets the entity-id frontier to 1 under a "
            + "live journal or skips the release entirely");
        string midSession = Body(origin, "ResetBeforeHostJoinPointReload");
        Require(!midSession.Contains("EntityIdAllocatorSnapshot.CurrentSchemaVersion, 1",
                StringComparison.Ordinal),
            "the mid-session origin resets the entity-id frontier to 1, so the "
            + "allocator hands out ids the live journal already refers to");
        Require(midSession.Contains("previous.Allocator", StringComparison.Ordinal),
            "the mid-session origin does not carry the frontier it has to keep");
        Require(midSession.Contains("_lifecycles.Reset(", StringComparison.Ordinal),
            "the mid-session origin keeps the entries the reload is about to "
            + "hand back, which the snapshot authority refuses as duplicates");
        // And the session-start variant must not have quietly become the
        // mid-session one, or a second host in one process inherits the first
        // host's frontier in a registry holding none of its entries.
        string genesis = Body(origin, "ResetBeforeHostWorldLoad");
        Require(genesis.Contains("EntityIdAllocatorSnapshot.CurrentSchemaVersion, 1",
                StringComparison.Ordinal),
            "the session-start origin stopped resetting the frontier");
    }

    /// <summary>
    /// The frame is committed before the host reloads, never after.
    /// </summary>
    private static void VerifyTheJoinPointIsArmedBeforeTheHostReloads()
    {
        string root = Uncommented(Production(
            "Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        string take = Body(root, "TryTakeHostJoinPoint");
        int armAt = take.IndexOf("TryScheduleJoinPoint", StringComparison.Ordinal);
        int reloadAt = take.IndexOf("BeginHostJoinPointReload", StringComparison.Ordinal);
        Require(armAt > 0 && reloadAt > armAt,
            "the host reloads before the join-point frame is committed, so the "
            + "artifact the frame names is not the one the host loaded");
        // A reload that refuses after the frame is committed leaves the cut
        // stage holding every tick for a quorum nobody can close. That is the
        // permanent HostLoading shape and must end the session loudly instead.
        Require(take.Contains("TryTerminate()", StringComparison.Ordinal),
            "a reload refused after the join point was armed leaves the host "
            + "holding every tick for a quorum that can never close");
    }

    /// <summary>
    /// Ordinary joins still refuse live peers; the authenticated shared path
    /// admits only the exact cohort at an idle, sealed current boundary.
    /// </summary>
    private static void VerifyLivePeersRequireTheAuthenticatedSharedReload()
    {
        string flow = Uncommented(Production("Multiplayer/Host/HostCanonicalControlFlow.cs"));
        string why = Body(flow, "WhyNoJoinPointLocked");
        Require(why.Contains("HostPeerLeaseStage.Live", StringComparison.Ordinal)
                && why.Contains("if (sharedPeers != null)", StringComparison.Ordinal)
                && why.Contains("IsExactSharedReloadCohort(sharedPeers)", StringComparison.Ordinal),
            "live peers must require the exact authenticated shared reload cohort");
        Require(Body(flow, "TryScheduleJoinPoint").Contains(
                "TryScheduleJoinPointCore(snapshot, snapshotGeneration, null, out refusal)", StringComparison.Ordinal),
            "ordinary admission may not silently authorize shared live-peer reloads");
        string schedule = Body(flow, "TryScheduleJoinPointCore");
        IfStatementSyntax refused = CSharpSyntaxTree.ParseText(schedule).GetRoot().DescendantNodes()
            .OfType<IfStatementSyntax>().Single(statement => statement.Condition.ToString() == "refusal.Length != 0");
        Require(refused.Statement.ToString().Contains("return false;", StringComparison.Ordinal)
                && !refused.Statement.ToString().Contains("Terminal", StringComparison.Ordinal),
            "a pre-commit refusal must leave the current session intact");
        Require(schedule.IndexOf("return false;", StringComparison.Ordinal)
                < schedule.IndexOf("ScheduleJoinPointMarker(", StringComparison.Ordinal)
                && schedule.Contains("catch (HostAuthorityTerminalException exception)", StringComparison.Ordinal)
                && schedule.Contains("TerminalizeOutsideGate(exception);", StringComparison.Ordinal),
            "pre-commit rejection or post-commit terminal handling was lost");
        string shared = Uncommented(Production("Multiplayer/Host/HostAuthorityRoomReload.cs"));
        Require(Body(shared, "TryScheduleSharedJoinPoint").Contains("peers == null || peers.Count == 0", StringComparison.Ordinal)
                && Body(shared, "TryScheduleSharedJoinPoint").Contains(
                    "TryScheduleJoinPointCore(snapshot, snapshotGeneration, peers, out refusal)", StringComparison.Ordinal),
            "shared admission must pass its nonempty exact cohort into the common guarded scheduler");
        string root = Uncommented(Production("Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs"));
        string take = Body(root, "TryTakeHostJoinPoint");
        int sharedAt = take.IndexOf("TryBeginSharedHostReload(coordinator, artifact, room)", StringComparison.Ordinal);
        Require(sharedAt >= 0 && sharedAt < take.IndexOf("coordinator.TryScheduleJoinPoint(", StringComparison.Ordinal),
            "a live room must enter the shared snapshot channel before ordinary join scheduling");
    }

    private static void VerifyAShortGapStillRequiresTheCommonReload()
    {
        var tree = CSharpSyntaxTree.ParseText(Production("Multiplayer/Host/HostCanonicalControlFlow.cs")).GetRoot();
        string guard = tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "WhyNoJoinPointLocked").ToString();
        string exact = Body(Production("Multiplayer/Host/HostAuthorityRoomReload.cs"), "IsExactSharedReloadCohort");
        string limit = string.Join("\n", tree.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(field => field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == "MinimumJoinPointTickSpacing")));
        string fixture = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            public sealed class JoinPointGuardProbe {
                sealed class CanonicalSnapshot {}
                sealed class Progress { public long LastJoinPointTick; public string State="Live"; }
                sealed class Cut { public bool IsLive=true; public Progress Progress=new(); public CanonicalSnapshot Published=new(); }
                sealed class Scheduler {
                    public long EarliestAdmissionTick;
                    public List<int> Pending=new();
                    public IReadOnlyList<int> CapturePendingCommands()=>Pending;
                }
                enum HostPeerLeaseStage { Live, Loading }
                sealed class Peer {
                    public string Value="peer";
                    public override bool Equals(object other)=>other is Peer peer && Value==peer.Value;
                    public override int GetHashCode()=>Value.GetHashCode();
                }
                sealed class HostPeerAuthorityLease {
                    public HostPeerLeaseStage Stage; public Peer Peer=new();
                    public string Binding="binding"; public int LeaseRevision=1;
                }
                sealed class Leases {
                    public List<HostPeerAuthorityLease> Items=new(){new(){Stage=HostPeerLeaseStage.Loading}};
                    public IEnumerable<HostPeerAuthorityLease> Snapshot()=>Items;
                }
                sealed class Receipt { public string StateHash="sealed"; public long LastExecutedSequence=8; }
                static class StateHashCadence { public const string Unsealed="unsealed"; }
                sealed class JournalHead { public long LastCommandSequence=8; }
                sealed class Journal { public JournalHead Head=new(); }
                bool _terminal; Cut _cut=new(); Scheduler _scheduler=new(); Leases _leases=new();
                Receipt _hostAppliedReceipt=new(); Journal _journal=new(); object _activeTick, _activeTickHandle;
            """ + limit + "\n" + guard + "\n" + exact + """
                static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
                void Rejected(CanonicalSnapshot snapshot,IReadOnlyList<HostPeerAuthorityLease> cohort,string why)
                    =>Check(WhyNoJoinPointLocked(snapshot,cohort).Length>0,why);
                public static void Run(){
                    foreach(long gap in new long[]{1,100,391,599,600,6000}){
                        var p=new JoinPointGuardProbe();p._cut.Progress.LastJoinPointTick=415;p._scheduler.EarliestAdmissionTick=415+gap;
                        var snapshot=p._cut.Published;
                        Check(p.WhyNoJoinPointLocked(snapshot,null).Length==0,"new admission snapshot skipped common reload for gap "+gap);
                        p._leases.Items[0].Stage=HostPeerLeaseStage.Live;
                        p.Rejected(snapshot,null,"ordinary admission ignored live peer shared-channel requirement");
                        var cohort=p._leases.Items.ToArray();
                        Check(p.WhyNoJoinPointLocked(snapshot,cohort).Length==0,"exact sealed live cohort was refused");
                        p.Rejected(snapshot,new[]{cohort[0],cohort[0]},"duplicate live cohort accepted");
                        p.Rejected(snapshot,Array.Empty<HostPeerAuthorityLease>(),"missing live participant accepted");
                        p.Rejected(snapshot,new HostPeerAuthorityLease[]{null},"null live participant accepted");
                        var stale=new HostPeerAuthorityLease{Stage=HostPeerLeaseStage.Live,Binding="old"};
                        p.Rejected(snapshot,new[]{stale},"replacement connection inherited stale cohort membership");
                        stale.Binding="binding";stale.LeaseRevision=2;
                        p.Rejected(snapshot,new[]{stale},"stale lease revision accepted");
                        stale.LeaseRevision=1;stale.Stage=HostPeerLeaseStage.Loading;
                        p.Rejected(snapshot,new[]{stale},"loading peer accepted as an existing live member");
                        p._leases.Items.Add(new(){Stage=HostPeerLeaseStage.Live,Peer=new(){Value="second"}});
                        p.Rejected(snapshot,cohort,"new live member was omitted from cohort");
                        var both=p._leases.Items.ToArray();
                        Check(p.WhyNoJoinPointLocked(snapshot,both).Length==0,"exact multi-client cohort refused");
                        p._activeTick=new();p.Rejected(snapshot,both,"active canonical tick accepted");p._activeTick=null;
                        p._activeTickHandle=new();p.Rejected(snapshot,both,"active native handle accepted");p._activeTickHandle=null;
                        p._scheduler.Pending.Add(1);p.Rejected(snapshot,both,"pending unexecuted command accepted");p._scheduler.Pending.Clear();
                        p._journal.Head.LastCommandSequence=9;p.Rejected(snapshot,both,"journal beyond applied boundary accepted");p._journal.Head.LastCommandSequence=8;
                        p._hostAppliedReceipt.StateHash=StateHashCadence.Unsealed;p.Rejected(snapshot,both,"unsealed host boundary accepted");
                        p._hostAppliedReceipt=null;p.Rejected(snapshot,both,"missing host receipt accepted");p._hostAppliedReceipt=new();
                        p._terminal=true;p.Rejected(snapshot,both,"terminal authority accepted shared reload");p.Rejected(snapshot,null,"terminal authority accepted ordinary reload");
                        p._terminal=false;p._cut.IsLive=false;p.Rejected(snapshot,both,"in-flight cut replaced by shared reload");p.Rejected(snapshot,null,"in-flight cut replaced by ordinary reload");
                        p._cut.IsLive=true;p.Rejected(new CanonicalSnapshot(),both,"unpublished snapshot accepted by shared reload");
                        p.Rejected(new CanonicalSnapshot(),null,"unpublished snapshot accepted by ordinary reload");
                    }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(file => MetadataReference.CreateFromFile(file));
        var compilation = CSharpCompilation.Create("JoinPointGuard_"+Guid.NewGuid(),
            new[] {CSharpSyntaxTree.ParseText(fixture)}, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream=new MemoryStream();var result=compilation.Emit(stream);
        Require(result.Success,string.Join("; ",result.Diagnostics));
        System.Reflection.Assembly.Load(stream.ToArray()).GetType("JoinPointGuardProbe")!.GetMethod("Run")!.Invoke(null,null);
    }

    /// <summary>
    /// A mid-session spawn must not reach anything genesis owns.
    /// </summary>
    /// <remarks>
    /// A completion that reached TryActivateFreshHost mid-session would mint a
    /// new canonical generation and a new GenerationRuntime, silently
    /// restarting the session as generation N+1 with a new journal and new
    /// leases. So the purpose is read before the genesis branch, not inside it.
    /// </remarks>
    private static void VerifyAMidSessionSpawnNeverReachesTheGenesisPath()
    {
        string owner = Uncommented(Production(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs"));
        string spawned = Body(owner, "OnHostWorldSpawned");
        int purposeAt = spawned.IndexOf("NativeWorldLoadPurpose.JoinPoint",
            StringComparison.Ordinal);
        int genesisAt = spawned.IndexOf("SessionState.HostLoading",
            StringComparison.Ordinal);
        Require(purposeAt > 0 && genesisAt > purposeAt,
            "a mid-session join-point spawn is not diverted before the genesis "
            + "branch, so it can mint a second canonical generation and restart "
            + "the session underneath itself");
        // Before the lock, not merely before the genesis branch. Inside it, the
        // owner's gate is held across the whole reload completion -- which ends
        // by closing the quorum on the root, and the root takes its session
        // gate before this owner's. That is the lock order TryTerminate
        // forbids, and a mutation run showed the ordering assertion above does
        // not see it.
        int lockAt = spawned.IndexOf("lock (_gate)", StringComparison.Ordinal);
        Require(lockAt > 0 && purposeAt < lockAt,
            "the join-point spawn is diverted from inside the owner's gate, so "
            + "the gate is held across a completion that ends by taking the "
            + "root's session gate -- the inverted lock order");
        string reloaded = Body(owner, "OnHostWorldReloadedAtJoinPoint");
        Require(!reloaded.Contains("PrepareFreshHostActivation", StringComparison.Ordinal)
                && !reloaded.Contains("PrepareFreshHostLayout", StringComparison.Ordinal)
                && !reloaded.Contains("ReserveCanonicalGeneration", StringComparison.Ordinal),
            "the mid-session reload path does genesis work, so a join point "
            + "restarts the session as a new canonical generation");
        Require(reloaded.Contains("_hostCanonicalGeneration.HasValue",
                StringComparison.Ordinal)
                && reloaded.Contains("SessionState.HostLive", StringComparison.Ordinal),
            "the mid-session reload path does not assert on the way in that it "
            + "is inside the live session it belongs to");
        Require(reloaded.Contains("CloseHostJoinPointReloadQuorum",
                StringComparison.Ordinal),
            "a completed host reload never closes the quorum, so the cut stage "
            + "holds every tick for good");
        Require(reloaded.Contains("SetState(", StringComparison.Ordinal),
            "a host reload that fails to complete leaves the session running "
            + "against a world it no longer describes");
    }

    private static WorldLoadCapability SnapshotCapability()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        WorldLoadTransitionResult begun = lifecycle.TryBegin(
            WorldLoadLifecycleRole.HostCanonicalReload,
            new SnapshotGeneration(1));
        Require(begun.Succeeded, "a snapshot capability could not begin");
        return begun.Capability;
    }

    private static SnapshotArtifactIdentity Artifact()
        => new(
            "artifact",
            new CanonicalEpochGeneration(1),
            StableDigest.Sha256(new byte[] { 1, 2, 3 }));

    private static string Production(string relative)
        => File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(), "ONI_Together", relative));

    /// <summary>
    /// The declaration of <paramref name="member"/>, longest first.
    /// </summary>
    /// <remarks>
    /// Longest rather than only, because a type may declare a name twice: the
    /// session activation owner has both an explicit
    /// IHostWorldLoadCompletionObserver.OnHostWorldSpawned, which is a one-line
    /// forward, and the private method it forwards to. Taking the only one
    /// throws; taking the first one pins the forward and asserts nothing.
    /// </remarks>
    private static string Body(string source, string member)
    {
        List<MethodDeclarationSyntax> declarations =
            CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
                .DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.ValueText == member)
                .ToList();
        Require(declarations.Count != 0,
            "no declaration of " + member + " remains");
        declarations.Sort((left, right) =>
            right.ToFullString().Length.CompareTo(left.ToFullString().Length));
        return declarations[0].ToFullString();
    }

    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void RequireThrows(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
