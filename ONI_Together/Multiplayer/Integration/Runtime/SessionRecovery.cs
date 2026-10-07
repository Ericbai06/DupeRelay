using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public enum SessionRecoveryPhase { None, Scheduled, Restoring, Complete, Paused }

    public sealed class SessionRecoverySnapshot
    {
        public SessionRecoveryPhase Phase { get; }
        public int Attempt { get; }
        public string Reason { get; }
        public bool IsActive => Phase == SessionRecoveryPhase.Scheduled
            || Phase == SessionRecoveryPhase.Restoring;
        public bool IsPaused => Phase == SessionRecoveryPhase.Paused;
        public bool IsHoldingWorld => IsActive || IsPaused;

        internal SessionRecoverySnapshot(SessionRecoveryPhase phase, int attempt, string reason)
        {
            Phase = phase;
            Attempt = attempt;
            Reason = reason;
        }
    }

    /// <summary>Process lifetime state survives world reload and runtime replacement.</summary>
    public static class SessionRecovery
    {
        private static readonly SessionRecoveryTracker Tracker = new SessionRecoveryTracker();
        private static System.Action _retry;
        private static System.Action _exit;
        private static System.Action _previousCheckpoint;

        public static SessionRecoverySnapshot Read() => Tracker.Read();
        public static bool IsHoldingWorld => Tracker.IsHoldingWorld;
        internal static bool Request(string reason, bool automaticAllowed)
            => Tracker.Request(reason, automaticAllowed);
        internal static bool TryStartAttempt() => Tracker.TryStartAttempt();
        internal static bool FailAttempt(string detail, bool retryAllowed)
            => Tracker.FailAttempt(detail, retryAllowed);
        internal static void Complete() => Tracker.Complete();
        internal static void Pause(string reason) => Tracker.Pause(reason);
        internal static bool Retry() => Tracker.Retry();
        internal static void Clear() => Tracker.Clear();

        internal static void BindActions(System.Action retry, System.Action exit,
            System.Action previousCheckpoint = null)
        {
            _retry = retry;
            _exit = exit;
            _previousCheckpoint = previousCheckpoint;
        }

        internal static bool CanRetry => _retry != null;
        internal static bool CanExit => _exit != null;
        internal static bool CanUsePreviousCheckpoint => _previousCheckpoint != null;
        internal static void RetryFromPresentation() => Invoke(_retry);
        internal static void ExitFromPresentation() => Invoke(_exit);
        internal static void PreviousCheckpointFromPresentation() => Invoke(_previousCheckpoint);

        private static void Invoke(System.Action action)
        {
            if (!Read().IsPaused || action == null) return;
            try { action(); }
            catch (Exception error) { Pause(error.Message); }
        }
    }

    internal sealed class SessionRecoveryTracker
    {
        internal const int MaximumAutomaticAttempts = 2;
        private readonly object _gate = new object();
        private readonly Dictionary<string, int> _attempts = new Dictionary<string, int>(StringComparer.Ordinal);
        private SessionRecoveryPhase _phase;
        private string _reason = string.Empty;
        private string _attemptReason = string.Empty;
        private int _attempt;

        internal bool IsHoldingWorld
        {
            get
            {
                lock (_gate) return IsHoldingWorldLocked();
            }
        }

        internal bool Request(string reason, bool automaticAllowed)
        {
            lock (_gate)
            {
                // Faults from the retired runtime must not replace a recovery
                // already in flight or revive a deliberately paused world.
                if (IsHoldingWorldLocked()) return false;
                _reason = Normalize(reason);
                _attemptReason = _reason;
                _attempts.TryGetValue(_attemptReason, out _attempt);
                if (!automaticAllowed || _attempt >= MaximumAutomaticAttempts)
                {
                    _phase = SessionRecoveryPhase.Paused;
                    return false;
                }
                _phase = SessionRecoveryPhase.Scheduled;
                return true;
            }
        }

        internal bool TryStartAttempt()
        {
            lock (_gate)
            {
                if (_phase != SessionRecoveryPhase.Scheduled) return false;
                _attempt++;
                _attempts[_attemptReason] = _attempt;
                _phase = SessionRecoveryPhase.Restoring;
                return true;
            }
        }

        internal void Complete()
        {
            lock (_gate)
            {
                // Only a started, verified recovery can release the hold.
                // A late success callback must never dismiss a paused failure.
                if (_phase == SessionRecoveryPhase.Restoring)
                    _phase = SessionRecoveryPhase.Complete;
            }
        }

        internal bool FailAttempt(string detail, bool retryAllowed)
        {
            lock (_gate)
            {
                if (_phase != SessionRecoveryPhase.Restoring) return false;
                _reason = Normalize(detail);
                bool retry = retryAllowed && _attempt < MaximumAutomaticAttempts;
                _phase = retry ? SessionRecoveryPhase.Scheduled : SessionRecoveryPhase.Paused;
                return retry;
            }
        }

        internal void Pause(string reason)
        {
            lock (_gate)
            {
                if (!IsHoldingWorldLocked())
                {
                    _attemptReason = Normalize(reason);
                    _attempts.TryGetValue(_attemptReason, out _attempt);
                }
                _reason = Normalize(reason);
                _phase = SessionRecoveryPhase.Paused;
            }
        }

        internal bool Retry()
        {
            lock (_gate)
            {
                if (_phase != SessionRecoveryPhase.Paused) return false;
                // A manual retry grants a fresh budget for this cause only.
                if (_attemptReason.Length == 0) _attemptReason = _reason;
                _attempts[_attemptReason] = _attempt = 0;
                _phase = SessionRecoveryPhase.Scheduled;
                return true;
            }
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _phase = SessionRecoveryPhase.None;
                _attempt = 0;
                _reason = _attemptReason = string.Empty;
                _attempts.Clear();
            }
        }

        internal SessionRecoverySnapshot Read()
        {
            lock (_gate) return ReadLocked();
        }

        private SessionRecoverySnapshot ReadLocked()
            => new SessionRecoverySnapshot(_phase, _attempt, _reason);
        private bool IsHoldingWorldLocked() => _phase == SessionRecoveryPhase.Scheduled
            || _phase == SessionRecoveryPhase.Restoring || _phase == SessionRecoveryPhase.Paused;
        private static string Normalize(string reason)
            => string.IsNullOrWhiteSpace(reason) ? "recovery-required" : reason.Trim();
    }
}
