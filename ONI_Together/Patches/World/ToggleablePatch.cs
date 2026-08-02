using HarmonyLib;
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

			bool expectedQueue = !__instance.IsToggleQueued(targetIdx);
            return SideScreenSyncHelper.SyncQueueToggleable(
                __instance.gameObject, targetIdx, expectedQueue);
        }
    }
}
