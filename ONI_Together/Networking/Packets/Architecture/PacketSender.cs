using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.Multiplayer.Integration.Transport;

namespace ONI_Together.Networking
{
    public static class PacketSender
    {
        public static bool TrySendAuthorityFrame(
            AuthorityFrame frame,
            ulong peerId,
            long connectionGeneration)
        {
            if (frame == null
                || peerId == 0
                || connectionGeneration <= 0)
                return false;
            return MultiplayerRuntimeBootstrap.TrySendAuthorityFrame(
                frame,
                new AuthorityPeerTarget(peerId, connectionGeneration));
        }
    }
}
