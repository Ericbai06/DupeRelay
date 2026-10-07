using System.Reflection;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Transport;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class ImmutablePayloadSharingRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS immutable payload sharing regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL immutable payload sharing regression: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        Require(typeof(ImmutablePayload).IsSealed,
            "shared payloads must not permit mutable subclasses");
        byte[] source = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        BitConverter.GetBytes(0x46494e4fu).CopyTo(source, 0);
        byte[] expected = (byte[])source.Clone();
        var payload = new ImmutablePayload(source);
        ImmutableDigest digest = payload.Digest;
        string expectedDigest = digest.ToHex();
        source[17] ^= 0xff;
        payload.ToArray()[19] ^= 0xff;
        digest.ToArray()[0] ^= 0xff;
        Require(payload.ToArray().SequenceEqual(expected) && payload.Digest.ToHex() == expectedDigest,
            "caller input or returned array mutated the immutable payload");

        AuthorityEgressLeaseClaim first = Claim("one");
        AuthorityEgressLeaseClaim second = Claim("two");
        var claims = new[] { first, second };
        var egress = new AuthorityEgressRequest(payload, claims);
        claims[0] = Claim("replacement");
        Require(egress.FrozenRemoteLiveLeases[0].Peer.Equals(first.Peer),
            "payload sharing accidentally weakened the frozen peer-list boundary");
        var handoff = (AuthorityDispatchHandoff)Activator.CreateInstance(typeof(AuthorityDispatchHandoff),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { egress }, null)!;
        var messages = new List<ImmutablePayload> { egress.CanonicalMessage, handoff.Request.CanonicalMessage };
        byte[]? firstWire = null;
        foreach (AuthorityEgressLeaseClaim claim in egress.FrozenRemoteLiveLeases)
        {
            var request = new AuthenticatedAuthorityTransportRequest(
                claim.Peer, claim.Binding, claim.LeaseRevision, handoff.Request.CanonicalMessage);
            var wire = new WirePayload(WirePayloadCategory.Authority, request.CanonicalMessage);
            messages.Add(request.CanonicalMessage);
            messages.Add(wire.CanonicalBytes);
            Require(NativeIngress.TryEncode(wire, out byte[] bytes), "shared authority bytes did not encode");
            if (firstWire == null) firstWire = (byte[])bytes.Clone();
            else Require(firstWire.SequenceEqual(bytes), "peers received different wire bytes");
            bytes[bytes.Length - 1] ^= 0xff;
            wire.CanonicalBytes.ToArray()[21] ^= 0xff;
        }
        foreach (ImmutablePayload message in messages)
            Require(ReferenceEquals(payload, message)
                && message.ToArray().SequenceEqual(expected) && message.Digest.Equals(digest),
                "handoff rebuilt immutable bytes or peer output mutation escaped into another peer");

        VerifyAuthorityFrameValidation(payload);
        VerifySnapshotSharing(payload);
        var empty = new ImmutablePayload(Array.Empty<byte>());
        Throws<ArgumentException>(() => new AuthorityEgressRequest(empty, Array.Empty<AuthorityEgressLeaseClaim>()));
        Throws<ArgumentException>(() => new AuthenticatedAuthorityTransportRequest(
            first.Peer, first.Binding, first.LeaseRevision, empty));
        Throws<ArgumentException>(() => new WirePayload(WirePayloadCategory.Authority, empty));
        Throws<ArgumentException>(() => new NativeSimulationState(1, empty));
        Throws<ArgumentException>(() => new CanonicalSnapshotCaptureSections(empty, State(payload)));
        Throws<ArgumentException>(() => State(empty));
        Throws<ArgumentException>(() => new WirePayload((WirePayloadCategory)999, payload));
        Throws<ArgumentException>(() => new AuthorityEgressRequest(null!, Array.Empty<AuthorityEgressLeaseClaim>()));
    }

    private static void VerifyAuthorityFrameValidation(ImmutablePayload body)
    {
        var prior = new JournalPrefixCommitment(new CanonicalEpochGeneration(1), 0, 0,
            new ImmutableDigest(new byte[32]));
        var envelope = new CanonicalAuthorityEnvelope(ProtocolCompatibility.Current, 1,
            prior.CanonicalGeneration, 1, AuthorityFrameKind.TickStart, prior, 0, body);
        var codec = new AuthorityFrameEnvelopeCodec(1, 1024 * 1024);
        ImmutablePayload encoded = codec.Encode(envelope);
        JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(prior, envelope.Identity, body, 0);
        var frame = new AuthorityFrame(envelope, encoded, commitment);
        Require(ReferenceEquals(envelope.Body, body) && ReferenceEquals(frame.CanonicalBytes, encoded),
            "authority containers recomputed an already immutable payload");
        byte[] tampered = encoded.ToArray();
        tampered[tampered.Length - 1] ^= 0xff;
        Throws<ArgumentException>(() => new AuthorityFrame(envelope, new ImmutablePayload(tampered), commitment));
        Throws<ArgumentException>(() => new AuthorityFrame(envelope, encoded,
            new JournalPrefixCommitment(prior.CanonicalGeneration, 1, 0, new ImmutableDigest(new byte[32]))));
        Require(codec.TryDecode(encoded, out CanonicalAuthorityEnvelope decoded, out _)
            && codec.Encode(decoded).Equals(encoded), "shared frame no longer round trips exactly");
    }

    private static void VerifySnapshotSharing(ImmutablePayload payload)
    {
        CanonicalDeterministicSnapshotState state = State(payload);
        var sections = new CanonicalSnapshotCaptureSections(payload, state);
        CanonicalSnapshot snapshot = CanonicalSnapshot.Create(SnapshotRequest(), sections);
        foreach (ImmutablePayload section in new[] { state.SchedulerState, state.RandomState,
                     state.EntityAllocatorState, state.LifecycleState, state.NativeSimulationState.Payload,
                     state.SemanticSeals, state.PendingCommands, sections.NativeSaveArtifact, snapshot.NativeSaveArtifact })
            Require(ReferenceEquals(payload, section), "snapshot container recopied an immutable section");
        var codec = new CanonicalSnapshotCodec(3, 16 * 1024 * 1024, 8 * 1024 * 1024);
        ImmutablePayload encoded = codec.Encode(snapshot);
        snapshot.NativeSaveArtifact.ToArray()[22] ^= 0xff;
        Require(codec.Encode(snapshot).Equals(encoded), "returned save bytes mutated the captured snapshot");
        Require(codec.TryDecode(encoded, out CanonicalSnapshot decoded, out _)
            && codec.Encode(decoded).Equals(encoded), "shared snapshot sections changed the wire representation");
    }

    internal static CanonicalDeterministicSnapshotState State(ImmutablePayload payload)
        => new(payload, payload, payload, payload, new NativeSimulationState(5, payload), payload, payload);

    internal static CanonicalSnapshotCaptureRequest SnapshotRequest()
    {
        var generation = new CanonicalEpochGeneration(1);
        var digest = new ImmutableDigest(new byte[32]);
        var prefix = new JournalPrefixCommitment(generation, 1, 1, digest);
        return new CanonicalSnapshotCaptureRequest("sharing-fixture", "fixture-build",
            new CommandPrefixAnchor(generation, 1, 1, 1, prefix),
            new ProposalRegistryFingerprint(digest), new SyncRegistryFingerprint(digest));
    }

    internal static AuthorityEgressLeaseClaim Claim(string id)
        => new(new LogicalPeerId(id),
            new ConnectionBinding("connection-" + id, "binding-" + id, new ConnectionGeneration(1), id),
            new PeerLeaseRevision(1));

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
