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

        public StateHashCollector(
            IEnumerable<IReadOnlyStateHashContributor> contributors)
        {
            if (contributors == null)
                throw new ArgumentNullException(nameof(contributors));
            foreach (IReadOnlyStateHashContributor contributor in contributors)
                Register(contributor);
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
            StateHashEntry[] entries = _contributors.Values
                .OrderBy(contributor => contributor.ContributorId, StringComparer.Ordinal)
                .Select(contributor =>
                {
                    ImmutablePayload payload = contributor.CaptureCanonicalState()
                        ?? throw new InvalidOperationException(
                            $"State hash contributor '{contributor.ContributorId}' returned null.");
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
            if (_described < DescribedSeals)
            {
                _described++;
                ONI_Together.Diagnostics.ProductionLog.Log(
                    "[state-hash] " + seal.Describe());
            }
            return seal;
        }
    }
}
