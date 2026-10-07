using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.HeadlessTests;

internal static partial class SharedClientReloadTests
{
    internal static void Verify()
    {
        BoundaryWaitsAndRejectsDivergence();
        CompletedReloadWaitsForExactReleaseAndPreservesVirtualState();
        ReadbackMismatchCannotAcknowledgeOrRelease();
        IncompatibleSnapshotsCannotStartLoading();
        HigherRoundRetriesExactSnapshotAfterSuccessOrFailure();
        HigherRoundRetriesAfterOnlyThisPeerAcceptedRelease();
        NewlyAdmittedPeerCanRetryItsExactInitialSnapshot();
        CompletedFenceRecyclesOnlyItsOwnOperation();
        SharedReloadNeverUsesColdAdmissionOrRebasesJournal();
    }

    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS shared client current-cut reload"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL shared client current-cut reload: " + error); return 1; }
    }

    private static void BoundaryWaitsAndRejectsDivergence()
    {
        var fixture = new Fixture();
        object boundary = fixture.Boundary();
        var behind = new AppliedSimulationReceipt(fixture.Receipt.Peer, fixture.Generation,
            29, 4, fixture.Hash, fixture.Required);
        Require(!Match(boundary, behind, 1, out string waiting) && waiting.Length == 0,
            "a client behind T must drain normally, without claiming Ready or failing");
        Require(Match(boundary, fixture.Receipt, 0, out _), "the exact completed boundary was rejected");
        Require(!Match(boundary, fixture.Receipt, 1, out string future) && future.Length != 0,
            "an executing/future native tick must prevent parking");
        var wrongHash = new AppliedSimulationReceipt(fixture.Receipt.Peer, fixture.Generation,
            30, 4, StableDigest.Sha256(new byte[] { 99 }), fixture.Required);
        Require(!Match(boundary, wrongHash, 0, out string mismatch) && mismatch.Length != 0,
            "a state mismatch must not become Prepared");
        var ahead = new AppliedSimulationReceipt(fixture.Receipt.Peer, fixture.Generation,
            31, 4, fixture.Hash, fixture.Required);
        Require(!Match(boundary, ahead, 0, out _), "an advanced receipt cannot be rolled back in place");
        Throws<ArgumentException>(() => NewBoundary("op", 1, fixture.Generation,
            30, 4, StateHashCadence.Unsealed, fixture.Required));
    }

    private static void CompletedReloadWaitsForExactReleaseAndPreservesVirtualState()
    {
        var fixture = new Fixture();
        ClientEpochBinding originalBinding = fixture.Runtime.Epoch.Binding;
        AppliedSimulationReceipt originalReceipt = fixture.Runtime.CommandPlane.Simulator.AppliedReceipt;
        JournalPrefixCommitment originalReceived = fixture.Runtime.CommandPlane.ReceivedCommitment;
        object originalCheckpointOwner = fixture.Runtime.CheckpointCoordinator;
        Require(fixture.Prepare(out string failure), "prepare failed: " + failure);
        Require(fixture.Runtime.Epoch.State == ClientEpochState.ReloadingAtJoinPoint,
            "prepare must park the live epoch");
        Require(fixture.Begin() == string.Empty && fixture.Loads.Count == 1,
            "shared snapshot must begin one physical load");
        Require(!fixture.Release("op", 1) && fixture.Resume.Count == 0,
            "Release before validated native completion must not resume");
        fixture.FinishLoad();
        Require(fixture.Callbacks.Count == 1 && fixture.Callbacks[0] == string.Empty,
            "a complete canonical restore must acknowledge only after readback validation");
        Require(fixture.Resume.Count == 0
                && fixture.Runtime.Epoch.State == ClientEpochState.ReloadingAtJoinPoint,
            "successful local loading must still wait for the host's quorum Release");
        Require(fixture.Runtime.LoadedSnapshotGeneration == new SnapshotGeneration(2),
            "the T+1 join-point marker must recognize the newly loaded snapshot");
        Require(ReferenceEquals(fixture.Runtime.Epoch.Binding, originalBinding)
                && ReferenceEquals(fixture.Runtime.CommandPlane.Simulator.AppliedReceipt, originalReceipt)
                && ReferenceEquals(fixture.Runtime.CommandPlane.ReceivedCommitment, originalReceived)
                && ReferenceEquals(fixture.Runtime.CheckpointCoordinator, originalCheckpointOwner),
            "physical reload must not replace the original epoch, journal cursor, receipt or checkpoint owner");
        Require(fixture.Begin() == string.Empty && fixture.Loads.Count == 1
                && fixture.Callbacks.Count == 2,
            "an exact retransmitted snapshot must repeat its acknowledgement without reloading");
        Require(!fixture.Release("op", 2) && !fixture.Release("other", 1),
            "stale or foreign Release must not open gameplay");
        Require(fixture.Release("op", 1) && fixture.Runtime.Epoch.State == ClientEpochState.Gameplay
                && fixture.Resume.Count == 1,
            "the exact host Release must resume once");
        Require(fixture.Release("op", 1) && fixture.Resume.Count == 1,
            "Release retransmission must be idempotent");
    }

    private static void ReadbackMismatchCannotAcknowledgeOrRelease()
    {
        var fixture = new Fixture();
        Require(fixture.Prepare(out _), "prepare fixture");
        Require(fixture.Begin() == string.Empty, "begin fixture");
        fixture.Native.TamperRestore = true;
        fixture.FinishLoad();
        Require(fixture.Callbacks.Count == 1 && fixture.Callbacks[0].Contains("readback"),
            "a native state digest mismatch must surface through the completion failure");
        Require(!fixture.Release("op", 1) && fixture.Resume.Count == 0
                && fixture.Runtime.LoadedSnapshotGeneration == new SnapshotGeneration(1)
                && fixture.Runtime.Epoch.State == ClientEpochState.ReloadingAtJoinPoint,
            "failed validation must leave the client isolated with its old accepted snapshot generation");
    }

    private static void IncompatibleSnapshotsCannotStartLoading()
    {
        var fixture = new Fixture();
        Require(fixture.Prepare(out _), "prepare fixture");
        Require(fixture.Begin(snapshotGeneration: 1).Contains("stale") && fixture.Loads.Count == 0,
            "the original snapshot generation cannot be reused for a new shared operation");
        CanonicalSnapshot wrongBuild = Snapshot("wrong-build", fixture.Required, 30,
            fixture.State.Capture(), build: "other-build");
        Require(fixture.Begin(wrongBuild).Contains("incompatible") && fixture.Loads.Count == 0,
            "another game build must be rejected before native loading");
        CanonicalSnapshot wrongTick = Snapshot("wrong-tick", fixture.Required, 31, fixture.State.Capture());
        Require(fixture.Begin(wrongTick).Contains("prepared") && fixture.Loads.Count == 0,
            "same-generation snapshots still have to match the exact prepared tick");
        Require(fixture.Begin() == string.Empty, "a valid replacement must remain usable after pre-load refusals");
        var different = Snapshot("different", fixture.Required, 30, fixture.State.Capture());
        Require(fixture.Begin(different).Contains("cannot replace") && fixture.Loads.Count == 1,
            "an active operation cannot change its accepted snapshot");
    }

    private static void CompletedFenceRecyclesOnlyItsOwnOperation()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var fence = new ClientWorldLoadFence(lifecycle);
        Require(((string)Call(fence, "CompleteAndResetForSharedReload")!).Length != 0,
            "a fence that owns no completed load must not reset the lifecycle");
        var first = fence.BeginSnapshot(new SnapshotGeneration(1), new CompleteFence(fence));
        NativeWorldLoadCompletion old = Completion(LoadRequest(first.Capability));
        Require(((string)Call(fence, "CompleteAndResetForSharedReload")!).Length != 0,
            "a live native load must not be silently recycled");
        fence.OnWorldSpawned(old);
        Require((string)Call(fence, "CompleteAndResetForSharedReload")! == string.Empty,
            "the completed cold-load owner must release its exact capability");
        var next = fence.BeginSnapshot(new SnapshotGeneration(2), new CompleteFence(fence));
        Throws<InvalidOperationException>(() => fence.OnWorldSpawned(old));
        fence.OnWorldSpawned(Completion(LoadRequest(next.Capability)));
        Require(lifecycle.State.Phase == WorldLoadLifecyclePhase.Completed,
            "the new continuation must complete independently of the stale callback");
    }

    private static void HigherRoundRetriesExactSnapshotAfterSuccessOrFailure()
    {
        foreach (bool failedFirstRestore in new[] { false, true })
        {
            var fixture = new Fixture();
            AppliedSimulationReceipt receipt = fixture.Runtime.CommandPlane.Simulator.AppliedReceipt;
            JournalPrefixCommitment received = fixture.Runtime.CommandPlane.ReceivedCommitment;
            Require(fixture.Prepare(out _) && fixture.Begin() == string.Empty, "first round did not begin");
            NativeWorldLoadCompletion firstCompletion = Completion(fixture.Loads.Request!);
            Require(fixture.Loads.Request!.Purpose == NativeWorldLoadPurpose.JoinPoint,
                "live-client reloads must preserve the current native origin, not arm fresh genesis");
            Require(!fixture.Prepare(out string waiting, "retry", 2) && waiting.Length == 0,
                "a later round cannot cancel a native world still deserializing");
            fixture.Native.TamperRestore = failedFirstRestore;
            fixture.FinishLoad();
            Require(fixture.Prepare(out string failure, "retry", 2),
                "the same parked frontier must support a later round after validation success or failure: " + failure);
            Require(!fixture.Prepare(out _, "op", 1), "the superseded operation cannot reclaim the parked client");
            CanonicalSnapshot altered = Snapshot(fixture.Current.Manifest.SnapshotId,
                fixture.Required, 30, fixture.Current.DeterministicState, nativeByte: 8);
            Require(fixture.Begin(altered, operation: "retry", round: 2).Contains("exact previously accepted")
                    && fixture.Loads.Count == 1,
                "a same-tick retry must not substitute different snapshot contents or identity");
            fixture.Native.TamperRestore = false;
            Require(fixture.Begin(operation: "retry", round: 2) == string.Empty && fixture.Loads.Count == 2,
                "the identical accepted snapshot generation must load again under the new round");
            Require(fixture.Loads.Request!.Capability.OperationGeneration
                    != firstCompletion.Capability.OperationGeneration,
                "a retry must issue a new world-load capability even for identical snapshot bytes");
            Throws<InvalidOperationException>(() => fixture.Fence.OnWorldSpawned(firstCompletion));
            fixture.FinishLoad();
            Require(fixture.Callbacks.Last() == string.Empty && fixture.Resume.Count == 0,
                "a successful retry still waits for the new host Release");
            Require(!fixture.Release("op", 1) && fixture.Release("retry", 2)
                    && fixture.Resume.Count == 1,
                "only the new exact operation may release the retried world");
            Require(ReferenceEquals(receipt, fixture.Runtime.CommandPlane.Simulator.AppliedReceipt)
                    && ReferenceEquals(received, fixture.Runtime.CommandPlane.ReceivedCommitment),
                "retry must not replace or rewind receipt and journal cursor");
        }
    }

    private static void HigherRoundRetriesAfterOnlyThisPeerAcceptedRelease()
    {
        var fixture = new Fixture();
        AppliedSimulationReceipt receipt = fixture.Runtime.CommandPlane.Simulator.AppliedReceipt;
        JournalPrefixCommitment received = fixture.Runtime.CommandPlane.ReceivedCommitment;
        Require(fixture.Prepare(out _) && fixture.Begin() == string.Empty, "first round did not begin");
        fixture.FinishLoad();
        Require(fixture.Release("op", 1) && fixture.Runtime.Epoch.State == ClientEpochState.Gameplay
                && fixture.Resume.Count == 1, "the first Release was not accepted locally");

        // Another peer never acknowledged Release, so the host has emitted no
        // new tick and retries the identical current-cut snapshot at round 2.
        Require(fixture.Prepare(out string failure, "partial-release-retry", 2),
            "a locally released peer must rejoin a later round while still exactly at T: " + failure);
        Require(!fixture.Release("op", 1) && fixture.Resume.Count == 1,
            "an old Release must not acknowledge or open the newly parked retry round");
        CanonicalSnapshot substituted = Snapshot(fixture.Current.Manifest.SnapshotId,
            fixture.Required, 30, fixture.Current.DeterministicState, nativeByte: 8);
        Require(fixture.Begin(substituted, operation: "partial-release-retry", round: 2)
                .Contains("exact previously accepted") && fixture.Loads.Count == 1,
            "retaining a released snapshot must not authorize changed bytes under the same identity");
        Require(fixture.Begin(operation: "partial-release-retry", round: 2) == string.Empty
                && fixture.Loads.Count == 2,
            "partial Release retry must permit the exact last released snapshot generation");
        fixture.FinishLoad();
        Require(fixture.Callbacks.Last() == string.Empty && fixture.Resume.Count == 1
                && fixture.Runtime.Epoch.State == ClientEpochState.ReloadingAtJoinPoint,
            "the repeated round must still wait for its own exact Release");
        Require(fixture.Release("partial-release-retry", 2) && fixture.Resume.Count == 2,
            "the retry's Release did not resume the peer");
        Require(ReferenceEquals(receipt, fixture.Runtime.CommandPlane.Simulator.AppliedReceipt)
                && ReferenceEquals(received, fixture.Runtime.CommandPlane.ReceivedCommitment)
                && fixture.Runtime.LoadedSnapshotGeneration == new SnapshotGeneration(2),
            "partial Release retry must preserve receipt, received cursor and snapshot identity at T");
    }

    private static void NewlyAdmittedPeerCanRetryItsExactInitialSnapshot()
    {
        var fixture = new Fixture(admissionAtCurrentCut: true);
        ClientEpochBinding binding = fixture.Runtime.Epoch.Binding;
        AppliedSimulationReceipt receipt = fixture.Runtime.CommandPlane.Simulator.AppliedReceipt;
        JournalPrefixCommitment received = fixture.Runtime.CommandPlane.ReceivedCommitment;
        Require(binding.SnapshotId == fixture.Current.Manifest.SnapshotId
                && fixture.Runtime.LoadedSnapshotGeneration == new SnapshotGeneration(1),
            "the fixture must be a newcomer admitted directly on the held current-cut snapshot");
        Require(fixture.Prepare(out string failure, "cohort-retry", 2),
            "the newly admitted live peer must be able to prepare the next shared round: " + failure);
        CanonicalSnapshot altered = Snapshot(fixture.Current.Manifest.SnapshotId,
            fixture.Required, 30, fixture.Current.DeterministicState, nativeByte: 8);
        Require(fixture.Begin(altered, snapshotGeneration: 1, operation: "cohort-retry", round: 2)
                .Contains("stale") && fixture.Loads.Count == 0,
            "the initial-admission exception must reject changed bytes even under the same snapshot ID");
        Require(fixture.Begin(snapshotGeneration: 1, operation: "cohort-retry", round: 2) == string.Empty,
            "the exact initial admission snapshot must be reusable without shared-release history");
        fixture.FinishLoad();
        Require(fixture.Callbacks.Last() == string.Empty && fixture.Resume.Count == 0,
            "an admitted peer's retry must still validate and wait for host Release");
        Require(fixture.Release("cohort-retry", 2) && fixture.Resume.Count == 1,
            "the admitted peer could not finish the new shared round");
        Require(ReferenceEquals(binding, fixture.Runtime.Epoch.Binding)
                && ReferenceEquals(receipt, fixture.Runtime.CommandPlane.Simulator.AppliedReceipt)
                && ReferenceEquals(received, fixture.Runtime.CommandPlane.ReceivedCommitment),
            "reusing the initial artifact must preserve its epoch and virtual frontier");

        Require(fixture.Prepare(out _, "newer-cut", 3), "next round fixture did not park");
        // At this point a same-frontier retry is intentionally locked to S.
        // Independently pin the monotonic floor when a newer snapshot has
        // already been accepted: initial admission must never lower it.
        Set(fixture.Runtime, "_lastReloadedSnapshotGeneration", new SnapshotGeneration(2));
        Require(fixture.Begin(snapshotGeneration: 1, operation: "newer-cut", round: 3)
                .Contains("stale") && fixture.Loads.Count == 1,
            "initial-admission reuse must never bypass a newer loaded snapshot generation");
    }

    private static void SharedReloadNeverUsesColdAdmissionOrRebasesJournal()
    {
        string source = File.ReadAllText(Path.Combine(ModAssemblyFixture.RepositoryRoot(),
            "ONI_Together/Multiplayer/Client/ClientSessionRuntime.SharedReload.cs"));
        var methods = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().ToDictionary(method => method.Identifier.ValueText);
        string complete = methods["CompleteSharedReload"].ToString();
        Require(complete.Contains(".Observe()") && complete.Contains(".Matches(_sharedReloadSnapshot.Manifest)"),
            "reload acknowledgement requires full deterministic readback");
        Require(!complete.Contains("ResumeAfterWorldLoad") && !complete.Contains("ClientEpochState.Gameplay"),
            "world completion cannot release gameplay locally");
        Require(!source.Contains("CheckpointCoordinator.Restore(")
                && !source.Contains("Epoch.CompleteAfterNativeSpawn(")
                && !source.Contains("_loader.BeginNativeLoad(")
                && !source.Contains("NativePlans.Clear("),
            "the physical roundtrip must retain the live epoch/journal/native-plan owner");
    }

    private static bool Match(object boundary, AppliedSimulationReceipt receipt, int pending, out string failure)
    {
        object?[] args = { receipt, pending, null };
        bool result = (bool)Call(boundary, "TryMatch", args)!;
        failure = (string)args[2]!;
        return result;
    }

    private static object NewBoundary(string operation, long round, CanonicalEpochGeneration generation,
        long tick, long sequence, ImmutableDigest hash, JournalPrefixCommitment required)
    {
        Type type = typeof(ClientSessionRuntime).Assembly.GetType(
            "ONI_Together.Multiplayer.Client.ClientSharedReloadBoundary")!;
        try
        {
            return Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { operation, round, generation, tick, sequence, hash, required }, null)!;
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }

    private static object? Call(object target, string method, params object?[] arguments)
    {
        try { return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(target, arguments); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }

    private static void Throws<T>(System.Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
