namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The three trait components start their first random deadline from
    /// OnSpawn, before a loaded world has a canonical tick to seed it.
    /// </summary>
    internal static class CanonicalLoadedTraitRandom
    {
        internal sealed class State
        {
            internal KRandom Utility;
            internal UnityEngine.Random.State Unity;
            internal bool Released;
        }

        internal static void Prefix(KMonoBehaviour __instance, out State __state)
        {
            __state = null;
            if (!CanonicalSessionWindow.IsOpen || CanonicalUtilityRandom.IsActive
                || __instance == null) return;
            KPrefabID prefab = __instance.GetComponent<KPrefabID>();
            if (!LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId)) return;
            LoadedPrefabIdentity.Validate(prefab, savedId);
            int seed = Seed(savedId, __instance.GetType().FullName);
            var utility = new KRandom(seed);
            __state = new State { Utility = Util.random, Unity = UnityEngine.Random.state };
            Util.random = utility;
            UnityEngine.Random.InitState(seed);
        }

        internal static void Finalizer(State __state)
        {
            if (__state == null || __state.Released) return;
            __state.Released = true;
            Util.random = __state.Utility;
            UnityEngine.Random.state = __state.Unity;
        }

        private static int Seed(int savedId, string trait)
        {
            unchecked
            {
                uint hash = 2166136261;
                for (int shift = 0; shift < 32; shift += 8)
                    hash = (hash ^ ((uint)savedId >> shift & 255)) * 16777619;
                foreach (char character in trait)
                    hash = (hash ^ character) * 16777619;
                return (int)hash;
            }
        }
    }
}
