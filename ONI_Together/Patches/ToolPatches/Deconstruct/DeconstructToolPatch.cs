using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Tools;
using ONI_Together.Networking.Packets.Tools.Deconstruct;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(DeconstructTool), nameof(DeconstructTool.OnDragTool))]
	public static class DeconstructToolPatch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InSession || DragToolPacket.ProcessingIncoming)
				return true;

			DeconstructPacket packet = DeconstructPacket.CreateLocal(cell, distFromOrigin);
			PacketSender.SendToAllOtherPeers(packet);
#if DEBUG
			packet.LogOriginalBlocked("sync:cf4cb1fd5a23fdf78e8e377f");
#endif
			return false;
		}

	}
}
