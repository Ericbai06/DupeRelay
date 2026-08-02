using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Patches.DLC
{
    internal static class DlcUnsupportedLiveSessionGuard
    {
        internal static bool ShouldRunOriginal()
            => !MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                   out RuntimeSessionStatus status)
               || !status.IsLive;
    }
}
