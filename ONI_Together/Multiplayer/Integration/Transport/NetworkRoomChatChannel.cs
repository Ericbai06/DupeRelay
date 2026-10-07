using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Chat;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    // Reliable authenticated room traffic. No command plane or simulation state is consulted.
    internal sealed class NetworkRoomChatChannel
    {
        private sealed class Delivery
        {
            internal NativeTransportCarrier Carrier;
            internal bool Started, AwaitingAck;
            internal long Sequence, ConfirmedSequence, Handshake;
            internal double RetryAt, NextStartAt;
        }
        private sealed class Pending { internal string Text; internal double SentAt; }
        private sealed class Receipt { internal string Text, Error; internal long? Sequence; }
        private sealed class Rate { internal double Window; internal int Count; }
        private readonly object _gate = new object();
        private readonly Func<NetworkSessionTransportDirectory> _directory;
        private readonly INativeTransportSender _sender;
        private readonly Func<bool> _available, _isHost;
        private readonly Func<double> _time;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<RoomChatMessage> _messages = new List<RoomChatMessage>();
        private readonly List<Delivery> _deliveries = new List<Delivery>();
        private readonly Dictionary<string, Receipt> _receipts = new Dictionary<string, Receipt>(StringComparer.Ordinal);
        private readonly Queue<string> _receiptOrder = new Queue<string>();
        private readonly Dictionary<string, Pending> _pending = new Dictionary<string, Pending>(StringComparer.Ordinal);
        private readonly Dictionary<string, RoomChatMessage> _requests = new Dictionary<string, RoomChatMessage>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, Rate> _rates = new Dictionary<ulong, Rate>();
        private readonly HashSet<NativeTransportCarrier> _retiredCarriers = new HashSet<NativeTransportCarrier>();
        private NetworkSessionTransportDirectory _session;
        private NativeTransportCarrier _clientCarrier;
        private string _room, _localActor;
        private long _head, _handshakeSequence, _clientHandshake, _lastAcknowledgedHead;
        private double _lastAckAt;
        private bool _ackPending;
        private bool _retainingRecovery, _recoveryWasHost, _recoveryRebound;
        internal NetworkRoomChatChannel(Func<NetworkSessionTransportDirectory> directory, INativeTransportSender sender,
            Func<bool> available, Func<bool> isHost, Func<double> elapsedSeconds = null)
        { _directory = directory; _sender = sender; _available = available; _isHost = isHost; _time = elapsedSeconds; }
        private double Now => _time == null ? _clock.Elapsed.TotalSeconds : _time();
        internal void Reset()
        {
            lock (_gate) { _messages.Clear(); _deliveries.Clear(); _pending.Clear(); _receipts.Clear(); _receiptOrder.Clear(); _requests.Clear(); _rates.Clear(); _retiredCarriers.Clear(); _clientCarrier = null; _retainingRecovery = _recoveryWasHost = _recoveryRebound = false; _session = null; _room = _localActor = null; _head = _handshakeSequence = _clientHandshake = _lastAcknowledgedHead = 0; _lastAckAt = 0; _ackPending = false; }
        }
        internal void BeginRecovery()
        {
            lock (_gate)
            {
                if (!_retainingRecovery) _recoveryWasHost = _isHost();
                _retainingRecovery = true;
                _recoveryRebound = false;
                if (_session != null)
                {
                    foreach (var peer in _session.ReadPresencePeers())
                        if (AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer, out var peerCarrier))
                            _retiredCarriers.Add(peerCarrier);
                    if (_session.TryResolveClientHost(out var host)
                        && AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out var hostCarrier))
                        _retiredCarriers.Add(hostCarrier);
                }
                ResetDelivery();
            }
        }
        private void ResetDelivery()
        {
            _deliveries.Clear();
            _clientCarrier = null;
            _clientHandshake = _lastAcknowledgedHead = 0;
            _lastAckAt = 0;
            _ackPending = false;
            // The previous host may already have accepted these requests.
            // Preserve their outcome as unknown; never resend them on a new carrier.
            foreach (var pair in new List<KeyValuePair<string, Pending>>(_pending))
                RetirePending(pair.Key, pair.Value.Text, "recovery_interrupted", null);
        }
        private bool Refresh(bool requireLive = true)
        {
            var directory = _directory();
            if (!ReferenceEquals(directory, _session))
            {
                if (_retainingRecovery) ResetDelivery(); else Reset();
                _session = directory;
                if (_retainingRecovery && directory != null) _recoveryRebound = true;
            }
            if (directory == null) return false;
            if (_isHost())
            {
                if (_room == null) _room = Guid.NewGuid().ToString("N");
                bool live = _available();
                if (_recoveryRebound && live && !SessionRecovery.IsHoldingWorld) _retainingRecovery = false;
                return !requireLive || live;
            }
            if (!directory.TryResolveClientHost(out var host)
                || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(directory, host, out var carrier)
                || _retiredCarriers.Contains(carrier))
            {
                if (_retainingRecovery) ResetDelivery();
                else
                { _room = _localActor = null; _head = 0; _messages.Clear(); _pending.Clear(); _receipts.Clear(); _receiptOrder.Clear(); _requests.Clear(); _clientCarrier = null; _clientHandshake = _lastAcknowledgedHead = 0; _ackPending = false; }
                return false;
            }
            if (!ReferenceEquals(carrier, _clientCarrier))
            {
                ResetDelivery();
                _clientCarrier = carrier;
            }
            if (requireLive && (!_available() || _clientHandshake <= 0)) return false;
            if (_clientHandshake > 0 && _available() && !SessionRecovery.IsHoldingWorld)
                _retainingRecovery = false;
            return true;
        }
        internal RoomChatReadResult Read(long after, int limit, string room)
        {
            lock (_gate)
            {
                bool available = Refresh() && _room != null;
                bool readable = available || (_retainingRecovery && _room != null);
                long oldest = _messages.Count == 0 ? _head + 1 : _messages[0].Sequence;
                var result = new RoomChatReadResult { Available = available, RoomId = readable ? _room : null, SelfSenderId = readable ? ((_isHost() || (_retainingRecovery && _recoveryWasHost)) ? "host" : _localActor) : null,
                    OldestSequence = oldest, NextSequence = after,
                    ResetRequired = readable && ((room != null && room != _room) || after > _head || (after != 0 && after < oldest - 1)) };
                if (!readable) return result;
                if (result.ResetRequired) after = 0;
                var messages = new List<RoomChatMessage>();
                foreach (var message in _messages) if (message.Sequence > after)
                { if (messages.Count == limit) { result.HasMore = true; break; } messages.Add(message); }
                result.Messages = messages;
                result.Requests = ReadRequests();
                result.NextSequence = messages.Count == 0 ? (result.ResetRequired ? 0 : after) : messages[messages.Count - 1].Sequence;
                return result;
            }
        }
        private IReadOnlyList<RoomChatRequestStatus> ReadRequests()
        {
            var result = new List<RoomChatRequestStatus>();
            foreach (var pair in _pending)
                result.Add(new RoomChatRequestStatus { RequestId = pair.Key, Status = "queued" });
            string[] receipts = _receiptOrder.ToArray();
            int available = 256 - result.Count;
            for (int index = Math.Max(0, receipts.Length - available); index < receipts.Length; index++)
            {
                string request = receipts[index];
                Receipt receipt = _receipts[request];
                result.Add(new RoomChatRequestStatus { RequestId = request,
                    Status = receipt.Error == null ? "accepted" : "rejected", Sequence = receipt.Sequence,
                    ErrorCode = receipt.Error, ErrorMessage = receipt.Error == null ? null : RejectionMessage(receipt.Error) });
            }
            return result;
        }
        private static string RejectionMessage(string error)
            => error == "rate_limited" ? "The host rejected this message because chat is limited to 8 messages per 10 seconds."
                : error == "request_conflict" ? "The host rejected this requestId because it already names another message."
                : error == "recovery_interrupted" ? "Delivery was not confirmed before recovery. This message will not be sent again automatically."
                : "The host rejected this chat request.";
        internal RoomChatSendResult Send(string text, string request)
        {
            lock (_gate)
            {
                if (!Refresh()) return RoomChatSendResult.Error(_session == null ? "unavailable" : "not_connected", "No authenticated multiplayer connection is available.");
                if (_room == null) return RoomChatSendResult.Error("not_connected", "Waiting for the host chat room handshake.");
                if (_isHost())
                {
                    var result = Accept(text, request, "host", "Host", true, 0);
                    if (result.Ok) RetirePending(request, text, null, result.Sequence);
                    Pump(); return result;
                }
                foreach (var message in _messages)
                    if (message.SenderId == _localActor && message.RequestId == request)
                        return message.Text == text ? Result(request, "accepted", message.Sequence)
                            : RoomChatSendResult.Error("request_conflict", "This requestId already names another message.");
                if (_receipts.TryGetValue(request, out var receipt))
                {
                    if (receipt.Text != text) return RoomChatSendResult.Error("request_conflict", "This requestId already names another message.");
                    return receipt.Error == null ? Result(request, "accepted", receipt.Sequence)
                        : RoomChatSendResult.Error(receipt.Error, RejectionMessage(receipt.Error));
                }
                if (_pending.TryGetValue(request, out Pending previous))
                {
                    if (previous.Text != text) return RoomChatSendResult.Error("request_conflict", "This requestId already names another message.");
                    return Result(request, "queued", null);
                }
                if (_pending.Count >= 256) return RoomChatSendResult.Error("rate_limited", "Too many outstanding chat requests.");
                if (!WithinRate(0)) return RoomChatSendResult.Error("rate_limited", "Chat permits 8 messages per 10 seconds.");
                if (!_session.TryResolveClientHost(out var host) || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out var carrier))
                    return RoomChatSendResult.Error("not_connected", "The authenticated host is disconnected.");
                if (!SendPacket(carrier, Request(text, request))) return RoomChatSendResult.Error("send_failed", "The native transport rejected the chat send.");
                _pending.Add(request, new Pending { Text = text, SentAt = Now });
                return Result(request, "queued", null);
            }
        }
        private RoomChatSendResult Result(string request, string status, long? sequence)
            => new RoomChatSendResult { Ok = true, RoomId = _room, RequestId = request, Status = status, Sequence = sequence };
        private RoomChatPacket Request(string text, string request)
            => new RoomChatPacket { Kind = RoomChatKind.Request, RoomId = _room, Message = new RoomChatMessage { Text = text, RequestId = request } };
        private RoomChatSendResult Accept(string text, string request, string actor, string name, bool host, ulong rateActor)
        {
            string key = actor + ":" + request;
            if (_requests.TryGetValue(key, out var existing))
                return existing.Text == text ? Result(request, "accepted", existing.Sequence)
                    : RoomChatSendResult.Error("request_conflict", "This requestId already names another message.");
            if (!WithinRate(rateActor)) return RoomChatSendResult.Error("rate_limited", "Chat permits 8 messages per 10 seconds.");
            var message = new RoomChatMessage { Sequence = ++_head, RequestId = request, Text = text,
                SenderId = actor, SenderName = name, Host = host, TimestampUtc = System.DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) };
            Append(message); _requests[key] = message;
            return Result(request, "accepted", message.Sequence);
        }
        private bool WithinRate(ulong actor)
        {
            double now = Now;
            if (!_rates.TryGetValue(actor, out var rate)) { rate = new Rate { Window = now }; _rates[actor] = rate; }
            if (now - rate.Window >= 10) { rate.Window = now; rate.Count = 0; }
            if (rate.Count >= 8) return false;
            rate.Count++; return true;
        }
        private void Append(RoomChatMessage message)
        {
            _messages.Add(message); _head = Math.Max(_head, message.Sequence);
            if (_messages.Count > 256)
            {
                var removed = _messages[0]; _messages.RemoveAt(0);
                _requests.Remove(removed.SenderId + ":" + removed.RequestId);
                // Pending requests belong to the local author; history eviction never retires them.
            }
        }
        internal bool Receive(ImmutablePayload bytes, TrustedTransportIdentity source)
        {
            lock (_gate)
            {
                if (!Refresh(false) || source == null || !RoomChatCodec.TryDecode(bytes, out var packet)) return false;
                if (_isHost())
                {
                    if (source.SenderIsHost || packet.RoomId != _room
                        || !_session.TryResolveHostPeer(source, out var peer)
                        || !AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer, out var carrier)
                        || _retiredCarriers.Contains(carrier)) return false;
                    if (packet.Kind == RoomChatKind.Acknowledge)
                    {
                        var delivery = _deliveries.Find(d => ReferenceEquals(d.Carrier, carrier));
                        if (delivery == null || packet.Head > _head || packet.Handshake > delivery.Handshake) return false;
                        // A duplicate or delayed ACK never rewinds a later completed handshake.
                        if (packet.Handshake < delivery.Handshake) return true;
                        long oldest = _messages.Count == 0 ? _head + 1 : _messages[0].Sequence;
                        if (delivery.AwaitingAck)
                        {
                            delivery.Sequence = Math.Max(oldest - 1, packet.Head);
                            delivery.ConfirmedSequence = packet.Head;
                            delivery.Started = true; delivery.AwaitingAck = false;
                            delivery.NextStartAt = Now + 2;
                        }
                        else delivery.ConfirmedSequence = Math.Max(delivery.ConfirmedSequence, packet.Head);
                        return true;
                    }
                    if (packet.Kind != RoomChatKind.Request) return false;
                    string actor = source.AuthenticatedSenderId.ToString(CultureInfo.InvariantCulture);
                    var result = Accept(packet.Message.Text, packet.Message.RequestId, actor, "Player " + actor, false, source.AuthenticatedSenderId);
                    if (!result.Ok) return SendPacket(carrier, new RoomChatPacket { Kind = RoomChatKind.Reject,
                        RoomId = _room, Message = new RoomChatMessage { RequestId = packet.Message.RequestId }, Error = result.ErrorCode });
                    // Echo confirmed retries only after this carrier has received the history prefix.
                    var priorDelivery = _deliveries.Find(d => ReferenceEquals(d.Carrier, carrier));
                    if (_requests.TryGetValue(actor + ":" + packet.Message.RequestId, out var accepted)
                        && priorDelivery != null && priorDelivery.Sequence >= accepted.Sequence)
                        SendPacket(carrier, new RoomChatPacket { Kind = RoomChatKind.Publish, RoomId = _room, Message = accepted });
                    Pump(); return true;
                }
                if (!source.SenderIsHost || !_session.TryResolveClientHost(out var host)
                    || !Same(source, host.Identity) || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out _)) return false;
                if (packet.Kind == RoomChatKind.Start)
                {
                    if (_room != null && packet.RoomId != _room)
                    { _messages.Clear(); _pending.Clear(); _receipts.Clear(); _receiptOrder.Clear(); _requests.Clear(); _head = _clientHandshake = _lastAcknowledgedHead = 0; _ackPending = false; }
                    _room = packet.RoomId; _localActor = packet.Recipient;
                    if (packet.Handshake < _clientHandshake) return true;
                    _clientHandshake = packet.Handshake;
                    _recoveryRebound = true;
                    if (packet.Oldest > _head + 1) { _messages.Clear(); _head = packet.Oldest - 1; }
                    Acknowledge(force: true);
                    return true;
                }
                if (_room != packet.RoomId || _clientHandshake <= 0) return false;
                if (packet.Kind == RoomChatKind.Reject)
                {
                    if (_pending.TryGetValue(packet.Message.RequestId, out var pending))
                    { RetirePending(packet.Message.RequestId, pending.Text, packet.Error, null); }
                    return true;
                }
                if (packet.Kind != RoomChatKind.Publish) return false;
                if (packet.Message.Sequence <= _head) return _messages.Exists(m => m.Sequence == packet.Message.Sequence && m.SenderId == packet.Message.SenderId && m.RequestId == packet.Message.RequestId && m.Text == packet.Message.Text);
                // The host reliable channel is ordered; first history sequence can start after retained history eviction.
                if (packet.Message.Sequence != _head + 1) return false;
                Append(packet.Message);
                if (packet.Message.SenderId == _localActor && _pending.TryGetValue(packet.Message.RequestId, out var confirmed))
                    RetirePending(packet.Message.RequestId, confirmed.Text,
                        confirmed.Text == packet.Message.Text ? null : "request_conflict",
                        confirmed.Text == packet.Message.Text ? (long?)packet.Message.Sequence : null);
                else if (packet.Message.SenderId == _localActor
                    && _receipts.TryGetValue(packet.Message.RequestId, out var interrupted)
                    && interrupted.Error == "recovery_interrupted")
                    RetirePending(packet.Message.RequestId, interrupted.Text,
                        interrupted.Text == packet.Message.Text ? null : "request_conflict",
                        interrupted.Text == packet.Message.Text ? (long?)packet.Message.Sequence : null);
                Acknowledge(force: false);
                return true;
            }
        }
        private void RetirePending(string request, string text, string error, long? sequence)
        {
            _pending.Remove(request);
            if (!_receipts.ContainsKey(request)) _receiptOrder.Enqueue(request);
            _receipts[request] = new Receipt { Text = text, Error = error, Sequence = sequence };
            while (_receiptOrder.Count > 256) _receipts.Remove(_receiptOrder.Dequeue());
        }
        private void Acknowledge(bool force)
        {
            if (_room == null || _clientHandshake <= 0 || (!force && Now - _lastAckAt < 0.5)) return;
            if (!_session.TryResolveClientHost(out var host)
                || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out var carrier)) return;
            _lastAckAt = Now;
            _ackPending = !SendPacket(carrier, new RoomChatPacket { Kind = RoomChatKind.Acknowledge,
                RoomId = _room, Head = _head, Handshake = _clientHandshake });
            if (!_ackPending) _lastAcknowledgedHead = _head;
        }
        internal void Pump()
        {
            lock (_gate)
            {
                if (!Refresh()) return;
                if (!_isHost())
                {
                    if (_room == null || !_session.TryResolveClientHost(out var host)
                        || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out var carrier)) return;
                    if (_ackPending || _head != _lastAcknowledgedHead) Acknowledge(force: false);
                    int retries = 0;
                    foreach (var pair in _pending)
                        if (Now - pair.Value.SentAt >= 2 && !_messages.Exists(m => m.SenderId == _localActor && m.RequestId == pair.Key))
                        { if (++retries > 8) break; SendPacket(carrier, Request(pair.Value.Text, pair.Key)); pair.Value.SentAt = Now; }
                    return;
                }
                var connected = new HashSet<NativeTransportCarrier>();
                foreach (var peer in _session.ReadPresencePeers())
                {
                    if (!AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer, out var carrier)
                        || _retiredCarriers.Contains(carrier)) continue;
                    connected.Add(carrier);
                    var delivery = _deliveries.Find(d => ReferenceEquals(d.Carrier, carrier));
                    if (delivery == null) { delivery = new Delivery { Carrier = carrier }; _deliveries.Add(delivery); }
                    if (Now < delivery.RetryAt) continue;
                    long oldest = _messages.Count == 0 ? _head + 1 : _messages[0].Sequence;
                    if (!delivery.Started || delivery.Sequence < oldest - 1 || Now >= delivery.NextStartAt)
                    {
                        if (Now >= delivery.NextStartAt)
                        {
                            if (!delivery.AwaitingAck) delivery.Handshake = ++_handshakeSequence;
                            if (!SendPacket(carrier, new RoomChatPacket { Kind = RoomChatKind.Start, RoomId = _room,
                                Head = _head, Oldest = oldest, Handshake = delivery.Handshake,
                                Recipient = peer.Identity.AuthenticatedSenderId.ToString(CultureInfo.InvariantCulture) }))
                            { delivery.RetryAt = Now + 0.5; continue; }
                            delivery.AwaitingAck = true;
                            delivery.NextStartAt = Now + 0.5;
                        }
                    }
                    if (!delivery.Started) continue;
                    int count = 0;
                    foreach (var message in _messages)
                    {
                        if (message.Sequence <= delivery.Sequence) continue;
                        if (++count > 32) break;
                        if (!SendPacket(carrier, new RoomChatPacket { Kind = RoomChatKind.Publish, RoomId = _room, Message = message }))
                        { delivery.RetryAt = Now + 0.5; break; }
                        delivery.Sequence = message.Sequence;
                    }
                }
                _deliveries.RemoveAll(d => !connected.Contains(d.Carrier));
                var actors = new HashSet<ulong> { 0 };
                foreach (var peer in _session.ReadPresencePeers()) actors.Add(peer.Identity.AuthenticatedSenderId);
                var expired = new List<ulong>(); foreach (var actor in _rates.Keys) if (!actors.Contains(actor)) expired.Add(actor);
                foreach (var actor in expired) _rates.Remove(actor);
            }
        }
        private bool SendPacket(NativeTransportCarrier carrier, RoomChatPacket packet)
        {
            try { return _sender.TrySend(carrier, new WirePayload(WirePayloadCategory.Chat, RoomChatCodec.Encode(packet))) == NativeTransportSendResult.Published; }
            catch (Exception) { return false; }
        }
        private static bool Same(TrustedTransportIdentity a, TrustedTransportIdentity b)
            => a.AuthenticatedSenderId == b.AuthenticatedSenderId && a.SenderIsHost == b.SenderIsHost
                && a.ConnectionGeneration == b.ConnectionGeneration && a.SessionEpoch == b.SessionEpoch;
    }
}
