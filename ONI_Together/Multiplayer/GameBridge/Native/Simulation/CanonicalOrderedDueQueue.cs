using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// A deduplicated deadline queue whose due callbacks have a total stable
    /// identity order, independent of dictionary insertion order.
    /// </summary>
    /// <remarks>
    /// Negative infinity represents a request made before the canonical game
    /// clock is available. Its deadline is armed on the first canonical read,
    /// so render time during world loading cannot consume the delay.
    /// </remarks>
    internal sealed class CanonicalOrderedDueQueue<T> where T : class
    {
        internal readonly struct Entry
        {
            internal int StableId { get; }
            internal T Value { get; }
            internal float DueAt { get; }

            internal Entry(int stableId, T value, float dueAt)
            {
                StableId = stableId;
                Value = value;
                DueAt = dueAt;
            }
        }

        private readonly Dictionary<int, Entry> _pending = new();
        private readonly List<Entry> _due = new();
        private readonly List<Entry> _rearm = new();

        internal int Count => _pending.Count;

        internal bool TryGet(int stableId, out Entry entry)
            => _pending.TryGetValue(stableId, out entry);

        internal bool Remove(int stableId) => _pending.Remove(stableId);

        internal void Schedule(int stableId, T value, float dueAt)
        {
            if (stableId <= 0)
                throw new ArgumentOutOfRangeException(nameof(stableId),
                    "A canonical deadline requires a positive stable identity.");
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (float.IsNaN(dueAt) || float.IsPositiveInfinity(dueAt))
                throw new ArgumentOutOfRangeException(nameof(dueAt),
                    "A canonical deadline must be finite or unavailable.");

            if (_pending.TryGetValue(stableId, out Entry current))
            {
                if (!ReferenceEquals(current.Value, value))
                    throw new InvalidOperationException(
                        "A stable identity is already scheduled for another live object: "
                        + stableId);
                // Multiple solid-change notices can request the same recheck.
                // Keep the first deadline so later notices cannot postpone it.
                if (!float.IsNegativeInfinity(current.DueAt)
                    && !float.IsNegativeInfinity(dueAt)
                    && dueAt < current.DueAt)
                    _pending[stableId] = new Entry(stableId, value, dueAt);
                return;
            }

            _pending.Add(stableId, new Entry(stableId, value, dueAt));
        }

        /// <summary>
        /// Removes due entries before the caller invokes them. Callbacks may
        /// therefore safely schedule their next recheck into this queue.
        /// </summary>
        internal IReadOnlyList<Entry> TakeDue(float now, float delayForUnarmed)
        {
            _due.Clear();
            _rearm.Clear();
            if (!IsReading(now)) return _due;
            if (!IsFinite(delayForUnarmed) || delayForUnarmed < 0f)
                throw new ArgumentOutOfRangeException(nameof(delayForUnarmed));

            foreach (Entry entry in _pending.Values)
            {
                if (float.IsNegativeInfinity(entry.DueAt))
                    _rearm.Add(entry);
                else if (entry.DueAt <= now)
                    _due.Add(entry);
            }

            _due.Sort((left, right) => left.StableId.CompareTo(right.StableId));
            foreach (Entry entry in _due) _pending.Remove(entry.StableId);
            foreach (Entry entry in _rearm)
                _pending[entry.StableId] = new Entry(
                    entry.StableId, entry.Value, now + delayForUnarmed);
            return _due;
        }

        internal void Clear()
        {
            _pending.Clear();
            _due.Clear();
            _rearm.Clear();
        }

        private static bool IsReading(float value)
            => value >= 0f && IsFinite(value);

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
