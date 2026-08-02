using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

[HarmonyPatch(typeof(DisinfectTool), "OnDragTool", new[] { typeof(int), typeof(int) })]
public class DisinfectToolPatch
{
    [HarmonyPrefix]
    public static bool Prefix(int cell, int distFromOrigin)
    {
        using var _ = Profiler.Scope();

        return ToolProposalSubmission.ShouldRunOriginal(
            CellRangeToolAction.Disinfect,
            () => ToolProposalCapture.TryCreatePointToolProposal(
                CellRangeToolAction.Disinfect, cell, distFromOrigin, 0,
                DisinfectTool.Instance, out CellRangeToolProposal proposal)
                    ? proposal : null);
    }
}
