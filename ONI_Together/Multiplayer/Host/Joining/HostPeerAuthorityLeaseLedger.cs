using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Host.Transport;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class HostPeerAuthorityLeaseLedger
    {
        private readonly Dictionary<LogicalPeerId, HostPeerAuthorityLease> _leases
            = new Dictionary<LogicalPeerId, HostPeerAuthorityLease>();
        private readonly Dictionary<LogicalPeerId, Dictionary<long, JournalPrefixCommitment>> _accepted
            = new Dictionary<LogicalPeerId, Dictionary<long, JournalPrefixCommitment>>();

        internal void AttachAuthenticatedPeer(HostPeerAuthorityLease lease)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            if (lease.Binding == null
                || !string.Equals(
                    lease.Peer.Value,
                    lease.Binding.AuthenticatedSenderId,
                    StringComparison.Ordinal))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Persisted peer authority lease has a mismatched transport sender.");
            if (_leases.ContainsKey(lease.Peer))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Logical peer already has a host authority lease.");
            _leases.Add(lease.Peer, lease);
            var commitments = new Dictionary<long, JournalPrefixCommitment>
            {
                [lease.TailAccepted.Commitment.FrameOrdinal] = lease.TailAccepted.Commitment,
                [lease.AppliedReceipt.RequiredJournalCommitment.FrameOrdinal]
                    = lease.AppliedReceipt.RequiredJournalCommitment
            };
            _accepted.Add(lease.Peer, commitments);
        }

        internal void AttachPersistedLease(HostPeerAuthorityLeaseSeed seed)
        {
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            AttachAuthenticatedPeer(new HostPeerAuthorityLease(
                seed.Peer,
                seed.Binding,
                seed.LeaseRevision,
                seed.ReadyBinding,
                seed.TailAccepted,
                seed.AppliedReceipt,
                seed.ReadyRecord,
                seed.Stage));
        }

        internal HostPeerAuthorityLease Read(LogicalPeerId peer)
        {
            if (peer == null || !_leases.TryGetValue(peer, out HostPeerAuthorityLease lease))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Logical peer has no authority lease.");
            return lease;
        }

        internal bool ContainsPeer(LogicalPeerId peer)
            => peer != null && _leases.ContainsKey(peer);

        /// <summary>
        /// Drops a peer's lease and everything the ledger keys on that peer.
        /// </summary>
        /// <remarks>
        /// The ledger had no way out at all, so a peer that left held its lease
        /// for the rest of the host session and every later hello from it was
        /// refused with "Logical peer already has an active authority lease" --
        /// a player who went back to the menu could never return. Only
        /// <see cref="SessionAdmissionService"/> calls this, and only for a
        /// lease whose connection a newer one has already superseded.
        /// </remarks>
        internal bool ReleasePeer(LogicalPeerId peer)
        {
            if (peer == null || !_leases.Remove(peer)) return false;
            _accepted.Remove(peer);
            return true;
        }

        internal IReadOnlyList<HostPeerAuthorityLease> Snapshot()
        {
            var snapshot = new List<HostPeerAuthorityLease>(_leases.Values);
            snapshot.Sort((left, right) => string.CompareOrdinal(
                left.Peer.Value,
                right.Peer.Value));
            return snapshot.AsReadOnly();
        }

        internal IReadOnlyList<HostPeerAuthorityLeaseSeed> CaptureSeeds()
        {
            var seeds = new List<HostPeerAuthorityLeaseSeed>();
            foreach (HostPeerAuthorityLease lease in Snapshot())
            {
                seeds.Add(new HostPeerAuthorityLeaseSeed(
                    lease.Peer,
                    lease.Binding,
                    lease.LeaseRevision,
                    lease.ReadyBinding,
                    lease.TailAccepted,
                    lease.AppliedReceipt,
                    lease.Ready,
                    lease.Stage));
            }
            return seeds.AsReadOnly();
        }

        internal bool HasExactBinding(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision revision)
            => peer != null
                && binding != null
                && _leases.TryGetValue(peer, out HostPeerAuthorityLease lease)
                && string.Equals(
                    peer.Value,
                    binding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                && lease.Binding.Equals(binding)
                && string.Equals(
                    lease.Peer.Value,
                    lease.Binding.AuthenticatedSenderId,
                    StringComparison.Ordinal)
                && lease.LeaseRevision.Equals(revision)
                && lease.Stage != HostPeerLeaseStage.Terminal;

        /// <summary>
        /// True while some peer has been admitted but is not yet Live.
        /// </summary>
        /// <remarks>
        /// Such a peer is skipped by FreezeLiveEgress, so every frame the host
        /// appends while it loads is a frame that peer will never be sent. Its
        /// receive cursor stops at the head it was admitted against, and the
        /// first live frame it does get -- after Ready promotes it -- commits to
        /// a prior frame it never saw, which fails the cursor outright. The
        /// joiner needs minutes to load the world, so this is not a narrow race.
        /// The host holds its ticks instead, exactly as RimWorld's Multiplayer
        /// pauses the host for the duration of a join.
        /// </remarks>
        internal bool HasJoiningPeer
        {
            get
            {
                foreach (HostPeerAuthorityLease lease in Snapshot())
                {
                    if (lease.Stage is HostPeerLeaseStage.Loading
                        or HostPeerLeaseStage.ReadyReserved)
                        return true;
                }
                return false;
            }
        }

        internal IReadOnlyList<AuthorityEgressLeaseClaim> FreezeLiveEgress()
        {
            var claims = new List<AuthorityEgressLeaseClaim>();
            foreach (HostPeerAuthorityLease lease in Snapshot())
            {
                if (lease.Stage != HostPeerLeaseStage.Live)
                    continue;
                claims.Add(new AuthorityEgressLeaseClaim(
                    lease.Peer,
                    lease.Binding,
                    lease.LeaseRevision));
            }
            return claims.AsReadOnly();
        }

        internal void RecordTailAccepted(
            AuthorityEgressLeaseClaim claim,
            AuthorityFrame frame)
        {
            if (claim == null) throw new ArgumentNullException(nameof(claim));
            HostPeerAuthorityLease lease = RequireExact(claim);
            if (frame == null
                || frame.CanonicalGeneration != lease.TailAccepted.Commitment.CanonicalGeneration
                || frame.FrameOrdinal != lease.TailAccepted.Commitment.FrameOrdinal + 1)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.JournalConflict,
                    "Authority egress does not extend the peer tail exactly once.");
            if (frame.Commitment.CanonicalGeneration
                    != lease.TailAccepted.Commitment.CanonicalGeneration
                || frame.Commitment.FrameOrdinal != frame.FrameOrdinal
                || frame.Commitment.LastPublishedCommandSequence
                    < lease.TailAccepted.Commitment.LastPublishedCommandSequence)
            throw new HostAuthorityTerminalException(
                HostAuthorityFailureCode.JournalConflict,
                    "Authority egress commitment does not extend the lease tail.");
            frame.Envelope.PriorJournalCommitment.RequireExactIdentity(
                lease.TailAccepted.Commitment);
            JournalPrefixCommitment expected = JournalCommitmentCodec.Append(
                lease.TailAccepted.Commitment,
                frame.Envelope.Identity,
                frame.Envelope.Body,
                frame.Envelope.LastPublishedCommandSequence);
            if (!expected.Equals(frame.Commitment))
            {
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.JournalConflict,
                    "Authority egress commitment diverges from its canonical envelope.");
            }
            var nextTail = new TailAcceptedCursor(
                lease.Peer,
                lease.LeaseRevision,
                frame.Commitment);
            _leases[lease.Peer] = lease.WithTail(nextTail);
            _accepted[lease.Peer][frame.FrameOrdinal] = frame.Commitment;
        }

        internal void RecordApplied(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision revision,
            AppliedSimulationReceipt receipt)
        {
            HostPeerAuthorityLease lease = RequireExact(peer, binding, revision);
            if (receipt == null
                || !receipt.Peer.Equals(peer)
                || receipt.CanonicalGeneration
                    != lease.TailAccepted.Commitment.CanonicalGeneration
                || receipt.RequiredJournalCommitment.FrameOrdinal
                    > lease.TailAccepted.Commitment.FrameOrdinal
                || receipt.CompletedTick < lease.AppliedReceipt.CompletedTick
                || !ContainsAccepted(peer, receipt.RequiredJournalCommitment))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Applied receipt conflicts with the peer authority lease frontier.");
            _leases[peer] = lease.WithApplied(receipt);
        }

        internal HostPeerAuthorityLease ReserveReady(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token)
        {
            if (proof == null) throw new ArgumentNullException(nameof(proof));
            HostPeerAuthorityLease lease = Read(proof.Peer);
            if (!lease.ReadyBinding.Equals(proof.Binding)
                || lease.Stage is HostPeerLeaseStage.Live or HostPeerLeaseStage.Terminal)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready preparation is not bound to a loading peer lease.");
            if (revision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(revision));
            if (token == null) throw new ArgumentNullException(nameof(token));
            ReadyHandoffRecord ready = lease.Ready;
            if (ready != null)
            {
                int order = revision.CompareTo(ready.Revision);
                if (order < 0)
                    throw new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.InvalidStateTransition,
                        "Ready preparation revision is stale.");
                if (order == 0
                    && (!proof.Equals(ready.Proof)
                        || !token.Equals(ready.Token)))
                    throw new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.ReceiptConflict,
                        "Ready preparation reused a revision with different proof bytes.");
                if (order == 0)
                    return lease;
            }
            HostPeerAuthorityLease reserved = lease.WithReady(
                new ReadyHandoffRecord(
                    proof,
                    revision,
                    token,
                    ReadyHandoffStage.Prepared),
                HostPeerLeaseStage.ReadyReserved);
            _leases[lease.Peer] = reserved;
            return reserved;
        }

        internal HostPeerAuthorityLease AcknowledgeReady(ReadyPreparedAck acknowledgement)
        {
            if (acknowledgement == null)
                throw new ArgumentNullException(nameof(acknowledgement));
            HostPeerAuthorityLease lease = Read(acknowledgement.Proof.Peer);
            ReadyHandoffRecord ready = lease.Ready;
            if (ready == null)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Ready acknowledgement arrived before a prepared handoff.");
            int order = acknowledgement.Revision.CompareTo(ready.Revision);
            if (order < 0)
                return lease;
            if (order > 0
                || !acknowledgement.Proof.Equals(ready.Proof)
                || !acknowledgement.Token.Equals(ready.Token))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready acknowledgement conflicts with the prepared handoff.");
            if (ready.Stage == ReadyHandoffStage.PreparedAcknowledged
                || ready.Stage == ReadyHandoffStage.Committed)
                return lease;
            HostPeerAuthorityLease acknowledged = lease.WithReady(
                new ReadyHandoffRecord(
                    ready.Proof,
                    ready.Revision,
                    ready.Token,
                    ReadyHandoffStage.PreparedAcknowledged),
                HostPeerLeaseStage.ReadyReserved);
            _leases[lease.Peer] = acknowledged;
            return acknowledged;
        }

        internal HostPeerAuthorityLease CommitReady(
            ReadyHandoffProof proof,
            ReadyHandoffRevision revision,
            ReadyCommitToken token)
        {
            HostPeerAuthorityLease lease = Read(proof?.Peer);
            ReadyHandoffRecord ready = lease.Ready;
            if (ready == null
                || revision.CompareTo(ready.Revision) != 0
                || !proof.Equals(ready.Proof)
                || !token.Equals(ready.Token))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready commit does not match the acknowledged handoff.");
            if (ready.Stage == ReadyHandoffStage.Committed
                && lease.Stage == HostPeerLeaseStage.Live)
                return lease;
            if (ready.Stage != ReadyHandoffStage.PreparedAcknowledged)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Ready commit requires the exact acknowledged handoff.");
            HostPeerAuthorityLease live = lease.WithReady(
                new ReadyHandoffRecord(
                    ready.Proof,
                    ready.Revision,
                    ready.Token,
                    ReadyHandoffStage.Committed),
                HostPeerLeaseStage.Live);
            _leases[live.Peer] = live;
            return live;
        }

        internal bool ContainsAccepted(
            LogicalPeerId peer,
            JournalPrefixCommitment commitment)
        {
            return peer != null
                && commitment != null
                && _accepted.TryGetValue(peer, out Dictionary<long, JournalPrefixCommitment> accepted)
                && accepted.TryGetValue(commitment.FrameOrdinal, out JournalPrefixCommitment expected)
                && expected.Equals(commitment);
        }

        private HostPeerAuthorityLease RequireExact(AuthorityEgressLeaseClaim claim)
            => RequireExact(claim.Peer, claim.Binding, claim.LeaseRevision);

        private HostPeerAuthorityLease RequireExact(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision revision)
        {
            if (!HasExactBinding(peer, binding, revision))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.BindingConflict,
                    "Peer authority lease binding or revision is stale.");
            return _leases[peer];
        }
    }
}
