using System;
using System.Collections.Generic;
using System.Threading;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Host
{
    public sealed partial class HostAuthorityCoordinator
    {
        private HostAuthorityReplaySeed CaptureReplaySeedLocked()
        {
            RequireReplayCaptureGate();
            if (_activeTick != null || _activeTickHandle != null)
                throw new InvalidOperationException(
                    "Host replay capture cannot cross an active native tick.");
            if (_activeNativeCapture != null)
                throw new InvalidOperationException(
                    "Host replay capture cannot cross an active native admission.");
            CanonicalSnapshot snapshot = _cut.Published
                ?? throw new InvalidOperationException(
                    "Host replay capture requires a published canonical snapshot.");
            CommandPrefixAnchor anchor = snapshot.Manifest.PrefixAnchor;
            HostSchedulerRestoreState scheduler = _scheduler.CaptureRestoreState();
            if (scheduler.TickOpen)
                throw new InvalidOperationException(
                    "Host replay capture cannot persist an open scheduler tick.");
            HostCutCoordinatorRestoreState cut = _cut.CaptureRestoreState();
            HostAuthorityReplaySeed.RequirePublishedSnapshotState(cut);
            var leaseState = new HostPeerAuthorityLeaseRestoreState(
                _leases.CaptureSeeds(),
                new CanonicalTailRestoreState(
                    anchor,
                    _journal.CaptureExactEnvelopeTail(anchor)));
            var admission = new HostAuthorityAdmissionRestoreState(
                CaptureCausalCommitments(),
                _nextNativeOrdinal);
            var execution = new HostAuthorityExecutionRestoreState(
                scheduler,
                cut);
            return new HostAuthorityReplaySeed(leaseState, admission, execution);
        }

        private void RequireReplayCaptureGate()
        {
            if (!Monitor.IsEntered(_gate.SyncRoot))
                throw new InvalidOperationException(
                    "Host replay capture requires the authority transaction gate.");
        }

        private IReadOnlyList<CausalCommitmentSeed> CaptureCausalCommitments()
        {
            var commitments = new List<CausalCommitmentSeed>();
            foreach (CausalCommitRecord record in _causal.Values)
            {
                commitments.Add(new CausalCommitmentSeed(
                    record.Id,
                    record.ProposalId,
                    record.ProposalDigest,
                    _causalOutcomeCodec.Encode(record.Outcome)));
            }
            commitments.Sort(CompareCausalCommitments);
            return commitments.AsReadOnly();
        }

        private void RestoreCausalCommitments(
            IReadOnlyList<CausalCommitmentSeed> commitments)
        {
            if (commitments == null)
                throw new ArgumentNullException(nameof(commitments));
            foreach (CausalCommitmentSeed commitment in commitments)
            {
                if (!_causalOutcomeCodec.TryDecode(
                        commitment.ImmutableOutcomeBytes,
                        out AuthorityProposalOutcome outcome,
                        out string failure))
                {
                    throw new ArgumentException(
                        "Persisted causal outcome cannot be decoded: " + failure,
                        nameof(commitments));
                }
                ValidateRestoredCausalOutcome(commitment, outcome);
                _causal.Add(
                    commitment.Id,
                    new CausalCommitRecord(
                        commitment.Id,
                        commitment.ProposalId,
                        commitment.ProposalDigest,
                        outcome));
            }
        }

        private static int CompareCausalCommitments(
            CausalCommitmentSeed left,
            CausalCommitmentSeed right)
        {
            int peer = string.CompareOrdinal(left.Id.Peer.Value, right.Id.Peer.Value);
            return peer != 0
                ? peer
                : string.CompareOrdinal(left.Id.CausalKey, right.Id.CausalKey);
        }

        private void ValidateRestoredCausalOutcome(
            CausalCommitmentSeed commitment,
            AuthorityProposalOutcome outcome)
        {
            if (commitment == null || outcome == null || !outcome.IsAccepted
                || outcome.Commands.Count == 0
                || outcome.Commands.Count != outcome.Frames.Count)
            {
                throw new ArgumentException(
                    "Persisted causal outcome is not a complete accepted authority plan.");
            }
            for (int index = 0; index < outcome.Commands.Count; index++)
            {
                ONIScheduledCommand command = outcome.Commands[index];
                if (command.CanonicalGeneration != commitment.Id.CanonicalGeneration
                    || !command.SourcePeer.Equals(commitment.Id.Peer)
                    || !string.Equals(
                        command.CausalKey,
                        CreateCommandCausalKey(
                            commitment.Id.Peer.Value,
                            commitment.ProposalId.Value,
                            commitment.Id.CausalKey,
                            index),
                        StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        "Persisted causal outcome command conflicts with its causal identity.");
                }
            }
        }
    }
}
