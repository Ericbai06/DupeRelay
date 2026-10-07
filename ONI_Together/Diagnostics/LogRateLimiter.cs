using System;
using System.Collections.Generic;

namespace ONI_Together.Diagnostics
{
    /// <summary>Counts repeated events while admitting only one output per time window.</summary>
    internal sealed class LogRateLimiter
    {
        private sealed class Window
        {
            internal long Deadline;
            internal long Occurrences;
            internal long Suppressed;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, Window> _windows = new Dictionary<string, Window>(StringComparer.Ordinal);
        private readonly Func<long> _milliseconds;

        internal LogRateLimiter(Func<long> milliseconds)
            => _milliseconds = milliseconds ?? throw new ArgumentNullException(nameof(milliseconds));

        internal bool TryTake(string key, double seconds, out long occurrences, out long suppressed)
        {
            occurrences = suppressed = 0;
            if (string.IsNullOrEmpty(key) || seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                return false;
            long now = _milliseconds();
            lock (_gate)
            {
                if (!_windows.TryGetValue(key, out Window window))
                {
                    window = new Window();
                    _windows.Add(key, window);
                }
                if (window.Occurrences < long.MaxValue) window.Occurrences++;
                if (now < window.Deadline)
                {
                    if (window.Suppressed < long.MaxValue) window.Suppressed++;
                    return false;
                }
                occurrences = window.Occurrences;
                suppressed = window.Suppressed;
                window.Suppressed = 0;
                double delay = Math.Max(1, seconds * 1000);
                window.Deadline = delay >= long.MaxValue - now ? long.MaxValue : now + (long)delay;
                return true;
            }
        }

        internal void Clear()
        {
            lock (_gate) _windows.Clear();
        }
    }
}
