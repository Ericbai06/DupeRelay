using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools.Mop;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Mop
{
	[HarmonyPatch(typeof(MopTool), "OnDragTool")]
	public static class MoptoolPatch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InSession)
				return true;

			if (!Grid.IsValidCell(cell))
				return false;

			if (MopToolPacket.ProcessingIncoming)
				return true;

			PacketSender.SendToAllOtherPeers(new MopToolPacket { cell = cell, distFromOrigin = distFromOrigin });
			return false;
		}
	}

}
