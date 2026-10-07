using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class RoomReloadProtocolTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS room reload protocol and quorum");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL room reload protocol and quorum: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        VerifyCodecRoundTripAndBounds();
        VerifyMalformedPackets();
        VerifyIdentityValidation();
        VerifyQuorum(3);
        VerifyQuorum(5);
        VerifyStaleIdentityAndPeerRejection();
        VerifyMembershipAndDeadline();
    }

    private static void VerifyCodecRoundTripAndBounds()
    {
        var codec = new RoomReloadCodec();
        ImmutablePayload snapshot = SnapshotBytes();
        RoomReloadIdentity identity = Identity(snapshot);
        Require(RoomReloadCodec.MaximumPacketBytes + RoomReloadCodec.NativeEnvelopeBytes == WirePayload.MaximumPayloadBytes,
            "room reload wire bound must match the carrier bound");
        foreach (RoomReloadPacketKind kind in Enum.GetValues<RoomReloadPacketKind>())
        {
            RoomReloadPacket packet = RoomReloadPacket.Create(kind, identity,
                kind == RoomReloadPacketKind.Snapshot ? snapshot : null,
                kind == RoomReloadPacketKind.Failure ? "世界恢复失败" : null);
            ImmutablePayload encoded = codec.Encode(packet);
            Require(RoomReloadCodec.IsRoomReload(encoded), "reload packet must have its own discriminator");
            Require(!SnapshotTransferCodec.HasMagic(encoded), "reload envelope must not collide with initial join transfer");
            Require(codec.TryDecode(encoded, out RoomReloadPacket decoded, out string failure), failure);
            Require(decoded.Kind == kind && decoded.Identity.Equals(identity)
                && decoded.Identity.GetHashCode() == identity.GetHashCode()
                && decoded.Reason == packet.Reason && Equals(decoded.SnapshotBytes, packet.SnapshotBytes),
                "reload roundtrip changed immutable identity or body");
            Require(codec.Encode(decoded).Equals(encoded), "reload encoding must be canonical");
            WirePayloadCategory category = kind == RoomReloadPacketKind.Snapshot
                ? WirePayloadCategory.SnapshotTransfer : WirePayloadCategory.SessionControl;
            Require(NativeIngress.TryDeriveWireCategory(encoded, out WirePayloadCategory derived) && derived == category
                && NativeIngress.TryEncode(new WirePayload(category, encoded), out _),
                "reload packet must traverse its actual native framing category");
            Require(!NativeIngress.TryEncode(new WirePayload(category == WirePayloadCategory.SnapshotTransfer
                ? WirePayloadCategory.SessionControl : WirePayloadCategory.SnapshotTransfer, encoded), out _),
                "reload packet accepted a forged category");
        }
        RoomReloadPacket bounded = RoomReloadPacket.Create(RoomReloadPacketKind.Failure,
            identity, reason: new string('x', RoomReloadCodec.MaximumReasonBytes));
        Require(codec.TryDecode(codec.Encode(bounded), out _, out _), "maximum bounded failure reason must be accepted");
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Failure,
            identity, reason: new string('x', RoomReloadCodec.MaximumReasonBytes + 1)));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Failure,
            identity, reason: new string('界', 171)));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Failure, identity));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Loaded, identity, snapshot));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Loaded, identity, reason: "extra"));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot, identity));
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot, identity,
            new ImmutablePayload(new byte[] { 1, 2, 3 })));
        byte[] maximumBytes = new byte[RoomReloadCodec.MaximumPacketBytes - codec.Encode(
            RoomReloadPacket.Create(RoomReloadPacketKind.Prepared, identity)).Length - sizeof(int)];
        var maximumSnapshot = new ImmutablePayload(maximumBytes);
        ImmutablePayload maximumPacket = codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot,
            Identity(maximumSnapshot), maximumSnapshot));
        Require(maximumPacket.Length == WirePayload.MaximumPayloadBytes - RoomReloadCodec.NativeEnvelopeBytes
            && codec.TryDecode(maximumPacket, out _, out _)
            && NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.SnapshotTransfer, maximumPacket), out byte[] maximumNative)
            && maximumNative.Length == WirePayload.MaximumPayloadBytes, "exact native wire bound must be accepted");
        var oversizedSnapshot = new ImmutablePayload(new byte[maximumBytes.Length + 1]);
        Throws<ArgumentException>(() => RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot,
            Identity(oversizedSnapshot), oversizedSnapshot));
    }

    private static void VerifyMalformedPackets()
    {
        var codec = new RoomReloadCodec();
        ImmutablePayload snapshot = SnapshotBytes();
        RoomReloadIdentity identity = Identity(snapshot);
        byte[] prepare = codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Prepare, identity)).ToArray();
        byte[] transfer = codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Snapshot, identity, snapshot)).ToArray();
        for (int length = 0; length < prepare.Length; length++)
            Reject(codec, prepare.Take(length).ToArray(), "truncated identity accepted");
        Reject(codec, prepare.Concat(new byte[] { 0 }).ToArray(), "ack trailing byte accepted");
        Reject(codec, transfer.Concat(new byte[] { 0 }).ToArray(), "snapshot trailing byte accepted");
        Reject(codec, transfer.Take(transfer.Length - 1).ToArray(), "truncated snapshot accepted");
        Reject(codec, new byte[RoomReloadCodec.MaximumPacketBytes + 1], "oversized packet accepted");
        byte[] corrupt = (byte[])prepare.Clone();
        corrupt[0] ^= 1;
        Reject(codec, corrupt, "wrong magic accepted");
        corrupt = (byte[])prepare.Clone();
        corrupt[4] = 2;
        Reject(codec, corrupt, "unsupported version accepted");
        corrupt = (byte[])prepare.Clone();
        corrupt[8] = 255;
        Reject(codec, corrupt, "unknown packet kind accepted");
        corrupt = (byte[])prepare.Clone();
        BitConverter.GetBytes(RoomReloadCodec.SnapshotMagic).CopyTo(corrupt, 0);
        Reject(codec, corrupt, "snapshot magic on control packet accepted");
        corrupt = (byte[])transfer.Clone();
        BitConverter.GetBytes(RoomReloadCodec.ControlMagic).CopyTo(corrupt, 0);
        Reject(codec, corrupt, "control magic on snapshot packet accepted");
        corrupt = (byte[])transfer.Clone();
        corrupt[corrupt.Length - 1] ^= 1;
        Reject(codec, corrupt, "snapshot digest mismatch accepted");
        foreach (int length in new[] { -1, 0, int.MaxValue })
        {
            corrupt = (byte[])transfer.Clone();
            BitConverter.GetBytes(length).CopyTo(corrupt, prepare.Length);
            Reject(codec, corrupt, "invalid snapshot length accepted");
        }
        byte[] failure = codec.Encode(RoomReloadPacket.Create(RoomReloadPacketKind.Failure,
            identity, reason: "x")).ToArray();
        failure[failure.Length - 1] = 0xff;
        Reject(codec, failure, "malformed UTF-8 accepted");
        Require(!RoomReloadCodec.IsRoomReload(new ImmutablePayload(new byte[3])), "short discriminator must be safe");
    }

    private static void VerifyIdentityValidation()
    {
        ImmutablePayload snapshot = SnapshotBytes();
        RoomReloadIdentity identity = Identity(snapshot);
        Throws<ArgumentException>(() => Copy(identity, operation: "not-a-guid"));
        Throws<ArgumentException>(() => Copy(identity, operation: Guid.Empty.ToString("N")));
        Throws<ArgumentException>(() => Copy(identity, operation: identity.OperationId.ToUpperInvariant()));
        Throws<ArgumentOutOfRangeException>(() => Copy(identity, round: 0));
        Throws<ArgumentOutOfRangeException>(() => Copy(identity, tick: -1));
        Throws<ArgumentOutOfRangeException>(() => Copy(identity, sequence: -1));
        Throws<ArgumentException>(() => Copy(identity, stateHash: StateHashCadence.Unsealed));
        Throws<ArgumentException>(() => Copy(identity, commitment: new JournalPrefixCommitment(
            new CanonicalEpochGeneration(2), 8, identity.Sequence, identity.RequiredCommitment.PrefixDigest)));
        Throws<ArgumentException>(() => Copy(identity, commitment: new JournalPrefixCommitment(
            identity.CanonicalGeneration, 8, identity.Sequence + 1, identity.RequiredCommitment.PrefixDigest)));
    }

    private static void VerifyQuorum(int count)
    {
        RoomReloadIdentity identity = Identity(SnapshotBytes());
        string[] peers = Enumerable.Range(1, count).Select(index => "client-" + index).ToArray();
        var quorum = new RoomReloadQuorum(identity, peers, 10, 20);
        Require(!quorum.MarkLoaded(peers[0], identity) && !quorum.MarkHostLoaded(identity)
            && !quorum.BeginSnapshotTransfer() && !quorum.BeginRelease(), "stage barriers must reject out-of-order acknowledgements");
        foreach (string peer in peers.Take(count - 1)) Require(quorum.MarkPrepared(peer, identity), "prepare missing");
        Require(!quorum.AllPrepared && !quorum.BeginSnapshotTransfer(), "partial prepare quorum advanced snapshot transfer");
        Require(quorum.MarkPrepared(peers.Last(), identity) && quorum.AllPrepared && quorum.BeginSnapshotTransfer(),
            "full prepared quorum must permit snapshot transfer");
        foreach (string peer in peers.Take(count - 1)) Require(quorum.MarkLoaded(peer, identity), "load missing");
        Require(quorum.MarkHostLoaded(identity) && !quorum.CanRelease && !quorum.BeginRelease(),
            "host plus partial client loads released the room");
        Require(quorum.MarkLoaded(peers.Last(), identity) && quorum.CanRelease && quorum.BeginRelease(),
            "host and every client loaded must permit release");
        Require(!quorum.IsComplete, "sending release is not confirmation that every peer received it");
        foreach (string peer in peers.Take(count - 1)) Require(quorum.MarkReleased(peer, identity), "release missing");
        Require(!quorum.IsComplete, "partial release acknowledgement completed the round");
        Require(quorum.MarkReleased(peers.Last(), identity) && quorum.IsComplete, "full release quorum must complete");
        Require(quorum.MarkPrepared(peers[0], identity) && quorum.MarkLoaded(peers[0], identity)
            && quorum.MarkReleased(peers[0], identity), "duplicate acknowledgements must be idempotent");
        Require(!quorum.HasTimedOut(31), "completed round must not retroactively time out");
    }

    private static void VerifyStaleIdentityAndPeerRejection()
    {
        RoomReloadIdentity identity = Identity(SnapshotBytes());
        var quorum = new RoomReloadQuorum(identity, new[] { "a" }, 0, 10);
        Require(!quorum.MarkPrepared("uninvited", identity), "unknown peer counted toward barrier");
        RoomReloadIdentity[] stale =
        {
            Copy(identity, operation: "abcdef1234567890abcdef1234567890"), Copy(identity, round: 2),
            Copy(identity, generation: 2, commitment: new JournalPrefixCommitment(new CanonicalEpochGeneration(2),
                identity.RequiredCommitment.FrameOrdinal, identity.Sequence, identity.RequiredCommitment.PrefixDigest)),
            Copy(identity, snapshotGeneration: 2), Copy(identity, tick: 31),
            Copy(identity, sequence: 9, commitment: new JournalPrefixCommitment(identity.CanonicalGeneration,
                identity.RequiredCommitment.FrameOrdinal, 9, identity.RequiredCommitment.PrefixDigest)),
            Copy(identity, stateHash: StableDigest.Sha256(new byte[] { 91 })),
            Copy(identity, commitment: new JournalPrefixCommitment(identity.CanonicalGeneration,
                identity.RequiredCommitment.FrameOrdinal + 1, identity.Sequence, identity.RequiredCommitment.PrefixDigest)),
            Copy(identity, commitment: new JournalPrefixCommitment(identity.CanonicalGeneration,
                identity.RequiredCommitment.FrameOrdinal, identity.Sequence, StableDigest.Sha256(new byte[] { 92 }))),
            Copy(identity, snapshotDigest: StableDigest.Sha256(new byte[] { 93 }))
        };
        foreach (RoomReloadIdentity wrong in stale)
            Require(!identity.Equals(wrong) && !quorum.MarkPrepared("a", wrong), "nonmatching reload identity counted as prepared");
        Require(quorum.MarkPrepared("a", identity) && quorum.BeginSnapshotTransfer(), "correct prepare rejected");
        foreach (RoomReloadIdentity wrong in stale)
            Require(!quorum.MarkLoaded("a", wrong) && !quorum.MarkHostLoaded(wrong), "stale identity counted as loaded");
        Require(quorum.MarkLoaded("a", identity) && !quorum.CanRelease,
            "clients alone must not release a host that has not loaded");
        quorum.MarkHostLoaded(identity);
        quorum.BeginRelease();
        foreach (RoomReloadIdentity wrong in stale)
            Require(!quorum.MarkReleased("a", wrong), "stale identity counted as released");
    }

    private static void VerifyMembershipAndDeadline()
    {
        RoomReloadIdentity identity = Identity(SnapshotBytes());
        var quorum = new RoomReloadQuorum(identity, new[] { "a", "b", "c" }, 50, 10);
        quorum.MarkPrepared("a", identity);
        quorum.MarkPrepared("b", identity);
        Require(!quorum.AllPrepared && !quorum.RemoveAuthenticatedMember("unknown"), "missing client must remain expected");
        Require(quorum.RemoveAuthenticatedMember("c") && quorum.ParticipantCount == 2
            && quorum.AllPrepared && !quorum.MarkPrepared("c", identity), "authenticated removal must drop exactly one participant");
        quorum.BeginSnapshotTransfer();
        quorum.MarkHostLoaded(identity);
        quorum.MarkLoaded("a", identity);
        Require(!quorum.HasTimedOut(59.99) && quorum.MarkPrepared("a", identity)
            && !quorum.CanRelease && quorum.DeadlineSeconds == 60,
            "duplicate traffic extended timeout or waived missing load");
        Require(quorum.HasTimedOut(60) && quorum.HasTimedOut(51)
            && !quorum.MarkLoaded("b", identity) && !quorum.RemoveAuthenticatedMember("b")
            && !quorum.BeginRelease() && !quorum.IsComplete, "timeout must latch and fail closed");
        Throws<ArgumentException>(() => new RoomReloadQuorum(identity, new[] { "a", "a" }, 0, 1));
        Throws<ArgumentException>(() => new RoomReloadQuorum(identity,
            Enumerable.Range(0, 33).Select(index => index.ToString()), 0, 1));
        Throws<ArgumentOutOfRangeException>(() => new RoomReloadQuorum(identity, new[] { "a" }, 0, double.NaN));
        Throws<ArgumentOutOfRangeException>(() => quorum.HasTimedOut(double.PositiveInfinity));
    }

    private static ImmutablePayload SnapshotBytes()
    {
        var generation = new CanonicalEpochGeneration(1);
        var digest = StableDigest.Sha256(new byte[] { 1 });
        var anchor = new CommandPrefixAnchor(generation, 30, 8, 8,
            new JournalPrefixCommitment(generation, 8, 8, digest));
        var request = new CanonicalSnapshotCaptureRequest("room-reload", "test-build", anchor,
            new ProposalRegistryFingerprint(digest), new SyncRegistryFingerprint(digest));
        var payload = new ImmutablePayload(new byte[] { 1, 2, 3 });
        var state = new CanonicalDeterministicSnapshotState(payload, payload, payload, payload,
            new NativeSimulationState(5, payload), payload, payload);
        CanonicalSnapshot snapshot = CanonicalSnapshot.Create(request, new CanonicalSnapshotCaptureSections(payload, state));
        return new CanonicalSnapshotCodec(3, 1024 * 1024, 512 * 1024).Encode(snapshot);
    }

    private static RoomReloadIdentity Identity(ImmutablePayload snapshot)
        => new RoomReloadIdentity("0123456789abcdef0123456789abcdef", 1,
            new CanonicalEpochGeneration(1), new SnapshotGeneration(1), 30, 8,
            StableDigest.Sha256(new byte[] { 1 }), new JournalPrefixCommitment(new CanonicalEpochGeneration(1),
                8, 8, StableDigest.Sha256(new byte[] { 2 })), snapshot.Digest);

    private static RoomReloadIdentity Copy(RoomReloadIdentity source, string? operation = null,
        long? round = null, long? generation = null, long? snapshotGeneration = null,
        long? tick = null, long? sequence = null, ImmutableDigest? stateHash = null,
        JournalPrefixCommitment? commitment = null, ImmutableDigest? snapshotDigest = null)
        => new RoomReloadIdentity(operation ?? source.OperationId, round ?? source.Round,
            new CanonicalEpochGeneration(generation ?? source.CanonicalGeneration.Value),
            new SnapshotGeneration(snapshotGeneration ?? source.SnapshotGeneration.Value), tick ?? source.Tick,
            sequence ?? source.Sequence, stateHash ?? source.StateHash,
            commitment ?? source.RequiredCommitment, snapshotDigest ?? source.SnapshotDigest);

    private static void Reject(RoomReloadCodec codec, byte[] bytes, string detail)
    {
        Require(!codec.TryDecode(new ImmutablePayload(bytes), out RoomReloadPacket packet, out string failure)
            && packet == null && !string.IsNullOrWhiteSpace(failure), detail);
    }

    private static void Throws<T>(Action action) where T : Exception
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
