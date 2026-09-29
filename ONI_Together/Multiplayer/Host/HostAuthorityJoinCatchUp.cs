using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Host.Joining;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        /// <summary>
        /// Hands a joiner every journal frame its Tail Accepted Cursor does not
        /// cover, so that promoting it to Live states a fact rather than an
        /// assumption.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A joiner is admitted with its Tail Accepted Cursor on the snapshot
        /// anchor, and the snapshot transfer carries the journal backlog after
        /// that anchor with it -- read once, at admission. Ready commit then
        /// stamps that cursor on the journal head. Between those two moments the
        /// peer's lease is Loading, which
        /// <see cref="HostPeerAuthorityLeaseLedger.FreezeLiveEgress"/> skips, so
        /// anything appended in between is a frame the host records the peer as
        /// holding and never sent it. The peer's own receive cursor stops at the
        /// backlog, and the first live frame it is sent commits to a prior frame
        /// it never saw, which its cursor refuses as a FrameGap and its session
        /// ends on.
        /// </para>
        /// <para>
        /// That window used to be provably empty, which is why nothing here
        /// existed: <c>HostAuthorityCoordinator.HoldForJoiningPeerLocked</c>
        /// stands the host's ticks still for the whole join, and ticks were the
        /// only thing that appended. The canonical join point is the first
        /// appender that is not a tick --
        /// <c>HostCanonicalControlFlow.ScheduleJoinPointMarker</c> commits the
        /// join-point control command from inside the admission that opened the
        /// window -- and it is measurable: on the 2026-09-07 two-machine run the
        /// joiner was given anchor frame 314 plus one backlog frame, the marker
        /// was appended as frame 316 while the peer was still Loading, and the
        /// join point's own first tick sent it frame 317, which it refused.
        /// </para>
        /// <para>
        /// Handing the frames over is the repair rather than suppressing the
        /// append, because the joiner needs that frame: the marker is the
        /// control command every peer executes at the join-point tick, so a peer
        /// without it would diverge on the very tick the join point exists to
        /// make identical.
        /// </para>
        /// <para>
        /// The read starts at the peer's own cursor, which
        /// HostAuthorityAdmissionMaterialIssuer leaves on the snapshot anchor --
        /// "the snapshot and nothing past it". The snapshot transfer also
        /// carries the journal backlog after that anchor, and nothing records
        /// that, so those frames are offered a second time here. That is
        /// deliberate rather than tolerated: the cursor is the host's own record
        /// of what this peer holds, sending exactly what it does not cover is
        /// the only rule that cannot assert a delivery, and a frame the joiner
        /// already replayed comes back byte-identical and is answered
        /// <c>Duplicate</c> by JournalReceiveCursor without touching its
        /// commitment or its retained window. Recording the boundary instead
        /// would mean stamping a cursor at the moment the transfer read the
        /// backlog and before its send returned, which is the shape the
        /// admission comment was written against.
        /// </para>
        /// <para>
        /// Reserved before the lease is promoted and dispatched after the
        /// ReadyCommitted message. Before the promotion, because a peer whose
        /// transport will not take these frames must not become a peer the host
        /// believes it gave them to; after ReadyCommitted, because the joiner
        /// replays its snapshot backlog inside that message's own handler, so a
        /// frame that arrived first would be applied against a cursor still
        /// sitting on the anchor.
        /// </para>
        /// </remarks>
        private IReadOnlyList<AuthorityDispatchHandoff> ReserveJoinCatchUpUnderGate(
            HostPeerAuthorityLease joining)
        {
            if (joining == null) throw new ArgumentNullException(nameof(joining));
            long delivered = joining.TailAccepted.Commitment.FrameOrdinal;
            long head = _journal.Head.FrameOrdinal;
            if (delivered >= head)
                return Array.Empty<AuthorityDispatchHandoff>();
            IReadOnlyList<AuthorityFrame> missing = _journal.ReadTail(delivered);
            if (missing.Count == 0)
                return Array.Empty<AuthorityDispatchHandoff>();
            var claim = new AuthorityEgressLeaseClaim(
                joining.Peer, joining.Binding, joining.LeaseRevision);
            var handoffs = new List<AuthorityDispatchHandoff>(missing.Count);
            foreach (AuthorityFrame frame in missing)
            {
                AuthorityDispatchHandoff handoff = CommitEgressUnderGate(
                    new AuthorityEgressRequest(
                        frame.CanonicalBytes, new[] { claim }));
                // Reserve skips a lease whose transport no longer resolves and
                // says so only by retaining nothing. Silence here is the exact
                // defect this method exists to remove, so it is the one outcome
                // that must not pass: refuse the Ready commit instead. The
                // caller reports that as a rejected handoff, the peer never goes
                // Live, and its own material deadline ends the join -- which is
                // what already happens when a joiner's socket dies mid-handoff.
                if (handoff.Request.FrozenRemoteLiveLeases.Count != 0)
                {
                    handoffs.Add(handoff);
                    continue;
                }
                string refusal =
                    "[join-catchup] peer " + joining.Peer.Value
                    + " was given the journal through frame " + delivered
                    + " and the head is " + head
                    + ", but its transport would not take frame "
                    + frame.FrameOrdinal
                    + "; refusing the Ready commit rather than promoting a peer"
                    + " whose first live frame it could only reject.";
                ProductionLog.LogError(refusal);
                throw new InvalidOperationException(refusal);
            }
            ProductionLog.Log(
                "[join-catchup] handing peer " + joining.Peer.Value + " the "
                + handoffs.Count + " journal frame(s) its cursor does not cover, "
                + (delivered + 1) + ".." + head
                + "; the ones its snapshot transfer already carried come back as"
                + " duplicates, and without the rest its first live frame would"
                + " commit to a frame it never saw.");
            return handoffs.AsReadOnly();
        }
    }
}
