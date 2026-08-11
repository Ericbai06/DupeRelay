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
        /// Tracks the count across frames and reports when it has held steady
        /// long enough to be treated as complete.
        /// </summary>
        internal sealed class Watch
        {
            // Three stable readings, sampled once a frame. The measured fill
            // takes tens of frames and is monotonic, so a plateau this long is
            // the graph being done rather than one quiet frame mid-fill.
            private const int RequiredStableFrames = 3;

            // A joiner must not wait forever on a graph that never settles.
            // Past this the restore runs anyway and the layout identity check
            // reports the real difference, which is the honest failure.
            private const int FrameBudget = 900;

            private int _frames;
            private int _stable;
            private int _lastCount = -1;

            internal int LastCount => _lastCount;
            internal int Frames => _frames;
            internal bool BudgetExhausted => _frames >= FrameBudget;

            /// <summary>
            /// Samples one frame. Returns true once the graph has settled, or
            /// once the frame budget is spent.
            /// </summary>
            internal bool Sample()
            {
                _frames++;
                int count = CountRegistrations();
                if (count < 0)
                {
                    _stable = 0;
                    return BudgetExhausted;
                }
                if (count == _lastCount && count > 0)
                    _stable++;
                else
                    _stable = 0;
                _lastCount = count;
                return _stable >= RequiredStableFrames || BudgetExhausted;
            }
        }
    }
}
