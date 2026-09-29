using System.Threading;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Whether a session attempt is under way, and so whether the canonical
    /// substitutions for this process's own timing are in force.
    /// </summary>
    /// <remarks>
    /// SimAndRenderScheduler.Schedule stamps every new entry with
    /// <c>StateMachineUpdater.GetFrameTime(rate, bucket.frame)</c>, and
    /// UpdateBucketWithUpdater.Update spends it exactly once --
    /// <c>updater.Update(data, dt - lastUpdateTime); lastUpdateTime = 0f;</c>
    /// -- so it is a one-shot discount on that entry's very first step and
    /// zero for the whole rest of its life.
    ///
    /// GetFrameTime reads the bucket group's nextUpdateIndex, which advances
    /// once per sim sub-tick and therefore with real elapsed frames while a
    /// world loads. Two peers loading the same save at different speeds stamp
    /// different discounts. For SIM_33ms -- two sub-tick frames of 1/60s, so
    /// dt is 1/30s and the discount is either 1/60s or 2/60s -- the two
    /// possible first steps are 1/60s apart.
    ///
    /// GameClock is an ISim33ms updater whose Sim33ms is nothing but
    /// `timeSinceStartOfCycle += dt`, so that single 1/60s difference becomes
    /// a permanent clock offset. TimeOfDay.UpdateSunlightIntensity derives
    /// sunlight from GetCurrentCycleAsPercentage, and Game.UnsafeSim200ms
    /// copies the result into the native region payload, so the two peers hand
    /// the native simulation different sunlight at equal canonical ticks and
    /// their cells diverge in element, mass and temperature. That is the
    /// measured defect: a constant ~1/60s client clock lag, 54/54 sunlight
    /// inputs differing while every native frame counter agreed.
    ///
    /// The discount is the same class of quantity as nextBucketFrame -- a
    /// property of how this process got here, not of the world -- and it was
    /// removed from the state hash for exactly that reason. Removing it from
    /// the hash left it in the simulation's inputs, which is where it did the
    /// damage. Zero is the canonical value because it is what the field holds
    /// for every step after the first, so a canonical session simply never
    /// gives an entry a partial first step.
    ///
    /// Two substitutions read this window. The first is the offset above. The
    /// second is falling water: World.LateUpdate drives
    /// FallingWater.UpdateParticles(Time.deltaTime), whose AddToSim writes
    /// SimMessages.AddRemoveSubstance with mass, temperature and disease, so
    /// two peers integrate the same particles by different amounts per
    /// canonical tick and deposit them on different ticks. Measured live at
    /// eight consecutive paired seals: particle counts of 0,2,3,1,2,1 against
    /// 3,4,1,0,0,0 while duplicant positions matched exactly.
    ///
    /// Deliberately not latched: the window is recomputed from live session
    /// status every frame, so a second session in the same process opens it
    /// again on its own and there is no reset for a caller to forget.
    /// </remarks>
    internal static class CanonicalSessionWindow
    {
        private static int _open;

        internal static bool IsOpen => Volatile.Read(ref _open) != 0;

        internal static void Set(bool open)
            => Volatile.Write(ref _open, open ? 1 : 0);
    }
}
