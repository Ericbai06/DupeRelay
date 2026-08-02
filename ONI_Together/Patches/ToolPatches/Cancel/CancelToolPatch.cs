using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Cancel
{
	[HarmonyPatch(typeof(CancelTool), nameof(CancelTool.OnDragTool),
		new[] { typeof(int), typeof(int) })]
	public static class CancelToolPatch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();

			return ToolProposalSubmission.ShouldRunOriginal(
				CellRangeToolAction.Cancel,
				() => ToolProposalCapture.TryCreatePointToolProposal(
					CellRangeToolAction.Cancel, cell, distFromOrigin, 0,
					CancelTool.Instance, out CellRangeToolProposal proposal)
						? proposal : null);
		}
	}
}
