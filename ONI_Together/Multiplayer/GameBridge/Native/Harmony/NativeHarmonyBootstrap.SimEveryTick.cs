using System;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyBootstrap
    {
        internal static long NativeSimEveryTickStamp;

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
            // Everything after this returns into ONI's own SimEveryTick. That
            // stretch was never timed, so a 150ms frame could not be split into
            // "the mod's work" (measured at 2.4ms) and "the game's work".
            NativeSimEveryTickStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            return true;
        }
    }
}
