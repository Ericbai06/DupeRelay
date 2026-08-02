using HarmonyLib;

namespace ONI_Together.Patches.DLC.Common
{
    internal static class PoiTechSync
    {
        [HarmonyPatch(
            typeof(POITechItemUnlocks.Instance),
            nameof(POITechItemUnlocks.Instance.OnSidescreenButtonPressed))]
        internal static class ButtonPatch
        {
            internal static bool Prefix(POITechItemUnlocks.Instance __instance)
                => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
        }

        [HarmonyPatch(
            typeof(POITechItemUnlocks),
            "OnNotificationAknowledged",
            typeof(object))]
        internal static class NotificationPatch
        {
            internal static bool Prefix(object o)
                => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
        }
    }
}
