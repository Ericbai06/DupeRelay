namespace ONI_Together.Multiplayer.GameBridge.Loading
{
    /// <summary>
    /// Resumes this machine's own world once the load that a session needed has
    /// finished.
    /// </summary>
    /// <remarks>
    /// ONI pauses a world at the end of every spawn, and a session-driven load
    /// has no player pressing play. A paused world never calls SimEveryTick, so
    /// both roles stall on it: a joiner reached Gameplay and then sat at the
    /// tick its snapshot was taken on while the host ran away from it, and a
    /// host re-loading its world stayed armed at
    /// "awaiting the first frame that advances the sim" forever, because the
    /// genesis capture it is waiting for only seals on a frame with a real
    /// delta.
    /// </remarks>
    public interface ILocalWorldResumePort
    {
        void ResumeAfterWorldLoad();
    }
}
