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
    /// <c>Application.wantsToQuit</c> runs on the thread that asked, before the
    /// shutdown, so its managed stack separates them: a quit that came from
    /// inside the process has its caller on the stack, and one that came from
    /// the window manager or the OS does not.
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
                    "[process-exit] the application was asked to quit; the"
                    + " managed stack that asked follows. A stack that ends in"
                    + " Unity's message pump means the request came from outside"
                    + " the process (window close, AppleScript, SIGTERM); one"
                    + " that names mod or game code means it came from inside."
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
        }
    }
}
