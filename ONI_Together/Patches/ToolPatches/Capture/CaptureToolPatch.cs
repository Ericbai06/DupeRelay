using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.Capture;

[HarmonyPatch(typeof(CaptureTool), nameof(CaptureTool.OnDragComplete),
    new[] { typeof(Vector3), typeof(Vector3) })]
public class CaptureToolPatch
{
    private static bool Prefix(Vector3 downPos, Vector3 upPos, CaptureTool __instance)
    {
        using var _ = Profiler.Scope();

        return ToolProposalSubmission.ShouldRunOriginal(
            CellRangeToolAction.Capture,
            () =>
            {
                Vector2 min_object = __instance.GetRegularizedPos(
                    Vector2.Min(downPos, upPos), true);
                Vector2 max_object = __instance.GetRegularizedPos(
                    Vector2.Max(downPos, upPos), false);
                int minCell = Grid.PosToCell(
                    new Vector3(min_object.x, min_object.y, 0f));
                int maxCell = Grid.PosToCell(
                    new Vector3(max_object.x, max_object.y, 0f));
                return ToolProposalCapture.TryCreateCellRangeProposal(
                    CellRangeToolAction.Capture,
                    minCell,
                    maxCell,
                    new WorldPosition(min_object.x, min_object.y, 0f),
                    new WorldPosition(max_object.x, max_object.y, 0f),
                    distanceFromOrigin: 0,
                    animationDelay: 0,
                    __instance,
                    out CellRangeToolProposal proposal)
                    ? proposal
                    : null;
            });
    }
}
