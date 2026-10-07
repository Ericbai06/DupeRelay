using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host
{
    /// <summary>
    /// The moment a refreshed snapshot must describe, read off the host's own
    /// last completed tick.
    /// </summary>
    public sealed class HostSnapshotRefreshPoint
    {
        public CommandPrefixAnchor PrefixAnchor { get; }
        public ImmutableDigest StateHash { get; }

        internal HostSnapshotRefreshPoint(
            CommandPrefixAnchor prefixAnchor,
            ImmutableDigest stateHash)
        {
            PrefixAnchor = prefixAnchor
                ?? throw new ArgumentNullException(nameof(prefixAnchor));
            StateHash = stateHash
                ?? throw new ArgumentNullException(nameof(stateHash));
        }
    }

    public sealed partial class HostAuthorityCoordinator
    {
        /// <summary>
        /// The host's last applied tick receipt, for read-only diagnostics.
        /// </summary>
        public AppliedSimulationReceipt ReadAppliedReceipt()
        {
            lock (_gate.SyncRoot) return _hostAppliedReceipt;
        }

        /// <summary>
        /// The journal head, for read-only diagnostics.
        /// </summary>
        public JournalPrefixCommitment ReadJournalHead()
        {
            lock (_gate.SyncRoot) return _journal?.Head?.Commitment;
        }

        /// <summary>
        /// The anchor a snapshot captured right now would carry, or null when
        /// the published snapshot already describes this exact moment.
        /// </summary>
        /// <remarks>
        /// A joiner is admitted onto the host's applied receipt: Ready compares
        /// completed tick, executed sequence, state hash and required
        /// commitment field by field. So the anchor is that receipt -- the
        /// prefix its last tick required -- rather than the journal head, which
        /// sits one frame later on that tick's completion.
        /// </remarks>
        public HostSnapshotRefreshPoint ReadSnapshotRefreshPoint()
        {
            lock (_gate.SyncRoot)
            {
                EnsureActive();
                AppliedSimulationReceipt receipt = _hostAppliedReceipt;
                CanonicalSnapshot published = _cut.Published;
                if (receipt == null || published == null) return null;
                if (_activeTick != null || _activeTickHandle != null
                    || _scheduler.CapturePendingCommands().Count != 0
                    || _journal.Head.LastCommandSequence != receipt.LastExecutedSequence)
                    throw new InvalidOperationException(
                        "Snapshot refresh requires a completed host boundary with no unexecuted command tail.");
                CommandPrefixAnchor current = published.Manifest.PrefixAnchor;
                JournalPrefixCommitment required = receipt.RequiredJournalCommitment;
                if (current.CutTick == receipt.CompletedTick
                    && current.CutSequence == receipt.LastExecutedSequence
                    && current.PrefixCommitment.Equals(required))
                {
                    // Already current; capturing again would only cost a save.
                    return null;
                }
                if (required.LastPublishedCommandSequence
                    != receipt.LastExecutedSequence)
                {
                    // The anchor ties its sequence to the prefix commitment, and
                    // the receipt's own executed sequence has to be that same
                    // number or the two would describe different moments.
                    throw new InvalidOperationException(
                        "the host's applied receipt and its required journal"
                        + " prefix disagree on the executed sequence, so no"
                        + " snapshot anchor describes this moment.");
                }
                return new HostSnapshotRefreshPoint(
                    new CommandPrefixAnchor(
                        receipt.CanonicalGeneration,
                        receipt.CompletedTick,
                        receipt.LastExecutedSequence,
                        required.FrameOrdinal,
                        required),
                    receipt.StateHash);
            }
        }

        /// <summary>
        /// Publishes a snapshot captured at <see cref="ReadSnapshotRefreshPoint"/>
        /// in place of the one the cut is currently serving.
        /// </summary>
        public void PublishRefreshedSnapshot(CanonicalSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            try
            {
                lock (_gate.SyncRoot)
                {
                    EnsureActive();
                    _cut.ReplacePublishedSnapshot(snapshot);
                }
            }
            catch (HostAuthorityTerminalException exception)
            {
                TerminalizeOutsideGate(exception);
                throw;
            }
        }
    }
}
