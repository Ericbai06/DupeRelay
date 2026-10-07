using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// A failed loaded world cannot become an ordinary local world when its
    /// generation is detached. Generation disposal deliberately does not reset
    /// this latch; only the real world lifecycle does.
    /// </summary>
    internal sealed class NativeLoadedWorldTerminalBarrier
    {
        private object _world;

        internal void Arm(object loadedWorld)
        {
            if (loadedWorld == null) return;
            if (_world == null) _world = loadedWorld;
        }

        internal bool Blocks(object loadedWorld)
            => loadedWorld != null && ReferenceEquals(_world, loadedWorld);

        internal void ResetWorld() => _world = null;
    }
}
