using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Clear
{
	[HarmonyPatch(typeof(ClearTool), "OnDragTool", new[] { typeof(int), typeof(int) })]
	public static class ClearTool_OnDragTool_Patch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();

			return ToolProposalSubmission.ShouldRunOriginal(
				CellRangeToolAction.Clear,
				() => ToolProposalCapture.TryCreatePointToolProposal(
					CellRangeToolAction.Clear, cell, distFromOrigin, 0,
					ClearTool.Instance, out CellRangeToolProposal proposal)
						? proposal : null);
		}
	}

}
