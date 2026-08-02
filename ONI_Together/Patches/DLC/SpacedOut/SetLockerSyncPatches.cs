using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    internal static class SetLockerSync
    {
        [HarmonyPatch(typeof(SetLocker), nameof(SetLocker.OnSidescreenButtonPressed))]
        internal static class ButtonPatch
        {
            internal static bool Prefix(SetLocker __instance)
                => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
        }
    }
}
