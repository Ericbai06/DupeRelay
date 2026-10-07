using System;

namespace ONI_Together.Multiplayer.Host.Simulation
{
    /// <summary>
    /// Schedules one tick at a time while retaining render-frame timing remainder.
    /// The host loop owns serialization and calls this once per native invocation.
    /// </summary>
    internal sealed class HostTickPacer
    {
        private bool _hasDeadline;
        private double _nextDueMs;
        private double _previousIntervalMs;
        private double _lastIssuedMs = double.NegativeInfinity;

        internal bool IsDue(double nowMs)
        {
            if (double.IsNaN(nowMs) || double.IsInfinity(nowMs) || nowMs < 0)
                throw new ArgumentOutOfRangeException(nameof(nowMs));
            return nowMs > _lastIssuedMs && (!_hasDeadline || nowMs >= _nextDueMs);
        }

        internal void RecordIssued(double nowMs, double intervalMs)
        {
            if (double.IsNaN(intervalMs) || double.IsInfinity(intervalMs) || intervalMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(intervalMs));
            if (!IsDue(nowMs))
                throw new InvalidOperationException("A host tick cannot be issued before its pacing deadline.");

            // A new/held session starts at the current time. A larger peer
            // budget also gets its full interval, without spending old credit.
            if (!_hasDeadline || intervalMs > _previousIntervalMs)
                _nextDueMs = nowMs + intervalMs;
            else
                // Retain ordinary frame overshoot, but never keep more than
                // one tick of debt after a stall. There is no catch-up loop:
                // another tick needs another native invocation and timestamp.
                _nextDueMs = Math.Max(_nextDueMs + intervalMs, nowMs);

            _hasDeadline = true;
            _previousIntervalMs = intervalMs;
            _lastIssuedMs = nowMs;
        }

        /// <summary>Intentional holds and unarmed loads must not accumulate debt.</summary>
        internal void Suspend() => _hasDeadline = false;
    }
}
