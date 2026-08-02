using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    [HarmonyPatch(
        typeof(LogicClusterLocationSensor),
        nameof(LogicClusterLocationSensor.SetLocationEnabled))]
    internal static class ClusterLocationEnabledPatch
    {
        internal static bool Prefix(
            LogicClusterLocationSensor __instance,
            AxialI location,
            bool setting)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(LogicClusterLocationSensor),
        nameof(LogicClusterLocationSensor.SetSpaceEnabled))]
    internal static class ClusterSpaceEnabledPatch
    {
        internal static bool Prefix(
            LogicClusterLocationSensor __instance,
            bool setting)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
