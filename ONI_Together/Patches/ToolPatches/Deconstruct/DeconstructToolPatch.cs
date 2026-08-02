using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Deconstruct
{
	[HarmonyPatch(typeof(DeconstructTool), nameof(DeconstructTool.OnDragTool),
		new[] { typeof(int), typeof(int) })]
	public static class DeconstructToolPatch
	{
		public static bool Prefix(int cell, int distFromOrigin)
		{
			using var _ = Profiler.Scope();
			return ToolProposalSubmission.ShouldRunOriginal(
				CellRangeToolAction.Deconstruct,
				() => ToolProposalCapture.TryCreatePointToolProposal(
					CellRangeToolAction.Deconstruct, cell, distFromOrigin, 0,
					DeconstructTool.Instance, out CellRangeToolProposal proposal)
						? proposal : null);
		}

	}
}
