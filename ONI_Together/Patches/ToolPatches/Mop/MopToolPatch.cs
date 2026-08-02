using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Mop
{
	[HarmonyPatch(typeof(MopTool), "OnDragTool", new[] { typeof(int), typeof(int) })]
	public static class MoptoolPatch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();

			return ToolProposalSubmission.ShouldRunOriginal(
				CellRangeToolAction.Mop,
				() => ToolProposalCapture.TryCreatePointToolProposal(
					CellRangeToolAction.Mop, cell, distFromOrigin, 0,
					MopTool.Instance, out CellRangeToolProposal proposal)
						? proposal : null);
		}
	}

}
