using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    internal static class SpacedOutSyncGuard
    {
        private static int _applyDepth;

        internal static bool IsApplying => _applyDepth > 0;

        public static void ResetSessionState()
        {
            _applyDepth = 0;
        }

        internal static void Begin() => _applyDepth++;

        internal static void End()
        {
            if (_applyDepth > 0)
                _applyDepth--;
        }

        internal static void Run(System.Action action)
        {
            Begin();
            try
            {
                action();
            }
            finally
            {
                End();
            }
        }
    }

    [HarmonyPatch(
        typeof(RocketClusterDestinationSelector),
        nameof(RocketClusterDestinationSelector.SetDestination))]
    internal static class RocketDestinationPatch
    {
        internal static bool Prefix(RocketClusterDestinationSelector __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(RocketClusterDestinationSelector),
        nameof(RocketClusterDestinationSelector.SetDestinationPad))]
    internal static class RocketDestinationPadPatch
    {
        internal static bool Prefix(RocketClusterDestinationSelector __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(RocketClusterDestinationSelector),
        nameof(RocketClusterDestinationSelector.Repeat),
        MethodType.Setter)]
    internal static class RocketRepeatPatch
    {
        internal static bool Prefix(RocketClusterDestinationSelector __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(typeof(RocketClusterDestinationSelector), "SetUpReturnTrip")]
    internal static class RocketReturnTripPatch
    {
        internal static bool Prefix(RocketClusterDestinationSelector __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }

    [HarmonyPatch(
        typeof(RocketControlStation),
        nameof(RocketControlStation.RestrictWhenGrounded),
        MethodType.Setter)]
    internal static class RocketRestrictionPatch
    {
        internal static bool Prefix(RocketControlStation __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
