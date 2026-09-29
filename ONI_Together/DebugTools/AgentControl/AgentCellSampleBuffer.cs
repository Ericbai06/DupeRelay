#if DEBUG
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    internal sealed class AgentCellSampleBuffer
    {
        /// <summary>
        /// How many samples the ring retains.
        /// </summary>
        /// <remarks>
        /// 128 rather than 256, and the number is a response budget rather than
        /// a taste. Every retained sample carries the whole per-tick census --
        /// the native frame counters and both clock blocks, the five bucket
        /// summary rows, the banded grid, the minion cells and up to eight
        /// sampled cells -- so the ring is the term that decides whether the
        /// `cell_samples` response fits inside the control CLI's 1 MiB cap. At
        /// 256 it did not: a live capture measured 1,439,773 bytes and the CLI
        /// refused the whole response, which costs the acceptance reading
        /// rather than costing a sample.
        ///
        /// What halving it costs is span at a fixed cadence, not resolution and
        /// not the acceptance reading: that reading is one paired sample at the
        /// join point, and the ring keeps the newest samples. Span is
        /// recoverable without touching this number, because the cadence is
        /// armable -- `intervalTicks` runs to 600, so a capture that needs
        /// hours of coverage buys it by sampling sparsely rather than by
        /// retaining more.
        ///
        /// Pinned against the projection in
        /// CellSampleWatchRegressionTests, which prices every field of the
        /// sample from the declared constants and fails while there is still
        /// margin.
        /// </remarks>
        private const int Capacity = 128;
        private readonly Queue<JObject> _samples = new();
        private long? _generation;
        private long _lastTick;
        internal int Count => _samples.Count;

        internal void Clear()
        {
            _samples.Clear();
            _generation = null;
            _lastTick = -1;
        }

        internal void Record(JObject sample)
        {
            long generation = sample.Value<long>("canonicalGeneration");
            long tick = sample.Value<long>("tick");
            if (_generation != generation) Clear();
            if (_generation.HasValue && tick <= _lastTick)
                throw new ArgumentException("Cell samples repeated or reversed a canonical tick.");
            _generation = generation;
            _lastTick = tick;
            if (_samples.Count == Capacity) _samples.Dequeue();
            _samples.Enqueue((JObject)sample.DeepClone());
        }

        /// <summary>
        /// The retained samples themselves, for a budget that has to be
        /// re-spent over them.
        /// </summary>
        /// <remarks>
        /// Not a copy, on purpose, and the only caller that may write through
        /// it is the detail-row budget in
        /// <see cref="AgentCellSampleWatch"/>: that budget is spent by
        /// canonical distance from the join point, the anchor moves when a join
        /// point lands, and a sample that no longer deserves its rows has to be
        /// able to lose them. <see cref="Record"/> already deep-clones on the
        /// way in and <see cref="Capture"/> deep-clones on the way out, so the
        /// caller that built a sample and the caller that reads one still
        /// cannot reach these objects.
        /// </remarks>
        internal IEnumerable<JObject> Retained => _samples;

        internal JArray Capture() => (JArray)new JArray(_samples).DeepClone();
    }
}
#endif
