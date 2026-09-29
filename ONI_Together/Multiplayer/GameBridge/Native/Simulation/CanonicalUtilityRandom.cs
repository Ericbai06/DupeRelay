namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Gives Util.Shuffle and GaussianRandom the canonical sub-step's seed.
    /// Their KRandom is independent of UnityEngine.Random and otherwise starts
    /// from Environment.TickCount, including when shuffling physical cell choices.
    /// </summary>
    internal static class CanonicalUtilityRandom
    {
        private static KRandom _outside;
        private static bool _active;
        internal static bool IsActive => _active;

        internal static void Seed(int seed)
        {
            if (!_active)
            {
                _outside = Util.random;
                _active = true;
            }
            Util.random = new KRandom(seed);
        }

        // The Game.SimEveryTick finalizer runs on success as well as failure,
        // even if its postfix already cleared the lease's patch state.
        internal static void Release()
        {
            if (!_active) return;
            Util.random = _outside;
            _outside = null;
            _active = false;
        }
    }
}
