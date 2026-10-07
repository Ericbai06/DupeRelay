using System;
using System.Diagnostics;
using System.Threading;
using PeterHan.PLib.Core;

namespace ONI_Together.Diagnostics
{
    /// <summary>
    /// The mod's log front end: stamps every line with role and tick, drops
    /// debug lines at compile time, and throttles the repetitive ones.
    /// </summary>
    /// <remarks>
    /// Every part of this exists because its absence cost real debugging time:
    ///
    /// - **The stamp.** Without a tick on each line, a host that has been
    ///   played logs one range and a fresh joiner logs another, and the two
    ///   never overlap -- two complete logs from two machines that cannot be
    ///   compared at the same instant. Diagnosing a desync needed a whole
    ///   separate ring buffer and query to work around exactly this.
    /// - **Debug.** A per-packet line was 99.5% of a 6.5-hour log (60782 of
    ///   61169 lines), and with no level to switch, silencing it meant editing
    ///   code and redeploying. Conditional removes the call *and* its argument
    ///   evaluation from release builds.
    /// - **EverySeconds.** Five call sites had each hand-rolled their own
    ///   limiter -- `% 200 == 1`, `% 20 != 1`, a 48-line cap, a 600-frame cap,
    ///   a 30s window -- so every new diagnostic reinvented it, usually as a
    ///   fixed cap that goes quiet exactly when a long run goes wrong. Time
    ///   based on purpose: it keeps reporting for as long as the run lasts.
    /// </remarks>
    public static class ProductionLog
    {
        private const string Prefix = "[ONI_Together] ";

        private static string _role = "?";
        private static long _tick = -1;

        /// <summary>Set once when the runtime role is bound.</summary>
        public static void NoteRole(string role)
            => Volatile.Write(ref _role, string.IsNullOrWhiteSpace(role) ? "?" : role);

        /// <summary>Called once per tick from the state-hash collector.</summary>
        public static void NoteTick(long tick) => Interlocked.Exchange(ref _tick, tick);

        /// <summary>
        /// Drops the stamp when the session that set it ends.
        /// </summary>
        /// <remarks>
        /// The role and the tick are facts about a session, so between sessions
        /// there is no answer and the stamp has to say so. Keeping the last
        /// session's values is worse than "?", because it is a confident wrong
        /// answer on exactly the lines -- a re-host, a role switch -- that
        /// someone is reading to find out which role was running.
        /// </remarks>
        public static void ForgetRoleAndTick()
        {
            Volatile.Write(ref _role, "?");
            Interlocked.Exchange(ref _tick, -1);
            WarningLimits.Clear();
            PeriodicLimits.Clear();
        }

        private static string Stamp()
        {
            long tick = Interlocked.Read(ref _tick);
            return tick < 0
                ? Prefix + "[" + Volatile.Read(ref _role) + "] "
                : Prefix + "[" + Volatile.Read(ref _role) + " t" + tick + "] ";
        }

        public static void Log(string message) => PUtil.LogDebug(Stamp() + message);
        public static void LogWarning(string message) => PUtil.LogWarning(Stamp() + message);

