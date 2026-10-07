using System;
using System.Collections.Generic;
using System.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Presentation;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    /// <summary>Authenticated, disposable visual updates outside deterministic ingress.</summary>
    internal sealed class NetworkPlayerPresenceChannel
    {
        // Unreliable updates need periodic repair even when the pointer is idle.
        // This leaves room for a lost heartbeat before the three-second expiry.
        internal const double HeartbeatSeconds = 1;
        private sealed class LocalDelivery
        {
            internal NativeTransportCarrier Carrier;
            internal long Revision;
            internal double SentAt;
            internal bool Connected;
        }
        private readonly object _gate = new object();
        private readonly Func<NetworkSessionTransportDirectory> _directory;
        private readonly INativeTransportSender _sender;
        private readonly Func<long> _liveGeneration;
        private readonly Func<bool> _isHost;
        private readonly PlayerPresenceStore _store = new PlayerPresenceStore();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Func<double> _elapsedSeconds;
        private readonly List<LocalDelivery> _localDeliveries = new List<LocalDelivery>();
        private long _generation, _sequence, _actionSequence;
        private long _localRevision, _localActionSequence;
        private PlayerPresenceSnapshot _localSnapshot;
        private string _lastAction = string.Empty;
        private NetworkSessionTransportDirectory _session;

        internal NetworkPlayerPresenceChannel(Func<NetworkSessionTransportDirectory> directory,
            INativeTransportSender sender, Func<long> liveGeneration, Func<bool> isHost)
            : this(directory, sender, liveGeneration, isHost, null) { }

        internal NetworkPlayerPresenceChannel(Func<NetworkSessionTransportDirectory> directory,
            INativeTransportSender sender, Func<long> liveGeneration, Func<bool> isHost,
            Func<double> elapsedSeconds)
        {
            _directory = directory;
            _sender = sender;
            _liveGeneration = liveGeneration;
            _isHost = isHost;
            _elapsedSeconds = elapsedSeconds;
        }

        private double Now => _elapsedSeconds == null ? _clock.Elapsed.TotalSeconds : _elapsedSeconds();

        internal void Reset()
        {
            lock (_gate)
            {
                _store.Clear();
                _generation = _sequence = _actionSequence = 0;
                _lastAction = string.Empty;
                _session = null;
                _localDeliveries.Clear();
                _localSnapshot = null;
                _localRevision = _localActionSequence = 0;
            }
        }

        private bool Refresh()
        {
            long generation = _liveGeneration();
            NetworkSessionTransportDirectory directory = _directory();
            if (generation != _generation || !ReferenceEquals(directory, _session))
            {
                Reset();
                _generation = generation;
                _session = directory;
            }
            return generation > 0 && directory != null;
        }

        internal void RecordLocalAction(string proposalId)
        {
            lock (_gate)
            {
                if (!Refresh() || string.IsNullOrWhiteSpace(proposalId)) return;
                _lastAction = proposalId;
                _actionSequence++;
            }
        }

        internal bool Publish(PlayerPresenceSnapshot snapshot)
        {
            if (snapshot == null) return false;
            lock (_gate)
            {
                if (!Refresh()) return false;
                if (!snapshot.SamePresentation(_localSnapshot) || _localActionSequence != _actionSequence)
                {
                    _localSnapshot = snapshot;
                    _localActionSequence = _actionSequence;
                    _localRevision++;
                }
                double now = Now;
                bool published = false, isHost = _isHost();
                WirePayload payload = null;
                foreach (LocalDelivery delivery in _localDeliveries) delivery.Connected = false;
                if (isHost)
                {
                    foreach (AuthenticatedTransportConnection peer in _session.ReadPresencePeers())
                        if (AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer,
                            out NativeTransportCarrier carrier))
                            published |= PublishTo(carrier, now, isHost, ref payload);
                }
                else if (_session.TryResolveClientHost(out AuthenticatedTransportConnection host)
                    && AuthenticatedCarrierResolver.TryResolveClientHostCarrier(
                        _session, host, out NativeTransportCarrier carrier))
                    published = PublishTo(carrier, now, isHost, ref payload);
                for (int index = _localDeliveries.Count - 1; index >= 0; index--)
                    if (!_localDeliveries[index].Connected) _localDeliveries.RemoveAt(index);
                return published;
            }
        }

        private bool PublishTo(NativeTransportCarrier carrier, double now, bool isHost,
            ref WirePayload payload)
        {
            LocalDelivery delivery = null;
            foreach (LocalDelivery candidate in _localDeliveries)
                if (ReferenceEquals(candidate.Carrier, carrier)) { delivery = candidate; break; }
            if (delivery == null)
            {
                delivery = new LocalDelivery { Carrier = carrier };
                _localDeliveries.Add(delivery);
            }
            delivery.Connected = true;
            if (delivery.Revision == _localRevision && now - delivery.SentAt < HeartbeatSeconds)
                return false;
            if (payload == null)
                payload = Encode(new PlayerPresenceMessage { Generation = _generation,
                    Host = isHost, Snapshot = _localSnapshot.WithIdentity(0, ++_sequence)
                        .WithAction(_lastAction, _actionSequence) });
            if (payload == null) return false;
            if (!Send(carrier, payload)) return false;
            // A failed native send is retried at the next sample, independently
            // for each peer; a successful unreliable send is repaired by heartbeat.
            delivery.Revision = _localRevision;
            delivery.SentAt = now;
            return true;
        }

        internal bool Receive(ImmutablePayload bytes, TrustedTransportIdentity source)
        {
            lock (_gate)
            {
                if (!Refresh() || source == null
                    || !PlayerPresenceCodec.TryDecode(bytes, out PlayerPresenceMessage message)
                    || message.Generation != _generation) return false;
                if (_isHost())
                {
                    if (source.SenderIsHost || message.Host
                        || !_session.TryResolveHostPeer(source, out AuthenticatedTransportConnection peer)
                        || !AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer, out _))
                        return false;
                    // Sender-provided actor and connection identifiers have no authority.
                    message.ConnectionGeneration = source.ConnectionGeneration;
                    message.Snapshot = message.Snapshot.WithIdentity(
                        source.AuthenticatedSenderId, message.Snapshot.Sequence);
                    if (!_store.Accept(message, Now)) return false;
                    Broadcast(message, source.AuthenticatedSenderId);
                    return true;
                }
                if (!source.SenderIsHost
                    || !_session.TryResolveClientHost(out AuthenticatedTransportConnection host)
                    || !SameSource(source, host.Identity)
                    || !AuthenticatedCarrierResolver.TryResolveClientHostCarrier(_session, host, out _))
                    return false;
                if (message.Host)
                {
                    message.ConnectionGeneration = source.ConnectionGeneration;
                    message.Snapshot = message.Snapshot.WithIdentity(
                        source.AuthenticatedSenderId, message.Snapshot.Sequence);
                }
                else if (message.Snapshot.ActorId == 0 || message.ConnectionGeneration <= 0) return false;
                return _store.Accept(message, Now);
            }
        }

        internal IReadOnlyList<PlayerPresenceSnapshot> ReadRemote()
        {
            lock (_gate)
            {
                if (!Refresh()) return Array.Empty<PlayerPresenceSnapshot>();
                if (!_isHost() && !_session.TryResolveClientHost(out _))
                { _store.Clear(); return Array.Empty<PlayerPresenceSnapshot>(); }
                bool isHost = _isHost();
                IReadOnlyList<AuthenticatedTransportConnection> peers = isHost ? _session.ReadPresencePeers() : null;
                return _store.Read(Now, message =>
                {
                    if (!isHost) return true;
                    foreach (AuthenticatedTransportConnection peer in peers)
                        if (peer.Identity.AuthenticatedSenderId == message.Snapshot.ActorId
                            && peer.Identity.ConnectionGeneration == message.ConnectionGeneration)
                            return true;
                    return false;
                });
            }
        }

        private bool Broadcast(PlayerPresenceMessage message, ulong exclude)
        {
            bool published = false;
            WirePayload payload = null;
            foreach (AuthenticatedTransportConnection peer in _session.ReadPresencePeers())
            {
                if (peer.Identity.AuthenticatedSenderId == exclude) continue;
                if (AuthenticatedCarrierResolver.TryResolveHostPeerCarrier(_session, peer,
                    out NativeTransportCarrier carrier))
                {
                    if (payload == null) payload = Encode(message);
                    if (payload == null) return false;
                    published |= Send(carrier, payload);
                }
            }
            return published;
        }
        private static WirePayload Encode(PlayerPresenceMessage message)
        {
            try { return new WirePayload(WirePayloadCategory.Presence, PlayerPresenceCodec.Encode(message)); }
            catch (Exception) { return null; }
        }

        private bool Send(NativeTransportCarrier carrier, WirePayload payload)
        {
            try
            {
                return _sender.TrySend(carrier, payload) == NativeTransportSendResult.Published;
            }
            catch (Exception) { return false; } // Advisory delivery cannot terminate the simulation.
        }
        private static bool SameSource(TrustedTransportIdentity left, TrustedTransportIdentity right)
            => left.AuthenticatedSenderId == right.AuthenticatedSenderId
                && left.SenderIsHost == right.SenderIsHost
                && left.ConnectionGeneration == right.ConnectionGeneration
                && left.SessionEpoch == right.SessionEpoch;
    }
}
