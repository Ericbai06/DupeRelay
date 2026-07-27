using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools.Dig;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Dig
{
    [HarmonyPatch(typeof(DigTool), nameof(DigTool.PlaceDig))]
    public static class DigTool_PlaceDig_Patch
    {
        public static bool Prefix(int cell, int animationDelay)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.InSession)
            {
                DebugConsole.LogWarning("[PlaceDig Patch] Skipped: MultiplayerSession.InSession is false");
                return true;
            }

            if (DiggablePacket.ProcessingIncoming)
                return true;

            PacketSender.SendToAllOtherPeers(new DiggablePacket(cell, animationDelay));
            return false;
        }
    }
}
