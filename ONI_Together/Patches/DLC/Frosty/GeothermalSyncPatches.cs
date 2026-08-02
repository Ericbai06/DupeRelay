using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Patches.DLC.Frosty
{
    [HarmonyPatch]
    internal static class GeothermalControllerButtonPatch
    {
        internal static MethodBase TargetMethod()
            => AccessTools.Method(
                typeof(GeothermalController.StatesInstance),
                "ISidescreenButtonControl.OnSidescreenButtonPressed");

        internal static bool Prefix(GeothermalController.StatesInstance __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
