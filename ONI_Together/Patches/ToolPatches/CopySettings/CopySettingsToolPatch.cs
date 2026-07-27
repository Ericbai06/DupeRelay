using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Tools.CopySettingsTool;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches.CopySettings;

[HarmonyPatch(typeof(CopySettingsTool), nameof(CopySettingsTool.OnDragTool))]
public class CopySettingsToolPatch
{
    private static bool Prefix(int cell, CopySettingsTool __instance)
    {
        using var _ = Profiler.Scope();

        if (!MultiplayerSession.InSession)
            return true;

        GameObject src = __instance.sourceGameObject;
        if (src == null)
            return false;

        NetworkIdentity identity = src.GetComponent<NetworkIdentity>();
        if (identity == null)
            return false;

        PacketSender.SendToAllOtherPeers(new CopySettingsToolPacket(identity.NetId, cell));
        return false;
    }
}
