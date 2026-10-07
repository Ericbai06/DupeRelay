using System;
using System.Diagnostics;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    public enum SessionLoadingStage
    {
        None,
        Connecting,
        ReceivingSnapshot,
        VerifyingSnapshot,
        CapturingSnapshot,
        PreparingWorld,
        LoadingWorld,
        SettlingWorld,
        RestoringState,
        Synchronizing,
        Complete,
        Failed
    }

    public sealed class SessionLoadingProgressSnapshot
    {
        public SessionLoadingStage Stage { get; }
        public bool IsActive => Stage != SessionLoadingStage.None
            && Stage != SessionLoadingStage.Complete && Stage != SessionLoadingStage.Failed;
        public double StageElapsedSeconds { get; }
        public double ElapsedSeconds { get; }
        // These are bytes in the current Steam transfer, including the wire
        // envelope. LAN exposes complete messages only, so it has no byte ETA.
        public long? CompletedBytes { get; }
        public long? TotalBytes { get; }

        internal SessionLoadingProgressSnapshot(SessionLoadingStage stage,
            double stageSeconds, double seconds, long? completed, long? total)
        {
            Stage = stage;
            StageElapsedSeconds = stageSeconds;
            ElapsedSeconds = seconds;
            CompletedBytes = completed;
            TotalBytes = total;
        }
    }

    /// <summary>Observed local work only; never an estimate of overall completion.</summary>
    public static class SessionLoadingProgress
    {
        private static readonly SessionLoadingProgressTracker Tracker =
            new SessionLoadingProgressTracker(() =>
                (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);

        public static SessionLoadingProgressSnapshot Read() => Tracker.Read();
        internal static void Begin(SessionLoadingStage stage) => Tracker.Begin(stage);
        internal static void Clear() => Tracker.Begin(SessionLoadingStage.None);
        internal static void SetStage(SessionLoadingStage stage)
            => Tracker.SetStage(stage);

        internal static void ReceiveBytes(ulong transferId, long completed, long total)
            => Tracker.ReceiveBytes(transferId, completed, total);
        internal static void ForgetTransfer() => Tracker.ForgetTransfer();
    }

    internal sealed class SessionLoadingProgressTracker
    {
        private readonly object _gate = new object();
        private readonly Func<double> _clock;
        private SessionLoadingStage _stage;
        private double _started;
        private double _stageStarted;
        private double? _finished;
        private ulong _transferId;
        private long? _completed;
        private long? _total;

        internal SessionLoadingProgressTracker(Func<double> clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Begin(SessionLoadingStage.None);
        }

        internal void Begin(SessionLoadingStage stage)
        {
            lock (_gate)
            {
                _stage = stage;
                _started = _stageStarted = _clock();
                _finished = IsTerminal(stage) ? _started : (double?)null;
                ForgetTransferLocked();
            }
        }

        internal void SetStage(SessionLoadingStage stage)
        {
            lock (_gate)
            {
                if (_stage == stage) return;
                double now = _clock();
                if (IsTerminal(_stage) && !IsTerminal(stage)) _started = now;
                _stage = stage;
                _stageStarted = now;
                _finished = IsTerminal(stage) ? now : (double?)null;
                ForgetTransferLocked();
            }
        }

        internal void ReceiveBytes(ulong transferId, long completed, long total)
        {
            if (transferId == 0 || total <= 0 || completed < 0 || completed > total)
                return;
            lock (_gate)
            {
                // A late packet must never revive an old attempt or overwrite
                // the native load/restore stage with a transport percentage.
                if (_stage != SessionLoadingStage.Connecting
                    && _stage != SessionLoadingStage.ReceivingSnapshot) return;
                if (_stage != SessionLoadingStage.ReceivingSnapshot)
                {
                    _stage = SessionLoadingStage.ReceivingSnapshot;
                    _stageStarted = _clock();
                }
                if (_transferId == transferId && _total == total
                    && _completed.HasValue && completed < _completed.Value) return;
                _transferId = transferId;
                _completed = completed;
                _total = total;
            }
        }

        internal void ForgetTransfer()
        {
            lock (_gate) ForgetTransferLocked();
        }

        private void ForgetTransferLocked()
        {
            _transferId = 0;
            _completed = _total = null;
        }

        internal SessionLoadingProgressSnapshot Read()
        {
            lock (_gate)
            {
                double now = _finished ?? _clock();
                return new SessionLoadingProgressSnapshot(_stage,
                    Math.Max(0, now - _stageStarted), Math.Max(0, now - _started),
                    _completed, _total);
            }
        }

        private static bool IsTerminal(SessionLoadingStage stage)
            => stage == SessionLoadingStage.None || stage == SessionLoadingStage.Complete
                || stage == SessionLoadingStage.Failed;
    }
}
