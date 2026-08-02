using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

[HarmonyPatch(typeof(PrioritizeTool), nameof(PrioritizeTool.OnDragTool),
	new[] { typeof(int), typeof(int) })]
public static class PrioritizeToolPatch
{
	public static bool Prefix(int cell, int distFromOrigin)
	{
		using var _ = Profiler.Scope();

		return ToolProposalSubmission.ShouldRunOriginal(
			CellRangeToolAction.CellPriority,
			() => ToolProposalCapture.TryCreatePointToolProposal(
				CellRangeToolAction.CellPriority, cell, distFromOrigin, 0,
				PrioritizeTool.Instance, out CellRangeToolProposal proposal)
					? proposal : null);
	}
}
