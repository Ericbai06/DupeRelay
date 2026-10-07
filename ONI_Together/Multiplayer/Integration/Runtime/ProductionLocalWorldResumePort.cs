using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// Takes this machine's world off the pause every ONI world spawn leaves it
    /// in, so its simulation loop starts receiving ticks.
    /// </summary>
    internal sealed class ProductionLocalWorldResumePort
        : ILocalWorldResumePort
    {
        /// <summary>
        /// How many pause holds one resume will release.
        /// </summary>
        /// <remarks>
        /// SpeedControlScreen.IsPaused is <c>pauseCount &gt; 0</c>, and Pause
        /// and Unpause are a counter, not a switch. A world that spawns with a
        /// dialog over it -- the mod-footprint notice a session save raises
        /// every time -- holds two, so a single Unpause took the count from two
        /// to one and left the world exactly as paused as it was. A session has
        /// nobody to press play, so it releases every hold rather than one. The
        /// bound is only there so a world something else re-pauses each frame
        /// reports that instead of spinning.
        /// </remarks>
        private const int MaximumPauseHolds = 16;

        public void ResumeAfterWorldLoad()
        {
            SpeedControlScreen screen = SpeedControlScreen.Instance;
            if (screen == null)
            {
                ProductionLog.LogWarning(
                    "[world-resume] no speed control is present, so the loaded"
                    + " world stays paused and will not advance.");
                return;
            }
            int released = 0;
            while (screen.IsPaused && released < MaximumPauseHolds)
            {
                screen.Unpause(false);
                released++;
            }
            if (!screen.IsPaused
                && GameBridge.Native.Simulation.CanonicalGameplayPause.IsPaused)
            {
                screen.Pause(false);
                ProductionLog.Log("[world-resume] restored the shared gameplay pause.");
                return;
            }
            if (released == 0)
                return;
            if (screen.IsPaused)
            {
                ProductionLog.LogWarning(
                    "[world-resume] released " + released + " pause holds and"
                    + " the loaded world is still paused; it will not advance.");
                return;
            }
            ProductionLog.Log(
                "[world-resume] the loaded world was resumed after releasing "
                + released + " pause hold(s).");
        }
    }
}
