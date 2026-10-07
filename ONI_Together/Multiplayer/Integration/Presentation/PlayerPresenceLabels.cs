using System;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    internal static class PlayerPresenceLabels
    {
        internal static string PlayerName(PlayerPresenceSnapshot peer)
        {
            if (peer == null) throw new ArgumentNullException(nameof(peer));
            // LAN's local roster calls every client "You". Once relayed that
            // label must name the authenticated peer, rather than the viewer.
            string name = peer.DisplayName;
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "You", StringComparison.Ordinal))
                return peer.IsHost ? MultiplayerText.Get("HOST")
                    : MultiplayerText.Format("Player {0}", "玩家 {0}", peer.ActorId);
            return string.Equals(name, "Host", StringComparison.Ordinal)
                ? MultiplayerText.Get("HOST") : name;
        }
    }
}
