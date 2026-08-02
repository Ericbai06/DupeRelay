using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Harvest;

[HarmonyPatch(typeof(HarvestTool), nameof(HarvestTool.OnDragTool),
    new[] { typeof(int), typeof(int) })]
public class HarvestToolPatch
{
    private static bool Prefix(int cell, int distFromOrigin)
    {
        using var _ = Profiler.Scope();

        return ToolProposalSubmission.ShouldRunOriginal(
            CellRangeToolAction.Harvest,
            () => ToolProposalCapture.TryCreatePointToolProposal(
                CellRangeToolAction.Harvest, cell, distFromOrigin, 0,
                HarvestTool.Instance, out CellRangeToolProposal proposal)
                    ? proposal : null);
    }
}
