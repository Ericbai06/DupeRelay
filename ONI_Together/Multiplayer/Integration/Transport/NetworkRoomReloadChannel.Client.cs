using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Integration.Transport
{
    internal sealed partial class NetworkRoomReloadChannel
    {
        private enum ClientReloadPhase { None, Preparing, Prepared, Loading, Loaded, Released }
        private ClientReloadPhase _clientPhase;
        private NativeTransportCarrier _clientHost;
        private RoomReloadPacket _pendingSnapshot;
        private long _lastClientRound;
        private double _clientDeadline, _nextClientSend, _pendingSnapshotDeadline;

        private bool ReceiveClient(RoomReloadPacket packet, NativeTransportCarrier host)
        {
            RoomReloadIdentity identity = packet.Identity;
            if (_world.Generation != identity.CanonicalGeneration || identity.Round < _lastClientRound) return false;
            if (packet.Kind == RoomReloadPacketKind.Prepare)
            {
                if (_identity != null && identity.Round == _lastClientRound)
                {
                    if (!_identity.Equals(identity) || !ReferenceEquals(_clientHost, host)) return false;
                    SendClientAcknowledgement();
                    return true;
                }
                if (_active && !_failed) return false;
                _identity = identity;
                _lastClientRound = identity.Round;
                _clientHost = host;
                _clientPhase = ClientReloadPhase.Preparing;
                _clientDeadline = Now + 600;
                _nextClientSend = 0;
                _active = true; _failed = false;
                if (_pendingSnapshot != null && !_pendingSnapshot.Identity.Equals(identity)) _pendingSnapshot = null;
                _world.ReportProgress("preparing", 0, 1);
                return true;
            }
            if (packet.Kind == RoomReloadPacketKind.Snapshot)
            {
                if (_identity != null && identity.Round == _lastClientRound && !_identity.Equals(identity)) return false;
                if (_identity != null && _identity.Equals(identity)
                    && _clientPhase >= ClientReloadPhase.Loading) return true;
                if (_pendingSnapshot != null && _pendingSnapshot.Identity.Round > identity.Round) return false;
                _pendingSnapshot = packet;
                _pendingSnapshotDeadline = Now + 30;
                return true;
            }
            if (_identity == null || !_identity.Equals(identity) || !ReferenceEquals(_clientHost, host)) return false;
            if (packet.Kind == RoomReloadPacketKind.Failure)
            {
                Fail(packet.Reason);
                return true;
            }
            if (packet.Kind != RoomReloadPacketKind.Release || _failed) return false;
            if (_clientPhase == ClientReloadPhase.Released)
            {
                Send(host, RoomReloadPacketKind.Released);
                return true;
            }
            if (_clientPhase != ClientReloadPhase.Loaded || Now >= _clientDeadline) return false;
            if (!_world.ReleaseClient(identity)) { Fail("The synchronized client could not resume its exact epoch."); return false; }
            _clientPhase = ClientReloadPhase.Released;
            _active = false;
            _pendingSnapshot = null;
            Send(host, RoomReloadPacketKind.Released);
            _world.CompletePresentation();
            return true;
        }

        private void PumpClient()
        {
            if (_pendingSnapshot != null && !_active && Now >= _pendingSnapshotDeadline) _pendingSnapshot = null;
            if (!_active || _failed) return;
            if (Now >= _clientDeadline) { Fail("The host did not complete the shared world synchronization in time."); return; }
            var directory = _directory();
            if (directory == null || !directory.TryResolveClientHostCarrier(out var host)
                || !ReferenceEquals(host, _clientHost))
            { Fail("The host connection changed during shared synchronization."); return; }
            if (_clientPhase == ClientReloadPhase.Preparing)
            {
                if (!_world.TryPrepareClient(_identity, out string failure))
                {
                    if (!string.IsNullOrEmpty(failure)) Fail(failure);
                    return;
                }
                _clientPhase = ClientReloadPhase.Prepared;
                _nextClientSend = 0;
                _world.ReportProgress("receiving", 0, 1);
            }
            SendClientAcknowledgement();
            if (_clientPhase != ClientReloadPhase.Prepared || _pendingSnapshot == null
                || !_pendingSnapshot.Identity.Equals(_identity)) return;
            if (!_snapshots.TryDecode(_pendingSnapshot.SnapshotBytes, out CanonicalSnapshot snapshot, out string detail)
                || !MatchesSnapshot(_identity, snapshot))
            { Fail("The shared snapshot does not match its sealed simulation boundary: " + detail); return; }
            _pendingSnapshot = null;
            _clientPhase = ClientReloadPhase.Loading;
            _world.ReportProgress("loading", 0, 1);
            RoomReloadIdentity expected = _identity;
            string refused = _world.BeginClientReload(expected, snapshot, failure =>
            {
                if (!_active || _failed || !_identity.Equals(expected) || _clientPhase != ClientReloadPhase.Loading) return;
                if (Now >= _clientDeadline) { Fail("The shared snapshot finished loading after the synchronization deadline."); return; }
                if (!string.IsNullOrEmpty(failure)) { Fail(failure); return; }
                _clientPhase = ClientReloadPhase.Loaded;
                _nextClientSend = 0;
                _world.ReportProgress("confirming", 1, 1);
                SendClientAcknowledgement();
            });
            if (!string.IsNullOrEmpty(refused)) Fail(refused);
        }

        private void SendClientAcknowledgement()
        {
            if (_failed || _clientHost == null || Now < _nextClientSend) return;
            if (_clientPhase == ClientReloadPhase.Prepared) Send(_clientHost, RoomReloadPacketKind.Prepared);
            else if (_clientPhase == ClientReloadPhase.Loaded) Send(_clientHost, RoomReloadPacketKind.Loaded);
            else if (_clientPhase == ClientReloadPhase.Released) Send(_clientHost, RoomReloadPacketKind.Released);
            else return;
            _nextClientSend = Now + 1;
        }

        private void ResetClient()
        {
            _clientPhase = ClientReloadPhase.None;
            _clientHost = null; _pendingSnapshot = null; _lastClientRound = 0;
            _clientDeadline = _nextClientSend = _pendingSnapshotDeadline = 0;
        }
    }
}
