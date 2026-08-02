using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.CopySettings;

[HarmonyPatch(typeof(CopySettingsTool), nameof(CopySettingsTool.OnDragTool),
    new[] { typeof(int), typeof(int) })]
public class CopySettingsToolPatch
{
    private static bool Prefix(int cell, int __1, CopySettingsTool __instance)
    {
        using var _ = Profiler.Scope();

        return ToolProposalSubmission.ShouldRunOriginal(
            () =>
            {
                GameObject src = __instance.sourceGameObject;
                if (src == null)
                    return null;

                NetworkIdentity source = src.GetComponent<NetworkIdentity>();
                if (source == null)
                    return null;

                KPrefabID destinationPrefab = CopyBuildingSettings.ResolveTarget(
                    CopyBuildingSettings.ResolveLayer(src), cell);
                NetworkIdentity destination =
                    destinationPrefab?.GetComponent<NetworkIdentity>();
                if (destination == null)
                    return null;

                return ToolProposalCapture.TryCreateCopySettingsProposal(
                    source, destination, out CopySettingsProposal proposal)
                    ? proposal
                    : null;
            });
    }
}
