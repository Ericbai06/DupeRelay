using HarmonyLib;

namespace ONI_Together.Patches.DLC.SpacedOut
{
    internal static class HighEnergyParticleDirectionSync
    {
        internal static bool IsDirectionValid(EightDirection direction)
            => direction >= EightDirection.Up && direction <= EightDirection.UpRight;

        internal static bool BeforeSet(
            IHighEnergyParticleDirection target,
            EightDirection desired,
            out EightDirection previous)
        {
            previous = target?.Direction ?? default;
            return DlcUnsupportedLiveSessionGuard.ShouldRunOriginal();
        }
    }

    [HarmonyPatch(
        typeof(HighEnergyParticleSpawner),
        nameof(HighEnergyParticleSpawner.Direction),
        MethodType.Setter)]
    internal static class HighEnergyParticleSpawnerDirectionPatch
    {
        internal static bool Prefix(
            HighEnergyParticleSpawner __instance,
            EightDirection value,
            out EightDirection __state)
            => HighEnergyParticleDirectionSync.BeforeSet(
                __instance, value, out __state);
    }

    [HarmonyPatch(
        typeof(ManualHighEnergyParticleSpawner),
        nameof(ManualHighEnergyParticleSpawner.Direction),
        MethodType.Setter)]
    internal static class ManualHighEnergyParticleSpawnerDirectionPatch
    {
        internal static bool Prefix(
            ManualHighEnergyParticleSpawner __instance,
            EightDirection value,
            out EightDirection __state)
            => HighEnergyParticleDirectionSync.BeforeSet(
                __instance, value, out __state);
    }

    [HarmonyPatch(
        typeof(HighEnergyParticleRedirector),
        nameof(HighEnergyParticleRedirector.Direction),
        MethodType.Setter)]
    internal static class HighEnergyParticleRedirectorDirectionPatch
    {
        internal static bool Prefix(
            HighEnergyParticleRedirector __instance,
            EightDirection value,
            out EightDirection __state)
            => HighEnergyParticleDirectionSync.BeforeSet(
                __instance, value, out __state);
    }
}
