using System.Diagnostics;
using System.Text.Json;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.HeadlessTests;

// Opt-in microbenchmark. Replay the same valid tick stream into each build;
// only query execution is timed, never construction, append or restoration.
internal static class JournalQueryBenchmarks
{
    private static object? _retained;
    private static long _checksum;

    internal static int RunCli()
    {
        foreach (int frames in new[] { 2_000, 20_000, 100_000 })
        {
            var journal = new JournalQueryPerformanceTests.Probe(1_000_000);
            for (int index = 0; index < frames / 2; index++) journal.AppendTick();
            JournalPrefixCommitment head = journal.Head.Commitment;
            AuthorityFrame anchorFrame = journal.ReadTail(head.FrameOrdinal - 5)[0];
            CommandPrefixAnchor anchor = JournalQueryPerformanceTests.Anchor(anchorFrame.Commitment);
            const int iterations = 1_000;
            Measure("contains-head", frames, iterations, () => journal.Contains(head) ? 1 : 0);
            Measure("read-tail-4", frames, iterations, () =>
            {
                var result = journal.ReadTail(head.FrameOrdinal - 4);
                _retained = result;
                return result.Count;
            });
            Measure("capture-tail-4", frames, iterations, () =>
            {
                var result = journal.Capture(anchor);
                _retained = result;
                return result.Count;
            });
            Measure("read-empty-tail", frames, iterations, () =>
            {
                var result = journal.ReadTail(head.FrameOrdinal);
                _retained = result;
                return result.Count;
            });
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                invariant = "journal-query-results",
                retainedFrames = frames,
                initialOrdinal = journal.Initial.FrameOrdinal,
                headOrdinal = head.FrameOrdinal,
                headCommitment = head.PrefixDigest.ToHex(),
                readTailOrdinals = journal.ReadTail(head.FrameOrdinal - 4).Select(frame => frame.FrameOrdinal).ToArray(),
                captureTailDigests = journal.Capture(anchor).Select(bytes => bytes.Digest.ToHex()).ToArray(),
                emptyTailCount = journal.ReadTail(head.FrameOrdinal).Count,
                containsHead = journal.Contains(head)
            }));
        }
        return 0;
    }

    private static void Measure(string operation, int retainedFrames, int iterations, Func<long> query)
    {
        for (int index = 0; index < 128; index++) _checksum += query();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var watch = new Stopwatch();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        watch.Start();
        for (int index = 0; index < iterations; index++) _checksum += query();
        watch.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            benchmark = operation,
            retainedFrames,
            iterations,
            microsecondsPerQuery = watch.Elapsed.TotalMilliseconds * 1000 / iterations,
            allocatedBytesPerQuery = (double)allocated / iterations
        }));
        GC.KeepAlive(_retained);
        GC.KeepAlive(_checksum);
    }
}
