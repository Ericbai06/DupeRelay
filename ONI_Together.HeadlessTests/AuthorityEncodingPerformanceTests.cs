using System.Reflection;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Client.Syncing;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.HeadlessTests;

internal static class AuthorityEncodingPerformanceTests
{
    internal static readonly CanonicalEpochGeneration Generation = new(7);
    internal static readonly AuthorityFrameEnvelopeCodec Codec = new(1, 1024 * 1024);
    internal static JournalPrefixCommitment Initial(byte digestByte = 0)
        => new(Generation, 0, 0, new ImmutableDigest(Enumerable.Repeat(digestByte, 32).ToArray()));
    internal static TickStartFrame Start() => new(Generation, 1, 0, 1, 1, new CanonicalNativeStepPlan(1, 0.05f));
    internal static TickStartFrameCodec StartCodec() => new(1, 1024 * 1024);
    internal static CanonicalAuthorityEnvelope Envelope(ImmutablePayload body,
        JournalPrefixCommitment? prior = null, AuthorityFrameKind kind = AuthorityFrameKind.TickStart, int schema = 1)
    {
        prior ??= Initial();
        return new CanonicalAuthorityEnvelope(ProtocolCompatibility.Current, schema, Generation,
            prior.FrameOrdinal + 1, kind, prior, prior.LastPublishedCommandSequence, body);
    }
    internal static JournalPrefixCommitment OriginalAppend(CanonicalAuthorityEnvelope envelope)
        => JournalCommitmentCodec.Append(envelope.PriorJournalCommitment, envelope.Identity,
            envelope.Body, envelope.LastPublishedCommandSequence);
    internal static SyncRegistry Registry()
    {
        var builder = new SyncRegistryBuilder();
        new CanonicalControlRegistrationSource(new CanonicalControlExecutionSlot()).Register(builder);
        return builder.Freeze();
    }
    internal static AuthorityFrameDecoder Decoder() => new(new ClientAuthorityCodecSet(
        CanonicalWireProtocol.CreateCommandCodec(), new ClientAuthorityTickCodecs(StartCodec(),
            new TickCompletionFrameCodec(1, 1024 * 1024)), Codec), Registry());
    internal static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException(message);
    }

    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS authority encoding cache and strict validation"); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Verify()
    {
        BytesAndCommitmentsRemainExact();
        GoldenBytesAndCommitmentsMatchProtocol14();
        ExternalValuesCannotPoisonCaches();
        CodecBoundariesStillApplyAfterCaching();
        MalformedAndConflictingNetworkInputsFailClosed();
        CachedCommitmentStillRequiresTheCurrentPrior();
        ConcurrentReadersPublishOneImmutableResult();
    }

    private static void BytesAndCommitmentsRemainExact()
    {
        foreach (AuthorityFrameKind kind in Enum.GetValues<AuthorityFrameKind>())
        {
            var envelope = Envelope(new ImmutablePayload(new byte[] { 1, 2, 3, 4 }), kind: kind);
            ImmutablePayload bytes = Codec.Encode(envelope);
            JournalPrefixCommitment expected = OriginalAppend(envelope);
            Require(expected.Equals(JournalCommitmentCodec.Append(envelope)), "cached commitment differs from original append");
            var independentlySupplied = new ImmutablePayload(bytes.ToArray());
            var frame = new AuthorityFrame(envelope, independentlySupplied, expected);
            Require(ReferenceEquals(frame.CanonicalBytes, Codec.Encode(envelope)),
                "validated frame retained a duplicate canonical payload");
            Require(bytes.Equals(frame.CanonicalBytes), "frame changed supplied canonical bytes");
            Require(Codec.TryDecode(bytes, out CanonicalAuthorityEnvelope decoded, out _), "valid envelope did not decode");
            Require(Codec.Encode(decoded).Equals(bytes), "decode/reencode changed canonical bytes");
            Require(OriginalAppend(decoded).Equals(expected), "decode changed journal commitment");
            var restored = new AuthorityFrame(decoded, independentlySupplied, expected);
            Require(restored.CanonicalBytes.Equals(bytes) && restored.Commitment.Equals(expected),
                "restored frame failed exact bytes and commitment validation");
            byte[] exposed = bytes.ToArray();
            exposed[0] ^= 0xff;
            byte[] exposedBody = envelope.Body.ToArray();
            exposedBody[0] ^= 0xff;
            Require(Codec.Encode(envelope).Equals(independentlySupplied), "caller mutated cached storage");
        }
    }

    private static void GoldenBytesAndCommitmentsMatchProtocol14()
    {
        // Protocol 14 reference vectors were calculated independently with Python
        // struct.pack little-endian header/body encoding and hashlib.sha256.
        // The same reference first reproduced every original Protocol 13 vector;
        // only the protocol int32 at byte offset 4 (and nested TickStart offset 4)
        // changed. Prefix commitment remains SHA256(zero[32] || full wire).
        Require(ProtocolCompatibility.Current == 14, "golden vectors target Protocol 14");
        var vectors = new[]
        {
            (32, "fa7548f3779bf49e03f7407f1623d4dce5b15e44b3c6d4f2aa8406e0e39455ab", "ac68114f12d50b45367589c2b478165b190ddfa118834ddae18f72ffa000cd73"),
            (4096, "3f752fcc779d5db7c3f2b976f03c362e603d8164c2eddbd88ad06de89b121ea5", "fedd2ede1584ad0a3f86796866e523d53c0ace5eb8a11ce14d8c824e289cb827"),
            (65536, "a91d156611adde4023e02c6f58e2ae231978c096a8d9a49840603047712a5e87", "6ed942cc4aec0edd10cfd444222dc5663a147c3364c4006bf81aade91dde246e")
        };
        foreach (var (length, wireDigest, commitmentDigest) in vectors)
        {
            var envelope = Envelope(new ImmutablePayload(Enumerable.Range(0, length).Select(i => (byte)(i * 17)).ToArray()));
            Require(Codec.Encode(envelope).Digest.ToHex() == wireDigest, "golden authority wire digest changed");
            Require(JournalCommitmentCodec.Append(envelope).PrefixDigest.ToHex() == commitmentDigest,
                "golden authority commitment changed");
        }
        AuthorityFrame frame = AuthorityEncodingBenchmarks.Factory()(Start(), StartCodec().Encode(Start()));
        Require(frame.FrameDigest.ToHex() == "cd854b7b4778df6e107c2025a94d73aea37d00383741fb05bb9f1be0a02b653b"
            && frame.Commitment.PrefixDigest.ToHex() == "03b266aee071907bee65d9095dd0040b1beef59b50c73a0b8e1f7f3ffb724b4d",
            "production factory bytes or commitment changed");
    }

    private static void ExternalValuesCannotPoisonCaches()
    {
        var envelope = Envelope(StartCodec().Encode(Start()));
        ImmutablePayload bytes = Codec.Encode(envelope);
        JournalPrefixCommitment expected = OriginalAppend(envelope);
        foreach (JournalPrefixCommitment invalid in new[]
        {
            new JournalPrefixCommitment(new CanonicalEpochGeneration(8), expected.FrameOrdinal,
                expected.LastPublishedCommandSequence, expected.PrefixDigest),
            new JournalPrefixCommitment(Generation, expected.FrameOrdinal + 1,
                expected.LastPublishedCommandSequence, expected.PrefixDigest),
            new JournalPrefixCommitment(Generation, expected.FrameOrdinal,
                expected.LastPublishedCommandSequence + 1, expected.PrefixDigest),
            new JournalPrefixCommitment(Generation, expected.FrameOrdinal,
                expected.LastPublishedCommandSequence, new ImmutableDigest(new byte[32]))
        }) Throws(() => new AuthorityFrame(envelope, bytes, invalid), "invalid commitment was accepted");
        byte[] changed = bytes.ToArray();
        changed[^1] ^= 1;
        Throws(() => new AuthorityFrame(envelope, new ImmutablePayload(changed), expected),
            "wrong exact bytes were accepted after cache warmup");
        // Simulate a digest collision at the external input boundary. Equal
        // hashes must never replace the exact-byte comparison in AuthorityFrame.
        var sameDigestDifferentBytes = new ImmutablePayload(changed);
        typeof(ImmutablePayload).GetField("<Digest>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(sameDigestDifferentBytes, bytes.Digest);
        Throws(() => new AuthorityFrame(envelope, sameDigestDifferentBytes, expected),
            "matching content digest bypassed the full exact-byte comparison");
        var correct = new AuthorityFrame(envelope, bytes, expected);
        Require(correct.Commitment.Equals(expected), "rejected external value poisoned cache");

        // A fresh envelope has no cached verdict from any previous attempt.
        var fresh = Envelope(envelope.Body);
        Throws(() => new AuthorityFrame(fresh, new ImmutablePayload(changed), expected),
            "wrong exact bytes were accepted before cache warmup");
        Require(new AuthorityFrame(fresh, bytes, expected).Commitment.Equals(expected),
            "first rejected input poisoned a fresh envelope");
    }

    private static void CodecBoundariesStillApplyAfterCaching()
    {
        var envelope = Envelope(StartCodec().Encode(Start()));
        ImmutablePayload bytes = Codec.Encode(envelope);
        Throws(() => new AuthorityFrameEnvelopeCodec(2, 1024 * 1024).Encode(envelope),
            "cached encoding bypassed schema compatibility");
        Throws(() => new AuthorityFrameEnvelopeCodec(1, bytes.Length - 1).Encode(envelope),
            "cached encoding bypassed maximum size");
        Require(new AuthorityFrameEnvelopeCodec(1, bytes.Length).Encode(envelope).Equals(bytes),
            "exact maximum size was rejected");
        var otherSchema = Envelope(envelope.Body, schema: 2);
        ImmutablePayload schema2 = new AuthorityFrameEnvelopeCodec(2, 1024 * 1024).Encode(otherSchema);
        Require(!schema2.Equals(bytes), "different schemas shared an encoding");
        Throws(() => Codec.Encode(otherSchema), "schema-2 cache contaminated schema-1 codec");
        Require(!new AuthorityFrameEnvelopeCodec(1, bytes.Length - 1).TryDecode(bytes, out _, out _),
            "decode bypassed maximum size");
        Require(!Codec.TryDecode(schema2, out _, out _), "decode bypassed schema compatibility");
        var differentPrior = Envelope(envelope.Body, Initial(9));
        Require(!Codec.Encode(differentPrior).Equals(bytes)
            && !JournalCommitmentCodec.Append(differentPrior).Equals(JournalCommitmentCodec.Append(envelope)),
            "cache was keyed by body alone instead of full immutable envelope");
    }

    private static void MalformedAndConflictingNetworkInputsFailClosed()
    {
        var envelope = Envelope(StartCodec().Encode(Start()));
        ImmutablePayload bytes = Codec.Encode(envelope);
        JournalPrefixCommitment commitment = OriginalAppend(envelope);
        AuthorityFrameDecoder decoder = Decoder();
        Require(decoder.Decode(envelope, bytes, out _).Status == ClientStepStatus.Accepted,
            "valid network frame rejected");
        for (int index = 0; index < bytes.Length; index++)
        {
            byte[] altered = bytes.ToArray();
            altered[index] ^= 1;
            var supplied = new ImmutablePayload(altered);
            Throws(() => new AuthorityFrame(envelope, supplied, commitment),
                "constructor accepted changed byte at " + index);
            Require(decoder.Decode(envelope, supplied, out _).Status == ClientStepStatus.Terminal,
                "decoder accepted conflicting byte at " + index);
            // Some bit changes produce a different but valid envelope. Any
            // accepted decode must still reproduce every supplied byte exactly.
            if (Codec.TryDecode(supplied, out CanonicalAuthorityEnvelope decoded, out _))
                Require(Codec.Encode(decoded).Equals(supplied), "decoder accepted a noncanonical encoding");
        }
        for (int length = 0; length < bytes.Length; length++)
            Require(!Codec.TryDecode(new ImmutablePayload(bytes.ToArray().Take(length).ToArray()), out _, out _),
                "truncated authority envelope was accepted");
        var trailing = new ImmutablePayload(bytes.ToArray().Concat(new byte[] { 0 }).ToArray());
        Require(!Codec.TryDecode(trailing, out _, out _), "trailing byte accepted");
        var invalidBody = Envelope(new ImmutablePayload(new byte[] { 0, 1, 2 }));
        Require(decoder.Decode(invalidBody, Codec.Encode(invalidBody), out _).Status == ClientStepStatus.Terminal,
            "cached valid envelope bypassed typed body decode");
        Require(decoder.Decode(envelope, bytes, out _).Status == ClientStepStatus.Accepted,
            "malformed network input contaminated a subsequent valid decode");
    }

    private static void CachedCommitmentStillRequiresTheCurrentPrior()
    {
        JournalPrefixCommitment initial = Initial();
        var receipt = new AppliedSimulationReceipt(new LogicalPeerId("cache-test-client"), Generation, 0, 0,
            new ImmutableDigest(new byte[32]), initial);
        JournalReceiveCursor Cursor() => new(initial, new ScheduledCommandBuffer(Generation, 8, receipt),
            8, new ClientSessionStateGate());
        TickStartFrame start = Start();
        var otherPrior = Envelope(StartCodec().Encode(start), Initial(9));
        var frame = new AuthorityFrame(otherPrior, Codec.Encode(otherPrior), JournalCommitmentCodec.Append(otherPrior));
        Require(Cursor().Receive(ReceivedAuthorityFrame.FromTickStart(frame, start)).Status == ClientStepStatus.Terminal,
            "cached self-consistent frame bypassed exact prior identity");
        var correct = Envelope(StartCodec().Encode(start));
        var correctFrame = new AuthorityFrame(correct, Codec.Encode(correct), JournalCommitmentCodec.Append(correct));
        var cursor = Cursor();
        Require(cursor.Receive(ReceivedAuthorityFrame.FromTickStart(correctFrame, start)).Status == ClientStepStatus.Accepted,
            "valid cached frame failed to advance receive cursor");
        Require(cursor.Receive(ReceivedAuthorityFrame.FromTickStart(correctFrame, start)).Status == ClientStepStatus.Duplicate,
            "cached frame changed duplicate semantics");
    }

    private static void ConcurrentReadersPublishOneImmutableResult()
    {
        var envelope = Envelope(new ImmutablePayload(Enumerable.Range(0, 8192).Select(i => (byte)i).ToArray()));
        var results = new (ImmutablePayload Bytes, JournalPrefixCommitment Commitment)[64];
        Parallel.For(0, results.Length, index =>
        {
            var codec = new AuthorityFrameEnvelopeCodec(1, 1024 * 1024);
            ImmutablePayload bytes = codec.Encode(envelope);
            JournalPrefixCommitment commitment = JournalCommitmentCodec.Append(envelope);
            var frame = new AuthorityFrame(envelope, new ImmutablePayload(bytes.ToArray()), commitment);
            results[index] = (frame.CanonicalBytes, frame.Commitment);
        });
        Require(results.All(result => ReferenceEquals(result.Bytes, results[0].Bytes)
            && ReferenceEquals(result.Commitment, results[0].Commitment)),
            "concurrent readers published divergent cache instances");
        Require(results[0].Commitment.Equals(OriginalAppend(envelope)),
            "concurrent cache changed commitment bytes");
    }
}
