using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Common.Syncing;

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

    /// <summary>
    /// Which moment inside one tick label a seal was taken at.
    /// </summary>
    /// <remarks>
    /// The second axis of a seal's identity, and it is not optional. A
    /// generation's first tick is sealed twice: once before it runs, as the
    /// pre-CUT hash the genesis origin is built from, and once after its
    /// commands and its native step have run, as the state the TickCompletion
    /// publishes. Both carry tick 1 and executed sequence 1, because both are
    /// true statements about that tick -- so the two collided under one key and
    /// any consumer keying by tick silently dropped one of them. Live evidence
    /// from generations 2 and 5 shows the pair differing in exactly the three
    /// contributors a native step moves (native.cursor-index.v7,
    /// native.sim-step.v6, simulation.random-streams/v1) and agreeing on every
    /// contributor it does not, which is what fixed the axis as the step
    /// boundary rather than a command boundary.
    ///
    /// Ordinary ticks are sealed once, at <see cref="PostExecution"/>.
    /// </remarks>
    public enum StateHashSealPhase
    {
        /// <summary>Before this tick's commands and native step have run.</summary>
        PreExecution = 1,

        /// <summary>After them. Every ordinary tick seal is this one.</summary>
        PostExecution = 2
    }

    public sealed class StateHashSeal
    {
        private readonly StateHashEntry[] _entries;

        /// <summary>
        /// The canonical generation this seal was taken in. Part of the seal's
        /// identity, not decoration.
        /// </summary>
        /// <remarks>
        /// Tick numbering restarts at 1 in every generation, so a tick number
        /// alone does not identify a moment in this process's history. After an
        /// in-process rehost the ring held generation 1 and generation 2 seals
        /// under the same tick keys with legitimately different digests, and
        /// comparing two machines at "the same tick" reported a desync that had
        /// not happened -- the defect corrupted the evidence channel that exists
        /// to prove synchronization. A comparison that carries the generation
        /// cannot make that mistake even if the two rings were to overlap.
        /// </remarks>
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public long Tick { get; }
        public long LastExecutedSequence { get; }

        /// <summary>
        /// Which moment inside <see cref="Tick"/> this seal describes. Part of
        /// the seal's identity: generation, tick and executed sequence together
        /// are not unique, and this is the field that makes them so.
        /// </summary>
        public StateHashSealPhase Phase { get; }
        public PhysicalGridManifest PhysicalGridManifest { get; internal set; }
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
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long lastExecutedSequence,
            StateHashSealPhase phase,
            ImmutableDigest combinedDigest,
            IEnumerable<StateHashEntry> entries)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            if (!Enum.IsDefined(typeof(StateHashSealPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            CanonicalGeneration = canonicalGeneration;
            Tick = tick;
            LastExecutedSequence = lastExecutedSequence;
            Phase = phase;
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
            text.Append("generation=").Append(CanonicalGeneration.Value)
                .Append(" tick=").Append(Tick)
                .Append(" seq=").Append(LastExecutedSequence)
                .Append(" phase=").Append(Phase)
                .Append(" combined=").Append(CombinedDigest.ToHex());
            foreach (StateHashEntry entry in _entries)
                text.Append(' ').Append(entry.ContributorId)
                    .Append('=').Append(entry.Digest.ToHex());
            return text.ToString();
        }
    }

    public sealed class StateHashCollector
    {
        public PhysicalGridSealStore PhysicalGridSnapshots { get; } = new PhysicalGridSealStore(8);
        private static PhysicalGridSealStore _activePhysicalGridSnapshots;
        private bool _serveAuthorityRequests = true;
        private StateHashSeal _lastAuthoritySeal;
        private static StateHashCollector _activeAuthorityCollector;
        public static bool TryFindAuthoritySeal(CanonicalEpochGeneration generation, long tick, long sequence, out StateHashSeal seal)
        {
            lock (RecentGate)
            {
                seal = _activeAuthorityCollector?._lastAuthoritySeal;
                if (seal != null && seal.CanonicalGeneration == generation && seal.Tick == tick && seal.LastExecutedSequence == sequence && seal.Phase == StateHashSealPhase.PostExecution) return true;
                seal = null;
                return false;
            }
        }
        public void ConfigurePhysicalGridRetention(int capacity, bool serveAuthorityRequests)
        {
            PhysicalGridSnapshots.ConfigureCapacity(capacity);
            _serveAuthorityRequests = serveAuthorityRequests;
            if (!serveAuthorityRequests)
                lock (RecentGate)
                    if (ReferenceEquals(_activePhysicalGridSnapshots, PhysicalGridSnapshots)) _activePhysicalGridSnapshots = null;
        }
        public static bool TryGetAuthorityPhysicalGridManifest(GridSealIdentity identity, out PhysicalGridManifest manifest)
        {
            lock (RecentGate)
            {
                manifest = null;
                if (_activePhysicalGridSnapshots == null || !_activePhysicalGridSnapshots.TryGet(identity, out var snapshot)) return false;
                manifest = snapshot.Manifest(identity);
                return true;
            }
        }
        public static bool TryCreatePhysicalGridPatches(GridSealIdentity identity, IEnumerable<int> indices, out IReadOnlyList<GridChunkPatch> patches)
        {
            lock (RecentGate)
            {
                patches = Array.Empty<GridChunkPatch>();
                return _activePhysicalGridSnapshots != null && _activePhysicalGridSnapshots.TryCreatePatches(identity, indices, out patches);
            }
        }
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
        /// Static because the live collector belongs to one generation while
        /// the diagnostic that reads it is asked for at any moment, and
        /// reaching the collector through the runtime graph is more coupling
        /// than a read-only diagnostic deserves. The ring is therefore
        /// process-scoped state holding session-scoped facts, which is this
        /// repository's recurring defect -- so it carries its own generation
        /// and drops everything the moment a new one starts sealing.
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
        private static CanonicalEpochGeneration? _recentGeneration;

        /// <summary>
        /// The generation every retained seal belongs to, or null when nothing
        /// has been sealed yet.
        /// </summary>
        public static CanonicalEpochGeneration? RecentSealGeneration
        {
            get { lock (RecentGate) return _recentGeneration; }
        }

        /// <summary>
        /// The retained seals, which all belong to one canonical generation.
        /// </summary>
        /// <remarks>
        /// Never a mixture. Before the ring was generation-scoped, an
        /// in-process rehost left generation 1's seals in place while
        /// generation 2 restarted tick numbering at 1, and the two collided on
        /// the same tick keys -- measured at 563 host entries whose generation
        /// boundary was visible only as a tick number that went down at index
        /// 535. Two machines compared "at the same tick" then diffed one
        /// machine's old session against the other's new one and reported a
        /// desync that never happened.
        /// </remarks>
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

        // No teardown hook clears this deliberately. A session that has just
        // ended is exactly when its seals are read, and the next generation
        // evicts them on its first seal -- so the ring holds either the live
        // session or the one that just ended, and never a splice of two.
        private static void ClearRecentLocked()
        {
            Array.Clear(RecentSeals, 0, RecentSealCapacity);
            _recentNext = 0;
            _recentCount = 0;
            _recentGeneration = null;
        }

        private static void RecordRecent(StateHashSeal seal)
        {
            lock (RecentGate)
            {
                // Eviction by generation, on top of eviction by capacity. A
                // generation's seals are only ever comparable with the same
                // generation's seals on the other machine, so keeping the
                // previous one costs memory and buys a false comparison.
                if (!_recentGeneration.HasValue
                    || _recentGeneration.Value != seal.CanonicalGeneration)
                {
                    ClearRecentLocked();
                    _recentGeneration = seal.CanonicalGeneration;
                }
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

        public StateHashSeal Collect(
            CanonicalEpochGeneration canonicalGeneration,
            long tick,
            long lastExecutedSequence,
            StateHashSealPhase phase)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (lastExecutedSequence < 0)
                throw new ArgumentOutOfRangeException(nameof(lastExecutedSequence));
            if (!Enum.IsDefined(typeof(StateHashSealPhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));
            // Both host and client reach this exactly once per tick, so it is
            // where the log's tick stamp comes from.
            ONI_Together.Diagnostics.ProductionLog.NoteTick(tick);
            PhysicalGridSnapshot gridSnapshot = null;
            var gridIdentity = new GridSealIdentity(canonicalGeneration, tick, lastExecutedSequence, phase);
            StateHashEntry[] entries = _contributors.Values
                .OrderBy(contributor => contributor.ContributorId, StringComparer.Ordinal)
                .Select(contributor =>
                {
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (contributor is IPhysicalGridSnapshotContributor gridContributor)
                    {
                        if (gridSnapshot != null) throw new InvalidOperationException("Multiple physical grid contributors are registered.");
                        gridSnapshot = gridContributor.CapturePhysicalGrid();
                    }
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
                canonicalGeneration,
                tick,
                lastExecutedSequence,
                phase,
                StableDigest.Sha256(canonical.ToArray()),
                entries);
            if (gridSnapshot != null)
            {
                seal.PhysicalGridManifest = gridSnapshot.Manifest(gridIdentity);
                if (phase == StateHashSealPhase.PostExecution)
                {
                    PhysicalGridSnapshots.Retain(gridIdentity, gridSnapshot);
                    if (_serveAuthorityRequests)
                        lock (RecentGate) _activePhysicalGridSnapshots = PhysicalGridSnapshots;
                }
            }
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
            if (_serveAuthorityRequests && phase == StateHashSealPhase.PostExecution)
            {
                lock (RecentGate)
                {
                    _lastAuthoritySeal = seal;
                    _activeAuthorityCollector = this;
                }
            }
            RecordRecent(seal);
            if (phase == StateHashSealPhase.PostExecution)
                ONI_Together.Diagnostics.GridRecoveryEvents.Record("observation-heartbeat", "all",
                    tick, canonicalGeneration.Value, phase.ToString());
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
