using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Integration.Chat;
using ONI_Together.Multiplayer.Integration.Runtime;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.HeadlessTests;

internal static class RoomChatContractTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Assembly Mod = typeof(RoomChatService).Assembly;
    private static object Call(object target, string name, params object[] args)
        => target.GetType().GetMethod(name, Members)!.Invoke(target, args)!;
    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
    private sealed class Sender : INativeTransportSender
    {
        internal bool Fail;
        internal readonly List<WirePayload> Sent = new();
        public NativeTransportSendResult TrySend(NativeTransportCarrier carrier, WirePayload payload)
        { if (Fail) return NativeTransportSendResult.Rejected; Sent.Add(payload); return NativeTransportSendResult.Published; }
    }
    private static void Authenticate(NetworkSessionTransportDirectory directory, TrustedTransportIdentity identity)
    {
        object native = new();
        Require(directory.TryRegisterCarrier(new NativeTransportCarrier(identity, native)), "carrier registration");
        var binding = new ConnectionBinding("test", "room", new ConnectionGeneration(identity.ConnectionGeneration), identity.AuthenticatedSenderId.ToString());
        Call(directory, identity.SenderIsHost ? "BindClientHost" : "BindHostPeer", new AuthenticatedTransportConnection(identity, binding, native));
    }
    private static object Channel(Func<NetworkSessionTransportDirectory> directory, Sender sender, bool host, Func<double> now)
        => Activator.CreateInstance(Mod.GetType("ONI_Together.Multiplayer.Integration.Transport.NetworkRoomChatChannel", true)!,
            Members, null, new object[] { directory, sender, (Func<bool>)(() => true), (Func<bool>)(() => host), now }, null)!;
    private static RoomChatReadResult Read(object channel, long after = 0, int limit = 50, string? room = null)
        => (RoomChatReadResult)Call(channel, "Read", after, limit, room!);
    private static RoomChatSendResult Send(object channel, string text, string request)
        => (RoomChatSendResult)Call(channel, "Send", text, request);
    private static bool Receive(object channel, WirePayload packet, TrustedTransportIdentity source)
        => (bool)Call(channel, "Receive", packet.CanonicalBytes, source);
    private static void Deliver(Sender sender, object target, TrustedTransportIdentity source)
    { var packets = sender.Sent.ToArray(); sender.Sent.Clear(); foreach (var p in packets) Require(Receive(target, p, source), "authenticated reliable packet rejected"); }
    internal static void Verify()
    {
        double now = 0;
        var hostDirectory = new NetworkSessionTransportDirectory(); var clientDirectory = new NetworkSessionTransportDirectory();
        var clientIdentity = new TrustedTransportIdentity(42, false, 1, 0);
        var hostIdentity = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hostDirectory, clientIdentity); Authenticate(clientDirectory, hostIdentity);
        var hostSender = new Sender(); var clientSender = new Sender();
        object host = Channel(() => hostDirectory, hostSender, true, () => now);
        object client = Channel(() => clientDirectory, clientSender, false, () => now);
        Require(!Read(client).Available, "client available before chat handshake");
        hostSender.Fail = true; Call(host, "Pump");
        Require(hostSender.Sent.Count == 0 && !Read(client).Available, "failed room handshake must not report success");
        hostSender.Fail = false; now = 1;
        Call(host, "Pump"); Deliver(hostSender, client, hostIdentity);
        Deliver(clientSender, host, clientIdentity);
        Call(host, "Pump"); Deliver(hostSender, client, hostIdentity);
        Require(Read(client).Available && Read(host).RoomId == Read(client).RoomId, "room handshake");
        var queued = Send(client, "中文 🚀 <b>仅文本</b>", "request-1");
        Require(queued.Ok && queued.Status == "queued" && queued.Sequence == null && Read(client).Messages.Count == 0, "client must await host confirmation");
        WirePayload request = clientSender.Sent.Single(); clientSender.Sent.Clear();
        Require(request.Category == WirePayloadCategory.Chat && NativeIngress.TryEncode(request, out _), "chat native framing");
        Require(!Receive(host, new WirePayload(WirePayloadCategory.Chat, new ImmutablePayload(request.CanonicalBytes.ToArray().Concat(new byte[] { 0 }).ToArray())), clientIdentity), "trailing chat bytes accepted");
        Require(!Receive(host, new WirePayload(WirePayloadCategory.Chat, new ImmutablePayload(request.CanonicalBytes.ToArray().Take(10).ToArray())), clientIdentity), "truncated chat accepted");
        byte[] hugeString = request.CanonicalBytes.ToArray();
        hugeString[6] = 255; hugeString[7] = 255; hugeString[8] = 255; hugeString[9] = 255; hugeString[10] = 7;
        Require(!Receive(host, new WirePayload(WirePayloadCategory.Chat, new ImmutablePayload(hugeString)), clientIdentity), "unbounded string declaration accepted");
        Require(!NativeIngress.TryEncode(new WirePayload(WirePayloadCategory.Authority, request.CanonicalBytes), out _), "chat must not become authority");
        Require(!Receive(host, request, new TrustedTransportIdentity(42, false, 2, 0)), "stale connection accepted");
        Require(!Receive(host, request, new TrustedTransportIdentity(99, false, 1, 0)), "unauthenticated source accepted");
        Require(Receive(host, request, clientIdentity), "host request accepted"); Deliver(hostSender, client, hostIdentity);
        Require(Read(client).Messages.Single().SenderId == "42" && !Read(client).Messages.Single().Host, "author must come from authenticated source");
        Require(Send(client, "中文 🚀 <b>仅文本</b>", "request-1").Status == "accepted", "confirmed idempotent status");
        Require(Receive(host, request, clientIdentity), "retry should be idempotent"); Deliver(hostSender, client, hostIdentity);
        Require(Read(host).Messages.Count == 1 && Read(client).Messages.Count == 1, "duplicate request duplicated history");
        Require(!Send(client, "changed", "request-1").Ok, "conflicting request reuse accepted");
        var local = Send(host, "暂停时通信", "host-1"); Require(local.Ok && local.Status == "accepted", "host local acceptance");
        var publish = hostSender.Sent.Last();
        Require(!Receive(host, publish, clientIdentity), "client forged host publish accepted");
        Require(!Receive(client, publish, clientIdentity), "client accepted non-host source");
        Deliver(hostSender, client, hostIdentity);
        clientSender.Fail = true; Require(Send(client, "失败", "send-fail").ErrorCode == "send_failed", "native send failure hidden"); clientSender.Fail = false;
        for (int i = 0; i < 7; i++) Send(host, "message " + i, "rate-" + i);
        Require(Send(host, "blocked", "rate-block").ErrorCode == "rate_limited", "host rate bound");
        // Grow retained history while disconnected; late join receives exactly the bounded tail.
        hostDirectory.TryRemoveCarrier(clientIdentity); Call(host, "Pump"); hostSender.Sent.Clear();
        for (int i = 0; i < 270; i++) { now += 11; Require(Send(host, "history " + i, "history-" + i).Ok, "history acceptance"); }
        Require(Read(host, 0, 100).Messages.Count == 100 && Read(host, 0, 100).HasMore, "bounded read pagination");
        Require(Read(host, 1).ResetRequired && Read(host).OldestSequence > 1, "evicted cursor must require reset");
        var rejoined = new TrustedTransportIdentity(42, false, 2, 0); Authenticate(hostDirectory, rejoined);
        var lateDirectory = new NetworkSessionTransportDirectory(); Authenticate(lateDirectory, hostIdentity);
        var lateSender = new Sender(); object late = Channel(() => lateDirectory, lateSender, false, () => now);
        for (int i = 0; i < 9; i++) { Call(host, "Pump"); Deliver(hostSender, late, hostIdentity); Deliver(lateSender, host, rejoined); }
        long cursor = 0; int seen = 0;
        do { var page = Read(late, cursor, 100); seen += page.Messages.Count; cursor = page.NextSequence; if (!page.HasMore) break; } while (true);
        Require(seen == 256 && cursor == Read(host, cursor - 1, 1).Messages.Single().Sequence, "late join history count/head");
        string oldRoom = Read(host).RoomId;
        hostDirectory = new NetworkSessionTransportDirectory(); Call(host, "Pump");
        Require(Read(host).RoomId != oldRoom && Read(host).Messages.Count == 0, "room history leaked across directory reset");
        Require(!Receive(host, request, rejoined), "previous room request accepted");
        ForeignRequestCollision();
        CodecAndValidation();
        PublicJsonApi();
        LongLivedRequests();
        LoadingReceivesAuthenticatedHistory();
        PreMaterialDirectoryAndAcknowledgementRecovery();
        RecoveryPreservesRoomWithoutReplayingUnconfirmedRequests();
    }

    private static void RecoveryPreservesRoomWithoutReplayingUnconfirmedRequests()
    {
        double now = 0;
        bool live = true;
        NetworkSessionTransportDirectory? hd = new(), cd = new();
        var peer = new TrustedTransportIdentity(42, false, 1, 0);
        var authority = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hd, peer); Authenticate(cd, authority);
        var hs = new Sender(); var cs = new Sender();
        object Create(bool host, Sender sender) => Activator.CreateInstance(Mod.GetType(
            "ONI_Together.Multiplayer.Integration.Transport.NetworkRoomChatChannel", true)!,
            Members, null, new object[] { (Func<NetworkSessionTransportDirectory>)(() => (host ? hd : cd)!), sender,
                (Func<bool>)(() => live), (Func<bool>)(() => host), (Func<double>)(() => now) }, null)!;
        object host = Create(true, hs), client = Create(false, cs);
        Require(Send(host, "before recovery", "before-recovery").Ok, "recovery fixture message");
        Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump");
        WirePayload oldPublication = hs.Sent.Single();
        Deliver(hs, client, authority);
        string room = Read(host).RoomId;
        Require(Send(client, "unknown delivery", "unknown-delivery").Status == "queued", "unconfirmed recovery fixture");
        WirePayload oldRequest = cs.Sent.Last(); cs.Sent.Clear();
        Require(Send(client, "accepted before disconnect", "accepted-before-disconnect").Status == "queued",
            "accepted recovery fixture was not queued");
        Deliver(cs, host, peer);
        hs.Sent.Clear(); // Host accepted it, but its confirmation never reached the client.
        live = false;
        Call(host, "BeginRecovery"); Call(client, "BeginRecovery");
        Require(!Receive(host, oldRequest, peer) && !Receive(client, oldPublication, authority),
            "retired carrier remained trusted before directory teardown");
        hd = cd = null;
        var retained = Read(client);
        Require(!retained.Available && retained.RoomId == room
            && retained.Messages.Single().RequestId == "before-recovery"
            && retained.Requests.Single(r => r.RequestId == "unknown-delivery").ErrorCode == "recovery_interrupted",
            "disconnected recovery lost its read-only history or unknown delivery status");
        Require(!Read(host).Available && Read(host).RoomId == room && Read(host).NextSequence == 2,
            "host room identity or head was cleared during recovery");
        Require(!Send(client, "too early", "not-connected").Ok, "retained client history enabled sends");

        // Recovery may complete before presentation observes the new directory.
        hd = new(); cd = new();
        var replacementPeer = new TrustedTransportIdentity(42, false, 2, 1);
        var replacementHost = new TrustedTransportIdentity(7, true, 2, 1);
        Authenticate(hd, replacementPeer); Authenticate(cd, replacementHost);
        live = true; now = 3;
        Require(!Read(client).Available && Read(client).RoomId == room,
            "rebound carrier bypassed the new chat handshake");
        Require(!Receive(client, oldPublication, authority)
            && !Receive(client, oldPublication, replacementHost),
            "old generation or publication before Start survived recovery");
        Call(client, "Pump"); Require(cs.Sent.Count == 0, "unknown pending request was replayed on replacement carrier");
        Call(host, "Pump"); Deliver(hs, client, replacementHost); Deliver(cs, host, replacementPeer);
        Call(host, "Pump"); Deliver(hs, client, replacementHost);
        Require(Read(host).RoomId == room && Read(client).RoomId == room && Read(client).Available
            && Read(client).Messages.Count == 2, "recovery changed room identity or duplicated retained history");
        Require(Read(client).Requests.Single(r => r.RequestId == "accepted-before-disconnect").Status == "accepted",
            "recovered host history did not resolve the previously unknown delivery");
        Require(Send(client, "unknown delivery", "unknown-delivery").ErrorCode == "recovery_interrupted",
            "unknown request was silently resent after recovery");
        now = 5; Call(client, "Pump");
        Require(cs.Sent.All(packet => packet.CanonicalBytes.ToArray()[5] == 5),
            "automatic pump replayed an unconfirmed pre-recovery chat request");
        cs.Sent.Clear();
        Require(Send(host, "after recovery", "after-recovery").Sequence == 3,
            "host chat sequence restarted after recovery");
        Deliver(hs, client, replacementHost);
        Require(Read(client).Messages.Count == 3, "recovered room failed to deliver new chat");

        // Explicit exit keeps its original isolation contract.
        Call(host, "Reset"); Call(client, "Reset");
        Require(Read(host).RoomId != room && !Read(client).Available && Read(client).Messages.Count == 0,
            "explicit room exit retained recovery history");
    }
    private static void ForeignRequestCollision()
    {
        var hd = new NetworkSessionTransportDirectory(); var cd = new NetworkSessionTransportDirectory();
        var peer = new TrustedTransportIdentity(42, false, 1, 0); var authority = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hd, peer); Authenticate(cd, authority);
        var hs = new Sender(); var cs = new Sender();
        object host = Channel(() => hd, hs, true, () => 0), client = Channel(() => cd, cs, false, () => 0);
        Call(host, "Pump"); Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump"); Deliver(hs, client, authority);
        Require(Read(client).SelfSenderId == "42" && Read(host).SelfSenderId == "host", "self sender must come from authenticated host assignment");
        Require(Send(client, "local pending", "collision").Status == "queued", "local pending request");
        int queuedCount = cs.Sent.Count;
        var packetType = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatPacket", true)!;
        var kindType = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatKind", true)!;
        var codec = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatCodec", true)!;
        for (int i = 1; i <= 257; i++)
        {
            var message = new RoomChatMessage();
            void Property(string name, object value) => typeof(RoomChatMessage).GetProperty(name)!.SetValue(message, value);
            Property("Sequence", (long)i); Property("RequestId", i == 1 ? "collision" : "foreign-" + i);
            Property("Text", "local pending"); Property("SenderId", "13"); Property("SenderName", "Player 13");
            Property("Host", false); Property("TimestampUtc", System.DateTime.UtcNow.ToString("O"));
            object packet = Activator.CreateInstance(packetType, true)!;
            packetType.GetField("Kind", Members)!.SetValue(packet, Enum.ToObject(kindType, 3));
            packetType.GetField("RoomId", Members)!.SetValue(packet, Read(client).RoomId);
            packetType.GetField("Message", Members)!.SetValue(packet, message);
            var bytes = (ImmutablePayload)codec.GetMethod("Encode", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { packet })!;
            Require(Receive(client, new WirePayload(WirePayloadCategory.Chat, bytes), authority), "foreign history publication");
            if (i == 1) Require(Send(client, "local pending", "collision").Status == "queued", "foreign request id falsely confirmed local send");
        }
        Require(Send(client, "local pending", "collision").Status == "queued" && cs.Sent.Count == queuedCount,
            "foreign eviction removed local pending request and resent it");
    }
    private static void CodecAndValidation()
    {
        Require(RoomChatService.Send(new string('中', 1025)).ErrorCode == "invalid_arguments", "oversize text");
        Require(RoomChatService.Send("\ud800").ErrorCode == "invalid_arguments", "invalid UTF-16 must not be replaced");
        Require(RoomChatService.Send("ok", "bad request").ErrorCode == "invalid_arguments", "invalid request id");
        Require(!RoomChatService.Read(-1).Ok && !RoomChatService.Read(0, 101).Ok, "read bounds");
    }
    private static void PublicJsonApi()
    {
        string root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "Directory.Build.props.user")))
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Missing configured game libraries.");
        string game = System.Xml.Linq.XDocument.Load(Path.Combine(root, "Directory.Build.props.user"))
            .Descendants("GameLibsFolder").Single().Value;
        Assembly.LoadFrom(Path.Combine(game, "Newtonsoft.Json.dll"));
        double time = 0;
        var directory = new NetworkSessionTransportDirectory();
        object channel = Channel(() => directory, new Sender(), true, () => time);
        typeof(RoomChatService).GetMethod("Bind", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { channel });
        try
        {
            var api = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatApi", true)!;
            Require((int)api.GetProperty("ApiVersion")!.GetValue(null)! == 1, "public chat API version");
            string Invoke(string method, string args) => (string)api.GetMethod(method)!.Invoke(null, new object[] { args })!;
            using var sent = System.Text.Json.JsonDocument.Parse(Invoke("SendJson", "{\"text\":\"2026-10-04T00:00:00Z\",\"requestId\":\"json-api\"}"));
            Require(sent.RootElement.GetProperty("ok").GetBoolean() && sent.RootElement.GetProperty("data").GetProperty("status").GetString() == "accepted", "JSON text must remain a string, including ISO date text");
            using var read = System.Text.Json.JsonDocument.Parse(Invoke("ReadJson", "{}"));
            var data = read.RootElement.GetProperty("data");
            Require(data.GetProperty("available").GetBoolean() && data.GetProperty("selfSenderId").GetString() == "host"
                && data.GetProperty("nextSequence").GetInt64() == 1 && data.GetProperty("messages").GetArrayLength() == 1, "JSON history envelope");
            var request = data.GetProperty("requests").EnumerateArray().Single();
            Require(request.GetProperty("requestId").GetString() == "json-api" && request.GetProperty("status").GetString() == "accepted"
                && request.GetProperty("sequence").GetInt64() == 1 && !request.TryGetProperty("text", out _), "JSON request status without duplicating text");
            foreach (string args in new[] { "{\"limit\":0}", "{\"afterSequence\":1.5}", "{\"roomId\":\"invalid\"}", "{} {}" })
            {
                using var invalid = System.Text.Json.JsonDocument.Parse(Invoke("ReadJson", args));
                Require(!invalid.RootElement.GetProperty("ok").GetBoolean() && invalid.RootElement.GetProperty("error").GetProperty("code").GetString() == "invalid_arguments", "JSON invalid arguments must return an error envelope");
            }
        }
        finally { typeof(RoomChatService).GetMethod("Bind", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { null }); }
    }
    private static void LongLivedRequests()
    {
        double now = 0;
        var hd = new NetworkSessionTransportDirectory(); var cd = new NetworkSessionTransportDirectory();
        var peer = new TrustedTransportIdentity(42, false, 1, 0); var authority = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hd, peer); Authenticate(cd, authority);
        var hs = new Sender(); var cs = new Sender();
        object host = Channel(() => hd, hs, true, () => now), client = Channel(() => cd, cs, false, () => now);
        Call(host, "Pump"); Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump"); Deliver(hs, client, authority);
        for (int i = 0; i < 270; i++)
        {
            now += 11; string request = "accepted-" + i;
            Require(Send(client, "accepted", request).Status == "queued", "long lived client blocked a new send");
            var packet = cs.Sent.Single(); cs.Sent.Clear();
            Require(Receive(host, packet, peer), "long lived host rejected valid request"); Deliver(hs, client, authority); Deliver(cs, host, peer);
            Require(Send(client, "accepted", request).Status == "accepted", "long lived confirmation");
            Require(Send(client, "different", request).ErrorCode == "request_conflict", "confirmed request text conflict");
        }
        Require(((System.Collections.IDictionary)client.GetType().GetField("_pending", Members)!.GetValue(client)!).Count == 0,
            "accepted messages must leave no pending requests");
        var packetType = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatPacket", true)!;
        var kindType = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatKind", true)!;
        var codec = Mod.GetType("ONI_Together.Multiplayer.Integration.Chat.RoomChatCodec", true)!;
        for (int i = 0; i < 270; i++)
        {
            now += 11; string request = "rejected-" + i;
            Require(Send(client, "rejected", request).Status == "queued", "rejected receipts blocked new requests"); cs.Sent.Clear();
            var message = new RoomChatMessage(); typeof(RoomChatMessage).GetProperty("RequestId")!.SetValue(message, request);
            object packet = Activator.CreateInstance(packetType, true)!;
            packetType.GetField("Kind", Members)!.SetValue(packet, Enum.ToObject(kindType, 4));
            packetType.GetField("RoomId", Members)!.SetValue(packet, Read(client).RoomId);
            packetType.GetField("Message", Members)!.SetValue(packet, message);
            packetType.GetField("Error", Members)!.SetValue(packet, "rate_limited");
            var bytes = (ImmutablePayload)codec.GetMethod("Encode", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new[] { packet })!;
            Require(Receive(client, new WirePayload(WirePayloadCategory.Chat, bytes), authority), "authenticated rejection response");
            Require(Send(client, "rejected", request).ErrorCode == "rate_limited", "rejected receipt must remain explicit");
            var status = Read(client).Requests.Single(r => r.RequestId == request);
            Require(status.Status == "rejected" && status.ErrorCode == "rate_limited" && !string.IsNullOrWhiteSpace(status.ErrorMessage)
                && status.Sequence == null, "Read must expose the host rejection to UI and MCP");
            Require(Send(client, "different", request).ErrorCode == "request_conflict", "rejected request text conflict");
        }
        now += 11;
        Require(Send(client, "after 270 rejections", "after-rejects").Status == "queued", "rejection cache exhausted pending capacity");
        Require(((System.Collections.IDictionary)client.GetType().GetField("_receipts", Members)!.GetValue(client)!).Count == 256,
            "receipts must remain bounded");
        Require(Read(client).Requests.Count == 256 && Read(client).Requests.Single(r => r.RequestId == "after-rejects").Status == "queued",
            "read requests must bound receipts and include outstanding requests");
    }
    private static void LoadingReceivesAuthenticatedHistory()
    {
        bool live = false;
        var hd = new NetworkSessionTransportDirectory(); var cd = new NetworkSessionTransportDirectory();
        var peer = new TrustedTransportIdentity(42, false, 1, 0); var authority = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hd, peer); Authenticate(cd, authority);
        var hs = new Sender(); var cs = new Sender();
        object host = Channel(() => hd, hs, true, () => 0);
        object client = Activator.CreateInstance(Mod.GetType("ONI_Together.Multiplayer.Integration.Transport.NetworkRoomChatChannel", true)!,
            Members, null, new object[] { (Func<NetworkSessionTransportDirectory>)(() => cd), cs,
                (Func<bool>)(() => live), (Func<bool>)(() => false), (Func<double>)(() => 0) }, null)!;
        Require(Send(host, "history sent during snapshot loading", "loading-history").Ok, "host initial history");
        WirePayload start = hs.Sent.First();
        Require(!Receive(client, start, new TrustedTransportIdentity(7, true, 2, 0)), "loading must reject stale host connections");
        Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump");
        WirePayload publication = hs.Sent.Last(); Deliver(hs, client, authority);
        Require(!Read(client).Available && Read(client).Messages.Count == 0 && Read(client).Requests.Count == 0,
            "Loading cache must not expose live UI availability");
        Require(Send(client, "too early", "loading-send").ErrorCode == "not_connected" && cs.Sent.Count == 0,
            "Loading must not allow client sends");
        live = true;
        var loaded = Read(client);
        Require(loaded.Available && loaded.Messages.Single().RequestId == "loading-history" && loaded.NextSequence == 1,
            "accepted loading Start/history must remain available without a second host Start");
        Require(Send(client, "live after loading", "loaded-send").Status == "queued", "client unable to send after entering Live");
        cd.TryRemoveCarrier(authority); cs.Sent.Clear();
        live = false;
        Require(!Receive(client, publication, authority) && !Read(client).Available,
            "departed host must not retain authenticated loading ingress");
        var replacement = new TrustedTransportIdentity(7, true, 2, 0); Authenticate(cd, replacement);
        Require(!Receive(client, start, authority), "rejoined client must reject old Start identity");
        hd = new NetworkSessionTransportDirectory(); Authenticate(hd, peer);
        Require(Send(host, "new isolated room", "replacement-history").Ok, "replacement host room");
        Deliver(hs, client, replacement); Deliver(cs, host, peer); Call(host, "Pump"); Deliver(hs, client, replacement);
        Require(!Receive(client, publication, replacement), "previous room publication leaked across reset");
        live = true;
        Require(Read(client).Messages.Single().RequestId == "replacement-history", "new room loading cache must replace previous history");
        Call(client, "Reset"); cd.Clear();
        Require(!Receive(client, start, replacement) && !Read(client).Available, "exit reset must reject old authenticated packets");
    }
    private static void PreMaterialDirectoryAndAcknowledgementRecovery()
    {
        double now = 0; bool live = false;
        var hd = new NetworkSessionTransportDirectory(); NetworkSessionTransportDirectory? slot = null;
        var peer = new TrustedTransportIdentity(42, false, 1, 0); var authority = new TrustedTransportIdentity(7, true, 1, 0);
        Authenticate(hd, peer);
        var hs = new Sender(); var cs = new Sender();
        object host = Channel(() => hd, hs, true, () => now);
        object client = Activator.CreateInstance(Mod.GetType("ONI_Together.Multiplayer.Integration.Transport.NetworkRoomChatChannel", true)!,
            Members, null, new object[] { (Func<NetworkSessionTransportDirectory>)(() => slot!), cs,
                (Func<bool>)(() => live), (Func<bool>)(() => false), (Func<double>)(() => now) }, null)!;
        Require(Send(host, "before client material", "before-material").Ok, "host local message before client material");
        Require(hs.Sent.Count == 1 && hs.Sent[0].CanonicalBytes.ToArray()[5] == 1, "host must wait for Start acknowledgement before history");
        Require(!Receive(client, hs.Sent.Single(), authority), "unpublished production transport slot should reject early Start"); hs.Sent.Clear();
        now = 0.1; Call(host, "Pump"); Require(hs.Sent.Count == 0, "Start retries require throttle");
        now = 0.6; Call(host, "Pump");
        Require(hs.Sent.Count == 1 && !Receive(client, hs.Sent.Single(), authority), "early Start must be retried while process slot remains null"); hs.Sent.Clear();
        slot = new NetworkSessionTransportDirectory(); Authenticate(slot, authority);
        now = 1.2; Call(host, "Pump"); cs.Fail = true; Deliver(hs, client, authority);
        Require(cs.Sent.Count == 0 && !Read(client).Available, "failed native ACK must not complete handshake or expose Loading UI");
        now = 1.8; cs.Fail = false; Call(host, "Pump"); Deliver(hs, client, authority);
        Require(cs.Sent.Count == 1 && cs.Sent[0].CanonicalBytes.ToArray()[5] == 5, "Start ACK retry after native send failure");
        cs.Sent.Clear(); // Model transport accepting an ACK which the application never receives.
        now = 2.4; Call(host, "Pump"); Deliver(hs, client, authority);
        var ack = cs.Sent.Single(); cs.Sent.Clear();
        byte[] oversizedHead = ack.CanonicalBytes.ToArray(); Array.Copy(BitConverter.GetBytes(999L), 0, oversizedHead, 39, 8);
        Require(!Receive(host, new WirePayload(WirePayloadCategory.Chat, new ImmutablePayload(oversizedHead)), peer), "ACK beyond authoritative head accepted");
        byte[] wrongHandshake = ack.CanonicalBytes.ToArray(); Array.Copy(BitConverter.GetBytes(long.MaxValue), 0, wrongHandshake, 47, 8);
        Require(!Receive(host, new WirePayload(WirePayloadCategory.Chat, new ImmutablePayload(wrongHandshake)), peer), "ACK for an unsent handshake accepted");
        Require(!Receive(host, ack, new TrustedTransportIdentity(99, false, 1, 0)), "unauthenticated ACK accepted");
        Require(Receive(host, ack, peer) && Receive(host, ack, peer), "ACK and duplicate ACK must be idempotent");
        Call(host, "Pump"); var oldPublication = hs.Sent.Single(); Deliver(hs, client, authority);
        live = true;
        Require(Read(client).Available && Read(client).Messages.Single().RequestId == "before-material", "slot null to valid material/Live failed to recover history");
        now = 3; Call(client, "Pump"); Deliver(cs, host, peer); // Cumulative application acknowledgement.
        slot = new NetworkSessionTransportDirectory(); Authenticate(slot, authority);
        Require(!Read(client).Available, "directory replacement should invalidate the client cache");
        now = 5; Call(host, "Pump"); Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump"); Deliver(hs, client, authority);
        Require(Read(client).Available && Read(client).Messages.Single().RequestId == "before-material", "heartbeat ACK prefix did not restore history after directory replacement");
        Call(host, "Reset"); cs.Sent.Clear(); now = 8;
        Require(Send(host, "new room after reset", "after-reset").Ok, "host room reset");
        Deliver(hs, client, authority); Deliver(cs, host, peer); Call(host, "Pump"); Deliver(hs, client, authority);
        Require(Read(client).Messages.Single().RequestId == "after-reset" && !Receive(host, ack, peer)
            && !Receive(client, oldPublication, authority), "old room ACK/history survived room reset");
        Call(client, "Reset"); slot.Clear();
        Require(!Receive(client, oldPublication, authority) && !Read(client).Available, "exit must clear recovery handshake and reject stale source");
    }
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS room chat contract"); return 0; }
        catch (Exception e) { Console.Error.WriteLine("FAIL room chat contract: " + e); return 1; }
    }
}
