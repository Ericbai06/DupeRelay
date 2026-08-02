using System;
using HarmonyLib;

namespace ONI_Together.Patches.DLC.Prehistoric
{
    [HarmonyPatch(
        typeof(FossilBits),
        nameof(FossilBits.OnSidescreenButtonPressed),
        new Type[0])]
    internal static class FossilBitsMarkerPatch
    {
        internal static bool Prefix(FossilBits __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(MinorFossilDigSite.Instance),
        "OnExcavateButtonPressed",
        new Type[0])]
    internal static class MinorFossilMarkerPatch
    {
        internal static bool Prefix(MinorFossilDigSite.Instance __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(MajorFossilDigSite.Instance),
        "OnExcavateButtonPressed",
        new Type[0])]
    internal static class MajorFossilMarkerPatch
    {
        internal static bool Prefix(MajorFossilDigSite.Instance __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
