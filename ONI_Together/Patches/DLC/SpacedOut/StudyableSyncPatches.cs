using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    [HarmonyPatch(typeof(Studyable), nameof(Studyable.OnSidescreenButtonPressed))]
    internal static class StudyableButtonPatch
    {
        internal static bool Prefix(Studyable __instance)
            => DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
    }
}
