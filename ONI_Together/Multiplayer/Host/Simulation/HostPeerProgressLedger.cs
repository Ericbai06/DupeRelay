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
        /// How long a peer may say nothing before the host stops waiting for
        /// it, retires it, and says so.
        /// </summary>
        /// <remarks>
        /// Wall clock, and that is the whole point -- but for *removal*, not
        /// for disarming the hold. Denominating it in host ticks is what
        /// deadlocked this before: the hold stops host ticks, so the clock that
        /// was supposed to expire the report stopped with it, and the host
        /// stood still reporting "worst 91 ticks behind" for seven minutes
        /// about a machine that had already left (observed 2026-08-16). A
        /// timeout must never be measured in the units its own expiry stops
        /// producing.
        ///
        /// The fix for that was to discard the report after three seconds,
        /// which cured the deadlock by making the gate fail *open*: a peer that
        /// went quiet became a peer with no opinion, and
        /// <see cref="HostPeerPacing.MayAdvance"/> let the host run away from
        /// it. Measured 2026-08-30: a client froze at tick 35160 while the host
        /// advanced to 40673, the gap growing linearly for nine minutes, and
        /// neither end reported anything wrong. RimWorld Multiplayer does not
        /// expire its reports at all -- <c>ExtrapolatedTicksBehind</c> keeps
        /// growing, so silence makes a player *more* overdue, never less
        /// relevant -- and escapes the deadlock by putting removal on a clock
        /// the hold cannot stop. This is that, on this codebase's wall clock.
        ///
        /// Thirty seconds is past any collection pause, autosave or world
        /// reload, and far short of the nine minutes of silence that provoked
        /// it. The report itself is never dropped for age: only a retirement
        /// removes it, so extrapolation always has something to extrapolate.
        /// </remarks>
        internal const long PeerSilenceRemovalMilliseconds = 30000;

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
                bool anyReports = false;
                List<string> drowning = null;
                List<LogicalPeerId> unresponsive = null;
                foreach (KeyValuePair<LogicalPeerId, Report> entry in _reports)
                {
                    Report report = entry.Value;
                    anyReports = true;
                    // The report was true when it was sent; every tick the host
                    // has taken since then is another tick the peer is behind.
                    // No age check guards this on purpose: an old report is not
                    // an absent opinion, it is an increasingly overdue one, and
                    // treating it as absent is what let the host run away.
                    long behind = report.TicksBehind
                        + Math.Max(0, hostTick - report.ReceivedAtTick);
                    if (behind > worstBehind) worstBehind = behind;
                    if (report.FrameTimeMicroseconds > slowestFrameMicroseconds)
                        slowestFrameMicroseconds = report.FrameTimeMicroseconds;
                    if (behind < HostPeerPacing.KeepingUpTicks) anyKeepingUp = true;
                    if (behind > HostPeerPacing.DrowningTicks)
                        (drowning ??= new List<string>()).Add(entry.Key.Value);
                    if (nowMs - report.ReceivedAtRealtimeMs
                            > PeerSilenceRemovalMilliseconds)
                        (unresponsive ??= new List<LogicalPeerId>()).Add(entry.Key);
                }
                // Named, not removed here. Reading the pace is not the same act
                // as deciding a peer is gone: the pacer reads this too, and it
                // swallows exceptions because it is advisory. Only a retirement
                // empties this ledger, so extrapolation always has something to
                // extrapolate and the removal is always someone's decision.
                return new HostPeerPacing(
                    anyReports,
                    anyKeepingUp,
                    worstBehind,
                    slowestFrameMicroseconds,
                    drowning,
                    unresponsive);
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

        /// <summary>
        /// Whether any peer has ever reported and not since been retired.
        /// </summary>
        /// <remarks>
        /// Deliberately not "fresh". This used to mean "reported within three
        /// seconds", and <see cref="MayAdvance"/> reads it, so a peer that went
        /// quiet stopped counting as a peer at all and the host was released to
        /// run away from it. A report has no expiry now; only a retirement
        /// takes one out of the ledger, so false here means what it says --
        /// nobody is in this session but the host.
        /// </remarks>
        public bool HasReports { get; }

        public bool AnyKeepingUp { get; }
        public long WorstTicksBehind { get; }
        public long SlowestFrameMicroseconds { get; }

        /// <summary>Peers past <see cref="DrowningTicks"/>, or null.</summary>
        public IReadOnlyList<string> Drowning { get; }

        public bool AnyDrowning => Drowning != null && Drowning.Count > 0;

        /// <summary>
        /// Peers that have said nothing for
        /// <see cref="HostPeerProgressLedger.PeerSilenceRemovalMilliseconds"/>,
        /// or null. Reading this does not retire them; the host decides.
        /// </summary>
        public IReadOnlyList<LogicalPeerId> Unresponsive { get; }

        public bool AnyUnresponsive
            => Unresponsive != null && Unresponsive.Count > 0;

        /// <summary>
        /// The host may take this tick when nobody is drowning and somebody is
        /// keeping up. With no reports at all -- a solo host, or one whose peers
        /// have all been retired -- it runs unimpeded.
        /// </summary>
        public bool MayAdvance
            => !HasReports || (AnyKeepingUp && !AnyDrowning);

        public HostPeerPacing(
            bool hasReports,
            bool anyKeepingUp,
            long worstTicksBehind,
            long slowestFrameMicroseconds,
            IReadOnlyList<string> drowning)
            : this(hasReports, anyKeepingUp, worstTicksBehind,
                slowestFrameMicroseconds, drowning, null) { }

        public HostPeerPacing(
            bool hasReports,
            bool anyKeepingUp,
            long worstTicksBehind,
            long slowestFrameMicroseconds,
            IReadOnlyList<string> drowning,
            IReadOnlyList<LogicalPeerId> unresponsive)
        {
            HasReports = hasReports;
            AnyKeepingUp = anyKeepingUp;
            WorstTicksBehind = worstTicksBehind;
            SlowestFrameMicroseconds = slowestFrameMicroseconds;
            Drowning = drowning;
            Unresponsive = unresponsive;
        }
    }
}
