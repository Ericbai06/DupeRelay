using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        public static bool SimEveryTickPrefix(
            ref float dt,
            out NativeSimEveryTickPatchState __state)
        {
            SimulationTickStart start = RequireRuntime().Simulation
                .BeginSimEveryTick(ref dt);
            if (start is SimulationTickStart.PassThrough)
            {
                NativePreGenerationNativeTickCapture capture = RequireRuntime()
                    .PreGenerationTicks.BeginOrdinaryInvocation(dt);
                __state = capture == null
                    ? null
                    : new NativeSimEveryTickPatchState(null, capture);
                return true;
            }
            if (start is SimulationTickStart.Skip)
            {
                __state = null;
                return false;
            }
            var execute = start as SimulationTickStart.Execute
                ?? throw new InvalidOperationException(
                    "Unknown simulation tick start decision.");
            __state = new NativeSimEveryTickPatchState(execute.Lease, null);
            return true;
        }
    }
}
