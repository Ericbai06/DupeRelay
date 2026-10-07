using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Presentation;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class PlayerPresenceContractTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Assembly Mod = typeof(PlayerPresenceSnapshot).Assembly;
    private static Type Type(string name) => Mod.GetType(name, true)!;
    private static object Call(object target, string method, params object[] args)
        => target.GetType().GetMethod(method, Members)!.Invoke(target, args)!;
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
    private static void Set(object target, string field, object value)
        => target.GetType().GetField(field, Members)!.SetValue(target, value);
    private static PlayerPresenceSnapshot Snapshot() => new(3, 10, 20, 30, 40,
        true, 25, 35, 30, 40, "DigTool", "小王<color=red>\n");

    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS player presence contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL player presence contract: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        CodecBoundsAndFraming();
        RelayAuthenticatesAndSeparatesGenerations();
        ExpiryDoesNotReacceptOldSequence();
    }

    private static object Message(long generation, ulong actor, long sequence, bool host = false)
    {
        object message = Activator.CreateInstance(Type(
            "ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceMessage"), true)!;
        Set(message, "Generation", generation);
        Set(message, "ConnectionGeneration", 1L);
        Set(message, "Host", host);
        var snapshot = (PlayerPresenceSnapshot)Call(Snapshot(), "WithIdentity", actor, sequence);
        Call(snapshot, "WithAction", "build", 7L);
        Set(message, "Snapshot", snapshot);
        return message;
    }
    private static ImmutablePayload Encode(object message) => (ImmutablePayload)Type(
        "ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceCodec")
        .GetMethod("Encode", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { message })!;
    private static bool Decode(ImmutablePayload payload)
    {
        object?[] args = { payload, null };
        return (bool)Type("ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceCodec")
            .GetMethod("TryDecode", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!;
    }
    private static void CodecBoundsAndFraming()
    {
        ImmutablePayload bytes = Encode(Message(4, 99, 1));
        Require(Decode(bytes), "valid presence must roundtrip");
        Require(NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.Presence, bytes), out _),
            "presence must traverse native framing");
        Require(!NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.Authority, bytes), out _),
            "presence must not be mislabeled as authority");
        byte[] trailing = bytes.ToArray().Concat(new byte[] { 0 }).ToArray();
        Require(!Decode(new ImmutablePayload(trailing)), "trailing bytes must be rejected");
        Require(!Decode(new ImmutablePayload(bytes.ToArray().Take(20).ToArray())), "truncation must be rejected");
        byte[] malformed = bytes.ToArray();
        // Fixed header is 4+1+8+8+1+8+8+4; camera X follows.
        Array.Copy(BitConverter.GetBytes(float.NaN), 0, malformed, 42, 4);
        Require(!Decode(new ImmutablePayload(malformed)), "NaN camera must be rejected");
        Require(!Snapshot().DisplayName.Contains('<') && !Snapshot().DisplayName.Contains('\n'),
            "display text must not inject rich text or control characters");
    }

    private sealed class Sender : INativeTransportSender
    {
        internal readonly List<(NativeTransportCarrier Carrier, WirePayload Payload)> Sent = new();
        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        { Sent.Add((carrier, payload)); return NativeTransportSendResult.Published; }
    }
    private static void Authenticate(NetworkSessionTransportDirectory directory, TrustedTransportIdentity identity)
    {
        object native = new();
        var carrier = new NativeTransportCarrier(identity, native);
        Require(directory.TryRegisterCarrier(carrier), "carrier registration failed");
        var binding = new ConnectionBinding("test", "test", new ConnectionGeneration(identity.ConnectionGeneration),
            identity.AuthenticatedSenderId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Call(directory, identity.SenderIsHost ? "BindClientHost" : "BindHostPeer",
            new AuthenticatedTransportConnection(identity, binding, native));
    }
    private static object Channel(NetworkSessionTransportDirectory directory, Sender sender,
        Func<long> generation, bool host)
        => Activator.CreateInstance(Type("ONI_Together.Multiplayer.Integration.Transport.NetworkPlayerPresenceChannel"),
            Members, null, new object[] { (Func<NetworkSessionTransportDirectory>)(() => directory), sender,
                generation, (Func<bool>)(() => host) }, null)!;
    private static void RelayAuthenticatesAndSeparatesGenerations()
    {
        long generation = 4;
        var directory = new NetworkSessionTransportDirectory();
        var first = new TrustedTransportIdentity(11, false, 1, 0);
        var second = new TrustedTransportIdentity(22, false, 1, 0);
        Authenticate(directory, first);
        Authenticate(directory, second);
        var sender = new Sender();
        object channel = Channel(directory, sender, () => generation, true);
        ImmutablePayload spoof = Encode(Message(4, 999, 1));
        Require((bool)Call(channel, "Receive", spoof, first), "authenticated presence rejected");
        var remote = (IReadOnlyList<PlayerPresenceSnapshot>)Call(channel, "ReadRemote");
        Require(remote.Count == 1 && remote[0].ActorId == 11, "host must overwrite spoofed actor id");
        Require(remote[0].LastAction == "build" && remote[0].ActionSequence == 7, "submitted action lost");
        Require(sender.Sent.Count == 1 && sender.Sent[0].Carrier.Identity.AuthenticatedSenderId == 22,
            "relay must reach other peer without echoing submitter");
        Require(!(bool)Call(channel, "Receive", spoof, first), "duplicate sequence accepted");
        Require(!(bool)Call(channel, "Receive", Encode(Message(4, 999, 2, true)), first),
            "client must not impersonate host");
        Require(!(bool)Call(channel, "Receive", Encode(Message(3, 999, 2)), first), "old generation accepted");
        Require(!(bool)Call(channel, "Receive", spoof, new TrustedTransportIdentity(33, false, 1, 0)),
            "unauthenticated source accepted");
        directory.TryRemoveCarrier(first);
        Require(((IReadOnlyList<PlayerPresenceSnapshot>)Call(channel, "ReadRemote")).Count == 0,
            "disconnected peer remained visible");
        Require(!(bool)Call(channel, "Receive", Encode(Message(4, 999, 2)), first), "stale carrier accepted");
        generation = 0;
        Require(!(bool)Call(channel, "Publish", Snapshot()), "non-live session published presence");
        generation = 5;
        Require(!(bool)Call(channel, "Receive", spoof, second), "previous session payload survived reset");

        var clientDirectory = new NetworkSessionTransportDirectory();
        var host = new TrustedTransportIdentity(88, true, 1, 0);
        Authenticate(clientDirectory, host);
        object client = Channel(clientDirectory, new Sender(), () => 4, false);
        Require((bool)Call(client, "Receive", Encode(Message(4, 999, 1, true)), host), "host snapshot rejected");
        Require(((IReadOnlyList<PlayerPresenceSnapshot>)Call(client, "ReadRemote"))[0].ActorId == 88,
            "host identity was not resolved from authenticated carrier");
        Require((bool)Call(client, "Receive", Encode(Message(4, 88, 1)), host),
            "LAN peer sharing host numeric id was rejected");
        var lanPeers = (IReadOnlyList<PlayerPresenceSnapshot>)Call(client, "ReadRemote");
        Require(lanPeers.Count == 2 && lanPeers[0].IsHost && !lanPeers[1].IsHost,
            "host and peer identity namespaces collided");
        Require(!(bool)Call(client, "Receive", Encode(Message(4, 999, 2, true)),
            new TrustedTransportIdentity(88, true, 2, 0)), "stale host connection accepted");
    }

    private static void ExpiryDoesNotReacceptOldSequence()
    {
        object store = Activator.CreateInstance(Type(
            "ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceStore"), true)!;
        object message = Message(4, 11, 7);
        Require((bool)Call(store, "Accept", message, 0d), "initial snapshot rejected");
        // Build the internal predicate without exposing presentation internals publicly.
        Type messageType = message.GetType();
        var parameter = System.Linq.Expressions.Expression.Parameter(messageType);
        var predicate = System.Linq.Expressions.Expression.Lambda(
            typeof(Func<,>).MakeGenericType(messageType, typeof(bool)),
            System.Linq.Expressions.Expression.Constant(true), parameter).Compile();
        var read = (IReadOnlyList<PlayerPresenceSnapshot>)Call(store, "Read", 4d, predicate);
        Require(read.Count == 0, "presence did not expire after three seconds");
        Require(!(bool)Call(store, "Accept", Message(4, 11, 6), 4d), "expired stale sequence reappeared");
    }
}
