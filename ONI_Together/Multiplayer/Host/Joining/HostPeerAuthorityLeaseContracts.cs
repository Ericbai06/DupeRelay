using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Host.Joining
{
    public sealed class HostPeerAuthorityLease
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public ReadyHandoffRecord Ready { get; }
        public HostPeerLeaseStage Stage { get; }

        public HostPeerAuthorityLease(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt,
            ReadyHandoffRecord ready,
            HostPeerLeaseStage stage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            ReadyBinding = readyBinding
                ?? throw new ArgumentNullException(nameof(readyBinding));
            TailAccepted = tailAccepted ?? throw new ArgumentNullException(nameof(tailAccepted));
            AppliedReceipt = appliedReceipt
                ?? throw new ArgumentNullException(nameof(appliedReceipt));
            if (!Enum.IsDefined(typeof(HostPeerLeaseStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));
            if (!peer.Equals(tailAccepted.Peer)
                || !peer.Equals(appliedReceipt.Peer)
                || !leaseRevision.Equals(tailAccepted.LeaseRevision)
                || !readyBinding.LeaseBinding.Equals(
                    LeaseBinding.FromTrustedConnection(binding))
                || !leaseRevision.Equals(readyBinding.LeaseRevision)
                || tailAccepted.Commitment.CanonicalGeneration
                    != appliedReceipt.CanonicalGeneration
                || appliedReceipt.RequiredJournalCommitment.FrameOrdinal
                    > tailAccepted.Commitment.FrameOrdinal
                || appliedReceipt.LastExecutedSequence
                    > tailAccepted.Commitment.LastPublishedCommandSequence)
            {
                throw new ArgumentException(
                    "Peer lease cursor state conflicts with its peer, revision, or authority generation.");
            }
            if (ready != null
                && (!ready.Proof.Peer.Equals(peer)
                    || !ready.Proof.Binding.Equals(readyBinding)
                    || !ReceiptEquals(ready.Proof.AppliedReceipt, appliedReceipt)
                    || !ready.Proof.JournalCommitment.Equals(
                        appliedReceipt.RequiredJournalCommitment)))
            {
                throw new ArgumentException(
                    "Ready handoff state conflicts with its peer lease binding.",
                    nameof(ready));
            }
            if (stage == HostPeerLeaseStage.Live
                && (ready == null || ready.Stage != ReadyHandoffStage.Committed))
            {
                throw new ArgumentException(
                    "A live peer lease requires a committed Ready handoff.",
                    nameof(stage));
            }
            if (stage == HostPeerLeaseStage.ReadyReserved && ready == null)
            {
                throw new ArgumentException(
                    "A Ready-reserved peer lease requires a typed Ready handoff.",
                    nameof(stage));
            }
            if (stage == HostPeerLeaseStage.Loading && ready != null)
            {
                throw new ArgumentException(
                    "A loading lease cannot retain a Ready record.",
                    nameof(ready));
            }
            Ready = ready;
            Stage = stage;
        }

        internal HostPeerAuthorityLease WithTail(TailAcceptedCursor tail)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding,
                tail, AppliedReceipt, Ready, Stage);

        internal HostPeerAuthorityLease WithApplied(AppliedSimulationReceipt receipt)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding,
                TailAccepted, receipt, Ready, Stage);

        internal HostPeerAuthorityLease WithReady(
            ReadyHandoffRecord ready,
            HostPeerLeaseStage stage)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding,
                TailAccepted, AppliedReceipt, ready, stage);

        internal HostPeerAuthorityLease WithStage(HostPeerLeaseStage stage)
            => new HostPeerAuthorityLease(
                Peer, Binding, LeaseRevision, ReadyBinding,
                TailAccepted, AppliedReceipt, Ready, stage);

        private static bool ReceiptEquals(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left != null
                && right != null
                && left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && left.RequiredJournalCommitment.Equals(
                    right.RequiredJournalCommitment);
        }
    }

}
