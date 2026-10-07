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
        GoldenBytesAndCommitmentsMatchThePrechangeBinary();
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

    private static void GoldenBytesAndCommitmentsMatchThePrechangeBinary()
    {
        // Captured by the same production-path benchmark using baseline DLL
        // a3ce7f72c01d7275c00cd535ca02ac835112f38b56de91641cc9f8f7d3bd7871.
        var vectors = new[]
        {
            (32, "25fed07681096e8e1d697b2c0633c1074a7f389eef2d64ebb723df724e0388e1", "94fefe67d3aefddf4c842e40cabb9d18047959f8b68eb32204c4cbbc8e1dd0fa"),
            (4096, "f9c57b4a8063e579a41758fda76ec16ed9287007b48d6df043252c0265afe0c0", "43eb4171c2c38e44dc481387dbfb1abb569c8cf3846518fbd5dbfd2ba5185052"),
            (65536, "7d861874683e521ad5607b034bd5daaae3debf4cfafd66f51ad7fbb6d7b03407", "4892bfb58f0fcc09d3d1abd9959df96e554e8a8b982ec6772a4bae7f6f42c8d5")
        };
        foreach (var (length, wireDigest, commitmentDigest) in vectors)
        {
            var envelope = Envelope(new ImmutablePayload(Enumerable.Range(0, length).Select(i => (byte)(i * 17)).ToArray()));
            Require(Codec.Encode(envelope).Digest.ToHex() == wireDigest, "golden authority wire digest changed");
            Require(JournalCommitmentCodec.Append(envelope).PrefixDigest.ToHex() == commitmentDigest,
                "golden authority commitment changed");
        }
        AuthorityFrame frame = AuthorityEncodingBenchmarks.Factory()(Start(), StartCodec().Encode(Start()));
        Require(frame.FrameDigest.ToHex() == "e6be0d05d65fca3d8b8b8eaf144403961fdd1fdc01d71f6b6aa53f077830fa18"
            && frame.Commitment.PrefixDigest.ToHex() == "082d678f9b4d8fc78def6e2d17fe2de6765a6322bdc2ecbcfeb96bd0b2466117",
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
