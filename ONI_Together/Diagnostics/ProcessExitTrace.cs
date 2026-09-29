using System;
using UnityEngine;

namespace ONI_Together.Diagnostics
{
    /// <summary>
    /// Says why the game is shutting down, on the way out.
    /// </summary>
    /// <remarks>
    /// A session that stalls because its process is gone looks exactly like a
    /// session that stalls because it deadlocked: the log simply stops, the CLI
    /// keeps polling, and thirty seconds later something reports a timeout. The
    /// only line the base game leaves is <c>Game.OnApplicationQuit()</c>, which
    /// is printed for a player closing the window, for an AppleScript quit, for
    /// a SIGTERM, and for a managed <c>Application.Quit()</c> alike -- four very
    /// different diagnoses that were indistinguishable in the evidence.
    ///
    /// <c>Application.wantsToQuit</c> runs before the shutdown, so the line is
    /// still worth having: it timestamps the request and separates "the
    /// process was asked to stop" from "the process wedged".
    ///
    /// What the stack does NOT do is say who asked. That claim was made here
    /// once and it was wrong. Unity does not raise <c>wantsToQuit</c> from
    /// inside <c>Application.Quit</c>; it records the request and raises the
    /// event later, from the player loop, so a managed <c>Application.Quit()</c>
    /// and a window-manager quit produce the identical three-frame stack that
    /// ends at <c>Application.Internal_ApplicationWantsToQuit</c>. Reading that
    /// stack as "the request came from outside the process" sent a whole
    /// investigation after the network, Steam, Gatekeeper, a computer-use agent
    /// and two endpoint agents, while the caller was in this repository: a
    /// refused join logged at <c>LogType.Error</c>, which arms ONI's
    /// <c>ReportErrorDialog</c>, whose <c>OnDestroy</c> calls
    /// <c>App.QuitCode(1)</c> on the next scene load. See
    /// <see cref="ProductionLog.LogError"/>.
    ///
    /// So: read this line as "a quit was requested at time T", never as
    /// "a quit was requested by X".
    /// </remarks>
    public static class ProcessExitTrace
    {
        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            Application.wantsToQuit += ReportRequestedQuit;
            Application.quitting += ReportQuitting;
        }

        private static bool ReportRequestedQuit()
        {
            try
            {
                ProductionLog.LogWarning(
                    "[process-exit] the application was asked to quit. The"
                    + " managed stack follows, but it does NOT identify who"
                    + " asked: Unity defers the quit and raises this event from"
                    + " the player loop, so a managed Application.Quit() and a"
                    + " window close/AppleScript/SIGTERM all end at"
                    + " Internal_ApplicationWantsToQuit with no caller above"
                    + " it. Use the timestamp, not the origin."
                    + Environment.NewLine + Environment.StackTrace);
            }
            catch
            {
            }
            // Never veto: this observes, it does not decide.
            return true;
        }

        private static void ReportQuitting()
        {
            try
            {
                ProductionLog.LogWarning("[process-exit] the application is quitting.");
            }
            catch
            {
            }
            // The last chance to say goodbye on the wire. Without it the peer
            // waits out its whole DisconnectTimeout for a process that has
            // already gone, and LiteNetLib's receive thread is still running
            // when Mono starts tearing the runtime down.
            try
            {
                Multiplayer.Integration.Bootstrap.MultiplayerRuntimeBootstrap
                    .StopSessionTransportForProcessExit();
            }
            catch (Exception error)
            {
                try
                {
                    ProductionLog.LogWarning(
                        "[process-exit] the session transport did not close"
                        + " cleanly: " + error.Message);
                }
                catch
                {
                }
            }
        }
    }
}
