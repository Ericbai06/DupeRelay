namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Gives a loaded actor's idle timer its own draw at a canonical simulation point.</summary>
    internal static class CanonicalIdleTimerRandom
    {
        internal sealed class Scope
        {
            private readonly UnityEngine.Random.State _previous;
            private bool _restored;
            internal Scope(UnityEngine.Random.State previous) { _previous = previous; }
            internal void Restore()
            {
                if (_restored) return;
                UnityEngine.Random.state = _previous;
                _restored = true;
            }
        }

        internal static Scope Enter(IdleStates.Instance owner, bool canonical,
            long generation, long tick, int subTick)
        {
            if (!canonical || owner == null
                || !LoadedPrefabIdentity.TryGetSavedId(owner.kpid, out int savedId)) return null;
            LoadedPrefabIdentity.Validate(owner.kpid, savedId);
            var scope = new Scope(UnityEngine.Random.state);
            try
            {
                UnityEngine.Random.InitState(ComputeSeed(savedId, generation, tick, subTick));
                return scope;
            }
            catch
            {
                scope.Restore();
                throw;
            }
        }

        internal static int ComputeSeed(int savedId, long generation, long tick, int subTick)
        {
            unchecked
            {
                uint hash = 2166136261u;
                hash = (hash ^ 0x49445431u) * 16777619u; // IDT1: independent from idle query budgets.
                hash = (hash ^ (uint)savedId) * 16777619u;
                hash = (hash ^ (uint)generation) * 16777619u;
                hash = (hash ^ (uint)((ulong)generation >> 32)) * 16777619u;
                hash = (hash ^ (uint)tick) * 16777619u;
                hash = (hash ^ (uint)((ulong)tick >> 32)) * 16777619u;
                hash = (hash ^ (uint)subTick) * 16777619u;
                return (int)hash;
            }
        }
    }
}
