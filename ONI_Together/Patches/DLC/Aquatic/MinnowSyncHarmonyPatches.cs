using HarmonyLib;

namespace ONI_Together.Patches.DLC.Aquatic
{
    [HarmonyPatch(
        typeof(MinnowImperativePOIStates.Instance),
        nameof(MinnowImperativePOIStates.Instance.OnSidescreenButtonPressed))]
    internal static class MinnowPoiButtonPatch
    {
        internal static bool Prefix(
            MinnowImperativePOIStates.Instance __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
