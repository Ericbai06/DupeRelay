using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class HostCheckpointRecoveryTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS host checkpoint recovery");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL host checkpoint recovery: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        RandomFactReplacementRequiresExactUnclaimedCompletion();
        FullRestoreRequiresExactCompletionAndPropagatesValidationFailure();
        HostActivationRequiresSuccessfulFullRestore();
        PeriodicCaptureDoesNotInvalidateAdmission();
        PeriodicHostCheckpointBoundaryTests.Verify();
        PoisonedLifecycleRecoveryReleasesOnlyItsInterruptedRestore();
    }

    private static void PoisonedLifecycleRecoveryReleasesOnlyItsInterruptedRestore()
    {
        var allocator = new EntityIdAllocator();
        var lifecycles = new LifecycleRegistry(allocator, new LifecycleEvents());
        var identity = new EntityLifecycleIdentity(1, 1,
            new EntityAllocationDescriptor(EntityFamily.Building, 123, 0));
        lifecycles.Admit(identity);
        LifecycleRegistrySnapshot trusted = lifecycles.CaptureSnapshot();
        var payload = new ImmutablePayload(new byte[] { 1 });
        var state = new CanonicalDeterministicSnapshotState(payload, payload,
            EncodeEntity("EncodeAllocator", trusted.Allocator),
            EncodeEntity("EncodeLifecycle", trusted),
            new NativeSimulationState(5, payload), payload, payload);
        var port = new CanonicalSnapshotRestorePort(new Loads(),
            new ProductionLifecycleSnapshotRestorePort(lifecycles, new PostNative(), new Identities()));
        port.LoadNative(Snapshot(state), new SnapshotGeneration(1), Request().Capability);
        Require(lifecycles.IsSnapshotAuthoritative, "fixture must own an interrupted snapshot restore");
        MethodInfo poison = typeof(LifecycleRegistry).GetMethod("PoisonAfterNativeSideEffect",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Invoke(poison, lifecycles, identity);
        Throws<InvalidOperationException>(() => lifecycles.CaptureSnapshot());
        Throws<InvalidOperationException>(() => allocator.Capture());
        Throws<InvalidOperationException>(() => lifecycles.RestoreSnapshot(trusted));
        MethodInfo reset = typeof(LifecycleRegistry).GetMethod("ResetForCanonicalRecovery",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Throws<InvalidOperationException>(() => Invoke(reset, lifecycles, trusted.Allocator));
        Require(lifecycles.IsSnapshotAuthoritative,
            "recovery reset must not steal an unrelated active snapshot authority");
        MethodInfo abandon = typeof(CanonicalSnapshotRestorePort).GetMethod("AbandonPendingForRecovery",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Invoke(abandon, port);
        Require(!lifecycles.IsSnapshotAuthoritative, "exact interrupted loader did not release authority");
        Invoke(reset, lifecycles, trusted.Allocator);
        Require(lifecycles.CaptureSnapshot().Entries.Count == 0 && allocator.Capture().NextNetId == 2,
            "recovery must clear poisoned entries without reading them and restore the trusted frontier");
        port.LoadNative(Snapshot(state), new SnapshotGeneration(1), Request().Capability);
        Require(lifecycles.IsSnapshotAuthoritative
                && lifecycles.CaptureSnapshot().Entries.Count == 1,
            "a second load must acquire fresh authority and restore the trusted lifecycle");
        Invoke(abandon, port);
    }

    private static ImmutablePayload EncodeEntity(string method, object value)
        => (ImmutablePayload)typeof(LifecycleRegistry).Assembly.GetType(
            "ONI_Together.Multiplayer.GameBridge.Entity.EntitySnapshotCodec")!
            .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { value })!;

    private static void PeriodicCaptureDoesNotInvalidateAdmission()
    {
        var lifecycle = new SealedArtifactLifecycle();
        SealedCanonicalArtifact admission = lifecycle.CreateTransferHandoff()
            .PublishTransferred(Snapshot(), new SnapshotGeneration(1));
        CanonicalSnapshot? latest = null;
        for (int generation = 2; generation <= 5; generation++)
        {
            latest = Snapshot();
            lifecycle.RetainRecoveryCheckpoint(latest, lifecycle.NextSnapshotGeneration);
            Require(lifecycle.IsCurrent(admission),
                "periodic checkpoints invalidated an active snapshot admission/transfer");
        }
        Require(lifecycle.ReadTrustedCheckpoints().Count == 3
                && lifecycle.TryReadLatestTrustedCheckpoint(out var retained)
                && ReferenceEquals(retained.Snapshot, latest)
                && lifecycle.NextSnapshotGeneration.Value == 6,
            "periodic retention must remain bounded and allocate distinct snapshot identities");
        Throws<InvalidOperationException>(() => lifecycle.RetainRecoveryCheckpoint(
            Snapshot(), new SnapshotGeneration(5)));
        Require(lifecycle.IsCurrent(admission), "rejected capture changed the published artifact");
    }

    private static void RandomFactReplacementRequiresExactUnclaimedCompletion()
    {
        var sink = new BootstrapWorldLifecycleEventSink();
        sink.Bind(new RandomSource());
        NativeWorldLoadCompletion completion = Completion(Request());
        sink.OnWorldSpawned(completion);
        var restored = new ImmutablePayload(new byte[] { 9, 8, 7 });
        MethodInfo replace = typeof(BootstrapWorldLifecycleEventSink).GetMethod(
            "ReplaceUnclaimedRandomForRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Throws<InvalidOperationException>(() => Invoke(replace, sink,
            Completion(completion.Request), restored));
        Invoke(replace, sink, completion, restored);
        Require(sink.TryClaimExact(completion, out var claim), "restored fact was not claimable");
        using (claim)
        {
            object fact = claim.GetType().GetProperty("Fact",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(claim)!;
            var observed = (ImmutablePayload)fact.GetType().GetProperty("RandomState")!.GetValue(fact)!;
            Require(observed.ToArray().SequenceEqual(restored.ToArray()),
                "new genesis did not retain checkpoint random streams");
            Throws<InvalidOperationException>(() => Invoke(replace, sink, completion, restored));
            claim.Commit();
        }
        Throws<InvalidOperationException>(() => Invoke(replace, sink, completion, restored));
    }

    private static void FullRestoreRequiresExactCompletionAndPropagatesValidationFailure()
    {
        CanonicalSnapshot snapshot = Snapshot();
        var loads = new Loads();
        var restore = new Restore { FailValidation = true };
        var port = new CanonicalSnapshotRestorePort(loads, restore);
        NativeWorldLoadRequest request = Request();
        port.LoadNative(snapshot, new SnapshotGeneration(1), request.Capability);
        Require(ReferenceEquals(restore.Prepared, snapshot.DeterministicState),
            "full checkpoint must prepare identities before native loading");
        Throws<InvalidOperationException>(() => port.RestoreDeterministicState(snapshot,
            Completion(Request())));
        Require(restore.Attempts == 0, "a foreign completion entered restoration");
        Throws<InvalidOperationException>(() => port.RestoreDeterministicState(snapshot,
            Completion(loads.Request!)));
        Require(restore.Attempts == 1 && restore.Released == 1,
            "validation failure must propagate and release the exact restore authority");
    }

    private static void HostActivationRequiresSuccessfulFullRestore()
    {
        string owner = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs"));
        MethodDeclarationSyntax spawned = CSharpSyntaxTree.ParseText(owner).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => method.Identifier.ValueText == "OnHostWorldSpawned")
            .OrderByDescending(method => method.ToString().Length).First();
        string body = spawned.Body!.ToString();
        Require(body.IndexOf("RestoreHostCheckpointAfterSpawn(completion)", StringComparison.Ordinal)
                < body.IndexOf("PrepareFreshHostActivation(", StringComparison.Ordinal),
            "host activation must follow checkpoint validation");
        string recovery = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.HostRecovery.cs"));
        MethodDeclarationSyntax restored = CSharpSyntaxTree.ParseText(recovery).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "RestoreHostCheckpointAfterSpawn");
        Require(!restored.DescendantNodes().OfType<CatchClauseSyntax>().Any(),
            "a failed semantic restore must prevent host activation and resume");
        string restoreBody = restored.ToString();
        Require(restoreBody.IndexOf("RestoreDeterministicState", StringComparison.Ordinal)
                < restoreBody.IndexOf("ReplaceFreshHostRandomForRecovery", StringComparison.Ordinal),
            "new random fact cannot be published before full canonical restore validates");
        Require(restoreBody.Contains("_hostRecoveryDeterministic.Observe()", StringComparison.Ordinal)
                && restoreBody.Contains("restored.Matches(checkpoint.Manifest)", StringComparison.Ordinal)
                && restoreBody.Contains("restored.DescribeMismatch(checkpoint.Manifest)", StringComparison.Ordinal),
            "host restore must read back all canonical sections against the checkpoint manifest");
        Require(restoreBody.IndexOf("restored.Matches", StringComparison.Ordinal)
                < restoreBody.IndexOf("ReplaceFreshHostRandomForRecovery", StringComparison.Ordinal),
            "readback must precede replacing restored random and native layout ownership");
    }

    private static CanonicalSnapshot Snapshot(CanonicalDeterministicSnapshotState? state = null)
    {
        var generation = new CanonicalEpochGeneration(1);
        var digest = new ImmutableDigest(new byte[32]);
        var prefix = new JournalPrefixCommitment(generation, 1, 1, digest);
        var request = new CanonicalSnapshotCaptureRequest("recovery-test", "fixture-build",
            new CommandPrefixAnchor(generation, 1, 1, 1, prefix),
            new ProposalRegistryFingerprint(digest), new SyncRegistryFingerprint(digest));
        var payload = new ImmutablePayload(new byte[] { 1 });
        return CanonicalSnapshot.Create(request, new CanonicalSnapshotCaptureSections(payload,
            state ?? new CanonicalDeterministicSnapshotState(payload, payload, payload, payload,
                new NativeSimulationState(5, payload), payload, payload)));
    }

    private static NativeWorldLoadRequest Request()
    {
        var lifecycle = new WorldLoadLifecycleStateMachine();
        var begun = lifecycle.TryBegin(WorldLoadLifecycleRole.HostCanonicalReload, new SnapshotGeneration(1));
        return new NativeWorldLoadRequest(begun.Capability, NativeWorldLoadKind.SnapshotArtifact,
            new SnapshotArtifactIdentity("recovery-test", new CanonicalEpochGeneration(1),
                StableDigest.Sha256(new byte[] { 1 })));
    }

    private static NativeWorldLoadCompletion Completion(NativeWorldLoadRequest request)
        => (NativeWorldLoadCompletion)Activator.CreateInstance(typeof(NativeWorldLoadCompletion),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { request }, null)!;

    private static void Invoke(MethodInfo method, object owner, params object[] arguments)
    {
        try { method.Invoke(owner, arguments); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); }
    }

    private sealed class RandomSource : IFreshHostCanonicalRandomSource
    {
        public ImmutablePayload CaptureAfterLoadedWorld(NativeWorldLoadCompletion completion)
            => new(new byte[] { 1, 2, 3 });
    }

    private sealed class LifecycleEvents : ILifecycleEventSink
    {
        public void Record(ONI_Together.Multiplayer.GameBridge.Entity.LifecycleEvent lifecycleEvent) { }
    }

    private sealed class PostNative : ICanonicalPostNativeDeterministicRestorePort
    {
        public void RestoreWithoutLifecycleAfterNativeLoad(CanonicalDeterministicSnapshotState state) { }
    }

    private sealed class Identities : INativeRestoreIdentityPrefabPort
    {
        public void CarryIdentitiesThroughNativeLoad(IReadOnlyCollection<int> prefabHashes) { }
        public void CarryEveryIdentityThroughNativeLoad() { }
    }

    private sealed class Loads : INativeWorldLoadPort
    {
        internal NativeWorldLoadRequest? Request;
        public NativeWorldLoadResult Load(NativeWorldLoadRequest request, ISnapshotArtifactReadPort artifacts)
        {
            Request = request;
            return NativeWorldLoadResult.Success;
        }
    }

    private sealed class Restore : ICanonicalSnapshotPreloadRestorePort
    {
        internal CanonicalDeterministicSnapshotState? Prepared;
        internal bool FailValidation;
        internal int Attempts;
        internal int Released;
        public void PrepareBeforeNativeLoad(CanonicalDeterministicSnapshotState state) => Prepared = state;
        public void RestoreAfterNativeLoad(CanonicalDeterministicSnapshotState state)
        {
            Attempts++;
            if (FailValidation) throw new InvalidOperationException("semantic seal mismatch");
        }
        public void AbortBeforeNativeLoad(CanonicalDeterministicSnapshotState state) { }
        public void ReleaseAfterNativeLoad(CanonicalDeterministicSnapshotState state) => Released++;
    }

    private static void Throws<T>(System.Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
