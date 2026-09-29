using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Answers whether the live sim bucket graph has finished registering.
    ///
    /// A world does not finish populating StateMachineUpdater at Game.OnSpawn.
    /// Measured on a real world load, the graph holds 870 registrations on the
    /// first frame after the spawn and 6014 twenty frames later. A joiner's
    /// deterministic restore ran on that first frame and compared its 873
    /// registrations against the 5977 the host's snapshot carries, so every
    /// join failed on a layout mismatch that was really a timing mismatch.
    ///
    /// Every part of the post-native restore that touches native state --
    /// validate, capture-for-rollback, and restore -- reads this graph, so the
    /// restore has to wait for it as a whole rather than skipping one check.
    ///
    /// The reflection here duplicates two field lookups that
    /// NativeCanonicalSimulationStatePort also performs. Threading that port
    /// into the world lifecycle adapter would have meant rebuilding its
    /// construction chain; keeping this self-contained was the smaller change.
    /// </summary>
    internal static class NativeLiveBucketGraphSettling
    {
        private static readonly FieldInfo SimBucketGroups =
            AccessTools.Field(typeof(StateMachineUpdater), "simBucketGroups");

        // Named to match NativeCanonicalSimulationStatePort exactly. Guessing
        // "buckets" here silently produced a null FieldInfo, which made every
        // count unreadable and stalled the joiner on the frame budget instead
        // of the graph.
        private static readonly FieldInfo BucketFrames =
            AccessTools.Field(
                typeof(StateMachineUpdater.BucketGroup), "bucketFrames");

        /// <summary>
        /// Counts every registration currently in the live bucket graph, or -1
        /// when the graph cannot be read yet.
        /// </summary>
        internal static int CountRegistrations()
        {
            StateMachineUpdater updater = StateMachineUpdater.Instance;
            if (updater == null
                || SimBucketGroups == null
                || BucketFrames == null
                || !(SimBucketGroups.GetValue(updater) is IList groups))
                return -1;
            int total = 0;
            foreach (object value in groups)
            {
                if (!(value is StateMachineUpdater.BucketGroup group)
                    || !(BucketFrames.GetValue(group) is IList frames))
                    return -1;
                foreach (object frame in frames)
                {
                    if (frame is IList items)
                        total += items.Count;
                }
            }
            return total;
        }

        /// <summary>
        /// The last thing a settle wait observed, readable from outside the
        /// coroutine.
        /// </summary>
        /// <remarks>
        /// A joiner waiting for the graph used to be indistinguishable from a
        /// joiner that had died: nothing between the "deferring the client
        /// restore" line and the settle line moved, so the session surface an
        /// external poller reads stood perfectly still. That cost this
        /// acceptance a wrong diagnosis -- a process that was killed 5.6s into
        /// a normal wait was read as a 120-second hang in this code. Progress
        /// is published so a wait that is working can be told apart from one
        /// that is not.
        /// </remarks>
        internal sealed class SettleProgress
        {
            internal int Frames { get; }
            internal int LastCount { get; }
            internal int StableFrames { get; }
            internal double ElapsedSeconds { get; }
            internal bool Complete { get; }
            internal bool DeadlineExpired { get; }

            internal SettleProgress(
                int frames,
                int lastCount,
                int stableFrames,
                double elapsedSeconds,
                bool complete,
                bool deadlineExpired)
            {
                Frames = frames;
                LastCount = lastCount;
                StableFrames = stableFrames;
                ElapsedSeconds = elapsedSeconds;
                Complete = complete;
                DeadlineExpired = deadlineExpired;
            }

            public override string ToString()
                => (Complete
                        ? DeadlineExpired ? "gave-up" : "settled"
                        : "waiting")
                    + " frames=" + Frames
                    + " registrations=" + LastCount
                    + " stable=" + StableFrames
                    + " elapsed="
                    + ElapsedSeconds.ToString(
                        "F1", System.Globalization.CultureInfo.InvariantCulture)
                    + "s";
        }

        private static SettleProgress _progress;

        /// <summary>What the current or last settle wait has observed.</summary>
        internal static SettleProgress Progress => _progress;

        internal static void ForgetProgress() => _progress = null;

        /// <summary>
        /// Tracks the count across frames and reports when it has held steady
        /// long enough to be treated as complete.
        /// </summary>
        internal sealed class Watch
        {
            // Three stable readings, sampled once a frame. The measured fill
            // takes tens of frames and is monotonic, so a plateau this long is
            // the graph being done rather than one quiet frame mid-fill.
            private const int RequiredStableFrames = 3;

            /// <summary>
            /// How long a joiner will wait for a graph that never settles.
            /// </summary>
            /// <remarks>
            /// Wall clock, not frames. This was a 900-frame budget, chosen as
            /// "about fifteen seconds", which is what 900 frames costs at 60fps.
            /// The frames it actually counts are world-load frames on a machine
            /// this mod is documented to run at 6-40fps on, and the live logs
            /// measure them at 0.95s and 1.48s each -- so the escape hatch was
            /// really fourteen to twenty-two minutes of silence, far past any
            /// observer's patience and past every timeout that watches a join.
            /// A frame budget is the wrong unit for a bound whose whole purpose
            /// is to survive a low frame rate.
            ///
            /// Sixty seconds is an order of magnitude above the measured settle
            /// (3.2s over 5 frames, 6.7s over 7) and inside the 120s no-progress
            /// lease that watches a join, so a graph that never settles is
            /// reported by this code, with its readings, rather than by a
            /// stopwatch somewhere else that can only say "nothing happened".
            /// </remarks>
            private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

            // A floor in frames as well: a deadline alone would give up without
            // sampling at all if the very first frames after a world load are
            // slower than the whole budget.
            private const int MinimumFrames = 8;

            private readonly System.Diagnostics.Stopwatch _elapsed
                = System.Diagnostics.Stopwatch.StartNew();
            private int _frames;
            private int _stable;
            private int _lastCount = -1;

            internal int LastCount => _lastCount;
            internal int Frames => _frames;
            internal TimeSpan Elapsed => _elapsed.Elapsed;

            internal bool DeadlineExpired
                => _frames >= MinimumFrames && _elapsed.Elapsed >= Deadline;

            /// <summary>
            /// Samples one frame. Returns true once the graph has settled, or
            /// once the wait has run out of time.
            /// </summary>
            internal bool Sample()
            {
                _frames++;
                int count = CountRegistrations();
                if (count < 0)
                    _stable = 0;
                else
                {
                    if (count == _lastCount && count > 0)
                        _stable++;
                    else
                        _stable = 0;
                    _lastCount = count;
                }
                bool settled = _stable >= RequiredStableFrames;
                bool expired = DeadlineExpired;
                _progress = new SettleProgress(
                    _frames,
                    _lastCount,
                    _stable,
                    _elapsed.Elapsed.TotalSeconds,
                    settled || expired,
                    expired && !settled);
                return settled || expired;
            }
        }
    }
}
