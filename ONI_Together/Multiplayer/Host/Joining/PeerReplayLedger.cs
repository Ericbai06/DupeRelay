using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class PeerReplayLedger
    {
        private readonly Dictionary<LogicalPeerId, PeerReplayState> _states
            = new Dictionary<LogicalPeerId, PeerReplayState>();
        private readonly Dictionary<LogicalPeerId, Dictionary<long, JournalPrefixCommitment>> _accepted
            = new Dictionary<LogicalPeerId, Dictionary<long, JournalPrefixCommitment>>();

        internal void Add(PeerReplayState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (_states.ContainsKey(state.Peer)) Fail("Logical peer already has replay state.");
            _states.Add(state.Peer, state);
            Dictionary<long, JournalPrefixCommitment> commitments
                = new Dictionary<long, JournalPrefixCommitment>();
            commitments.Add(state.TailAccepted.Commitment.FrameOrdinal, state.TailAccepted.Commitment);
            JournalPrefixCommitment applied = state.Applied.RequiredJournalCommitment;
            if (!commitments.ContainsKey(applied.FrameOrdinal)) commitments.Add(applied.FrameOrdinal, applied);
            _accepted.Add(state.Peer, commitments);
        }

        internal PeerReplayState Read(LogicalPeerId peer)
        {
            if (peer == null || !_states.TryGetValue(peer, out PeerReplayState state))
                throw new KeyNotFoundException("Logical peer has no replay state.");
            return state;
        }

        internal IReadOnlyList<PeerReplayState> Snapshot()
        {
            var peers = new List<PeerReplayState>(_states.Values);
            peers.Sort((left, right) => string.CompareOrdinal(
                left.Peer.Value,
                right.Peer.Value));
            return peers.AsReadOnly();
        }

        internal bool HasExactBinding(LogicalPeerId peer, ConnectionBinding binding)
            => peer != null && binding != null && _states.TryGetValue(peer, out PeerReplayState state)
                && state.Binding.Equals(binding);

        internal bool ContainsAccepted(
            LogicalPeerId peer,
            JournalPrefixCommitment commitment)
        {
            return peer != null && commitment != null
                && _accepted.TryGetValue(peer, out Dictionary<long, JournalPrefixCommitment> commitments)
                && commitments.TryGetValue(commitment.FrameOrdinal, out JournalPrefixCommitment expected)
                && expected.LastPublishedCommandSequence == commitment.LastPublishedCommandSequence
                && expected.PrefixDigest.Equals(commitment.PrefixDigest);
        }

        internal void RecordTailAccepted(
            LogicalPeerId peer,
            ConnectionBinding expectedBinding,
            AuthorityFrame frame)
        {
            PeerReplayState state = RequireBinding(peer, expectedBinding);
            JournalPrefixCommitment tail = state.TailAccepted.Commitment;
            if (frame == null || frame.FrameOrdinal != tail.FrameOrdinal + 1
                || frame.CanonicalGeneration != tail.CanonicalGeneration)
                Fail("Tail accepted cursor does not extend exactly once.");
            frame.Envelope.PriorJournalCommitment.RequireExactIdentity(tail);
            JournalPrefixCommitment expected = JournalCommitmentCodec.Append(
                tail,
                frame.Envelope.Identity,
                frame.Envelope.Body,
                frame.Envelope.LastPublishedCommandSequence);
            if (!expected.Equals(frame.Commitment))
                Fail("Tail accepted cursor conflicts with canonical frame bytes.");
            TailAcceptedCursor accepted = new TailAcceptedCursor(peer,
                state.TailAccepted.LeaseRevision, frame.Commitment);
            _accepted[peer].Add(frame.FrameOrdinal, frame.Commitment);
            _states[peer] = new PeerReplayState(expectedBinding, accepted, state.Applied);
        }

        internal void RecordApplied(
            LogicalPeerId peer,
            ConnectionBinding expectedBinding,
            AppliedSimulationReceipt receipt)
        {
            PeerReplayState state = RequireBinding(peer, expectedBinding);
            if (receipt == null || !receipt.Peer.Equals(peer)
                || receipt.CanonicalGeneration != state.TailAccepted.Commitment.CanonicalGeneration
                || receipt.RequiredJournalCommitment.FrameOrdinal > state.TailAccepted.Commitment.FrameOrdinal
                || !ContainsAccepted(peer, receipt.RequiredJournalCommitment)
                || receipt.CompletedTick < state.Applied.CompletedTick)
                Fail("Applied simulation receipt conflicts with peer replay bounds.");
            _states[peer] = new PeerReplayState(expectedBinding, state.TailAccepted, receipt);
        }

        internal PeerReplayState Rotate(
            LogicalPeerId peer,
            ConnectionBinding expected,
            ConnectionBinding replacement)
        {
            PeerReplayState state = RequireBinding(peer, expected);
            ValidateRotation(expected, replacement);
            if (state.TailAccepted.LeaseRevision.Value == long.MaxValue)
                return Fail<PeerReplayState>("Peer lease revision overflowed during reconnect.");
            TailAcceptedCursor tail = new TailAcceptedCursor(peer,
                new PeerLeaseRevision(state.TailAccepted.LeaseRevision.Value + 1),
                state.TailAccepted.Commitment);
            PeerReplayState rotated = new PeerReplayState(replacement, tail, state.Applied);
            _states[peer] = rotated;
            return rotated;
        }

        private PeerReplayState RequireBinding(LogicalPeerId peer, ConnectionBinding binding)
        {
            if (!HasExactBinding(peer, binding)) return Fail<PeerReplayState>("Peer binding is stale or absent.");
            return _states[peer];
        }

        private static void ValidateRotation(ConnectionBinding current, ConnectionBinding replacement)
        {
            if (replacement == null
                || current == null
                || current.ConnectionGeneration.Value == long.MaxValue
                || replacement.ConnectionGeneration.Value
                    != current.ConnectionGeneration.Value + 1
                || replacement.Equals(current))
                Fail("Reconnect must rotate the exact connection binding once.");
        }

        private static void Fail(string detail) => Fail<object>(detail);

        private static T Fail<T>(string detail)
            => throw new HostAuthorityTerminalException(HostAuthorityFailureCode.BindingConflict, detail);
    }
}
