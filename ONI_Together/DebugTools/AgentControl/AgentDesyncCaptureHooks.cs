#if DEBUG
using System;
using HarmonyLib;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.DebugTools.AgentControl
{
    // Observe the existing typed simulation boundary. Production sources and
    // the Release assembly have no dependency on the diagnostic recorder.
    internal static class AgentDesyncCaptureHooks
    {
        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(NativeSimulationLoopAdapter), nameof(NativeSimulationLoopAdapter.BeginSimEveryTick)),
                postfix: new HarmonyMethod(typeof(AgentDesyncCaptureHooks), nameof(Began)));
            harmony.Patch(AccessTools.Method(typeof(NativeSimulationLoopAdapter), nameof(NativeSimulationLoopAdapter.CompleteSimEveryTick)),
                prefix: new HarmonyMethod(typeof(AgentDesyncCaptureHooks), nameof(Completing)));
            harmony.Patch(AccessTools.Method(typeof(NativeSimulationLoopAdapter), nameof(NativeSimulationLoopAdapter.AbortSimEveryTick)),
                prefix: new HarmonyMethod(typeof(AgentDesyncCaptureHooks), nameof(Aborting)));
            harmony.Patch(AccessTools.Method(typeof(DesyncReport), nameof(DesyncReport.Write)),
                prefix: new HarmonyMethod(typeof(AgentDesyncCaptureHooks), nameof(Desync)));
        }

        private static void Began(SimulationTickStart __result)
        {
            if (__result is SimulationTickStart.Execute execute)
                AgentDesyncCapture.BeginTick(execute.Lease);
        }

        private static void Completing(SimulationTickLease lease)
            => AgentDesyncCapture.EndTick(lease);

        private static void Aborting(SimulationTickLease lease, Exception error)
            => AgentDesyncCapture.Freeze("simulation-abort tick=" + lease.Tick + ": " + error?.Message);

        private static void Desync(long tick, string localDigest, string authoritativeDigest)
            => AgentDesyncCapture.Freeze("desync-report tick=" + tick + " local=" + localDigest
                + " authoritative=" + authoritativeDigest);
    }
}
#endif
