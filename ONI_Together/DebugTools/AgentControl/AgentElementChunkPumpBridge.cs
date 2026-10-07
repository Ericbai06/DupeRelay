#if DEBUG
namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        // Kept with the excluded diagnostic sources, so the native source boundary stays clean.
        private static void ObserveChunkPumpDebug(string phase)
        {
            try { ONI_Together.DebugTools.AgentControl.AgentElementChunkIdentity.ObservePump(phase); }
            catch { /* Observation never replaces the native pump's exception. */ }
        }
    }
}
#endif
