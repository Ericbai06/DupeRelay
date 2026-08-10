namespace ONI_Together.Multiplayer.GameBridge.Native
{
    /// <summary>
    /// Marks the span between asking the game to load a world and the new world
    /// spawning.
    ///
    /// The Sim's unmanaged buffers are released inside that span while the
    /// scene is still ticking, and AmbienceManager.LateUpdate keeps sampling
    /// the grid across it. Its Quadrant pass clears Grid.IsValidCell -- the
    /// dimensions are plain statics that outlive the buffers -- and then reads
    /// Grid.Mass through IsSubstantialLiquidUnsafe, which is an unchecked read
    /// of freed memory and segfaults the process.
    ///
    /// Static because the guard runs from a Harmony prefix on a vanilla
    /// component, with no access to the session graph.
    /// </summary>
    internal static class NativeWorldReloadWindow
    {
        private static readonly object Gate = new object();
        private static int _depth;

        internal static bool IsOpen
        {
            get { lock (Gate) return _depth > 0; }
        }

        internal static void Enter()
        {
            lock (Gate) _depth++;
        }

        /// <summary>
        /// Closes the window. Idempotent: the load is also abandoned on failure
        /// paths that never reach a spawn, and a window left open would mute
        /// ambience for the rest of the run.
        /// </summary>
        internal static void Exit()
        {
            lock (Gate)
            {
                if (_depth > 0) _depth--;
            }
        }

        internal static void Reset()
        {
            lock (Gate) _depth = 0;
        }
    }
}
