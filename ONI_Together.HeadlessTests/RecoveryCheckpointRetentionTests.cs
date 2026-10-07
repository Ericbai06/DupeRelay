using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.HeadlessTests;

internal static class RecoveryCheckpointRetentionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS recovery checkpoint retention");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL recovery checkpoint retention: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyFailedRefreshPreservesFullSnapshot();
        VerifyBoundedHistoryAndSessionReset();
        VerifyFailedValidationCannotReplaceCheckpoint();
        VerifyAtomicDiskRetentionAndCorruption();
        VerifyStorageFailurePreservesPublishedState();
        VerifyFullDiskRingFailurePreservesPreviousThree();
    }

    private static void VerifyFailedRefreshPreservesFullSnapshot()
    {
        var lifecycle = new SealedArtifactLifecycle();
        Require(!lifecycle.TryReadLatestTrustedCheckpoint(out _),
            "an empty lifecycle must not invent a trusted checkpoint");
        Throws<InvalidOperationException>(() => lifecycle.PublishRefreshed(
            Snapshot(1), new SnapshotGeneration(1)));
        var source = new CaptureSource();
        SealedCanonicalArtifact first = lifecycle.CreateCaptureHandoff(source)
            .CaptureAndPublish(Request(1), new SnapshotGeneration(1));
        Require(lifecycle.IsCurrent(first), "initial publication must be current");
        Require(lifecycle.TryBeginRefresh(), "refresh must clear currentness");
        Require(!lifecycle.IsCurrent(first) && !lifecycle.TryReadPublished(out _),
            "a retained checkpoint must not masquerade as a current join artifact");
        Throws<InvalidOperationException>(() => lifecycle.PublishRefreshed(
            Snapshot(2), new SnapshotGeneration(1)));
        Require(lifecycle.TryReadLatestTrustedCheckpoint(out SealedCanonicalArtifact retained)
            && ReferenceEquals(first, retained), "failed refresh discarded the last sealed checkpoint");
        Require(ReferenceEquals(retained.Snapshot.NativeSaveArtifact, source.Sections.NativeSaveArtifact)
            && ReferenceEquals(retained.Snapshot.DeterministicState, source.Sections.DeterministicState),
            "recovery must retain the full native and deterministic snapshot");
        byte[] exported = retained.NativeSaveArtifact.ToArray();
        exported[0] ^= 0xff;
        Require(retained.NativeSaveArtifact.ToArray()[0] == 1,
            "checkpoint save bytes must remain immutable");
        SealedCanonicalArtifact refreshed = lifecycle.PublishRefreshed(
            Snapshot(2), new SnapshotGeneration(2));
        Require(lifecycle.IsCurrent(refreshed) && !lifecycle.IsCurrent(first),
            "successful refresh must only publish the new artifact as current");
    }

    private static void VerifyBoundedHistoryAndSessionReset()
    {
        var lifecycle = new SealedArtifactLifecycle();
        SealedArtifactTransferHandoff transfer = lifecycle.CreateTransferHandoff();
        SealedCanonicalArtifact first = transfer.PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
        IReadOnlyList<SealedCanonicalArtifact> earlierView = lifecycle.ReadTrustedCheckpoints();
        for (int generation = 2; generation <= 5; generation++)
        {
            Require(lifecycle.TryBeginRefresh(), "each successful publication must be refreshable");
            lifecycle.PublishRefreshed(Snapshot(generation), new SnapshotGeneration(generation));
        }
        IReadOnlyList<SealedCanonicalArtifact> retained = lifecycle.ReadTrustedCheckpoints();
        Require(retained.Count == SealedArtifactLifecycle.MaximumTrustedCheckpoints
            && retained.Select(item => item.SnapshotGeneration.Value).SequenceEqual(new long[] { 5, 4, 3 }),
            "checkpoint history must retain exactly the three newest sealed full snapshots");
        Require(earlierView.Count == 1 && ReferenceEquals(earlierView[0], first),
            "a caller's checkpoint list must not change underneath it");
        Throws<NotSupportedException>(() => ((IList<SealedCanonicalArtifact>)retained).Clear());
        Throws<InvalidOperationException>(() => transfer.PublishTransferred(Snapshot(6), new SnapshotGeneration(6)));
        Require(lifecycle.ReadTrustedCheckpoints().Count == 3
            && lifecycle.ReadTrustedCheckpoints()[0].SnapshotGeneration.Value == 5,
            "rejected publication must not enter retained history");
        Require(lifecycle.TryInvalidate(new CanonicalEpochGeneration(1)), "session artifact must invalidate");
        Require(lifecycle.TryReadLatestTrustedCheckpoint(out _), "invalidation must preserve recovery choices");
        lifecycle.ResetTransferLineage();
        Require(lifecycle.ReadTrustedCheckpoints().Count == 0
            && !lifecycle.TryReadLatestTrustedCheckpoint(out _)
            && lifecycle.NextSnapshotGeneration.Value == 1,
            "ended-session checkpoints or generation counters leaked into the next session");
        SealedCanonicalArtifact nextSession = transfer.PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
        Require(lifecycle.IsCurrent(nextSession) && !lifecycle.IsCurrent(first)
            && lifecycle.ReadTrustedCheckpoints().Count == 1,
            "the next session must start an independent checkpoint history");
    }

    private static void VerifyFailedValidationCannotReplaceCheckpoint()
    {
        var lifecycle = new SealedArtifactLifecycle();
        CanonicalSnapshot good = Snapshot(1);
        lifecycle.CreateTransferHandoff().PublishTransferred(good, new SnapshotGeneration(1));
        Require(lifecycle.TryBeginRefresh(), "validation fixture must enter refresh");
        Throws<ArgumentException>(() => lifecycle.PublishRefreshed(
            new CanonicalSnapshot(good.Manifest, new ImmutablePayload(new byte[] { 99 }), good.DeterministicState),
            new SnapshotGeneration(2)));
        Require(lifecycle.TryReadLatestTrustedCheckpoint(out SealedCanonicalArtifact retained)
            && ReferenceEquals(retained.Snapshot, good) && lifecycle.ReadTrustedCheckpoints().Count == 1,
            "a digest-invalid snapshot replaced a verified checkpoint");
    }

    private static void VerifyAtomicDiskRetentionAndCorruption()
    {
        string directory = Path.Combine(Path.GetTempPath(), "oni-recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var codec = new CanonicalSnapshotCodec(3, 1024 * 1024, 512 * 1024);
            var store = new CanonicalRecoveryCheckpointStore(directory, codec);
            var lifecycle = new SealedArtifactLifecycle();
            lifecycle.BindRecoveryStore(store);
            SealedArtifactTransferHandoff transfer = lifecycle.CreateTransferHandoff();
            transfer.PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
            for (int generation = 2; generation <= 5; generation++)
            {
                Require(lifecycle.TryBeginRefresh(), "disk fixture must refresh");
                lifecycle.PublishRefreshed(Snapshot(generation), new SnapshotGeneration(generation));
            }
            Require(lifecycle.CheckpointPersistenceFailure.Length == 0
                && Directory.GetFiles(directory, "*.checkpoint").Length == 3
                && Directory.GetFiles(directory, "*.pending").Length == 0,
                "atomic disk ring must retain exactly three completed snapshots without temporary files");
            Require(!store.TryRead(new SnapshotGeneration(2), out _, out _),
                "evicted snapshot must not be usable for recovery");
            Require(store.TryRead(new SnapshotGeneration(5), out CanonicalSnapshot restored, out string failure)
                && codec.Encode(restored).Equals(codec.Encode(Snapshot(5))),
                "disk checkpoint lost full canonical state: " + failure);
            var restarted = new CanonicalRecoveryCheckpointStore(directory, codec);
            Require(!restarted.TryRead(new SnapshotGeneration(5), out _, out _),
                "a new process must not trust files from an earlier session");
            string latest = Directory.GetFiles(directory, "*.checkpoint").Single(path =>
                codec.TryDecode(new ImmutablePayload(File.ReadAllBytes(path)), out CanonicalSnapshot candidate, out _)
                && candidate.Manifest.SnapshotId == "checkpoint-5");
            byte[] corrupt = File.ReadAllBytes(latest);
            corrupt[corrupt.Length - 1] ^= 0xff;
            File.WriteAllBytes(latest, corrupt);
            Require(!store.TryRead(new SnapshotGeneration(5), out _, out failure)
                && failure.Contains("digest"), "corrupted disk bytes must be rejected before decoding");
            Require(store.TryRead(new SnapshotGeneration(4), out _, out _),
                "corruption of the latest checkpoint must not discard an earlier valid checkpoint");
            lifecycle.TryInvalidate(new CanonicalEpochGeneration(1));
            lifecycle.ResetTransferLineage();
            Require(!store.TryRead(new SnapshotGeneration(4), out _, out _),
                "session reset must clear disk-read trust as well as in-memory history");
            transfer.PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
            Require(Directory.GetFiles(directory, "*.checkpoint").Length == 3,
                "next-session publication must reuse an old slot without creating a fourth file");
            for (int session = 0; session < 5; session++)
            {
                lifecycle.TryInvalidate(new CanonicalEpochGeneration(1));
                lifecycle.ResetTransferLineage();
                transfer.PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
                Require(Directory.GetFiles(directory, "*.checkpoint").Length == 3,
                    "repeated sessions accumulated stale GUID checkpoint files");
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void VerifyStorageFailurePreservesPublishedState()
    {
        string blocked = Path.Combine(Path.GetTempPath(), "oni-recovery-blocked-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocked, "directory unavailable");
        try
        {
            var lifecycle = new SealedArtifactLifecycle();
            lifecycle.BindRecoveryStore(new CanonicalRecoveryCheckpointStore(blocked,
                new CanonicalSnapshotCodec(3, 1024 * 1024, 512 * 1024)));
            SealedCanonicalArtifact published = lifecycle.CreateTransferHandoff()
                .PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
            Require(lifecycle.IsCurrent(published)
                && lifecycle.TryReadLatestTrustedCheckpoint(out SealedCanonicalArtifact retained)
                && ReferenceEquals(retained, published)
                && lifecycle.CheckpointPersistenceFailure.Length > 0,
                "disk failure must preserve the sealed in-memory checkpoint and expose the failure");
        }
        finally { File.Delete(blocked); }
    }

    private static void VerifyFullDiskRingFailurePreservesPreviousThree()
    {
        string directory = Path.Combine(Path.GetTempPath(), "oni-recovery-full-" + Guid.NewGuid().ToString("N"));
        try
        {
            var codec = new CanonicalSnapshotCodec(3, 1024 * 1024, 512 * 1024);
            var store = new CanonicalRecoveryCheckpointStore(directory, codec);
            var lifecycle = new SealedArtifactLifecycle();
            lifecycle.BindRecoveryStore(store);
            lifecycle.CreateTransferHandoff().PublishTransferred(Snapshot(1), new SnapshotGeneration(1));
            for (int generation = 2; generation <= 3; generation++)
            {
                lifecycle.TryBeginRefresh();
                lifecycle.PublishRefreshed(Snapshot(generation), new SnapshotGeneration(generation));
            }
            string[] before = Directory.GetFiles(directory, "*.checkpoint");
            var previousBytes = before.ToDictionary(path => path, File.ReadAllBytes);
            string oldest = before.Single(path => codec.TryDecode(
                new ImmutablePayload(File.ReadAllBytes(path)), out CanonicalSnapshot snapshot, out _)
                && snapshot.Manifest.SnapshotId == "checkpoint-1");
            // A directory at the temporary-file path reliably rejects writing
            // on every OS, including when permission-bit tests run as root.
            Directory.CreateDirectory(oldest + ".pending");
            lifecycle.TryBeginRefresh();
            lifecycle.PublishRefreshed(Snapshot(4), new SnapshotGeneration(4));
            Require(lifecycle.CheckpointPersistenceFailure.Contains("cleanup failed")
                && Directory.GetFiles(directory, "*.checkpoint").Length == 3,
                "failed full-ring write must report cleanup failure without publishing a fourth file");
            foreach (string path in before)
                Require(File.ReadAllBytes(path).SequenceEqual(previousBytes[path]),
                    "failed replacement modified an earlier checkpoint");
            for (int generation = 1; generation <= 3; generation++)
                Require(store.TryRead(new SnapshotGeneration(generation), out _, out _),
                    "failed replacement evicted previous checkpoint metadata");
            Require(!store.TryRead(new SnapshotGeneration(4), out _, out _),
                "failed disk replacement must not publish new disk metadata");
            Directory.Delete(oldest + ".pending");
            Require(lifecycle.TryReadLatestTrustedCheckpoint(out SealedCanonicalArtifact latest)
                && store.TryPersist(latest, out _)
                && Directory.GetFiles(directory, "*.checkpoint").Length == 3
                && !store.TryRead(new SnapshotGeneration(1), out _, out _)
                && store.TryRead(new SnapshotGeneration(4), out _, out _),
                "retry must atomically replace only the oldest checkpoint and retain exactly three files");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static CanonicalSnapshot Snapshot(int generation)
        => CanonicalSnapshot.Create(Request(generation), Sections((byte)generation));

    private static CanonicalSnapshotCaptureRequest Request(int generation)
    {
        var epoch = new CanonicalEpochGeneration(1);
        var digest = new ImmutableDigest(new byte[32]);
        var prefix = new JournalPrefixCommitment(epoch, generation, generation, digest);
        return new CanonicalSnapshotCaptureRequest("checkpoint-" + generation, "fixture-build",
            new CommandPrefixAnchor(epoch, generation, generation, generation, prefix),
            new ProposalRegistryFingerprint(digest), new SyncRegistryFingerprint(digest));
    }

    private static CanonicalSnapshotCaptureSections Sections(byte value)
    {
        var payload = new ImmutablePayload(new[] { value });
        var state = new CanonicalDeterministicSnapshotState(payload, payload, payload, payload,
            new NativeSimulationState(5, payload), payload, payload);
        return new CanonicalSnapshotCaptureSections(payload, state);
    }

    private sealed class CaptureSource : ICanonicalSnapshotCaptureSource
    {
        internal CanonicalSnapshotCaptureSections Sections { get; } = RecoveryCheckpointRetentionTests.Sections(1);
        public CanonicalSnapshotCaptureSections Capture(CanonicalSnapshotCaptureRequest request) => Sections;
    }

    private static void Throws<T>(System.Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("expected " + typeof(T).Name);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
