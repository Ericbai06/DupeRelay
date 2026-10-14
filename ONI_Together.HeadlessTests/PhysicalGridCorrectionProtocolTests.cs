#nullable disable
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class PhysicalGridCorrectionProtocolTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS physical grid correction protocol and boundary recovery"); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL physical grid correction protocol and boundary recovery: " + error); return 1; }
    }
    internal static void Verify()
    {
        var generation = new CanonicalEpochGeneration(9381);
        var identity = new GridSealIdentity(generation, 30, 1, StateHashSealPhase.PostExecution);
        byte[] exact = new byte[35 * 2 * 15]; exact[exact.Length - 1] = 17;
        byte[] drift = (byte[])exact.Clone(); drift[drift.Length - 1] ^= 1;
        var hostGrid = new GridContributor(new PhysicalGridSnapshot(35, 2, exact));
        var hostCollector = new StateHashCollector(new[] { hostGrid }, null);
        var hostSeal = hostCollector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
        var commitment = new JournalPrefixCommitment(generation, 2, 1, Digest(3));
        var completion = new TickCompletionFrame(generation, 30, 1, hostSeal.CombinedDigest, commitment, 1, 1, hostSeal);
        var completionCodec = new TickCompletionFrameCodec(1, 65536);
        var wireCompletion = completionCodec.Encode(completion);
        Require(completionCodec.TryDecode(wireCompletion, out var decoded, out var reason), reason);
        Require(decoded.CorrectionSeal.PhysicalGridManifest.Identity.Equals(identity)
            && decoded.CorrectionSeal.PhysicalGridManifest.Chunks.Count == 2
            && decoded.CorrectionSeal.Entries.Count == 1, "completion lost chunk or domain seals");
        Require(completionCodec.Encode(decoded).Equals(wireCompletion), "completion extension is not canonical");
        Require(!completionCodec.TryDecode(new ImmutablePayload(wireCompletion.ToArray()[..^1]), out _, out _), "truncated completion accepted");
        byte[] inconsistent = wireCompletion.ToArray(); inconsistent[40] ^= 1;
        Require(!completionCodec.TryDecode(new ImmutablePayload(inconsistent), out _, out _), "combined digest inconsistency accepted");
        var noSeal = new TickCompletionFrame(generation, 30, 1, hostSeal.CombinedDigest, commitment, 1, 1);
        Require(completionCodec.TryDecode(completionCodec.Encode(noSeal), out var absent, out _) && absent.CorrectionSeal == null, "absent correction seal changed");
        var localGrid = new GridContributor(new PhysicalGridSnapshot(35, 2, drift));
        var clientCollector = new StateHashCollector(new[] { localGrid }, null);
        clientCollector.ConfigurePhysicalGridRetention(1, false);
        var localSeal = clientCollector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
        Require(localSeal.PhysicalGridManifest.DifferentChunks(hostSeal.PhysicalGridManifest).SequenceEqual(new[] { 1 }), "edge chunk mismatch attribution failed");
        var network = new NetworkFixture(); var exactPort = new ExactPort(localGrid);
        var client = new PhysicalGridCorrectionRuntime(network, network, network, () => exactPort);
        var host = new PhysicalGridCorrectionRuntime(network, network, network);
        client.StartGeneration(generation); host.StartGeneration(generation);
        Require(client.Begin(decoded).Status == ClientStepStatus.Waiting, "client did not hold the completed tick");
        var request = network.Last;
        Require(PhysicalGridCorrectionCodec.TryDecode(request, out var requested) && requested.IsRequest
            && requested.Indices.SequenceEqual(new[] { 1 }), "request did not identify only the divergent chunk");
        Require(NativeIngress.TryDeriveWireCategory(request, out var category) && category == WirePayloadCategory.SessionControl
            && NativeIngress.TryEncode(new WirePayload(category, request), out _), "correction request cannot traverse native framing");
        Require(host.Receive(request, network.PeerIdentity) == SessionControlIngressStatus.Applied, "host rejected exact retained seal");
        var response = network.Last;
        Require(client.Receive(response, network.PeerIdentity) == SessionControlIngressStatus.Rejected, "client accepted a peer as authority");
        Require(client.Receive(response, network.HostIdentity) == SessionControlIngressStatus.Applied, "client rejected authenticated exact response");
        Require(client.Pump(identity, out var corrected).Status == ClientStepStatus.Ready && corrected && exactPort.Writes == 1, "verified fake native transaction did not apply");
        Require(clientCollector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution).CombinedDigest.Equals(decoded.StateHash), "repaired complete state hash differs");
        client.ConfirmVerified();
        Require(!PhysicalGridCorrectionCodec.TryDecode(new ImmutablePayload(request.ToArray().Concat(new byte[] { 0 }).ToArray()), out _), "trailing correction bytes accepted");
        Require(!PhysicalGridCorrectionCodec.TryDecode(new ImmutablePayload(response.ToArray()[..^1]), out _), "truncated patch accepted");
        Throws(() => PhysicalGridCorrectionCodec.Encode(new PhysicalGridCorrectionMessage(identity, new[] { 1, 1 })));
        Throws(() => PhysicalGridCorrectionCodec.Encode(new PhysicalGridCorrectionMessage(identity, new[] { -1 })));
        var stale = new GridSealIdentity(generation, 0, 1, StateHashSealPhase.PostExecution);
        Require(host.Receive(PhysicalGridCorrectionCodec.Encode(new PhysicalGridCorrectionMessage(stale, new[] { 1 })), network.PeerIdentity)
            == SessionControlIngressStatus.Applied, "expired seal did not produce bounded unavailable response");
        Require(PhysicalGridCorrectionCodec.TryDecode(network.Last, out var expired) && !expired.Available && expired.Patches.Count == 0, "expired seal returned unrelated state");
        // The shipping writer must refuse a valid patch until the native frame
        // transaction is proved. Refusal falls back; it never claims success.
        localGrid.Snapshot = new PhysicalGridSnapshot(35, 2, drift);
        clientCollector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
        var unsupported = new PhysicalGridCorrectionRuntime(network, network, network);
        unsupported.StartGeneration(generation);
        Require(unsupported.Begin(decoded).Status == ClientStepStatus.Waiting, "unsupported writer skipped chunk diagnostics");
        Require(host.Receive(network.Last, network.PeerIdentity) == SessionControlIngressStatus.Applied, "host failed second patch response");
        Require(unsupported.Receive(network.Last, network.HostIdentity) == SessionControlIngressStatus.Applied, "unsupported writer failed response admission");
        var fallback = unsupported.Pump(identity, out corrected);
        Require(fallback.IsFailure && !corrected && fallback.FailureCode == ClientFailureCode.StateHashMismatch
            && fallback.Detail.Contains("Native exact-write capability is unavailable"), "shipping writer did not safely request full snapshot");
        var unsafeSeal = new StateHashSeal(generation, 30, 1, StateHashSealPhase.PostExecution, Digest(99), new[] { new StateHashEntry("simulation.behavior/v1", Digest(99)) });
        var unsafeCompletion = new TickCompletionFrame(generation, 30, 1, unsafeSeal.CombinedDigest, commitment, 1, 1, unsafeSeal);
        Require(unsupported.Begin(unsafeCompletion).IsFailure, "unknown domain divergence advanced without full snapshot");
        client.RetireGeneration(); host.RetireGeneration(); unsupported.RetireGeneration();
        VerifyCarrierRetirement();
    }
    private static void VerifyCarrierRetirement()
    {
        var generation = new CanonicalEpochGeneration(9390);
        var identity = new GridSealIdentity(generation, 30, 1, StateHashSealPhase.PostExecution);
        var hostGrid = new GridContributor(new PhysicalGridSnapshot(1, 1, new byte[15]));
        var hostCollector = new StateHashCollector(new[] { hostGrid }, null);
        var hostSeal = hostCollector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
        var completion = new TickCompletionFrame(generation, 30, 1, hostSeal.CombinedDigest,
            new JournalPrefixCommitment(generation, 2, 1, Digest(3)), 1, 1, hostSeal);
        byte[] drift = new byte[15]; drift[0] = 1;
        var local = new GridContributor(new PhysicalGridSnapshot(1, 1, drift));
        var collector = new StateHashCollector(new[] { local }, null); collector.ConfigurePhysicalGridRetention(1, false);
        collector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
        var network = new NetworkFixture(); var writer = new ExactPort(local);
        var client = new PhysicalGridCorrectionRuntime(network, network, network, () => writer);
        var host = new PhysicalGridCorrectionRuntime(network, network, network);
        client.StartGeneration(generation); host.StartGeneration(generation);
        var firstIdentity = network.HostIdentity; var firstConnection = network.HostConnection;
        Require(client.Begin(completion).Status == ClientStepStatus.Waiting, "first carrier did not start request");
        Require(host.Receive(network.Last, network.PeerIdentity) == SessionControlIngressStatus.Applied, "first carrier response failed");
        var firstResponse = network.Last;
        Require(client.Receive(firstResponse, firstIdentity) == SessionControlIngressStatus.Applied, "first response not cached");
        network.HostIdentity = new TrustedTransportIdentity(1, true, 2, 1); network.HostConnection = new object();
        Require(client.Pump(identity, out bool corrected).IsFailure && !corrected && writer.Writes == 0,
            "cached response from retired carrier changed native state");
        client.StartGeneration(generation);
        Require(client.Begin(completion).Status == ClientStepStatus.Waiting, "fresh carrier could not start a fresh request");
        Require(host.Receive(network.Last, network.PeerIdentity) == SessionControlIngressStatus.Applied, "second carrier response failed");
        var secondResponse = network.Last;
        var secondIdentity = network.HostIdentity; var secondConnection = network.HostConnection;
        network.HostIdentity = new TrustedTransportIdentity(1, true, 3, 1); network.HostConnection = new object();
        Require(client.Receive(secondResponse, network.HostIdentity) == SessionControlIngressStatus.Rejected,
            "replacement current carrier supplied a response for an old request");
        network.HostIdentity = secondIdentity; network.HostConnection = secondConnection;
        Require(client.Receive(firstResponse, firstIdentity) == SessionControlIngressStatus.Rejected, "late response from old carrier was accepted");
        client.CarrierRetired(network, secondIdentity);
        Require(client.Receive(secondResponse, secondIdentity) == SessionControlIngressStatus.Rejected, "carrier retirement retained pending response state");
        client.StartGeneration(generation);
        Require(client.Begin(completion).Status == ClientStepStatus.Waiting, "retired attempt contaminated next session with same tick identity");
        client.RetireGeneration();
        Require(client.Receive(secondResponse, secondIdentity) == SessionControlIngressStatus.Rejected,
            "retired generation admitted late chunks");
        Require(client.Begin(completion).IsFailure, "retired generation started another correction");
        client.StartGeneration(generation);
        Require(client.Begin(completion).Status == ClientStepStatus.Waiting, "reactivated generation did not start cleanly");
        typeof(PhysicalGridCorrectionRuntime).GetField("_started", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(client, System.Diagnostics.Stopwatch.GetTimestamp() - 11L * System.Diagnostics.Stopwatch.Frequency);
        Require(client.Pump(identity, out corrected).IsFailure && !corrected && writer.Writes == 0,
            "missing patch response remained waiting indefinitely");
        client.RetireGeneration();
        // Future exact native ports can re-enter session lifecycle callbacks.
        // A completed write/readback may not release the tick after retirement.
        foreach (bool retireGeneration in new[] { true, false })
        {
            local.Snapshot = new PhysicalGridSnapshot(1, 1, drift);
            collector.Collect(generation, 30, 1, StateHashSealPhase.PostExecution);
            client.StartGeneration(generation);
            writer.AfterWrite = retireGeneration
                ? () => client.RetireGeneration()
                : () => client.CarrierRetired(network, network.HostIdentity);
            int writesBefore = writer.Writes;
            Require(client.Begin(completion).Status == ClientStepStatus.Waiting, "reentrant recovery did not start");
            Require(host.Receive(network.Last, network.PeerIdentity) == SessionControlIngressStatus.Applied, "reentrant response failed");
            Require(client.Receive(network.Last, network.HostIdentity) == SessionControlIngressStatus.Applied, "reentrant response admission failed");
            var interrupted = client.Pump(identity, out corrected);
            Require(interrupted.IsFailure && !corrected && writer.Writes == writesBefore + 1,
                "native callback retirement released a completed tick");
            Require(client.Pump(identity, out corrected).IsFailure && !corrected,
                "retired native callback could later release the tick");
            client.RetireGeneration();
        }
        writer.AfterWrite = null; host.RetireGeneration();
    }
    private static ImmutableDigest Digest(byte value) => new(Enumerable.Repeat(value, 32).ToArray());
    private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    private static void Throws(Action action) { try { action(); } catch (ArgumentException) { return; } throw new InvalidOperationException("invalid correction accepted"); }
    private sealed class GridContributor : IPhysicalGridSnapshotContributor
    {
        public PhysicalGridSnapshot Snapshot;
        public GridContributor(PhysicalGridSnapshot snapshot) { Snapshot = snapshot; }
        public string ContributorId => "native.physical-grid/v1";
        public PhysicalGridSnapshot CapturePhysicalGrid() => Snapshot;
        public ImmutablePayload CaptureCanonicalState() => Snapshot.CaptureLegacyCanonicalState();
    }
    private sealed class ExactPort : IPhysicalGridCorrectionPort
    {
        private readonly GridContributor _grid; public int Writes;
        public Action AfterWrite;
        public ExactPort(GridContributor grid) { _grid = grid; }
        public bool TryApplyAtBoundary(GridSealIdentity identity, IReadOnlyList<GridChunkPatch> patches, out string reason)
        {
            var cells = _grid.Snapshot.ToArray(); int width = _grid.Snapshot.Width, height = _grid.Snapshot.Height;
            foreach (var patch in patches)
            {
                int columns = (width + 31) / 32, x = patch.Index % columns * 32, y = patch.Index / columns * 32;
                int w = Math.Min(32, width - x), h = Math.Min(32, height - y); byte[] body = patch.Cells.ToArray();
                for (int row = 0; row < h; row++) Buffer.BlockCopy(body, row * w * 15, cells, ((y + row) * width + x) * 15, w * 15);
            }
            _grid.Snapshot = new PhysicalGridSnapshot(width, height, cells); Writes++; AfterWrite?.Invoke(); reason = null; return true;
        }
        public PhysicalGridSnapshot CaptureAtBoundary(GridSealIdentity identity) => _grid.Snapshot;
    }
    private sealed class NetworkFixture : INativeCarrierDirectory, INativeTransportSender, ITrustedTransportBindingResolver, IAuthenticatedTransportDirectory
    {
        public TrustedTransportIdentity HostIdentity = new(1, true, 1, 1);
        public readonly TrustedTransportIdentity PeerIdentity = new(2, false, 1, 1);
        public ImmutablePayload Last;
        public object HostConnection = new object();
        private TrustedTransportBinding Bind(TrustedTransportIdentity identity) => new(identity, new ConnectionBinding("connection", "binding", new ConnectionGeneration(identity.ConnectionGeneration), identity.AuthenticatedSenderId.ToString()));
        private AuthenticatedTransportConnection Auth(TrustedTransportIdentity identity) => new(identity, Bind(identity).Connection, identity.SenderIsHost ? HostConnection : this);
        public bool TryResolveClientHostCarrier(out NativeTransportCarrier carrier) { carrier = new(HostIdentity, HostConnection); return true; }
        public bool TryResolveHostPeerCarrier(TrustedTransportIdentity source, out NativeTransportCarrier carrier) { carrier = new(PeerIdentity, this); return ReferenceEquals(source, PeerIdentity); }
        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload) { Last = payload.CanonicalBytes; return NativeTransportSendResult.Published; }
        public bool TryResolveClientHost(TrustedTransportIdentity source, out TrustedTransportBinding binding) { binding = Bind(HostIdentity); return ReferenceEquals(source, HostIdentity); }
        public bool TryResolveHostPeer(TrustedTransportIdentity source, out TrustedTransportBinding binding) { binding = Bind(PeerIdentity); return ReferenceEquals(source, PeerIdentity); }
        public bool TryResolveClientHost(out AuthenticatedTransportConnection host) { host = Auth(HostIdentity); return true; }
        public bool TryResolveHostPeer(TrustedTransportIdentity source, out AuthenticatedTransportConnection peer) { peer = Auth(PeerIdentity); return ReferenceEquals(source, PeerIdentity); }
        public bool TryResolveHostPeer(LogicalPeerId peer, ConnectionBinding binding, out AuthenticatedTransportConnection connection) { connection = null; return false; }
        public bool TryResolveHostPeer(AuthorityPeerTarget target, out AuthenticatedTransportConnection connection) { connection = null; return false; }
    }
}
