namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// True only while the mod is driving one canonical sub-step's work.
    /// </summary>
    /// <remarks>
    /// Deliberately not <see cref="CanonicalSessionWindow"/>, and the
    /// difference is not cosmetic. The session window is recomputed from live
    /// session status every SteamManager.Update and is therefore true from the
    /// moment a session is under way -- through the whole of a joiner's world
    /// load, when no canonical sub-step is running and the game is drawing
    /// loading-screen animations from its own stream. A gate that answered
    /// "yes" during world loading has already stalled this project's host
    /// permanently once, and anything that suppresses or rewinds a draw during
    /// a load would do it again in a way no test would see.
    ///
    /// This is the same shape as <see cref="CanonicalAnimationClock"/>'s own
    /// `_driving` flag -- set for the length of the pass, cleared in a finally
    /// -- widened from the animation pass alone to the whole canonical driver
    /// block, because the falling-water driver reaches a presentation draw of
    /// its own (FallingWater.SpawnLiquidSplash) and the animation flag is false
    /// by then. The animation clock keeps its narrower flag: that one answers a
    /// different question, which delta time the event manager advances by.
    ///
    /// A plain field and not a volatile one. Everything that sets it and
    /// everything that reads it runs on Unity's main thread: the setter is
    /// NativeHarmonyBootstrap.CanonicalRandomSubTickPrefix, itself a Harmony
    /// prefix on StateMachineUpdater.AdvanceOneSimSubTick, and the readers are
    /// Harmony prefixes on methods only that block reaches.
    /// </remarks>
    internal static class CanonicalSubStepWindow
    {
        private static bool _driving;

        /// <summary>
        /// True between <see cref="Open"/> and <see cref="Close"/>, which is
        /// exactly the canonical sub-step's own seeded draw window.
        /// </summary>
        internal static bool IsDriving => _driving;

        internal static void Open() => _driving = true;

        internal static void Close() => _driving = false;
    }
}
