using System;
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal sealed class NativeLayoutRuntime
    {
        internal NativeCanonicalSimulationStatePort Simulation { get; }

        internal NativeLayoutRuntime()
        {
            var layout = new NativeLayoutPort();
            Simulation = new NativeCanonicalSimulationStatePort(layout);
        }
    }
}
