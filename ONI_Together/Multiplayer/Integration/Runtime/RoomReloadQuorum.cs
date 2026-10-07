using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// A fixed authenticated membership barrier. The transport owner authenticates
    /// each key and samples the absolute deadline before handling incoming packets.
    /// </summary>
    public sealed class RoomReloadQuorum
    {
        public const int MaximumParticipants = 32;
        private readonly HashSet<string> _participants = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _prepared = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _loaded = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _released = new HashSet<string>(StringComparer.Ordinal);
        private bool _hostLoaded;
        private bool _snapshotStarted;
        private bool _releaseStarted;
        private bool _timedOut;

        public RoomReloadIdentity Identity { get; }
        public double DeadlineSeconds { get; }
        public int ParticipantCount => _participants.Count;
        public bool AllPrepared => !_timedOut && _prepared.Count == _participants.Count;
        public bool CanRelease => !_timedOut && _snapshotStarted && _hostLoaded
            && _loaded.Count == _participants.Count;
        public bool IsComplete => !_timedOut && _releaseStarted
            && _released.Count == _participants.Count;

        public RoomReloadQuorum(RoomReloadIdentity identity, IEnumerable<string> participants,
            double nowSeconds, double timeoutSeconds)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (participants == null) throw new ArgumentNullException(nameof(participants));
            if (!Finite(nowSeconds) || nowSeconds < 0) throw new ArgumentOutOfRangeException(nameof(nowSeconds));
            if (!Finite(timeoutSeconds) || timeoutSeconds <= 0
                || !Finite(nowSeconds + timeoutSeconds))
                throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
            DeadlineSeconds = nowSeconds + timeoutSeconds;
            foreach (string key in participants)
            {
                if (string.IsNullOrWhiteSpace(key) || key.Length > 256 || !_participants.Add(key))
                    throw new ArgumentException("Reload participants must have unique bounded identities.", nameof(participants));
                if (_participants.Count > MaximumParticipants)
                    throw new ArgumentException("Reload participant limit exceeded.", nameof(participants));
            }
        }

        public bool MarkPrepared(string peer, RoomReloadIdentity identity)
        {
            if (!Matches(peer, identity)) return false;
            if (_prepared.Contains(peer)) return true;
            if (_snapshotStarted) return false;
            return _prepared.Add(peer);
        }

        public bool BeginSnapshotTransfer()
        {
            if (!AllPrepared) return false;
            _snapshotStarted = true;
            return true;
        }

        public bool MarkLoaded(string peer, RoomReloadIdentity identity)
        {
            if (!_snapshotStarted || !Matches(peer, identity) || !_prepared.Contains(peer)) return false;
            if (_loaded.Contains(peer)) return true;
            if (_releaseStarted) return false;
            return _loaded.Add(peer);
        }

        public bool MarkHostLoaded(RoomReloadIdentity identity)
        {
            if (_timedOut || !_snapshotStarted || !Identity.Equals(identity)) return false;
            _hostLoaded = true;
            return true;
        }

        public bool BeginRelease()
        {
            if (!CanRelease) return false;
            _releaseStarted = true;
            return true;
        }

        public bool MarkReleased(string peer, RoomReloadIdentity identity)
        {
            if (!_releaseStarted || !Matches(peer, identity) || !_loaded.Contains(peer)) return false;
            _released.Add(peer);
            return true;
        }

        /// <summary>Only the authenticated membership owner may remove a departed member.</summary>
        public bool RemoveAuthenticatedMember(string peer)
        {
            if (peer == null || _timedOut || !_participants.Remove(peer)) return false;
            _prepared.Remove(peer);
            _loaded.Remove(peer);
            _released.Remove(peer);
            return true;
        }

        /// <summary>Timeout latches; late packets or a backwards clock cannot revive this round.</summary>
        public bool HasTimedOut(double nowSeconds)
        {
            if (!Finite(nowSeconds) || nowSeconds < 0) throw new ArgumentOutOfRangeException(nameof(nowSeconds));
            if (!IsComplete && nowSeconds >= DeadlineSeconds) _timedOut = true;
            return _timedOut;
        }

        private bool Matches(string peer, RoomReloadIdentity identity)
            => !_timedOut && peer != null && _participants.Contains(peer) && Identity.Equals(identity);
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
