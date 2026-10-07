namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Shared gameplay pause, changed only by ordered commands or snapshot restore.
    /// UI dialogs and world loading have their own local pause holds.
    /// </summary>
    internal static class CanonicalGameplayPause
    {
        internal static bool IsPaused { get; private set; }
        internal static void Set(bool paused) => IsPaused = paused;
        internal static void Reset() => IsPaused = false;
    }
}
