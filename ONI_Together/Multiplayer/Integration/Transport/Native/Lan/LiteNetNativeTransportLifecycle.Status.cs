using System.Collections.Generic;
using LiteNetLib;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal sealed partial class LiteNetNativeTransportLifecycle
    {
        IReadOnlyList<NativeTransportPlayerStatus>
            INativeTransportStatusSource.CapturePlayers()
        {
            var players = new List<NativeTransportPlayerStatus>();
            lock (_gate)
            {
                players.Add(new NativeTransportPlayerStatus(
                    _isHost ? "Host" : "You",
                    0,
                    true,
                    _isHost,
                    "Connected"));
                if (_isHost)
                    CaptureHostPlayers(players);
                else
                    CaptureClientHost(players);
            }
            return players;
        }

        private void CaptureHostPlayers(
            ICollection<NativeTransportPlayerStatus> players)
        {
            foreach (KeyValuePair<NetPeer, NativeTransportCarrier> entry
                     in _hostCarriers)
            {
                players.Add(new NativeTransportPlayerStatus(
                    "Player " + entry.Value.Identity.AuthenticatedSenderId,
                    entry.Key.Ping,
                    false,
                    false,
                    "Connected"));
            }
        }

        private void CaptureClientHost(
            ICollection<NativeTransportPlayerStatus> players)
        {
            if (_clientPeer == null && _clientConfiguration == null) return;
            players.Add(new NativeTransportPlayerStatus(
                "Host",
                _clientPeer?.Ping,
                false,
                true,
                _clientHostCarrier == null ? "Connecting" : "Connected"));
        }
    }
}
