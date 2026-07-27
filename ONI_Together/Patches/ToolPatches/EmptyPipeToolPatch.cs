using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools;
using ONI_Together.Networking.Packets.Tools.Deconstruct;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches
{
	internal class EmptyPipeToolPatch
	{
		[HarmonyPatch(typeof(EmptyPipeTool), nameof(EmptyPipeTool.OnDragTool))]
		public class EmptyPipeTool_OnDragTool_Patch
		{
			public static bool Prefix(int cell, int distFromOrigin)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InSession)
					return true;

				//prevent recursion
				if (EmptyPipePacket.ProcessingIncoming)
					return true;
				PacketSender.SendToAllOtherPeers(new EmptyPipePacket() { cell = cell, distFromOrigin = distFromOrigin });
				return false;
			}
		}
	}
}
