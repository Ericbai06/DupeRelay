using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    internal interface IRoomReloadWorld
    {
        bool IsHost { get; }
        CanonicalEpochGeneration? Generation { get; }
        bool TryPrepareClient(RoomReloadIdentity identity, out string failure);
        string BeginClientReload(RoomReloadIdentity identity, CanonicalSnapshot snapshot,
            System.Action<string> completed);
        bool ReleaseClient(RoomReloadIdentity identity);
        string BeginHostReload(SealedCanonicalArtifact artifact, RoomReloadIdentity identity);
        bool JoiningPeersReady { get; }
        void CloseHostQuorum();
        void ReportProgress(string stage, int completed, int total);
        void CompletePresentation();
        void Pause(string reason);
    }

    /// <summary>Same-generation current-cut reload, over existing authenticated carriers.</summary>
    internal sealed partial class NetworkRoomReloadChannel
    {
        private sealed class Member
        {
            internal string Key;
            internal NativeTransportCarrier Carrier;
            internal bool Prepared, SnapshotSent, Loaded, Released;
            internal double NextSend;
        }

        private readonly Func<NetworkSessionTransportDirectory> _directory;
        private readonly INativeTransportSender _sender;
        private readonly IRoomReloadWorld _world;
        private readonly Func<double> _time;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly RoomReloadCodec _codec = new RoomReloadCodec();
        private readonly CanonicalSnapshotCodec _snapshots = SnapshotTransferCodec.CreateSnapshotCodec();
        private readonly List<Member> _members = new List<Member>();
        private RoomReloadIdentity _identity;
        private RoomReloadQuorum _quorum;
        private SealedCanonicalArtifact _artifact;
        private AppliedSimulationReceipt _hostReceipt;
        private ImmutablePayload _snapshotPacket;
        private long _round;
        private bool _active, _failed, _snapshotStarted, _hostStarted, _hostLoadPending, _releaseStarted;
        private bool _pumping;
        private double Now => _time == null ? _clock.Elapsed.TotalSeconds : _time();

        internal NetworkRoomReloadChannel(Func<NetworkSessionTransportDirectory> directory,
            INativeTransportSender sender, IRoomReloadWorld world, Func<double> time = null)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _time = time;
        }

        internal bool IsActive => _active;

        internal bool TryBeginHost(SealedCanonicalArtifact artifact, AppliedSimulationReceipt receipt,
            IReadOnlyList<HostPeerAuthorityLease> livePeers, Func<bool> armCut)
        {
            if (!_world.IsHost || _active || artifact == null || receipt == null
                || livePeers == null || armCut == null) return false;
            NetworkSessionTransportDirectory directory = _directory();
            if (directory == null) return false;
            var members = new List<Member>();
            foreach (var peer in livePeers)
            {
                if (peer.Stage != HostPeerLeaseStage.Live
                    || !directory.TryResolveHostPeer(peer.Peer, peer.Binding, out var connection)
                    || !directory.TryResolveHostPeerCarrier(connection.Identity, out var carrier)) return false;
                members.Add(new Member { Key = PeerKey(carrier.Identity), Carrier = carrier });
            }
            ImmutablePayload snapshot = _snapshots.Encode(artifact.Snapshot);
            var identity = new RoomReloadIdentity(Guid.NewGuid().ToString("N"), checked(_round + 1),
                receipt.CanonicalGeneration, artifact.SnapshotGeneration, receipt.CompletedTick,
                receipt.LastExecutedSequence, receipt.StateHash, receipt.RequiredJournalCommitment,
                snapshot.Digest);
            if (!MatchesSnapshot(identity, artifact.Snapshot)) return false;
            var keys = new List<string>(); foreach (var member in members) keys.Add(member.Key);
            var quorum = new RoomReloadQuorum(identity, keys, Now, 600);
            ImmutablePayload packet = _codec.Encode(RoomReloadPacket.Create(
                RoomReloadPacketKind.Snapshot, identity, snapshot));
            // Everything fallible above is prepared before the authority fence.
            // After arming, all failure paths leave the room held for recovery.
            if (!armCut()) return false;
            _round = identity.Round;
            _identity = identity;
            _quorum = quorum;
            _artifact = artifact;
            _hostReceipt = receipt;
            _snapshotPacket = packet;
            _members.Clear(); _members.AddRange(members);
            _failed = _snapshotStarted = _hostStarted = _hostLoadPending = _releaseStarted = false;
            _active = true;
            _world.ReportProgress("preparing", 0, _members.Count);
            return true;
        }

        internal void Pump()
        {
            if (_pumping) return;
            _pumping = true;
            try
            {
                if (_world.IsHost) PumpHost(); else PumpClient();
            }
            finally { _pumping = false; }
        }

        internal bool Receive(ImmutablePayload bytes, TrustedTransportIdentity source)
        {
            var directory = _directory();
            if (directory == null || source == null) return false;
            if (_world.IsHost)
            {
                if (!_active || _failed || source.SenderIsHost
                    || !directory.TryResolveHostPeerCarrier(source, out var carrier)) return false;
                Member member = _members.Find(value => ReferenceEquals(value.Carrier, carrier));
                if (member == null || !_codec.TryDecode(bytes, out var packet, out _)) return false;
                if (_quorum.HasTimedOut(Now)) { Fail("Room reload confirmation timed out."); return false; }
                if (!_identity.Equals(packet.Identity)) return false;
                switch (packet.Kind)
                {
                    case RoomReloadPacketKind.Prepared:
                        if (!_quorum.MarkPrepared(member.Key, packet.Identity)) return false;
                        member.Prepared = true; return true;
                    case RoomReloadPacketKind.Loaded:
                        if (!_quorum.MarkLoaded(member.Key, packet.Identity)) return false;
                        member.Loaded = true; return true;
                    case RoomReloadPacketKind.Released:
                        if (!_quorum.MarkReleased(member.Key, packet.Identity)) return false;
                        member.Released = true; return true;
                    case RoomReloadPacketKind.Failure:
                        Fail("Player " + source.AuthenticatedSenderId + " could not synchronize: " + packet.Reason);
                        return true;
                    default: return false;
                }
            }
            if (!source.SenderIsHost || !directory.TryResolveClientHost(out var host)
                || !Same(source, host.Identity)
                || !directory.TryResolveClientHostCarrier(out var hostCarrier)
                || !Same(source, hostCarrier.Identity)
                || !_codec.TryDecode(bytes, out var clientPacket, out _)) return false;
            return ReceiveClient(clientPacket, hostCarrier);
        }

        private void PumpHost()
        {
            if (!_active || _failed) return;
            if (_quorum.HasTimedOut(Now)) { Fail("Room reload confirmation timed out."); return; }
            var directory = _directory();
            if (directory == null) { Fail("The room connection is unavailable during synchronization."); return; }
            for (int index = _members.Count - 1; index >= 0; index--)
            {
                Member member = _members[index];
                if (directory.TryResolveHostPeerCarrier(member.Carrier.Identity, out var current)
                    && ReferenceEquals(current, member.Carrier)) continue;
                // A departed exact connection cannot execute future ticks. A
                // replacement connection must join again through admission.
                _quorum.RemoveAuthenticatedMember(member.Key);
                _members.RemoveAt(index);
            }
            if (!_snapshotStarted)
            {
                foreach (Member member in _members)
                    if (!member.Prepared && Now >= member.NextSend)
                    {
                        Send(member.Carrier, RoomReloadPacketKind.Prepare);
                        member.NextSend = Now + 1;
                    }
                _world.ReportProgress("preparing", _members.FindAll(value => value.Prepared).Count, _members.Count);
                if (!_quorum.AllPrepared) return;
                if (!_quorum.BeginSnapshotTransfer()) { Fail("The room preparation barrier is inconsistent."); return; }
                _snapshotStarted = true;
                foreach (Member member in _members) member.NextSend = 0;
            }
            foreach (Member member in _members)
            {
                if (member.SnapshotSent || Now < member.NextSend) continue;
                member.SnapshotSent = TrySend(member.Carrier, _snapshotPacket, snapshot: true);
                member.NextSend = Now + 1;
            }
            if (!_hostStarted && _members.TrueForAll(value => value.SnapshotSent))
            {
                _hostStarted = _hostLoadPending = true;
                string failure = _world.BeginHostReload(_artifact, _identity);
                if (!string.IsNullOrEmpty(failure)) { _hostLoadPending = false; Fail(failure); return; }
            }
            _world.ReportProgress("loading", _members.FindAll(value => value.Loaded).Count, _members.Count);
            if (!_releaseStarted)
            {
                if (!_quorum.CanRelease || !_world.JoiningPeersReady) return;
                if (!_quorum.BeginRelease()) { Fail("The room restore barrier is inconsistent."); return; }
                _releaseStarted = true;
                foreach (Member member in _members) member.NextSend = 0;
            }
            foreach (Member member in _members)
                if (!member.Released && Now >= member.NextSend)
                {
                    Send(member.Carrier, RoomReloadPacketKind.Release);
                    member.NextSend = Now + 1;
                }
            _world.ReportProgress("confirming", _members.FindAll(value => value.Released).Count, _members.Count);
            if (!_quorum.IsComplete || !_world.JoiningPeersReady) return;
            _world.CloseHostQuorum();
            _active = false;
            _artifact = null;
            _snapshotPacket = null;
            _world.CompletePresentation();
        }

        internal bool NoteHostLoaded(RoomReloadIdentity expected)
        {
            if (!_active || !_world.IsHost || !_identity.Equals(expected)) return false;
            _hostLoadPending = false;
            if (!_failed && _quorum.HasTimedOut(Now)) { Fail("The host completed the room reload after its deadline."); return true; }
            if (!_hostStarted) { Fail("The host acknowledged a reload that was never started."); return true; }
            if (!_failed && !_quorum.MarkHostLoaded(expected)) Fail("The host reload acknowledgement is stale.");
            return true;
        }

        internal bool IsCurrentHostOperation(RoomReloadIdentity expected)
            => _active && _world.IsHost && _identity != null && _identity.Equals(expected);

        internal bool ReportHostFailure(RoomReloadIdentity expected, string detail)
        {
            if (!IsCurrentHostOperation(expected)) return false;
            _hostLoadPending = false;
            Fail(detail); return true;
        }

        internal bool TryRetryHost(IReadOnlyList<HostPeerAuthorityLease> livePeers)
        {
            if (!_world.IsHost || !_failed || _hostLoadPending || _artifact == null || _hostReceipt == null) return false;
            var artifact = _artifact;
            var receipt = _hostReceipt;
            _active = false;
            // The original T+1 marker is still fenced. Retry the physical
            // reload with a fresh operation identity, without a second marker.
            try { return TryBeginHost(artifact, receipt, livePeers, () => true); }
            finally { if (_failed) _active = true; }
        }

        private bool Send(NativeTransportCarrier carrier, RoomReloadPacketKind kind, string reason = null)
            => TrySend(carrier, _codec.Encode(RoomReloadPacket.Create(kind, _identity, reason: reason)), false);
        private bool TrySend(NativeTransportCarrier carrier, ImmutablePayload bytes, bool snapshot)
        {
            try { return _sender.TrySend(carrier, new WirePayload(snapshot
                    ? WirePayloadCategory.SnapshotTransfer : WirePayloadCategory.SessionControl, bytes))
                == NativeTransportSendResult.Published; }
            catch (Exception) { return false; }
        }

        private void Fail(string reason)
        {
            if (_failed) return;
            _failed = true;
            string wireReason = reason.Length > 120 ? reason.Substring(0, 120) : reason;
            if (_world.IsHost)
                foreach (var member in _members) Send(member.Carrier, RoomReloadPacketKind.Failure, wireReason);
            else if (_clientHost != null) Send(_clientHost, RoomReloadPacketKind.Failure, wireReason);
            _world.Pause(reason);
        }

        internal void Reset()
        {
            _active = _failed = _snapshotStarted = _hostStarted = _hostLoadPending = _releaseStarted = false;
            _identity = null; _quorum = null; _artifact = null; _hostReceipt = null; _snapshotPacket = null;
            _members.Clear(); ResetClient();
        }

        private static string PeerKey(TrustedTransportIdentity source)
            => source.AuthenticatedSenderId.ToString(CultureInfo.InvariantCulture) + ":" + source.ConnectionGeneration;
        private static bool Same(TrustedTransportIdentity left, TrustedTransportIdentity right)
            => left != null && right != null && left.AuthenticatedSenderId == right.AuthenticatedSenderId
                && left.SenderIsHost == right.SenderIsHost && left.ConnectionGeneration == right.ConnectionGeneration
                && left.SessionEpoch == right.SessionEpoch;
        private static bool MatchesSnapshot(RoomReloadIdentity identity, CanonicalSnapshot snapshot)
            => snapshot != null && snapshot.Manifest.PrefixAnchor.CanonicalGeneration == identity.CanonicalGeneration
                && snapshot.Manifest.PrefixAnchor.CutTick == identity.Tick
                && snapshot.Manifest.PrefixAnchor.CutSequence == identity.Sequence
                && snapshot.Manifest.PrefixAnchor.PrefixCommitment.Equals(identity.RequiredCommitment);
    }
}
