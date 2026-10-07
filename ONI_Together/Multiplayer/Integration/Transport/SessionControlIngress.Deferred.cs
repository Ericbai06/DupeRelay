using System.Collections.Generic;
using System.Diagnostics;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    public sealed partial class SessionControlIngress
    {
        private const int MaximumDeferredHellos = 32;
        private const int DeferredHelloTimeoutSeconds = 20;
        // Only the native transport's game-thread poll enters this queue.
        // Admission remains on that same thread, after the native poll returns.
        private readonly List<DeferredHello> _deferredHellos = new List<DeferredHello>();
        private bool _pumpingDeferredHellos;
        private bool _dispatchingDeferredHello;

        private sealed class DeferredHello
        {
            internal readonly ClientHello Hello;
            internal readonly TrustedTransportBinding Peer;
            internal readonly long StartedAt;

            internal DeferredHello(ClientHello hello, TrustedTransportBinding peer, long startedAt)
            {
                Hello = hello;
                Peer = peer;
                StartedAt = startedAt;
            }
        }

        private SessionControlIngressStatus RetainDeferredHello(
            ClientHello hello, TrustedTransportBinding peer)
        {
            for (int index = 0; index < _deferredHellos.Count; index++)
            {
                DeferredHello pending = _deferredHellos[index];
                if (pending.Peer.Source.AuthenticatedSenderId != peer.Source.AuthenticatedSenderId)
                    continue;
                // Duplicates cannot refresh either the request or its deadline.
                // A superseding carrier replaces the binding, retaining the
                // original deadline so reconnect churn cannot hold the host.
                if (!pending.Peer.Connection.Equals(peer.Connection))
                    _deferredHellos[index] = new DeferredHello(hello, peer, pending.StartedAt);
                return SessionControlIngressStatus.Applied;
            }
            if (_deferredHellos.Count >= MaximumDeferredHellos)
            {
                SendRefusal(peer, ClientAdmissionRefusal.SnapshotRecutBusyReason);
                return SessionControlIngressStatus.Rejected;
            }
            _deferredHellos.Add(new DeferredHello(hello, peer, Stopwatch.GetTimestamp()));
            return SessionControlIngressStatus.Applied;
        }

        private bool HasDeferredHello(TrustedTransportBinding peer)
        {
            foreach (DeferredHello pending in _deferredHellos)
                if (pending.Peer.Source.AuthenticatedSenderId == peer.Source.AuthenticatedSenderId)
                    return true;
            return false;
        }

        public SessionControlIngressStatus PumpDeferredHellos()
            => PumpDeferredHellos(Stopwatch.GetTimestamp());

        internal SessionControlIngressStatus PumpDeferredHellos(long now)
        {
            if (_pumpingDeferredHellos || _deferredHellos.Count == 0)
                return SessionControlIngressStatus.Applied;
            _pumpingDeferredHellos = true;
            var deferred = _hostAdmissions as IDeferredHostAdmissionPort;
            try
            {
                // Discard departed connections even while the host is still
                // draining commands. Never answer a replacement connection
                // using a retired connection's retained request.
                for (int index = _deferredHellos.Count - 1; index >= 0; index--)
                {
                    DeferredHello pending = _deferredHellos[index];
                    bool current = IsDeferredPeerCurrent(pending.Peer);
                    bool expired = now - pending.StartedAt
                        >= Stopwatch.Frequency * (long)DeferredHelloTimeoutSeconds;
                    if (current && !expired) continue;
                    _deferredHellos.RemoveAt(index);
                    if (current)
                        SendRefusal(pending.Peer, ClientAdmissionRefusal.SnapshotRecutBusyReason);
                }

                int budget = _deferredHellos.Count;
                while (budget-- > 0 && _deferredHellos.Count != 0)
                {
                    if (deferred?.ShouldDeferHello() == true) break;
                    DeferredHello pending = _deferredHellos[0];
                    _deferredHellos.RemoveAt(0);
                    if (!IsDeferredPeerCurrent(pending.Peer)) continue;
                    _dispatchingDeferredHello = true;
                    SessionControlIngressStatus result;
                    try { result = HandleHello(pending.Hello, pending.Peer.Source); }
                    finally { _dispatchingDeferredHello = false; }
                    if (result == SessionControlIngressStatus.Terminal)
                        return result;
                }
                return SessionControlIngressStatus.Applied;
            }
            finally
            {
                _pumpingDeferredHellos = false;
                if (_deferredHellos.Count == 0)
                    deferred?.OnDeferredHellosDrained();
            }
        }

        private bool IsDeferredPeerCurrent(TrustedTransportBinding expected)
            => _bindings.TryResolveHostPeer(expected.Source, out TrustedTransportBinding current)
                && current != null
                && current.Connection.Equals(expected.Connection)
                && current.LeaseBinding.Equals(expected.LeaseBinding);
    }
}
