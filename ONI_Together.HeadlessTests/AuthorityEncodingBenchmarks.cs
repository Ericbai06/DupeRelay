using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host;

namespace ONI_Together.HeadlessTests;

internal static class AuthorityEncodingBenchmarks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static object? _retained;

    internal static int RunCli()
    {
        TickStartFrame start = AuthorityEncodingPerformanceTests.Start();
        ImmutablePayload body = AuthorityEncodingPerformanceTests.StartCodec().Encode(start);
        Func<TickStartFrame, ImmutablePayload, AuthorityFrame> factory = Factory();
        Measure("factory_create_tick_start", 5000, () => factory(start, body));

        AuthorityFrame frame = factory(start, body);
        AuthorityFrameDecoder decoder = AuthorityEncodingPerformanceTests.Decoder();
        Measure("network_decode_tick_start", 5000, () =>
        {
            ClientStepResult result = decoder.Decode(frame.Envelope, frame.CanonicalBytes, out ReceivedAuthorityFrame decoded);
            AuthorityEncodingPerformanceTests.Require(result.Status == ClientStepStatus.Accepted,
                "benchmark network frame was rejected: " + result.Detail);
            return decoded;
        });

        foreach (int bodySize in new[] { 32, 4096, 65536 })
        {
            var envelope = AuthorityEncodingPerformanceTests.Envelope(
                new ImmutablePayload(Enumerable.Range(0, bodySize).Select(i => (byte)(i * 17)).ToArray()));
            ImmutablePayload encoded = AuthorityEncodingPerformanceTests.Codec.Encode(envelope);
            JournalPrefixCommitment commitment = AuthorityEncodingPerformanceTests.OriginalAppend(envelope);
            var independentlySupplied = new ImmutablePayload(encoded.ToArray());
            Measure("repeat_public_frame_validation_body_" + bodySize, bodySize == 65536 ? 300 : 3000,
                () => new AuthorityFrame(envelope, independentlySupplied, commitment));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                invariant = "authority_bytes_and_commitment",
                bodyBytes = bodySize,
                encodedBytes = encoded.Length,
                envelopeSha256 = encoded.Digest.ToHex(),
                commitmentSha256 = commitment.PrefixDigest.ToHex()
            }));
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            invariant = "factory_tick_start_bytes_and_commitment",
            encodedBytes = frame.CanonicalBytes.Length,
            envelopeSha256 = frame.FrameDigest.ToHex(),
            commitmentSha256 = frame.Commitment.PrefixDigest.ToHex(),
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString()
        }));
        return 0;
    }

    private static void Measure(string operation, int iterations, Func<object> action)
    {
        for (int i = 0; i < 200; i++) _retained = action();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var timer = new Stopwatch();
        long before = GC.GetAllocatedBytesForCurrentThread();
        timer.Start();
        for (int i = 0; i < iterations; i++) _retained = action();
        timer.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            operation,
            iterations,
            allocatedBytes = allocated,
            bytesPerOperation = (double)allocated / iterations,
            elapsedMilliseconds = timer.Elapsed.TotalMilliseconds
        }));
    }

    internal static Func<TickStartFrame, ImmutablePayload, AuthorityFrame> Factory()
    {
        Assembly mod = typeof(AuthorityFrame).Assembly;
        Type journalType = mod.GetType("ONI_Together.Multiplayer.Host.Journal.AuthoritativeCommandJournal", true)!;
        Type factoryType = mod.GetType("ONI_Together.Multiplayer.Host.Journal.AuthorityFrameFactory", true)!;
        JournalPrefixCommitment initial = AuthorityEncodingPerformanceTests.Initial();
        var receipt = new AppliedSimulationReceipt(LogicalPeerId.HostSystem, initial.CanonicalGeneration,
            0, 0, new ImmutableDigest(new byte[32]), initial);
        var position = new HostAuthorityPosition(initial.CanonicalGeneration, new HostAuthorityFrontier(0, 0), receipt);
        object journal = Activator.CreateInstance(journalType, Members, null, new object[] { initial, position, 0L }, null)!;
        object factory = Activator.CreateInstance(factoryType, Members, null, new object[]
        {
            journal, AuthorityEncodingPerformanceTests.Codec, CanonicalWireProtocol.CreateCommandCodec(),
            AuthorityEncodingPerformanceTests.StartCodec(), new TickCompletionFrameCodec(1, 1024 * 1024),
            AuthorityEncodingPerformanceTests.Registry()
        }, null)!;
        // Bind the actual internal factory once. Reflection/expression setup is
        // outside the measurement; each iteration creates the production frame.
        var start = Expression.Parameter(typeof(TickStartFrame), "start");
        var body = Expression.Parameter(typeof(ImmutablePayload), "body");
        var call = Expression.Call(Expression.Constant(factory), factoryType.GetMethod("CreateTickStart", Members)!, start, body);
        var frame = Expression.Property(call, "Frame");
        return Expression.Lambda<Func<TickStartFrame, ImmutablePayload, AuthorityFrame>>(frame, start, body).Compile();
    }
}
