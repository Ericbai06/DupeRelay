using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Simulation
{
    /// <summary>
    /// How far behind each live peer is, and how long its frames take.
    /// </summary>
    /// <remarks>
    /// Deliberately separate from the authority lease ledger, the way RimWorld
    /// Multiplayer keeps this on ServerPlayer rather than in anything the
    /// simulation depends on: nothing here is canonical, none of it is hashed,
    /// and a missing or stale report must never be able to fail a session. It
    /// only decides how fast the host is allowed to go.
    /// </remarks>
    internal sealed class HostPeerProgressLedger
    {
        /// <summary>
        /// A report is only worth acting on for a while. Past this the peer is
        /// treated as having no opinion rather than as standing still, so a
        /// peer that stops reporting slows nobody down -- the carrier timeout
        /// is what removes it.
        /// </summary>
        /// <remarks>
        /// Wall clock, and that is the whole point. This was denominated in
        /// host ticks, and the hold it feeds is what stops host ticks: a peer
        /// only needed to reach <see cref="HostPeerPacing.DrowningTicks"/> to
        /// freeze the session, and freezing the session froze the very clock
        /// that was supposed to expire its report. Ninety to latch the gate
        /// shut, six hundred to be forgotten, and no ticks in between -- so the
        /// second number could never arrive and the hold lasted the rest of the
        /// session. Observed 2026-08-16: a peer disconnected at t2460, its last
        /// report went on ageing without it, and the host stood still reporting
        /// "worst 91 ticks behind" for seven minutes about a machine that had
        /// already left. A timeout must never be measured in the units its own
        /// expiry stops producing.
        ///
        /// Three seconds is roughly eighteen missed reports at the client's
        /// 160ms cadence: past any frame hitch or collection pause, far short
        /// of the carrier timeout that actually removes a peer.
        /// </remarks>
        internal const long ReportStalenessMilliseconds = 3000;

        private readonly object _gate = new object();
        private readonly Dictionary<LogicalPeerId, Report> _reports = new();

        /// <summary>
        /// Monotonic, and independent of whether the session is advancing.
        /// </summary>
        private readonly System.Diagnostics.Stopwatch _clock
            = System.Diagnostics.Stopwatch.StartNew();

        private sealed class Report
        {
            internal long TicksBehind;
            internal long ReceivedAtTick;
            internal long ReceivedAtRealtimeMs;
            internal long FrameTimeMicroseconds;
        }

        internal void Record(
            ClientProgressReport progress,
            long hostTick)
        {
            if (progress == null) throw new ArgumentNullException(nameof(progress));
            if (hostTick < 0) throw new ArgumentOutOfRangeException(nameof(hostTick));
            lock (_gate)
            {
                if (!_reports.TryGetValue(progress.Peer, out Report report))
                {
                    report = new Report();
                    _reports.Add(progress.Peer, report);
                }
                report.TicksBehind = progress.TicksBehind;
                report.ReceivedAtTick = hostTick;
                report.ReceivedAtRealtimeMs = _clock.ElapsedMilliseconds;
                report.FrameTimeMicroseconds = progress.FrameTimeMicroseconds;
            }
        }

        internal void Forget(LogicalPeerId peer)
        {
            if (peer == null) return;
            lock (_gate) _reports.Remove(peer);
        }

        internal void Clear()
        {
            lock (_gate) _reports.Clear();
        }

        /// <summary>
        /// The pace the session may run at, given every peer that has reported
        /// recently.
        /// </summary>
        internal HostPeerPacing ReadPacing(long hostTick)
        {
            lock (_gate)
            {
                long nowMs = _clock.ElapsedMilliseconds;
                long worstBehind = 0;
                long slowestFrameMicroseconds = 0;
                bool anyKeepingUp = false;
                bool anyFresh = false;
                List<string> drowning = null;
                List<LogicalPeerId> expired = null;
                foreach (KeyValuePair<LogicalPeerId, Report> entry in _reports)
                {
                    Report report = entry.Value;
                    if (nowMs - report.ReceivedAtRealtimeMs > ReportStalenessMilliseconds)
                    {
                        // Dropped, not merely skipped. Nothing else empties this
                        // ledger -- a peer that leaves and comes back arrives
                        // under a fresh logical id on the LAN transport, so its
                        // old entry is never overwritten and would sit here
                        // ageing for the rest of the host's session.
                        (expired ??= new List<LogicalPeerId>()).Add(entry.Key);
                        continue;
                    }
                    anyFresh = true;
                    // The report was true when it was sent; every tick the host
                    // has taken since then is another tick the peer is behind.
                    long behind = report.TicksBehind
                        + Math.Max(0, hostTick - report.ReceivedAtTick);
                    if (behind > worstBehind) worstBehind = behind;
                    if (report.FrameTimeMicroseconds > slowestFrameMicroseconds)
                        slowestFrameMicroseconds = report.FrameTimeMicroseconds;
                    if (behind < HostPeerPacing.KeepingUpTicks) anyKeepingUp = true;
                    if (behind > HostPeerPacing.DrowningTicks)
                        (drowning ??= new List<string>()).Add(entry.Key.Value);
                }
                if (expired != null)
                    foreach (LogicalPeerId peer in expired)
                        _reports.Remove(peer);
                return new HostPeerPacing(
                    anyFresh,
                    anyKeepingUp,
                    worstBehind,
                    slowestFrameMicroseconds,
                    drowning);
            }
        }
    }

    /// <summary>
    /// The pacing decision for one host tick.
    /// </summary>
    public sealed class HostPeerPacing
    {
        /// <summary>
        /// Past this a peer is drowning and the session stops advancing until
        /// it recovers. RimWorld Multiplayer uses 90 ticks for the same
        /// purpose; our pending ledger holds 512, so this leaves a wide margin.
        /// </summary>
        public const long DrowningTicks = 90;

        /// <summary>
        /// A peer within this many ticks counts as keeping up. At least one
        /// must be, or the host is running for nobody.
        /// </summary>
        public const long KeepingUpTicks = 40;

        /// <summary>Whether any peer reported recently enough to be believed.</summary>
        public bool HasFreshReports { get; }

        public bool AnyKeepingUp { get; }
        public long WorstTicksBehind { get; }
        public long SlowestFrameMicroseconds { get; }

        /// <summary>Peers past <see cref="DrowningTicks"/>, or null.</summary>
        public IReadOnlyList<string> Drowning { get; }

        public bool AnyDrowning => Drowning != null && Drowning.Count > 0;

        /// <summary>
        /// The host may take this tick when nobody is drowning and somebody is
        /// keeping up. With no fresh reports at all -- a solo host, or one whose
        /// peers have gone quiet -- it runs unimpeded.
        /// </summary>
        public bool MayAdvance
            => !HasFreshReports || (AnyKeepingUp && !AnyDrowning);

        public HostPeerPacing(
            bool hasFreshReports,
            bool anyKeepingUp,
            long worstTicksBehind,
            long slowestFrameMicroseconds,
            IReadOnlyList<string> drowning)
        {
            HasFreshReports = hasFreshReports;
            AnyKeepingUp = anyKeepingUp;
            WorstTicksBehind = worstTicksBehind;
            SlowestFrameMicroseconds = slowestFrameMicroseconds;
            Drowning = drowning;
        }
    }
}
