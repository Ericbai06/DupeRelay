using System.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class NativeWireAllocationRegressionTests
{
    private static readonly TrustedTransportIdentity Source = new(7, false, 1, 0);
    private sealed class Receiver : ICanonicalWireIngress
    {
        internal ImmutablePayload? Last;
        internal int Count;
        public CanonicalWireIngressResult Receive(ImmutablePayload body, TrustedTransportIdentity identity)
        { Last = body; Count++; return CanonicalWireIngressResult.Applied; }
    }

    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS native wire allocation regression"); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    internal static void Verify()
    {
        SliceOwnsBytesAndValidatesBounds();
        FramingPreservesBytesAndRejectsMalformedInput();
        MeasureLargeFrameAllocations();
    }

    private static void SliceOwnsBytesAndValidatesBounds()
    {
        byte[] source = { 99, 0x78, 0x56, 0x34, 0x12, 98 };
        var payload = new ImmutablePayload(source, 1, 4);
        source[1] = 0;
        Require(payload.TryReadUInt32LittleEndian(0, out uint magic) && magic == 0x12345678,
            "slice retained caller storage or changed byte order");
        Require(!payload.TryReadUInt32LittleEndian(-1, out _) && !payload.TryReadUInt32LittleEndian(int.MaxValue, out _)
            && !payload.TryReadUInt32LittleEndian(1, out _), "out-of-range magic read succeeded");
        byte[] destination = new byte[6]; payload.CopyTo(destination, 1);
        Require(destination.SequenceEqual(new byte[] { 0, 0x78, 0x56, 0x34, 0x12, 0 }), "copy changed slice or neighboring bytes");
        destination[1] = 0; byte[] exposed = payload.ToArray(); exposed[0] = 0;
        Require(payload.StartsWith(0x12345678), "copied bytes mutated immutable storage");
        Require(payload.Digest.Equals(StableDigest.Sha256(new byte[] { 0x78, 0x56, 0x34, 0x12 })), "slice hash included surrounding bytes");
        Throws<ArgumentNullException>(() => new ImmutablePayload(null!, 0, 0));
        Throws<ArgumentOutOfRangeException>(() => new ImmutablePayload(source, -1, 2));
        Throws<ArgumentOutOfRangeException>(() => new ImmutablePayload(source, 1, int.MaxValue));
        Throws<ArgumentOutOfRangeException>(() => new ImmutablePayload(source, 7, 0));
        Throws<ArgumentException>(() => payload.CopyTo(new byte[3], 0));
        Require(new ImmutablePayload(source, source.Length, 0).Length == 0, "empty terminal slice rejected");
    }

    private static void FramingPreservesBytesAndRejectsMalformedInput()
    {
        var receiver = new Receiver(); var ingress = new NativeIngress(receiver);
        (WirePayloadCategory Category, uint Magic)[] categories = {
            (WirePayloadCategory.SessionControl, 0x53503331), (WirePayloadCategory.Authority, 0x46494e4f),
            (WirePayloadCategory.ClientIntent, 0x544e4943), (WirePayloadCategory.Ready, 0x44525052),
            (WirePayloadCategory.Ready, 0x4b415052), (WirePayloadCategory.Ready, 0x59445243),
            (WirePayloadCategory.SnapshotTransfer, 0x54534e50), (WirePayloadCategory.Presence, 0x53525050)
        };
        foreach (var item in categories)
        foreach (int length in new[] { 4, 5, 65535, 65536, 65537 })
        {
            byte[] bytes = Body(length, item.Magic);
            var payload = new WirePayload(item.Category, new ImmutablePayload(bytes));
            Require(NativeIngress.TryEncode(payload, out byte[] encoded), "valid body rejected");
            Require(encoded.SequenceEqual(LegacyEncode(payload)), "canonical envelope bytes changed");
            Require(ingress.Dispatch(encoded, Source) == CanonicalWireIngressResult.Applied, "valid envelope not dispatched");
            encoded[10] ^= 0xff;
            Require(receiver.Last!.ToArray().SequenceEqual(bytes), "receive retained mutable transport buffer");
            Require(ingress.Dispatch(encoded, Source) == CanonicalWireIngressResult.Rejected, "wrong magic accepted");
        }
        var valid = new WirePayload(WirePayloadCategory.Authority, new ImmutablePayload(Body(1024, 0x46494e4f)));
        NativeIngress.TryEncode(valid, out byte[] frame);
        foreach (int offset in new[] { 0, 4, 5, 6, 9, 10 })
        {
            byte[] bad = (byte[])frame.Clone(); bad[offset] ^= 0xff;
            Require(ingress.Dispatch(bad, Source) == CanonicalWireIngressResult.Rejected, "malformed header/body accepted at " + offset);
        }
        Require(ingress.Dispatch(frame[..^1], Source) == CanonicalWireIngressResult.Rejected, "truncation accepted");
        Require(ingress.Dispatch(frame.Concat(new byte[1]).ToArray(), Source) == CanonicalWireIngressResult.Rejected, "trailing byte accepted");
        Require(ingress.Dispatch(frame, null!) == CanonicalWireIngressResult.Rejected, "missing authentication accepted");
        var mismatch = new WirePayload(WirePayloadCategory.Ready, valid.CanonicalBytes);
        Require(!NativeIngress.TryEncode(mismatch, out _), "outbound category mismatch accepted");
        var oversized = new WirePayload(WirePayloadCategory.SnapshotTransfer,
            new ImmutablePayload(Body(WirePayload.MaximumPayloadBytes - 9, 0x54534e50)));
        Require(!NativeIngress.TryEncode(oversized, out _), "envelope exceeded wire size limit");
    }

    private static void MeasureLargeFrameAllocations()
    {
        const int size = 2 * 1024 * 1024;
        var payload = new WirePayload(WirePayloadCategory.SnapshotTransfer, new ImmutablePayload(Body(size, 0x54534e50)));
        var receiver = new Receiver(); var ingress = new NativeIngress(receiver);
        NativeIngress.TryEncode(payload, out byte[] wire); ingress.Dispatch(wire, Source);
        _ = LegacyEncode(payload); NativeIngress.TryDeriveWireCategory(payload.CanonicalBytes, out _);
        long begin = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) NativeIngress.TryDeriveWireCategory(payload.CanonicalBytes, out _);
        long classification = GC.GetAllocatedBytesForCurrentThread() - begin;
        begin = GC.GetAllocatedBytesForCurrentThread(); _ = LegacyEncode(payload);
        long oldEncode = GC.GetAllocatedBytesForCurrentThread() - begin;
        begin = GC.GetAllocatedBytesForCurrentThread(); NativeIngress.TryEncode(payload, out wire);
        long newEncode = GC.GetAllocatedBytesForCurrentThread() - begin;
        begin = GC.GetAllocatedBytesForCurrentThread(); ingress.Dispatch(wire, Source);
        long decode = GC.GetAllocatedBytesForCurrentThread() - begin;
        Require(classification < 1024, "classification allocated full payload copies");
        Require(newEncode < size + 4096 && oldEncode - newEncode >= size, "framing retained intermediate full-body copy");
        Require(decode < size + 4096, "decoding retained duplicate full-body copies");
        Console.WriteLine($"INFO 2MiB wire allocations: classify100={classification} legacyEncode={oldEncode} encode={newEncode} decode={decode} bytes (.NET host)");
    }

    private static byte[] Body(int size, uint magic)
    {
        byte[] bytes = new byte[size]; new Random(819).NextBytes(bytes);
        BitConverter.GetBytes(magic).CopyTo(bytes, 0); return bytes;
    }
    private static byte[] LegacyEncode(WirePayload payload)
    {
        byte[] body = payload.CanonicalBytes.ToArray(); byte[] wire = new byte[10 + body.Length];
        BitConverter.GetBytes(0x334e3350u).CopyTo(wire, 0); wire[4] = 1; wire[5] = (byte)payload.Category;
        BitConverter.GetBytes(body.Length).CopyTo(wire, 6); Buffer.BlockCopy(body, 0, wire, 10, body.Length); return wire;
    }
    private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    private static void Throws<T>(Action action) where T : Exception
    { try { action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
}
