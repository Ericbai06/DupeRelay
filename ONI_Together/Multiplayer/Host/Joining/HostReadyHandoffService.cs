using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    internal sealed class HostReadyHandoffService
    {
        private readonly HostPeerAuthorityLeaseLedger _ledger;
        private readonly IReadyCommitTokenIssuer _tokens;
        private readonly ReadyPreparedMessageCodec _preparedCodec;
        private readonly ReadyCommittedMessageCodec _committedCodec;

        internal HostReadyHandoffService(
            HostPeerAuthorityLeaseLedger ledger,
            IReadyCommitTokenIssuer tokens,
            ReadyPreparedMessageCodec preparedCodec,
            ReadyCommittedMessageCodec committedCodec)
        {
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
            _preparedCodec = preparedCodec
                ?? throw new ArgumentNullException(nameof(preparedCodec));
            _committedCodec = committedCodec
                ?? throw new ArgumentNullException(nameof(committedCodec));
        }

        internal HostReadyPreparedAction Prepare(
            ReadyPreparationRequest request,
            CanonicalSnapshot snapshot,
            AppliedSimulationReceipt hostReceipt,
            JournalPrefixCommitment authorityJournalHead)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (hostReceipt == null) throw new ArgumentNullException(nameof(hostReceipt));
            if (authorityJournalHead == null)
                throw new ArgumentNullException(nameof(authorityJournalHead));

            HostPeerAuthorityLease lease = _ledger.Read(request.Proof.Peer);
            ValidateLeaseStage(lease);
            ValidateSnapshot(request.Proof, snapshot);
            ValidateProof(request.Proof, lease, hostReceipt, authorityJournalHead);
            _ledger.RecordApplied(
                lease.Peer,
                lease.Binding,
                lease.LeaseRevision,
                request.Proof.AppliedReceipt);

            ReadyCommitToken token = ResolveToken(lease, request);
            HostPeerAuthorityLease prepared = _ledger.ReserveReady(
                request.Proof,
                request.Revision,
                token);
            var message = new ReadyPreparedMessage(
                request.Proof,
                request.Revision,
                token);
            ImmutablePayload canonicalMessage = _preparedCodec.Encode(message);
            return new HostReadyPreparedAction(
                message,
                HostReadyEgress.Create(prepared, canonicalMessage));
        }

        internal HostPeerAuthorityLease Acknowledge(
            ReadyPreparedAck acknowledgement)
        {
            if (acknowledgement == null)
                throw new ArgumentNullException(nameof(acknowledgement));
            return _ledger.AcknowledgeReady(acknowledgement);
        }

        internal HostReadyCommitAction Commit(
            ReadyPreparedAck acknowledgement,
            JournalPrefixCommitment authorityJournalHead)
        {
            if (acknowledgement == null)
                throw new ArgumentNullException(nameof(acknowledgement));
            if (authorityJournalHead == null)
                throw new ArgumentNullException(nameof(authorityJournalHead));
            HostPeerAuthorityLease lease = _ledger.AcknowledgeReady(acknowledgement);
            ReadyHandoffRecord ready = lease.Ready;
            if (!AcknowledgementMatches(ready, acknowledgement))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready commit requires the exact acknowledged preparation.");
            if (ready.Stage != ReadyHandoffStage.PreparedAcknowledged
                && ready.Stage != ReadyHandoffStage.Committed)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Ready commit cannot skip the acknowledgement stage.");

            var message = new ReadyCommittedMessage(
                ready.Proof,
                ready.Revision,
                ready.Token);
            ImmutablePayload canonicalMessage = _committedCodec.Encode(message);
            return new HostReadyCommitAction(
                _ledger,
                message,
                HostReadyEgress.Create(lease, canonicalMessage),
                authorityJournalHead);
        }

        private ReadyCommitToken ResolveToken(
            HostPeerAuthorityLease lease,
            ReadyPreparationRequest request)
        {
            ReadyHandoffRecord existing = lease.Ready;
            if (existing != null)
            {
                int order = request.Revision.CompareTo(existing.Revision);
                if (order < 0)
                    throw new HostAuthorityTerminalException(
                        HostAuthorityFailureCode.InvalidStateTransition,
                        "Ready preparation revision is stale.");
                if (order == 0)
                {
                    if (!request.Proof.Equals(existing.Proof))
                        throw new HostAuthorityTerminalException(
                            HostAuthorityFailureCode.ReceiptConflict,
                            "Ready preparation reused a revision with a different proof.");
                    return existing.Token;
                }
            }
            ReadyCommitToken token = _tokens.Issue(
                request.Proof,
                request.Revision);
            if (token == null)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Ready token issuance did not produce an opaque commit token.");
            return token;
        }

        private static void ValidateLeaseStage(HostPeerAuthorityLease lease)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            if (lease.Stage == HostPeerLeaseStage.Live
                || lease.Stage == HostPeerLeaseStage.Terminal)
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.InvalidStateTransition,
                    "Ready preparation is not valid for a Live or terminal peer lease.");
        }

        private void ValidateSnapshot(
            ReadyHandoffProof proof,
            CanonicalSnapshot snapshot)
        {
            JournalPrefixCommitment prefix =
                snapshot.Manifest.PrefixAnchor.PrefixCommitment;
            AppliedSimulationReceipt applied = proof.AppliedReceipt;
            if (!string.Equals(
                    proof.SnapshotId,
                    snapshot.Manifest.SnapshotId,
                    StringComparison.Ordinal)
                || applied.CanonicalGeneration != prefix.CanonicalGeneration
                || proof.JournalCommitment.CanonicalGeneration
                    != prefix.CanonicalGeneration
                || proof.JournalCommitment.FrameOrdinal < prefix.FrameOrdinal
                || applied.RequiredJournalCommitment.FrameOrdinal < prefix.FrameOrdinal
                || !_ledger.ContainsAccepted(proof.Peer, prefix))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready proof does not descend from the frozen snapshot prefix.");
        }

        private static void ValidateProof(
            ReadyHandoffProof proof,
            HostPeerAuthorityLease lease,
            AppliedSimulationReceipt hostReceipt,
            JournalPrefixCommitment authorityJournalHead)
        {
            AppliedSimulationReceipt actual = proof.AppliedReceipt;
            if (!lease.ReadyBinding.Equals(proof.Binding)
                || !proof.Binding.LeaseBinding.Equals(
                    LeaseBinding.FromTrustedConnection(lease.Binding))
                || !proof.JournalCommitment.Equals(
                    lease.TailAccepted.Commitment)
                // Not equality with the head. A tick's completion frame is
                // appended after the tick runs, so the head sits one frame past
                // the commitment that tick's receipt required -- always, from
                // genesis onward, where the snapshot anchors at J1 while J2 is
                // already in the journal. Demanding both this and the receipt
                // match below asked for two frames to be one frame, and no
                // joiner could ever be admitted to gameplay. What the check is
                // for survives: the proof still has to sit on the cursor the
                // host recorded for this peer, and it may not run ahead of the
                // host's own journal.
                || proof.JournalCommitment.FrameOrdinal
                    > authorityJournalHead.FrameOrdinal
                || proof.JournalCommitment.CanonicalGeneration
                    != authorityJournalHead.CanonicalGeneration
                || !actual.Peer.Equals(proof.Peer)
                || actual.CanonicalGeneration != hostReceipt.CanonicalGeneration
                || actual.CompletedTick != hostReceipt.CompletedTick
                || actual.LastExecutedSequence != hostReceipt.LastExecutedSequence
                || !actual.StateHash.Equals(hostReceipt.StateHash)
                || !actual.RequiredJournalCommitment.Equals(
                    hostReceipt.RequiredJournalCommitment))
                throw new HostAuthorityTerminalException(
                    HostAuthorityFailureCode.ReceiptConflict,
                    "Ready proof does not match the exact semantic execution receipt.");
        }

        private static bool AcknowledgementMatches(
            ReadyHandoffRecord state,
            ReadyPreparedAck acknowledgement)
            => state != null
                && state.Proof.Equals(acknowledgement.Proof)
                && state.Revision.CompareTo(acknowledgement.Revision) == 0
                && state.Token.Equals(acknowledgement.Token);

    }
}