        /// <summary>
        /// An error this mod is reporting -- carried at ONI's *warning*
        /// severity on purpose, with the word ERROR in the text.
        /// </summary>
        /// <remarks>
        /// In ONI, <c>LogType.Error</c> is not a severity, it is a crash
        /// signal, and one that ends the process.
        /// <c>KCrashReporter.HandleLog</c> is subscribed to
        /// <c>Application.logMessageReceived</c> for the whole life of the
        /// player and takes the same branch for <c>LogType.Error</c> as it
        /// does for <c>LogType.Exception</c>. That branch calls
        /// <c>ShowDialog</c>, which instantiates the "a mod caused an error"
        /// <c>ReportErrorDialog</c> under a fresh <c>ErrorCanvas</c> game
        /// object in the *current scene*, and -- for a mod that is not loaded
        /// from the dev folder -- disables the mod named in the stack trace.
        ///
        /// The part that kills the process is
        /// <c>ReportErrorDialog.OnDestroy</c>:
        /// <code>
        /// if (KCrashReporter.terminateOnError) App.QuitCode(1);
        /// </code>
        /// <c>terminateOnError</c> is <c>true</c> in every non-editor build
        /// and nothing in the shipped game clears it. So the dialog is a
        /// primed charge: it sits harmlessly on whatever scene it was born in,
        /// and the next scene load destroys it and quits the game. The managed
        /// stack that <c>Application.wantsToQuit</c> then reports has no
        /// caller on it, because Unity defers the quit -- which is exactly why
        /// this read as "the request came from outside the process" for a day
        /// and sent an investigation after the network, Steam, Gatekeeper and
        /// two endpoint agents.
        ///
        /// Concretely: a joiner whose lobby password the host refused logged
        /// two errors at the main menu, ONE dialog was built (the second error
        /// hit the dialog's own dedupe), and the world load started by the
        /// retry destroyed it. A plain join never built a dialog and never
        /// died -- which is the whole of the "died 9/9 after a refusal, 0/6
        /// without one" split. The host never died because a host that refuses
        /// a join logs a warning, not an error.
        ///
        /// Nothing this mod reports is an unhandled exception. A refused
        /// admission, a transport fault, a rejected proposal, a mailbox that
        /// could not be written -- these are session outcomes. They have to be
        /// loud in the log and they must never ask ONI to end the process.
        /// The severity therefore stops here, and the sink is the only place
        /// it can stop: fixing this at the call sites would be 36 chances to
        /// put it back.
        ///
        /// The text still carries <c>[ERROR]</c> so `grep '\[ERROR\]'` over a
        /// Player.log still finds these lines -- but note the level tag beside
        /// it now reads WARNING, so counting `[ERROR]` no longer tells you
        /// whether ONI's crash reporter fired.
        /// </remarks>
        public static void LogError(string message)
            => PUtil.LogWarning(Stamp() + "[ERROR] " + message);

        /// <summary>
        /// Diagnostics that are useful while developing and noise in a release.
        /// Compiled out entirely when DEBUG is not defined.
        /// </summary>
        [Conditional("DEBUG")]
        public static void Debug(string message) => PUtil.LogDebug(Stamp() + message);

        private static readonly Stopwatch ThrottleClock = Stopwatch.StartNew();
        private static readonly LogRateLimiter WarningLimits = new LogRateLimiter(() => ThrottleClock.ElapsedMilliseconds);
        private static readonly LogRateLimiter PeriodicLimits = new LogRateLimiter(() => ThrottleClock.ElapsedMilliseconds);

        /// <summary>Warning-level <see cref="EverySeconds"/>.</summary>
        public static void WarnEverySeconds(
            string key, double seconds, Func<string> message)
        {
            if (message == null || !WarningLimits.TryTake(key, seconds, out long occurrences, out long suppressed)) return;
            LogCountedWarning(message(), occurrences, suppressed);
        }

        /// <summary>
        /// Uses a stable call-site key and formats only admitted warnings. Pass
        /// state and a static formatter so suppressed attempts allocate neither
        /// a closure nor an exception description. Counts reset with the session.
        /// </summary>
        public static void WarnEverySeconds<T>(
            string key, double seconds, T state, Func<T, string> message)
        {
            if (message == null || !WarningLimits.TryTake(key, seconds, out long occurrences, out long suppressed)) return;
            LogCountedWarning(message(state), occurrences, suppressed);
        }

        private static void LogCountedWarning(string message, long occurrences, long suppressed)
            => LogWarning(message + " [occurrences=" + occurrences + " suppressed=" + suppressed + "]");

        /// <summary>
        /// Logs at most one line per <paramref name="seconds"/> for this key.
        /// Unlike a fixed cap, this keeps reporting through a long session --
        /// which is when the interesting failures happen.
        /// </summary>
        public static void EverySeconds(string key, double seconds, Func<string> message)
        {
            if (message == null || !PeriodicLimits.TryTake(key, seconds, out _, out _)) return;
            Log(message());
        }

        [Conditional("DEBUG")]
        public static void DebugEverySeconds(string key, double seconds, Func<string> message)
            => EverySeconds(key, seconds, message);
    }
}
