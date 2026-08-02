using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host
{
    public interface IHostAuthoritySeedProjectionSource
    {
        HostAuthoritySeedProjection CaptureSeedProjection(
            CanonicalSnapshot snapshot);
    }

    public sealed class HostAuthoritySeedProjection
    {
        public CanonicalSnapshot Snapshot { get; }
        public HostAuthorityPosition Position { get; }
        public JournalPrefixCommitment JournalPrefix { get; }
        public HostAuthorityReplaySeed Replay { get; }

        public HostAuthoritySeedProjection(
            CanonicalSnapshot snapshot,
            HostAuthorityPosition position,
            JournalPrefixCommitment journalPrefix,
            HostAuthorityReplaySeed replay)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Position = position ?? throw new ArgumentNullException(nameof(position));
            JournalPrefix = journalPrefix
                ?? throw new ArgumentNullException(nameof(journalPrefix));
            Replay = replay ?? throw new ArgumentNullException(nameof(replay));
            replay.ValidateAgainst(
                snapshot.Manifest.PrefixAnchor,
                position,
                journalPrefix);
            if (snapshot.Manifest.PrefixAnchor.CanonicalGeneration
                    != position.CanonicalGeneration
                || journalPrefix.CanonicalGeneration
                    != position.CanonicalGeneration
                || journalPrefix.FrameOrdinal
                    < snapshot.Manifest.PrefixAnchor.MarkerOrdinal
                || journalPrefix.LastPublishedCommandSequence
                    < snapshot.Manifest.PrefixAnchor.CutSequence)
                throw new ArgumentException(
                    "Host projection frontiers do not cover the bound snapshot.");
        }

        public HostAuthoritySeed CreateSeed()
            => new HostAuthoritySeed(
                Snapshot,
                Position,
                JournalPrefix,
                Replay);
    }

    public sealed class ImmutableHostAuthoritySeedProjectionSource
        : IHostAuthoritySeedProjectionSource
    {
        private readonly HostAuthoritySeedProjection _projection;

        public ImmutableHostAuthoritySeedProjectionSource(
            HostAuthoritySeedProjection projection)
        {
            _projection = projection
                ?? throw new ArgumentNullException(nameof(projection));
        }

        public HostAuthoritySeedProjection CaptureSeedProjection(
            CanonicalSnapshot snapshot)
        {
            if (!ReferenceEquals(snapshot, _projection.Snapshot))
                throw new InvalidOperationException(
                    "Seed projection requires the exact canonical snapshot artifact.");
            return _projection;
        }
    }

    public sealed partial class HostAuthorityCoordinator
        : IHostAuthoritySeedProjectionSource
    {
        public HostAuthoritySeedProjection CaptureSeedProjection(
            CanonicalSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            lock (_gate.SyncRoot)
            {
                EnsureActive();
                if (!ReferenceEquals(snapshot, _cut.Published))
                    throw new InvalidOperationException(
                        "Seed projection requires the exact published snapshot artifact.");
                if (_activeTick != null || _activeTickHandle != null)
                    throw new InvalidOperationException(
                        "Seed projection cannot cross an active native tick.");
                var position = new HostAuthorityPosition(
                    _seed.Position.CanonicalGeneration,
                    new HostAuthorityFrontier(
                        _scheduler.CurrentTick,
                        _scheduler.LastExecutedSequence),
                    _hostAppliedReceipt);
                HostAuthorityReplaySeed replay = CaptureReplaySeedLocked();
                return new HostAuthoritySeedProjection(
                    snapshot,
                    position,
                    _journal.Head.Commitment,
                    replay);
            }
        }
    }
}
