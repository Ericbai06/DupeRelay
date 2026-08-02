using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    [HarmonyPatch(
        typeof(TemporalTearOpener.Instance),
        "FireTemporalTearOpener",
        typeof(TemporalTearOpener.Instance))]
    internal static class TemporalTearFirePatch
    {
        internal static bool Prefix(TemporalTearOpener.Instance __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
