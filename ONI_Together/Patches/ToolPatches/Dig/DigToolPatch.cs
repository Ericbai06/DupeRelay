using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Dig
{
    [HarmonyPatch(typeof(DigTool), nameof(DigTool.PlaceDig),
        new[] { typeof(int), typeof(int) })]
    public static class DigTool_PlaceDig_Patch
    {
        public static bool Prefix(int cell, int animationDelay, ref GameObject __result)
        {
            using var _ = Profiler.Scope();

            bool runOriginal = ToolProposalSubmission.ShouldRunOriginal(
                CellRangeToolAction.Dig,
                () => ToolProposalCapture.TryCreatePointToolProposal(
                    CellRangeToolAction.Dig, cell, 0, animationDelay,
                    DigTool.Instance, out CellRangeToolProposal proposal)
                        ? proposal : null);
            if (!runOriginal)
                __result = null;
            return runOriginal;
        }
    }
}
