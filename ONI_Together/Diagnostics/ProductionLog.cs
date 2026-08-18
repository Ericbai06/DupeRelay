using System;
using System.Collections.Generic;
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
        public static void LogError(string message) => PUtil.LogError(Stamp() + message);

        /// <summary>
        /// Diagnostics that are useful while developing and noise in a release.
        /// Compiled out entirely when DEBUG is not defined.
        /// </summary>
        [Conditional("DEBUG")]
        public static void Debug(string message) => PUtil.LogDebug(Stamp() + message);

        private static readonly object ThrottleGate = new object();
        private static readonly Dictionary<string, long> Deadlines =
            new Dictionary<string, long>(StringComparer.Ordinal);
        private static readonly Stopwatch ThrottleClock = Stopwatch.StartNew();

        /// <summary>Warning-level <see cref="EverySeconds"/>.</summary>
        public static void WarnEverySeconds(
            string key, double seconds, Func<string> message)
        {
            if (message == null || seconds <= 0) return;
            if (!DueNow(key, seconds)) return;
            LogWarning(message());
        }

        private static bool DueNow(string key, double seconds)
        {
            long now = ThrottleClock.ElapsedMilliseconds;
            lock (ThrottleGate)
            {
                if (Deadlines.TryGetValue(key, out long due) && now < due)
                    return false;
                Deadlines[key] = now + (long)(seconds * 1000.0);
                return true;
            }
        }

        /// <summary>
        /// Logs at most one line per <paramref name="seconds"/> for this key.
        /// Unlike a fixed cap, this keeps reporting through a long session --
        /// which is when the interesting failures happen.
        /// </summary>
        public static void EverySeconds(string key, double seconds, Func<string> message)
        {
            if (message == null || seconds <= 0) return;
            if (!DueNow(key, seconds)) return;
            Log(message());
        }
    }
}
