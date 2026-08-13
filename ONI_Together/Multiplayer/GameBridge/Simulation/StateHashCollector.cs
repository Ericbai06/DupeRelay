using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.GameBridge.Simulation
{
    public interface IReadOnlyStateHashContributor
    {
        string ContributorId { get; }
        ImmutablePayload CaptureCanonicalState();
    }

    public sealed class StateHashEntry
    {
        public string ContributorId { get; }
        public ImmutableDigest Digest { get; }

        public StateHashEntry(string contributorId, ImmutableDigest digest)
        {
            if (string.IsNullOrWhiteSpace(contributorId))
                throw new ArgumentException("Contributor id is required.", nameof(contributorId));
            ContributorId = contributorId;
            Digest = digest ?? throw new ArgumentNullException(nameof(digest));
        }
    }

    public sealed class StateHashSeal
    {
        private readonly StateHashEntry[] _entries;

        public long Tick { get; }
        public long LastExecutedSequence { get; }
        public ImmutableDigest CombinedDigest { get; }
        public IReadOnlyList<StateHashEntry> Entries => Array.AsReadOnly(_entries);

        /// <summary>
        /// Recorded, never compared. State that is real but not deterministic
        /// across machines, kept visible so a future divergence can still be
        /// attributed without putting it back in the desync verdict.
        /// </summary>
        public IReadOnlyList<StateHashEntry> Observations
            => Array.AsReadOnly(_observations);
        private StateHashEntry[] _observations = Array.Empty<StateHashEntry>();

        internal void AttachObservations(IEnumerable<StateHashEntry> observations)
            => _observations = observations?.ToArray() ?? Array.Empty<StateHashEntry>();

        public StateHashSeal(
            long tick,
            long lastExecutedSequence,
            ImmutableDigest combinedDigest,
            IEnumerable<StateHashEntry> entries)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            Tick = tick;
            LastExecutedSequence = lastExecutedSequence;
            CombinedDigest = combinedDigest
                ?? throw new ArgumentNullException(nameof(combinedDigest));
            _entries = entries?.ToArray()
                ?? throw new ArgumentNullException(nameof(entries));
        }

        /// <summary>
        /// The per-contributor digests behind the combined hash.
        /// </summary>
        /// <remarks>
        /// A desync is reported as one number that does not match another
        /// number. Which of the four contributors actually moved is the entire
        /// question, and it is answered by diffing this line between the two
        /// machines at the same tick.
        /// </remarks>
        public string Describe()
        {
            var text = new StringBuilder();
            text.Append("tick=").Append(Tick)
                .Append(" seq=").Append(LastExecutedSequence)
                .Append(" combined=").Append(CombinedDigest.ToHex());
            foreach (StateHashEntry entry in _entries)
                text.Append(' ').Append(entry.ContributorId)
                    .Append('=').Append(entry.Digest.ToHex());
            return text.ToString();
        }
    }

    public sealed class StateHashCollector
    {
        private readonly Dictionary<string, IReadOnlyStateHashContributor> _contributors =
            new(StringComparer.Ordinal);

        /// <summary>
        /// The most recent seals, for diffing two machines at the same tick.
        /// </summary>
        /// <remarks>
        /// A desync reports one combined digest against another and stops. The
        /// per-contributor breakdown that would name the culprit is not on the
        /// wire -- an authority frame carries only the combined digest -- so the
        /// only way to attribute it is to read both machines' seals for the same
        /// tick. The DescribedSeals log cannot do that: it covers the first 48
        /// ticks, so a host that has been played logs ticks 1-47 while a fresh
        /// joiner logs whatever it starts at, and the two windows never overlap.
        /// Measured: host 1-47 against joiner 6287-6294, desync at 6294,
        /// nothing comparable in either log.
        ///
        /// Static because one process hosts at most one session, and reaching
        /// the live collector through the runtime graph is more coupling than a
        /// read-only diagnostic deserves.
        /// </remarks>
        // 256 covered only ~45s at 5.7 ticks/s, and the host kept running while
        // the joiner sat terminal -- by the time both were queried the windows
        // no longer overlapped (host 318-573 against client 106-114). 1024 is
        // about three minutes, which is the gap that actually has to be crossed.
        private const int RecentSealCapacity = 1024;
        private static readonly object RecentGate = new object();
        private static readonly StateHashSeal[] RecentSeals =
            new StateHashSeal[RecentSealCapacity];
        private static int _recentNext;
        private static int _recentCount;

        public static IReadOnlyList<StateHashSeal> CaptureRecentSeals()
        {
            lock (RecentGate)
            {
                var seals = new List<StateHashSeal>(_recentCount);
                int first = _recentCount < RecentSealCapacity
                    ? 0
                    : _recentNext;
                for (int offset = 0; offset < _recentCount; offset++)
                    seals.Add(RecentSeals[(first + offset) % RecentSealCapacity]);
                return seals;
            }
        }

        private static void RecordRecent(StateHashSeal seal)
        {
            lock (RecentGate)
            {
                RecentSeals[_recentNext] = seal;
                _recentNext = (_recentNext + 1) % RecentSealCapacity;
                if (_recentCount < RecentSealCapacity) _recentCount++;
            }
        }

        private readonly Dictionary<string, IReadOnlyStateHashContributor> _observers =
            new(StringComparer.Ordinal);

        public StateHashCollector(
            IEnumerable<IReadOnlyStateHashContributor> contributors)
            : this(contributors, null)
        {
        }

        /// <param name="observers">
        /// Captured into every seal but excluded from the combined digest, so
        /// they cannot fail a desync check. nextBucketFrame lives here: it
        /// counts how many buckets this process has ever registered, so two
        /// machines with different histories can never agree on it, and
        /// restoring it does not help because later AddBucket calls still land
        /// at different moments. Measured at tick 131 as the only disagreeing
        /// quantity while all eight real contributors matched -- the simulation
        /// itself had not diverged.
        /// </param>
        public StateHashCollector(
            IEnumerable<IReadOnlyStateHashContributor> contributors,
            IEnumerable<IReadOnlyStateHashContributor> observers)
        {
            if (contributors == null)
                throw new ArgumentNullException(nameof(contributors));
            foreach (IReadOnlyStateHashContributor contributor in contributors)
                Register(contributor);
            if (observers != null)
            {
                foreach (IReadOnlyStateHashContributor observer in observers)
                {
                    if (observer == null || string.IsNullOrWhiteSpace(observer.ContributorId))
                        throw new ArgumentException(
                            "An observation contributor id is required.", nameof(observers));
                    if (!_observers.TryAdd(observer.ContributorId, observer))
                        throw new InvalidOperationException(
                            $"Observation contributor '{observer.ContributorId}' is already registered.");
                }
            }
            if (_contributors.Count == 0)
                throw new ArgumentException(
                    "At least one deterministic state hash contributor is required.",
                    nameof(contributors));
        }

        private void Register(IReadOnlyStateHashContributor contributor)
        {
            if (contributor == null)
                throw new ArgumentNullException(nameof(contributor));
            if (string.IsNullOrWhiteSpace(contributor.ContributorId))
                throw new ArgumentException("State hash contributor id is required.", nameof(contributor));
            if (!_contributors.TryAdd(contributor.ContributorId, contributor))
                throw new InvalidOperationException(
                    $"State hash contributor '{contributor.ContributorId}' is already registered.");
        }

        // Bounded so the diff a desync needs is available without a log that
        // grows at tick rate for the rest of the session.
        private const int DescribedSeals = 48;
        private int _described;

        public StateHashSeal Collect(long tick, long lastExecutedSequence)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            // Both host and client reach this exactly once per tick, so it is
            // where the log's tick stamp comes from.
            ONI_Together.Diagnostics.ProductionLog.NoteTick(tick);
            StateHashEntry[] entries = _contributors.Values
                .OrderBy(contributor => contributor.ContributorId, StringComparer.Ordinal)
                .Select(contributor =>
                {
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    ImmutablePayload payload = contributor.CaptureCanonicalState()
                        ?? throw new InvalidOperationException(
                            $"State hash contributor '{contributor.ContributorId}' returned null.");
                    ONI_Together.Diagnostics.RuntimeTelemetry.RecordContributor(
                        contributor.ContributorId, started);
                    return new StateHashEntry(contributor.ContributorId, payload.Digest);
                })
                .ToArray();
            var canonical = new List<byte>();
            foreach (StateHashEntry entry in entries)
            {
                byte[] id = Encoding.UTF8.GetBytes(entry.ContributorId);
                canonical.Add((byte)(id.Length >> 24));
                canonical.Add((byte)(id.Length >> 16));
                canonical.Add((byte)(id.Length >> 8));
                canonical.Add((byte)id.Length);
                canonical.AddRange(id);
                canonical.AddRange(entry.Digest.ToArray());
            }
            var seal = new StateHashSeal(
                tick,
                lastExecutedSequence,
                StableDigest.Sha256(canonical.ToArray()),
                entries);
            if (_observers.Count > 0)
            {
                var observed = new List<StateHashEntry>(_observers.Count);
                foreach (IReadOnlyStateHashContributor observer in _observers.Values
                    .OrderBy(o => o.ContributorId, StringComparer.Ordinal))
                {
                    ImmutablePayload payload = observer.CaptureCanonicalState();
                    if (payload == null) continue;
                    observed.Add(new StateHashEntry(
                        observer.ContributorId, payload.Digest));
                }
                seal.AttachObservations(observed);
            }
            RecordRecent(seal);
            if (_described < DescribedSeals)
            {
                _described++;
                ONI_Together.Diagnostics.ProductionLog.Debug(
                    "[state-hash] " + seal.Describe());
            }
            return seal;
        }
    }
}
