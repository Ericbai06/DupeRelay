using System.Diagnostics;
using System.Text.Json;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

// An opt-in allocation benchmark, separate from correctness tests. Run the
// identical harness against two assemblies in separate processes. This times
// the container chain, not the network stack or the Unity player.
internal static class ImmutablePayloadSharingBenchmarks
{
    private static object? _retained;

    internal static int RunCli()
    {
        byte[] bytes = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        BitConverter.GetBytes(0x46494e4fu).CopyTo(bytes, 0);
        var payload = new ImmutablePayload(bytes);
        foreach (int peers in new[] { 1, 4 })
        {
            AuthorityEgressLeaseClaim[] claims = Enumerable.Range(0, peers)
                .Select(index => ImmutablePayloadSharingRegressionTests.Claim("peer-" + index)).ToArray();
            Measure("egress-containers-" + peers + "-peers", 20_000, 256,
                () => Egress(payload, claims));
        }
        var native = new ImmutablePayload(new byte[2 * 1024 * 1024]);
        var section = new ImmutablePayload(new byte[16 * 1024]);
        CanonicalSnapshotCaptureRequest request = ImmutablePayloadSharingRegressionTests.SnapshotRequest();
        Measure("snapshot-containers-2MiB-native-16KiB-sections", 40, native.Length,
            () => Snapshot(request, native, section));
        EmitWireInvariants(payload, request);
        return 0;
    }

    private static void EmitWireInvariants(ImmutablePayload payload,
        CanonicalSnapshotCaptureRequest request)
    {
        if (!NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.Authority, payload),
                out byte[] wire)) throw new InvalidOperationException("fixture wire encoding failed");
        var prior = new JournalPrefixCommitment(new CanonicalEpochGeneration(1), 0, 0,
            new ImmutableDigest(new byte[32]));
        var envelope = new CanonicalAuthorityEnvelope(ProtocolCompatibility.Current, 1,
            prior.CanonicalGeneration, 1, AuthorityFrameKind.TickStart, prior, 0, payload);
        ImmutablePayload encoded = new AuthorityFrameEnvelopeCodec(1, 1024 * 1024).Encode(envelope);
        JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(prior, envelope.Identity, payload, 0);
        CanonicalSnapshot snapshot = CanonicalSnapshot.Create(request,
            new CanonicalSnapshotCaptureSections(payload, ImmutablePayloadSharingRegressionTests.State(payload)));
        ImmutablePayload snapshotBytes = new CanonicalSnapshotCodec(3, 16 * 1024 * 1024, 8 * 1024 * 1024)
            .Encode(snapshot);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            invariant = "wire-envelope-commitment-snapshot",
            nativeWireSha256 = StableDigest.Sha256(wire).ToHex(),
            authorityEnvelopeSha256 = encoded.Digest.ToHex(),
            journalCommitmentSha256 = commitment.PrefixDigest.ToHex(),
            snapshotSha256 = snapshotBytes.Digest.ToHex()
        }));
    }

    private static int Egress(ImmutablePayload payload, AuthorityEgressLeaseClaim[] claims)
    {
        int rebuilt = 0;
        var initial = new AuthorityEgressRequest(payload, claims);
        rebuilt += Rebuilt(payload, initial.CanonicalMessage);
        foreach (AuthorityEgressLeaseClaim claim in claims)
        {
            var reservation = new AuthenticatedAuthorityTransportRequest(
                claim.Peer, claim.Binding, claim.LeaseRevision, initial.CanonicalMessage);
            rebuilt += Rebuilt(initial.CanonicalMessage, reservation.CanonicalMessage);
            _retained = reservation;
        }
        var reserved = new AuthorityEgressRequest(initial.CanonicalMessage, claims);
        rebuilt += Rebuilt(initial.CanonicalMessage, reserved.CanonicalMessage);
        // AuthorityDispatchHandoff builds exactly this request. Use the same
        // public constructor here to avoid timing reflection on the wrapper.
        var handedOff = new AuthorityEgressRequest(reserved.CanonicalMessage, claims);
        rebuilt += Rebuilt(reserved.CanonicalMessage, handedOff.CanonicalMessage);
        foreach (AuthorityEgressLeaseClaim claim in claims)
        {
            var dispatch = new AuthenticatedAuthorityTransportRequest(
                claim.Peer, claim.Binding, claim.LeaseRevision, handedOff.CanonicalMessage);
            rebuilt += Rebuilt(handedOff.CanonicalMessage, dispatch.CanonicalMessage);
            var wire = new WirePayload(WirePayloadCategory.Authority, dispatch.CanonicalMessage);
            rebuilt += Rebuilt(dispatch.CanonicalMessage, wire.CanonicalBytes);
            _retained = wire;
        }
        return rebuilt;
    }

    private static int Snapshot(CanonicalSnapshotCaptureRequest request,
        ImmutablePayload native, ImmutablePayload section)
    {
        CanonicalDeterministicSnapshotState state = ImmutablePayloadSharingRegressionTests.State(section);
        var sections = new CanonicalSnapshotCaptureSections(native, state);
        CanonicalSnapshot snapshot = CanonicalSnapshot.Create(request, sections);
        _retained = snapshot;
        return Rebuilt(native, sections.NativeSaveArtifact)
            + Rebuilt(sections.NativeSaveArtifact, snapshot.NativeSaveArtifact)
            + Rebuilt(section, state.SchedulerState) + Rebuilt(section, state.RandomState)
            + Rebuilt(section, state.EntityAllocatorState) + Rebuilt(section, state.LifecycleState)
            + Rebuilt(section, state.NativeSimulationState.Payload)
            + Rebuilt(section, state.SemanticSeals) + Rebuilt(section, state.PendingCommands);
    }

    private static int Rebuilt(ImmutablePayload input, ImmutablePayload output)
        => ReferenceEquals(input, output) ? 0 : 1;

    private static void Measure(string name, int iterations, int payloadBytes, Func<int> operation)
    {
        for (int index = 0; index < Math.Min(iterations, 512); index++) operation();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        int rebuilt = 0;
        var elapsed = Stopwatch.StartNew();
        for (int index = 0; index < iterations; index++) rebuilt += operation();
        elapsed.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            benchmark = name,
            iterations,
            payloadBytes,
            microsecondsPerOperation = elapsed.Elapsed.TotalMilliseconds * 1000 / iterations,
            allocatedBytesPerOperation = (double)allocated / iterations,
            immutablePayloadRebuildsPerOperation = (double)rebuilt / iterations,
            // Each observed rebuild currently does ToArray plus constructor
            // copy and one SHA-256. These are structural counts, not profiler
            // events, and explicitly exclude the initial payload construction.
            redundantPayloadClonesPerOperation = 2.0 * rebuilt / iterations,
            redundantPayloadHashesPerOperation = (double)rebuilt / iterations
        }));
        GC.KeepAlive(_retained);
    }
}
