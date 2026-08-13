using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Common.Persistence
{
    public sealed class ClientAppliedCheckpointIdentity
    {
        public LogicalPeerId Peer { get; }
        public CanonicalEpochGeneration CanonicalGeneration { get; }
        public string SnapshotId { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint RegistryFingerprint { get; }
        public JournalPrefixCommitment SnapshotCommitment { get; }

        public ClientAppliedCheckpointIdentity(
            LogicalPeerId peer,
            CanonicalEpochGeneration canonicalGeneration,
            string snapshotId,
            ProposalRegistryFingerprint proposalRegistryFingerprint,
            SyncRegistryFingerprint registryFingerprint,
            JournalPrefixCommitment snapshotCommitment)
        {
            Peer = peer ?? throw new ArgumentNullException(nameof(peer));
            if (canonicalGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(canonicalGeneration));
            CanonicalGeneration = canonicalGeneration;
            if (string.IsNullOrWhiteSpace(snapshotId))
                throw new ArgumentException("Snapshot identity is required.", nameof(snapshotId));
            SnapshotId = snapshotId;
            ProposalRegistryFingerprint = proposalRegistryFingerprint
                ?? throw new ArgumentNullException(nameof(proposalRegistryFingerprint));
            RegistryFingerprint = registryFingerprint
                ?? throw new ArgumentNullException(nameof(registryFingerprint));
            SnapshotCommitment = snapshotCommitment
                ?? throw new ArgumentNullException(nameof(snapshotCommitment));
            if (SnapshotCommitment.CanonicalGeneration != CanonicalGeneration)
                throw new ArgumentException(
                    "Snapshot commitment must use the checkpoint generation.",
                    nameof(snapshotCommitment));
        }

        public bool ExactlyEquals(ClientAppliedCheckpointIdentity other)
        {
            return other != null
                && Peer.Equals(other.Peer)
                && CanonicalGeneration == other.CanonicalGeneration
                && string.Equals(SnapshotId, other.SnapshotId, StringComparison.Ordinal)
                && ProposalRegistryFingerprint.Equals(other.ProposalRegistryFingerprint)
                && RegistryFingerprint.Equals(other.RegistryFingerprint)
                && CommitmentsEqual(SnapshotCommitment, other.SnapshotCommitment);
        }

        internal static bool CommitmentsEqual(
            JournalPrefixCommitment left,
            JournalPrefixCommitment right)
        {
            return left != null && right != null
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.LastPublishedCommandSequence == right.LastPublishedCommandSequence
                && left.PrefixDigest.Equals(right.PrefixDigest);
        }
    }

    public sealed class ClientPendingJournalTail
    {
        private readonly ImmutablePayload[] _exactEnvelopeBytes;

        public JournalPrefixCommitment BaseCommitment { get; }
        public JournalPrefixCommitment EndCommitment { get; }
        public IReadOnlyList<ImmutablePayload> ExactEnvelopeBytes => _exactEnvelopeBytes;

        public ClientPendingJournalTail(
            JournalPrefixCommitment baseCommitment,
            JournalPrefixCommitment endCommitment,
            IReadOnlyList<ImmutablePayload> exactEnvelopeBytes)
        {
            BaseCommitment = baseCommitment
                ?? throw new ArgumentNullException(nameof(baseCommitment));
            EndCommitment = endCommitment
                ?? throw new ArgumentNullException(nameof(endCommitment));
            if (BaseCommitment.CanonicalGeneration != EndCommitment.CanonicalGeneration)
                throw new ArgumentException(
                    "Journal tail commitments must use one generation.",
                    nameof(endCommitment));
            if (exactEnvelopeBytes == null)
                throw new ArgumentNullException(nameof(exactEnvelopeBytes));
            _exactEnvelopeBytes = new ImmutablePayload[exactEnvelopeBytes.Count];
            for (int index = 0; index < exactEnvelopeBytes.Count; index++)
            {
                ImmutablePayload item = exactEnvelopeBytes[index]
                    ?? throw new ArgumentException(
                        "Journal tail contains no exact envelope bytes.",
                        nameof(exactEnvelopeBytes));
                _exactEnvelopeBytes[index] = new ImmutablePayload(item.ToArray());
            }
            bool empty = _exactEnvelopeBytes.Length == 0;
            if (empty != ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    BaseCommitment, EndCommitment))
            {
                throw new ArgumentException(
                    "An empty journal tail must have one exact commitment boundary.",
                    nameof(exactEnvelopeBytes));
            }
        }

        public bool ExactlyEquals(ClientPendingJournalTail other)
        {
            if (other == null
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    BaseCommitment, other.BaseCommitment)
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    EndCommitment, other.EndCommitment)
                || _exactEnvelopeBytes.Length != other._exactEnvelopeBytes.Length)
            {
                return false;
            }
            for (int index = 0; index < _exactEnvelopeBytes.Length; index++)
            {
                if (!_exactEnvelopeBytes[index].Equals(other._exactEnvelopeBytes[index]))
                    return false;
            }
            return true;
        }
    }

    public sealed class ClientAppliedCheckpoint
    {
        public ClientAppliedCheckpointIdentity Identity { get; }
        public AppliedSimulationReceipt AppliedReceipt { get; }
        public JournalPrefixCommitment ReceivedCommitment { get; }
        public ClientPendingJournalTail PendingJournalTail { get; }
        public long Revision { get; }

        public ClientAppliedCheckpoint(
            ClientAppliedCheckpointIdentity identity,
            AppliedSimulationReceipt appliedReceipt,
            JournalPrefixCommitment receivedCommitment,
            ClientPendingJournalTail pendingJournalTail,
            long revision)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            AppliedReceipt = appliedReceipt
                ?? throw new ArgumentNullException(nameof(appliedReceipt));
            ReceivedCommitment = receivedCommitment
                ?? throw new ArgumentNullException(nameof(receivedCommitment));
            PendingJournalTail = pendingJournalTail
                ?? throw new ArgumentNullException(nameof(pendingJournalTail));
            if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
            Validate();
        }

        public bool ExactlyEquals(ClientAppliedCheckpoint other)
        {
            return other != null
                && Identity.ExactlyEquals(other.Identity)
                && ReceiptsEqual(AppliedReceipt, other.AppliedReceipt)
                && ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    ReceivedCommitment, other.ReceivedCommitment)
                && PendingJournalTail.ExactlyEquals(other.PendingJournalTail)
                && Revision == other.Revision;
        }

        private void Validate()
        {
            if (Identity.CanonicalGeneration != AppliedReceipt.CanonicalGeneration
                || Identity.CanonicalGeneration != ReceivedCommitment.CanonicalGeneration
                || Identity.CanonicalGeneration
                    != PendingJournalTail.BaseCommitment.CanonicalGeneration
                || Identity.CanonicalGeneration
                    != PendingJournalTail.EndCommitment.CanonicalGeneration
                || !Identity.Peer.Equals(AppliedReceipt.Peer)
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    AppliedReceipt.RequiredJournalCommitment,
                    PendingJournalTail.BaseCommitment)
                || !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    ReceivedCommitment, PendingJournalTail.EndCommitment)
                || ReceivedCommitment.FrameOrdinal
                    < AppliedReceipt.RequiredJournalCommitment.FrameOrdinal
                || (ReceivedCommitment.FrameOrdinal
                    == AppliedReceipt.RequiredJournalCommitment.FrameOrdinal
                    && !ClientAppliedCheckpointIdentity.CommitmentsEqual(
                        ReceivedCommitment,
                        AppliedReceipt.RequiredJournalCommitment)))
            {
                throw new ArgumentException(
                    "Client checkpoint frontiers do not form one exact session state.");
            }
        }

        private static bool ReceiptsEqual(
            AppliedSimulationReceipt left,
            AppliedSimulationReceipt right)
        {
            return left.Peer.Equals(right.Peer)
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.CompletedTick == right.CompletedTick
                && left.LastExecutedSequence == right.LastExecutedSequence
                && left.StateHash.Equals(right.StateHash)
                && ClientAppliedCheckpointIdentity.CommitmentsEqual(
                    left.RequiredJournalCommitment,
                    right.RequiredJournalCommitment);
        }
    }

    public enum ClientCheckpointCommitStatus
    {
        Committed = 1,
        AlreadyCommitted = 2,
        Rejected = 3
    }

    public sealed class ClientCheckpointReadResult
    {
        public ClientAppliedCheckpoint Checkpoint { get; }
        public bool Found => Checkpoint != null;

        private ClientCheckpointReadResult(ClientAppliedCheckpoint checkpoint)
        {
            Checkpoint = checkpoint;
        }

        public static ClientCheckpointReadResult Missing()
            => new ClientCheckpointReadResult(null);

        public static ClientCheckpointReadResult FoundCheckpoint(
            ClientAppliedCheckpoint checkpoint)
            => new ClientCheckpointReadResult(
                checkpoint ?? throw new ArgumentNullException(nameof(checkpoint)));
    }

    public sealed class ClientCheckpointCommitResult
    {
        public ClientCheckpointCommitStatus Status { get; }
        public ClientAppliedCheckpoint Checkpoint { get; }
        public string Detail { get; }

        private ClientCheckpointCommitResult(
            ClientCheckpointCommitStatus status,
            ClientAppliedCheckpoint checkpoint,
            string detail)
        {
            Status = status;
            Checkpoint = checkpoint;
            Detail = detail ?? string.Empty;
        }

        public static ClientCheckpointCommitResult Committed(
            ClientAppliedCheckpoint checkpoint)
            => new ClientCheckpointCommitResult(
                ClientCheckpointCommitStatus.Committed,
                checkpoint ?? throw new ArgumentNullException(nameof(checkpoint)),
                string.Empty);

        public static ClientCheckpointCommitResult AlreadyCommitted(
            ClientAppliedCheckpoint checkpoint)
            => new ClientCheckpointCommitResult(
                ClientCheckpointCommitStatus.AlreadyCommitted,
                checkpoint ?? throw new ArgumentNullException(nameof(checkpoint)),
                string.Empty);

        public static ClientCheckpointCommitResult Rejected(string detail)
            => new ClientCheckpointCommitResult(
                ClientCheckpointCommitStatus.Rejected,
                null,
                string.IsNullOrWhiteSpace(detail)
                    ? "Client checkpoint persistence was rejected."
                    : detail);
    }

    public interface IClientAppliedCheckpointStore
    {
        ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity);
        ClientCheckpointCommitResult Commit(
            long expectedRevision,
            ClientAppliedCheckpoint checkpoint);
        void Clear(ClientAppliedCheckpointIdentity identity);

        /// <summary>
        /// Deletes a stored checkpoint that belongs to a different session,
        /// keeping one that matches <paramref name="identity"/>.
        /// </summary>
        /// <remarks>
        /// A checkpoint exists to survive a reconnect *within* one session, and
        /// its identity carries SnapshotId and SnapshotCommitment -- both of
        /// which the host re-cuts on every join. So the stored file is
        /// guaranteed stale the moment a new session starts, and nothing else
        /// can remove it: Commit rejects a foreign identity as a CAS failure,
        /// and Clear refuses to act on one at all. That left every machine
        /// permanently unable to join after its first join, with the second
        /// attempt dying one tick in on "Client checkpoint identity CAS
        /// failed." Keeping a matching identity is what preserves reconnect.
        /// </remarks>
        void DiscardForeign(ClientAppliedCheckpointIdentity identity);
    }
}
