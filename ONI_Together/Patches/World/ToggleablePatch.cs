using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Patches.World.SideScreen;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
    [HarmonyPatch(typeof(Toggleable), nameof(Toggleable.Toggle))]
    public static class QueueToggleable
    {
        static bool Prefix(Toggleable __instance, int targetIdx)
        {
            using var _ = Profiler.Scope();

            if (!MultiplayerSession.InSession ||
                Networking.Packets.World.BuildingConfigPacket.IsApplyingPacket)
                return true;

            bool expectedQueue = !__instance.IsToggleQueued(targetIdx);
            SideScreenSyncHelper.SyncQueueToggleable(__instance.gameObject, targetIdx, expectedQueue);
            return false;
        }
    }
}
