using System.Diagnostics;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Presentation;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class PlayerPresencePerformanceTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type ChannelType = typeof(PlayerPresenceSnapshot).Assembly.GetType(
        "ONI_Together.Multiplayer.Integration.Transport.NetworkPlayerPresenceChannel", true)!;
    private static readonly Type CodecType = typeof(PlayerPresenceSnapshot).Assembly.GetType(
        "ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceCodec", true)!;
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }

    private sealed class Sender : INativeTransportSender
    {
        internal readonly List<(NativeTransportCarrier Carrier, WirePayload Payload)> Sent = new();
        internal bool Capture = true;
        internal ulong FailActor;
        internal bool Throw;
        internal int Count;
        internal long Bytes;
        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        {
            Require(payload.Category == WirePayloadCategory.Presence, "presence changed reliability category");
            Count++;
            Bytes += payload.CanonicalBytes.Length;
            if (Capture) Sent.Add((carrier, payload));
            if (Throw) throw new IOException("simulated native failure");
            return carrier.Identity.AuthenticatedSenderId == FailActor
                ? NativeTransportSendResult.Rejected : NativeTransportSendResult.Published;
        }
    }

    private sealed class Fixture
    {
        internal NetworkSessionTransportDirectory Directory = new();
        internal readonly Sender Sender = new();
        internal double Now;
        internal long Generation = 4;
        internal readonly object Channel;
        internal readonly Func<PlayerPresenceSnapshot, bool> Publish;
        internal readonly Func<ImmutablePayload, TrustedTransportIdentity, bool> Receive;
        internal readonly Func<IReadOnlyList<PlayerPresenceSnapshot>> Read;
        internal readonly Action<string> Action;

        internal Fixture(bool host, bool allowOldConstructor = false)
        {
            object[] arguments = { (Func<NetworkSessionTransportDirectory>)(() => Directory), Sender,
                (Func<long>)(() => Generation), (Func<bool>)(() => host), (Func<double>)(() => Now) };
            if (allowOldConstructor && !ChannelType.GetConstructors(Members).Any(c => c.GetParameters().Length == 5))
                arguments = arguments.Take(4).ToArray();
            Channel = Activator.CreateInstance(ChannelType, Members, null, arguments, null)!;
            Publish = ChannelType.GetMethod("Publish", Members)!.CreateDelegate<Func<PlayerPresenceSnapshot, bool>>(Channel);
            Receive = ChannelType.GetMethod("Receive", Members)!
                .CreateDelegate<Func<ImmutablePayload, TrustedTransportIdentity, bool>>(Channel);
            Read = ChannelType.GetMethod("ReadRemote", Members)!
                .CreateDelegate<Func<IReadOnlyList<PlayerPresenceSnapshot>>>(Channel);
            Action = ChannelType.GetMethod("RecordLocalAction", Members)!.CreateDelegate<Action<string>>(Channel);
        }

        internal TrustedTransportIdentity Add(ulong id, bool host = false, long connection = 1, long epoch = 0)
        {
            var identity = new TrustedTransportIdentity(id, host, connection, epoch);
            object native = new();
            Require(Directory.TryRegisterCarrier(new NativeTransportCarrier(identity, native)), "carrier registration failed");
            var binding = new ConnectionBinding("test", "test", new ConnectionGeneration(connection),
                id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Directory.GetType().GetMethod(host ? "BindClientHost" : "BindHostPeer", Members)!.Invoke(Directory,
                new object[] { new AuthenticatedTransportConnection(identity, binding, native) });
            return identity;
        }
    }

    private static PlayerPresenceSnapshot Snapshot(int field = -1) => new(
        field == 0 ? 4 : 3, field == 1 ? 11 : 10, field == 2 ? 21 : 20,
        field == 3 ? 31 : 30, field == 4 ? 41 : 40, field != 5,
        field == 6 ? 26 : 25, field == 7 ? 36 : 35, field == 8 ? 32 : 30,
        field == 9 ? 42 : 40, field == 10 ? "BuildTool" : "DigTool", field == 11 ? "小李" : "小王");

    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS player presence performance behavior");
            return RunBenchmarkCli();
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        IdleHeartbeatAndChanges();
        FailedSendAndNewConnections();
        HeartbeatRepairsLossWithoutReordering();
        SingleEncodingForHostAndRelay();
        PrefixProbeDoesNotCopySnapshots();
    }

    private static void IdleHeartbeatAndChanges()
    {
        var fixture = new Fixture(false);
        fixture.Add(88, host: true);
        Require(fixture.Publish(Snapshot()), "initial presence did not publish");
        for (int sample = 1; sample < 5; sample++)
        {
            fixture.Now = sample / 5d;
            Require(!fixture.Publish(Snapshot()), "idle presence published before heartbeat");
        }
        fixture.Now = 1;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == 2, "one-second heartbeat missing");
        for (int field = 0; field < 12; field++)
        {
            fixture.Now += 0.001;
            Require(fixture.Publish(Snapshot(field)), "presentation change was suppressed: " + field);
            Require(fixture.Publish(Snapshot()), "presentation revert was suppressed: " + field);
        }
        int beforeAction = fixture.Sender.Count;
        fixture.Action("dig");
        Require(fixture.Publish(Snapshot()), "action was suppressed while pointer idle");
        fixture.Action("dig");
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == beforeAction + 2,
            "repeat action must have a new action sequence");
        fixture.Generation++;
        Require(fixture.Publish(Snapshot()), "new world generation was throttled");
        fixture.Directory = new NetworkSessionTransportDirectory();
        fixture.Add(88, host: true);
        Require(fixture.Publish(Snapshot()), "replacement directory was throttled");
        fixture.Generation = 0;
        Require(!fixture.Publish(Snapshot()), "non-live session emitted presence");
    }

    private static void FailedSendAndNewConnections()
    {
        var fixture = new Fixture(true);
        fixture.Add(11);
        fixture.Add(22);
        fixture.Sender.FailActor = 22;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == 2, "first broadcast failed");
        fixture.Now = 0.2;
        fixture.Sender.FailActor = 0;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == 3
            && fixture.Sender.Sent[^1].Carrier.Identity.AuthenticatedSenderId == 22,
            "failed peer should retry without resending successful peer");
        TrustedTransportIdentity third = fixture.Add(33);
        fixture.Now = 0.4;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == 4
            && fixture.Sender.Sent[^1].Carrier.Identity.AuthenticatedSenderId == 33,
            "new peer must receive stationary host before heartbeat");
        Require(fixture.Directory.TryRemoveCarrier(third), "peer removal failed");
        fixture.Add(33, connection: 2, epoch: 1);
        fixture.Now = 0.6;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == 5,
            "new authenticated connection inherited old presence throttle");
        fixture.Sender.Throw = true;
        fixture.Action("build");
        Require(!fixture.Publish(Snapshot()), "native send exceptions escaped or succeeded");
        fixture.Sender.Throw = false;
        int beforeRetry = fixture.Sender.Count;
        Require(fixture.Publish(Snapshot()) && fixture.Sender.Count == beforeRetry + 3,
            "native exceptions poisoned retry bookkeeping");
    }

    private static void HeartbeatRepairsLossWithoutReordering()
    {
        var host = new Fixture(true);
        host.Add(11);
        var client = new Fixture(false);
        TrustedTransportIdentity hostIdentity = client.Add(88, host: true);
        host.Publish(Snapshot());
        ImmutablePayload first = host.Sender.Sent[^1].Payload.CanonicalBytes;
        Require(client.Receive(first, hostIdentity), "first host update rejected");
        // Simulate one successfully submitted native packet being lost in flight.
        host.Now = 1;
        host.Publish(Snapshot());
        host.Now = client.Now = 2;
        host.Publish(Snapshot());
        Require(client.Receive(host.Sender.Sent[^1].Payload.CanonicalBytes, hostIdentity),
            "heartbeat failed to recover unreliable packet loss");
        Require(!client.Receive(first, hostIdentity), "old packet reordered over heartbeat");
        client.Now = 4.9;
        Require(client.Read().Count == 1, "heartbeat did not refresh presence expiry");
        client.Now = 5.1;
        Require(client.Read().Count == 0, "disconnected sender never expired");
    }

    private static void SingleEncodingForHostAndRelay()
    {
        var host = new Fixture(true);
        TrustedTransportIdentity submitter = host.Add(11);
        host.Add(22); host.Add(33);
        host.Publish(Snapshot());
        Require(host.Sender.Sent.Take(3).All(s => ReferenceEquals(s.Payload, host.Sender.Sent[0].Payload)),
            "host encoded separately per recipient");
        var client = new Fixture(false);
        client.Add(88, host: true);
        client.Publish(Snapshot());
        host.Sender.Sent.Clear();
        Require(host.Receive(client.Sender.Sent[0].Payload.CanonicalBytes, submitter), "relay rejected valid presence");
        Require(host.Sender.Sent.Count == 2
            && ReferenceEquals(host.Sender.Sent[0].Payload, host.Sender.Sent[1].Payload),
            "relay should encode once and never echo submitter");
        Require(host.Read().Count == 1 && host.Read()[0].ActorId == 11, "relay lost authenticated actor");
    }

    private static void PrefixProbeDoesNotCopySnapshots()
    {
        var probe = CodecType.GetMethod("IsPresence", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<ImmutablePayload, bool>>();
        var snapshot = new ImmutablePayload(new byte[4 * 1024 * 1024]);
        for (int i = 0; i < 10; i++) probe(snapshot);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++) Require(!probe(snapshot), "world snapshot mislabeled presence");
        Require(GC.GetAllocatedBytesForCurrentThread() - before <= 1024,
            "presence dispatch copied a large world snapshot");
        Require(!probe(new ImmutablePayload(new byte[] { 0x50, 0x50, 0x52 })), "truncated magic accepted");
        Require(probe(new ImmutablePayload(new byte[] { 0x50, 0x50, 0x52, 0x53 })), "presence magic rejected");
    }

    // The same harness can run against a saved pre-change ONI_Together.dll:
    // it invokes the actual production channel through bound delegates and
    // falls back to the original constructor when clock injection is absent.
    internal static int RunBenchmarkCli()
    {
        foreach (int peers in new[] { 1, 3, 7 })
            foreach (bool moving in new[] { false, true })
            {
                var fixture = new Fixture(true, allowOldConstructor: true);
                fixture.Sender.Capture = false;
                for (int peer = 1; peer <= peers; peer++) fixture.Add((ulong)peer);
                PlayerPresenceSnapshot[] samples = Enumerable.Range(0, 300)
                    .Select(i => Snapshot(moving && i % 2 == 1 ? 3 : -1)).ToArray();
                for (int i = 0; i < 30; i++) { fixture.Now = i / 5d; fixture.Publish(samples[i]); }
                ChannelType.GetMethod("Reset", Members)!.Invoke(fixture.Channel, null);
                fixture.Sender.Count = 0; fixture.Sender.Bytes = 0;
                var watch = Stopwatch.StartNew();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < samples.Length; i++) { fixture.Now = i / 5d; fixture.Publish(samples[i]); }
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                watch.Stop();
                Console.WriteLine($"presence peers={peers} mode={(moving ? "moving" : "idle")} samples=300 simulated_seconds=60 "
                    + $"sends={fixture.Sender.Count} payload_bytes={fixture.Sender.Bytes} allocated_bytes={allocated} elapsed_ms={watch.Elapsed.TotalMilliseconds:F3}");
            }
        var probe = CodecType.GetMethod("IsPresence", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<ImmutablePayload, bool>>();
        var payload = new ImmutablePayload(new byte[4 * 1024 * 1024]);
        for (int i = 0; i < 10; i++) probe(payload);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 64; i++) probe(payload);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"presence prefix_probe bytes_per_payload={payload.Length} probes=64 allocated_bytes={bytes} elapsed_ms={timer.Elapsed.TotalMilliseconds:F3}");
        return 0;
    }
}
