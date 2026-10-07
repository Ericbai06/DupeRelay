using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Host
{
    internal sealed class HostRoomReloadPoint
    {
        internal AppliedSimulationReceipt Receipt { get; }
        internal IReadOnlyList<HostPeerAuthorityLease> LivePeers { get; }
        internal HostRoomReloadPoint(AppliedSimulationReceipt receipt, IReadOnlyList<HostPeerAuthorityLease> peers)
        { Receipt = receipt; LivePeers = peers; }
    }

    public sealed partial class HostAuthorityCoordinator
    {
        internal HostRoomReloadPoint ReadRoomReloadPoint()
        {
            lock (_gate.SyncRoot)
            {
                if (_terminal || _terminalFence.IsTripped) return null;
                var peers = new List<HostPeerAuthorityLease>();
                foreach (var peer in _leases.Snapshot())
                    if (peer.Stage == HostPeerLeaseStage.Live) peers.Add(peer);
                return new HostRoomReloadPoint(_hostAppliedReceipt, peers);
            }
        }

        internal bool JoiningPeersReadyForRoomReload
        {
            get { lock (_gate.SyncRoot) return !_terminal && _leases.JoiningPeers.Count == 0; }
        }

        internal bool TryScheduleSharedJoinPoint(CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration, IReadOnlyList<HostPeerAuthorityLease> peers,
            out string refusal)
        {
            if (peers == null || peers.Count == 0) throw new ArgumentException("Shared reload needs an exact live cohort.", nameof(peers));
            return TryScheduleJoinPointCore(snapshot, snapshotGeneration, peers, out refusal);
        }

        private bool IsExactSharedReloadCohort(IReadOnlyList<HostPeerAuthorityLease> expected)
        {
            if (expected == null || _hostAppliedReceipt == null
                || _hostAppliedReceipt.StateHash.Equals(StateHashCadence.Unsealed)
                || _activeTick != null || _activeTickHandle != null
                || _scheduler.CapturePendingCommands().Count != 0
                || _journal.Head.LastCommandSequence != _hostAppliedReceipt.LastExecutedSequence) return false;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var peer in expected)
                if (peer == null || peer.Stage != HostPeerLeaseStage.Live || !unique.Add(peer.Peer.Value)) return false;
            int matched = 0;
            foreach (var actual in _leases.Snapshot())
            {
                if (actual.Stage != HostPeerLeaseStage.Live) continue;
                bool found = false;
                foreach (var candidate in expected)
                    if (actual.Peer.Equals(candidate.Peer) && actual.Binding.Equals(candidate.Binding)
                        && actual.LeaseRevision.Equals(candidate.LeaseRevision)) { found = true; break; }
                if (!found) return false;
                matched++;
            }
            return matched == expected.Count;
        }
    }
}
