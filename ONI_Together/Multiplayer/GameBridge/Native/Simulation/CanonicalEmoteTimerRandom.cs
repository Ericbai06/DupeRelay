using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalEmoteTimerRandom
    {
        // ParamsOnly restore re-enters cooldown and recreates its scheduled
        // callback before canonical ticks start. The save does not retain this
        // delay, so restoring the global RNG after loading is too late.
        internal static Random.State? Enter(CritterEmoteMonitor.Instance owner,
            bool session, bool canonical)
        {
            if (!session || canonical || owner == null) return null;
            KPrefabID prefab = owner.GetComponent<KPrefabID>();
            if (!LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId)) return null;
            LoadedPrefabIdentity.Validate(prefab, savedId);
            Random.State previous = Random.state;
            try
            {
                Random.InitState(ComputeSeed(savedId));
                return previous;
            }
            catch
            {
                Random.state = previous;
                throw;
            }
        }

        internal static void Restore(Random.State? previous)
        {
            if (previous.HasValue) Random.state = previous.Value;
        }

        internal static int ComputeSeed(int savedId)
        {
            unchecked
            {
                uint hash = (2166136261u ^ 0x454d5431u) * 16777619u; // EMT1
                return (int)((hash ^ (uint)savedId) * 16777619u);
            }
        }
    }
}
