using HarmonyLib;

namespace ONI_Together.Patches.DLC.Bionic
{
    [HarmonyPatch(
        typeof(RemoteWorkTerminal),
        nameof(RemoteWorkTerminal.FutureDock),
        MethodType.Setter)]
    internal static class RemoteWorkerDockSelectionPatch
    {
        internal static bool Prefix(
            RemoteWorkTerminal __instance,
            RemoteWorkerDock value)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
