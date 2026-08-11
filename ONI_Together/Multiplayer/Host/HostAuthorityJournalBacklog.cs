using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        /// <summary>
        /// The exact canonical bytes of every journal frame published after the
        /// given snapshot anchor, in journal order.
        /// </summary>
        /// <remarks>
        /// A fresh joiner loads a world frozen at its snapshot's prefix anchor
        /// and is told to replay to the host's journal head. Those two are never
        /// equal: even a host that has not ticked once sits one frame ahead,
        /// because genesis anchors the snapshot at J1 (the TickStart carrying
        /// the ControlCut) while J2 (its TickCompletion) is already appended.
        /// A host that has been played is further ahead still -- measured on
        /// hardware at frame 1 against frame 305.
        ///
        /// Nothing else can close that distance. A peer admitted at the Loading
        /// stage is skipped by FreezeLiveEgress, so live publication reaches it
        /// only from the head onwards, and its accepted cursor is already
        /// recorded at the head. These frames are what that record asserts the
        /// joiner was given.
        /// </remarks>
        public IReadOnlyList<ImmutablePayload> ReadJournalBacklogAfterAnchor(
            CommandPrefixAnchor anchor)
        {
            if (anchor == null) throw new ArgumentNullException(nameof(anchor));
            lock (_gate.SyncRoot)
            {
                EnsureActive();
                if (!_journal.ContainsCommitment(anchor.PrefixCommitment))
                    throw new InvalidOperationException(
                        "the snapshot anchor is not retained in the journal, so"
                        + " its backlog cannot be read.");
                IReadOnlyList<AuthorityFrame> tail =
                    _journal.ReadTail(anchor.PrefixCommitment.FrameOrdinal);
                var bytes = new List<ImmutablePayload>(tail.Count);
                foreach (AuthorityFrame frame in tail)
                    bytes.Add(frame.CanonicalBytes);
                return bytes.AsReadOnly();
            }
        }
    }
}
