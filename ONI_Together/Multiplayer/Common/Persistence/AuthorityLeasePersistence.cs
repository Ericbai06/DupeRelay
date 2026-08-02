using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public enum HostPeerLeaseStage
    {
        Loading = 1,
        ReadyReserved = 2,
        Live = 3,
        ReconnectReserved = 4,
        Terminal = 5
    }

    public sealed class HostPeerAuthorityLeaseSeed
    {
        public LogicalPeerId Peer { get; }
        public ConnectionBinding Binding { get; }
        public PeerLeaseRevision LeaseRevision { get; }
        public ReadyHandoffBinding ReadyBinding { get; }
        public ReconnectCredentialVerifier CredentialVerifier { get; }
        public ReconnectCredentialLineage CredentialLineage { get; }
        public TailAcceptedCursor TailAccepted { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public ReadyHandoffRecord ReadyRecord { get; }
        public HostPeerLeaseStage Stage { get; }

        public HostPeerAuthorityLeaseSeed(
            LogicalPeerId peer,
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding,
            ReconnectCredentialVerifier credentialVerifier,
            ReconnectCredentialLineage credentialLineage,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt,
            ReadyHandoffRecord readyRecord,
            HostPeerLeaseStage stage)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
            if (leaseRevision.Value <= 0) throw new ArgumentOutOfRangeException(nameof(leaseRevision));
            LeaseRevision = leaseRevision;
            ReadyBinding = readyBinding ?? throw new ArgumentNullException(nameof(readyBinding));
            CredentialVerifier = credentialVerifier
                ?? throw new ArgumentNullException(nameof(credentialVerifier));
            CredentialLineage = credentialLineage
                ?? throw new ArgumentNullException(nameof(credentialLineage));
            TailAccepted = tailAccepted ?? throw new ArgumentNullException(nameof(tailAccepted));
            AppliedReceipt = appliedReceipt ?? throw new ArgumentNullException(nameof(appliedReceipt));
            if (!Enum.IsDefined(typeof(HostPeerLeaseStage), stage))
                throw new ArgumentOutOfRangeException(nameof(stage));
            ValidateLineage(peer, leaseRevision, credentialLineage, tailAccepted, appliedReceipt);
            ValidateReadyBinding(binding, leaseRevision, readyBinding);
            ValidateReadyRecord(
                peer, readyBinding, appliedReceipt, readyRecord, stage);
            ReadyRecord = readyRecord;
            Stage = stage;
        }

        private static void ValidateReadyBinding(
            ConnectionBinding binding,
            PeerLeaseRevision leaseRevision,
            ReadyHandoffBinding readyBinding)
        {
            if (!readyBinding.LeaseBinding.Equals(
                    P13LeaseBinding.FromTrustedConnection(binding))
                || readyBinding.LeaseRevision != leaseRevision)
                throw new ArgumentException(
                    "Ready binding does not retain the exact trusted lease identity.",
                    nameof(readyBinding));
        }

        private static void ValidateLineage(
            LogicalPeerId peer,
            PeerLeaseRevision leaseRevision,
            ReconnectCredentialLineage credentialLineage,
            TailAcceptedCursor tailAccepted,
            AppliedSimulationReceipt appliedReceipt)
        {
            if (!peer.Equals(tailAccepted.Peer) || !peer.Equals(appliedReceipt.Peer))
                throw new ArgumentException("Lease peer must own both tail and receipt state.");
            if (tailAccepted.LeaseRevision != leaseRevision
                || credentialLineage.LeaseRevision != leaseRevision)
                throw new ArgumentException("Lease revision must match every retained peer artifact.");
            if (credentialLineage.CanonicalGeneration != appliedReceipt.CanonicalGeneration
                || tailAccepted.Commitment.CanonicalGeneration != appliedReceipt.CanonicalGeneration)
                throw new ArgumentException("Lease artifacts must retain one canonical generation lineage.");
            if (tailAccepted.Commitment.FrameOrdinal
                    < appliedReceipt.RequiredJournalCommitment.FrameOrdinal
                || tailAccepted.Commitment.LastPublishedCommandSequence
                    < appliedReceipt.LastExecutedSequence)
                throw new ArgumentException(
                    "Tail acceptance cannot lag the retained semantic receipt.");
        }

        private static void ValidateReadyRecord(
            LogicalPeerId peer,
            ReadyHandoffBinding readyBinding,
            AppliedSimulationReceipt appliedReceipt,
            ReadyHandoffRecord readyRecord,
            HostPeerLeaseStage stage)
        {
            bool requiresReadyRecord = stage == HostPeerLeaseStage.ReadyReserved
                || stage == HostPeerLeaseStage.Live;
            if (requiresReadyRecord && readyRecord == null)
                throw new ArgumentException("Ready-reserved and live leases require a Ready record.");
            if (readyRecord == null) return;
            ReadyHandoffProof proof = readyRecord.Proof;
            if (!proof.Peer.Equals(peer)
                || !proof.Binding.Equals(readyBinding)
                || !ReceiptsEqual(proof.AppliedReceipt, appliedReceipt)
                || !proof.JournalCommitment.Equals(appliedReceipt.RequiredJournalCommitment))
                throw new ArgumentException("Ready record does not retain the exact lease identity.");
            if (stage == HostPeerLeaseStage.Live
                && readyRecord.Stage != ReadyHandoffStage.Committed)
                throw new ArgumentException("A live lease requires a committed Ready record.");
        }

        private static bool ReceiptsEqual(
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
                && left.RequiredJournalCommitment.Equals(right.RequiredJournalCommitment);
        }
    }

    public sealed class CausalCommitmentId : IEquatable<CausalCommitmentId>
    {
        private const int MaximumCausalKeyBytes = 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public LogicalPeerId Peer { get; }
        public string CausalKey { get; }

        public CausalCommitmentId(
            CanonicalEpochGeneration canonicalGeneration,
            LogicalPeerId peer,
            string causalKey)
        {
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (string.IsNullOrWhiteSpace(causalKey)
                || Utf8.GetByteCount(causalKey) > MaximumCausalKeyBytes)
                throw new ArgumentException("A bounded causal key is required.", nameof(causalKey));
            CanonicalGeneration = canonicalGeneration;
            CausalKey = causalKey;
        }

        public bool Equals(CausalCommitmentId other)
            => other != null
                && CanonicalGeneration == other.CanonicalGeneration
                && Peer.Equals(other.Peer)
                && string.Equals(CausalKey, other.CausalKey, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as CausalCommitmentId);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = CanonicalGeneration.GetHashCode();
                hash = hash * 397 ^ Peer.GetHashCode();
                return hash * 397 ^ StringComparer.Ordinal.GetHashCode(CausalKey);
            }
        }
    }

    public sealed class CausalCommitmentSeed
    {
        public CausalCommitmentId Id { get; }
        public ProposalRegistryId ProposalId { get; }
        public ImmutableDigest ProposalDigest { get; }
        public ImmutablePayload ImmutableOutcomeBytes { get; }

        public CausalCommitmentSeed(
            CausalCommitmentId id,
            ProposalRegistryId proposalId,
            ImmutableDigest proposalDigest,
            ImmutablePayload immutableOutcomeBytes)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            ProposalId = proposalId ?? throw new ArgumentNullException(nameof(proposalId));
            ProposalDigest = proposalDigest ?? throw new ArgumentNullException(nameof(proposalDigest));
            if (immutableOutcomeBytes == null || immutableOutcomeBytes.Length == 0)
                throw new ArgumentException(
                    "The immutable causal outcome bytes are required.",
                    nameof(immutableOutcomeBytes));
            ImmutableOutcomeBytes = new ImmutablePayload(immutableOutcomeBytes.ToArray());
        }
    }

    public sealed class CanonicalTailRestoreState
    {
        private readonly ImmutablePayload[] _exactEnvelopeBytes;

        public CommandPrefixAnchor Anchor { get; }
        public IReadOnlyList<ImmutablePayload> ExactEnvelopeBytes
            => Array.AsReadOnly(_exactEnvelopeBytes);

        public CanonicalTailRestoreState(
            CommandPrefixAnchor anchor,
            IReadOnlyList<ImmutablePayload> exactEnvelopeBytes)
        {
            Anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
            if (exactEnvelopeBytes == null)
                throw new ArgumentNullException(nameof(exactEnvelopeBytes));
            _exactEnvelopeBytes = exactEnvelopeBytes
                .Select(CopyExactEnvelope)
                .ToArray();
        }

        private static ImmutablePayload CopyExactEnvelope(ImmutablePayload envelope)
        {
            if (envelope == null || envelope.Length == 0)
                throw new ArgumentException("Each retained canonical envelope is required.");
            return new ImmutablePayload(envelope.ToArray());
        }
    }
}
