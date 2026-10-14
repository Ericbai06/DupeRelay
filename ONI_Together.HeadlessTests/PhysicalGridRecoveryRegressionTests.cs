using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.HeadlessTests;
internal static class PhysicalGridRecoveryRegressionTests
{
    public static int RunCli()
    {
        Verify(); Console.WriteLine("Physical grid recovery regression passed."); return 0;
    }
    public static int RunBenchmark()
    {
        const int width = 608, height = 368, rounds = 128;
        byte[] cells = new byte[width * height * 15];
        new Random(17).NextBytes(cells);
        var retained = new PhysicalGridSealStore(8);
        var snapshot = new PhysicalGridSnapshot(width,height,cells);
        // Capture surrogate includes both production allocations: a packed native
        // readback buffer and the immutable snapshot's defensive copy.
        void Seal(int i)
        {
            var value = new PhysicalGridSnapshot(width,height,(byte[])cells.Clone());
            value.Manifest(Identity(i)); retained.Retain(Identity(i),value);
        }
        void Measure(string mode, Action<int> action)
        {
            for (int i = 0; i < 8; i++) action(i);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memoryBefore = GC.GetTotalMemory(false), allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            var times = new double[rounds];
            for (int i = 0; i < rounds; i++)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp(); action(i);
                times[i] = (System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000d/System.Diagnostics.Stopwatch.Frequency;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            int collections0 = GC.CollectionCount(0)-gc0, collections1 = GC.CollectionCount(1)-gc1, collections2 = GC.CollectionCount(2)-gc2;
            long memoryAfter = GC.GetTotalMemory(true);
            Array.Sort(times);
            Console.WriteLine($"mode={mode} cells={width * height} iterations={rounds} ms_p50={times[rounds/2]:F3} ms_p95={times[(int)Math.Ceiling(rounds*.95)-1]:F3} ms_max={times[rounds-1]:F3} allocated_bytes_per_seal={allocated/rounds} retained_delta_bytes={memoryAfter-memoryBefore} retained_grid_bytes={(mode.StartsWith("production",StringComparison.Ordinal)?8L*cells.Length:0)} gc0={collections0} gc1={collections1} gc2={collections2}");
        }
        Measure("production-capture-manifest-retain",Seal);
        Measure("legacy-compatibility-only",_ => snapshot.CaptureLegacyCanonicalState());
        GC.KeepAlive(retained); return 0;
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static GridSealIdentity Identity(long tick, long generation = 1) => new(new CanonicalEpochGeneration(generation), tick, tick, StateHashSealPhase.PostExecution);
    public static void Verify()
    {
        const int w = 33, h = 34;
        byte[] original = new byte[w * h * 15];
        for (int i = 0; i < original.Length; i++) original[i] = (byte)(i * 17);
        var snapshot = new PhysicalGridSnapshot(w, h, original);
        original[0] ^= 1;
        Check(snapshot.ToArray()[0] != original[0], "snapshot retained caller-owned bytes");
        var id = Identity(5); var authority = snapshot.Manifest(id);
        for (int index=0;index<authority.Chunks.Count;index++)
        {
            var patch=snapshot.GetChunk(id,index); int x=index%2*32,y=index/2*32;
            using var oldStream=new MemoryStream(); using var oldWriter=new BinaryWriter(oldStream);
            oldWriter.Write(1);oldWriter.Write(w);oldWriter.Write(h);oldWriter.Write(index);
            oldWriter.Write(x);oldWriter.Write(y);oldWriter.Write(Math.Min(32,w-x));oldWriter.Write(Math.Min(32,h-y));
            oldWriter.Write(patch.Cells.ToArray());oldWriter.Flush();
            var expected=StableDigest.Sha256(oldStream.ToArray());
            Check(expected.Equals(authority.Chunks[index]) && expected.Equals(PhysicalGridSnapshot.HashChunk(w,h,patch)),"optimized chunk hash changed canonical bytes");
        }
        Check(authority.Chunks.Count == 4 && snapshot.GetChunk(id, 3).Cells.Length == 2 * 15, "edge chunk shape");
        byte[] damaged = snapshot.ToArray(); damaged[(33 * 33 + 32) * 15 + 6] ^= 1;
        var local = new PhysicalGridSnapshot(w, h, damaged).Manifest(id);
        Check(local.DifferentChunks(authority).SequenceEqual(new[] {3}), "single float bit must isolate its edge chunk");
        // Legacy v1 compatibility: same bytes, field-major SHA then payload digest.
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(1); writer.Write(w); writer.Write(h);
        var source = snapshot.ToArray();
        foreach (var field in new[] {(0,2),(2,4),(6,4),(10,1),(11,4)})
            for (int cell = 0; cell < w * h; cell++) writer.Write(source, cell * 15 + field.Item1, field.Item2);
        writer.Flush(); Check(snapshot.CaptureLegacyCanonicalState().Equals(new ImmutablePayload(StableDigest.Sha256(stream.ToArray()).ToArray())), "legacy raw contributor compatibility");
        var store = new PhysicalGridSealStore();
        for (int tick = 1; tick <= 9; tick++) store.Retain(Identity(tick), snapshot);
        Check(!store.TryGet(Identity(1), out _) && store.TryGet(Identity(2), out _), "eight-seal eviction");
        Check(!store.TryCreatePatches(Identity(9), new[] {3,3}, out _), "duplicate requests accepted");
        store.Retain(Identity(1, 2), snapshot); Check(!store.TryGet(Identity(9), out _), "generation eviction");
        var port = new FixturePort(new PhysicalGridSnapshot(w,h,damaged));
        var recovery = new PhysicalGridRecoveryCoordinator(port);
        recovery.Compare(local, authority); Check(!recovery.CanAdvance, "advance allowed during recovery");
        Check(recovery.Apply(new[] {snapshot.GetChunk(id,3)}, out _) && recovery.CanAdvance, "exact fixture correction rejected");
        port = new FixturePort(new PhysicalGridSnapshot(w,h,damaged)) { Refuse = true };
        recovery = new PhysicalGridRecoveryCoordinator(port); recovery.Compare(local, authority);
        Check(!recovery.Apply(new[] {snapshot.GetChunk(id,3)}, out _) && recovery.Status == GridRecoveryStatus.RequiresSnapshot && !recovery.CanAdvance, "unavailable native writer did not escalate");
        port = new FixturePort(new PhysicalGridSnapshot(w,h,damaged)) { Ignore = true };
        recovery = new PhysicalGridRecoveryCoordinator(port); recovery.Compare(local, authority);
        Check(!recovery.Apply(new[] {snapshot.GetChunk(id,3)}, out _) && recovery.Status == GridRecoveryStatus.Failed && !recovery.CanAdvance, "failed verification advanced");
        recovery = new PhysicalGridRecoveryCoordinator(port); recovery.Compare(local, authority);
        Check(!recovery.Apply(new[] {snapshot.GetChunk(Identity(6),3)}, out _) && port.Calls == 1, "wrong tick entered writer");
        VerifyCollector();
        NativePhysicalGridStateRegressionTests.Verify();
    }
    private static void VerifyCollector()
    {
        var host = new StateHashCollector(new[] {new GridContributor()});
        var client = new StateHashCollector(new[] {new GridContributor()});
        client.ConfigurePhysicalGridRetention(1, false);
        // Suppress only the first-seals debug log as other collector tests do.
        var log = typeof(StateHashCollector).GetField("_described",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        log.SetValue(host,48); log.SetValue(client,48);
        var generation = new CanonicalEpochGeneration(101);
        StateHashSeal Seal(StateHashCollector collector,long tick,StateHashSealPhase phase) => collector.Collect(generation,tick,tick,phase);
        for(int tick=1;tick<=9;tick++)
        {
            Seal(host,tick,StateHashSealPhase.PreExecution);
            var authoritative = Seal(host,tick,StateHashSealPhase.PostExecution);
            Seal(client,tick,StateHashSealPhase.PostExecution);
            Check(StateHashCollector.TryFindAuthoritySeal(generation,tick,tick,out var actual) && ReferenceEquals(actual,authoritative),"client replaced authority seal");
        }
        GridSealIdentity Id(long tick,StateHashSealPhase phase=StateHashSealPhase.PostExecution) => new(generation,tick,tick,phase);
        Check(!host.PhysicalGridSnapshots.TryGet(Id(1),out _) && host.PhysicalGridSnapshots.TryGet(Id(2),out _),"pre-execution consumed host retention");
        Check(!host.PhysicalGridSnapshots.TryGet(Id(9,StateHashSealPhase.PreExecution),out _),"pre-execution snapshot retained");
        Check(!client.PhysicalGridSnapshots.TryGet(Id(8),out _) && client.PhysicalGridSnapshots.TryGet(Id(9),out _),"client retention exceeds one");
        Check(StateHashCollector.TryCreatePhysicalGridPatches(Id(2),new[]{0},out _),"client overwrote authority ring");
        Check(!StateHashCollector.TryFindAuthoritySeal(generation,8,8,out _),"latest authority seal accepted wrong tick");
        generation = new CanonicalEpochGeneration(102);
        Seal(host,1,StateHashSealPhase.PostExecution);
        Check(!StateHashCollector.TryCreatePhysicalGridPatches(new GridSealIdentity(new CanonicalEpochGeneration(101),9,9,StateHashSealPhase.PostExecution),new[]{0},out _),"collector retained previous generation");
        Check(StateHashCollector.TryFindAuthoritySeal(generation,1,1,out var latest) && latest.PhysicalGridManifest.Identity.Equals(Id(1)),"latest seal identity differs from manifest");
    }
    private sealed class GridContributor : IPhysicalGridSnapshotContributor
    {
        public string ContributorId => "fixture.grid";
        public PhysicalGridSnapshot CapturePhysicalGrid() => new(33,34,new byte[33*34*15]);
        public ImmutablePayload CaptureCanonicalState() => new(new byte[]{1});
    }
    // Managed fixture only: this exercises protocol safety, not SimDLL certification.
    private sealed class FixturePort : IPhysicalGridCorrectionPort
    {
        private PhysicalGridSnapshot _snapshot;
        public bool Refuse, Ignore; public int Calls;
        public FixturePort(PhysicalGridSnapshot snapshot) => _snapshot = snapshot;
        public bool TryApplyAtBoundary(GridSealIdentity id, IReadOnlyList<GridChunkPatch> patches, out string reason)
        {
            Calls++; reason = "Fixture refusal"; if (Refuse) return false; if (Ignore) return true;
            byte[] data = _snapshot.ToArray(); int columns = (_snapshot.Width + 31) / 32;
            foreach (var patch in patches)
            {
                int x = patch.Index % columns * 32, y = patch.Index / columns * 32;
                int width = Math.Min(32,_snapshot.Width-x), height = Math.Min(32,_snapshot.Height-y);
                byte[] cells = patch.Cells.ToArray();
                for(int row=0;row<height;row++) Buffer.BlockCopy(cells,row*width*15,data,((y+row)*_snapshot.Width+x)*15,width*15);
            }
            _snapshot = new PhysicalGridSnapshot(_snapshot.Width,_snapshot.Height,data); return true;
        }
        public PhysicalGridSnapshot CaptureAtBoundary(GridSealIdentity id) => _snapshot;
    }
}
