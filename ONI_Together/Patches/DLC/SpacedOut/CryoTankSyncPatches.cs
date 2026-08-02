using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    [HarmonyPatch(typeof(CryoTank), nameof(CryoTank.OnSidescreenButtonPressed))]
    internal static class CryoTankButtonPatch
    {
        internal static bool Prefix(CryoTank __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
