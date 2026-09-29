namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalIdleQueryRandom
    {
        internal static void Reset(IdleStates.MoveCellQuery query, NavType navType,
            IdleStates.Instance owner, bool canonical, long generation, long tick, int subTick)
        {
            // Dynamic objects lack a shared saved identity. Their original
            // random path is retained; no process counter is guessed here.
            if (!canonical || owner == null
                || !LoadedPrefabIdentity.TryGetSavedId(owner.kpid, out int savedId))
            {
                query.Reset(navType);
                return;
            }
            LoadedPrefabIdentity.Validate(owner.kpid, savedId);
            UnityEngine.Random.State previous = UnityEngine.Random.state;
            try
            {
                UnityEngine.Random.InitState(ComputeSeed(savedId, generation, tick, subTick, navType));
                // Only the original Reset is inside this scope. Its query
                // budget draw must not depend on equal-deadline callback order.
                query.Reset(navType);
            }
            finally { UnityEngine.Random.state = previous; }
        }

        internal static int ComputeSeed(int savedId, long generation, long tick, int subTick, NavType navType)
        {
            unchecked
            {
                uint hash = 2166136261u;
                hash = (hash ^ 0x49445131u) * 16777619u; // IDQ1
                hash = (hash ^ (uint)savedId) * 16777619u;
                hash = (hash ^ (uint)generation) * 16777619u;
                hash = (hash ^ (uint)((ulong)generation >> 32)) * 16777619u;
                hash = (hash ^ (uint)tick) * 16777619u;
                hash = (hash ^ (uint)((ulong)tick >> 32)) * 16777619u;
                hash = (hash ^ (uint)subTick) * 16777619u;
                hash = (hash ^ (uint)navType) * 16777619u;
                return (int)hash;
            }
        }
    }
}
