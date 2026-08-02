using System;
using ONI_Together.Multiplayer.Client.Session;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Joining
{
    public static class ClientCheckpointRestoreValidator
    {
        public static void ValidateForAdmission(
            ClientAppliedCheckpoint checkpoint,
            ClientEpochBinding epoch,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (checkpoint == null)
                throw new ArgumentNullException(nameof(checkpoint));
            if (epoch == null)
                throw new ArgumentNullException(nameof(epoch));
            if (tailReplayTarget == null)
                throw new ArgumentNullException(nameof(tailReplayTarget));

            ClientAppliedCheckpointIdentity identity = checkpoint.Identity;
            if (identity.CanonicalGeneration != epoch.CanonicalGeneration
                || !string.Equals(
                    identity.SnapshotId,
                    epoch.SnapshotId,
                    StringComparison.Ordinal)
                || !identity.ProposalRegistryFingerprint.Equals(
                    epoch.Lease.ProposalRegistryFingerprint)
                || !identity.RegistryFingerprint.Equals(
                    epoch.Lease.RegistryFingerprint)
                || !identity.SnapshotCommitment.Equals(epoch.SnapshotCommitment))
            {
                throw new InvalidOperationException(
                    "Client checkpoint identity does not match the authenticated epoch.");
            }

            if (checkpoint.AppliedReceipt.CanonicalGeneration
                    != epoch.CanonicalGeneration
                || checkpoint.ReceivedCommitment.CanonicalGeneration
                    != epoch.CanonicalGeneration
                || checkpoint.AppliedReceipt.RequiredJournalCommitment
                    .CanonicalGeneration != epoch.CanonicalGeneration
                || tailReplayTarget.CanonicalGeneration
                    != epoch.CanonicalGeneration)
            {
                throw new InvalidOperationException(
                    "Client checkpoint and tail target use different generations.");
            }

            if (!checkpoint.Identity.Peer.Equals(checkpoint.AppliedReceipt.Peer)
                || !checkpoint.AppliedReceipt.RequiredJournalCommitment.Equals(
                    checkpoint.PendingJournalTail.BaseCommitment)
                || !checkpoint.ReceivedCommitment.Equals(
                    checkpoint.PendingJournalTail.EndCommitment))
            {
                throw new InvalidOperationException(
                    "Client checkpoint frontiers are not internally exact.");
            }

            if (tailReplayTarget.FrameOrdinal < checkpoint.ReceivedCommitment.FrameOrdinal
                || tailReplayTarget.LastPublishedCommandSequence
                    < checkpoint.ReceivedCommitment.LastPublishedCommandSequence
                || (tailReplayTarget.FrameOrdinal
                        == checkpoint.ReceivedCommitment.FrameOrdinal
                    && !tailReplayTarget.Equals(checkpoint.ReceivedCommitment)))
            {
                throw new InvalidOperationException(
                    "Client tail replay target does not extend the checkpoint frontier.");
            }
        }

        public static void ValidateForPlan(
            ClientAppliedCheckpoint checkpoint,
            ClientEpochBinding epoch,
            JournalPrefixCommitment tailReplayTarget,
            ClientRestoreSourceKind sourceKind,
            ClientRestoreExecutionKind executionKind)
        {
            if (sourceKind == ClientRestoreSourceKind.AdmissionSnapshot
                && executionKind == ClientRestoreExecutionKind.ColdNativeSnapshot)
            {
                ValidateForAdmission(checkpoint, epoch, tailReplayTarget);
                return;
            }
            ValidateCommon(checkpoint, epoch, tailReplayTarget);
            if (sourceKind != ClientRestoreSourceKind.AppliedCheckpointStore
                || executionKind != ClientRestoreExecutionKind.LiveNativeRebind)
                throw new InvalidOperationException(
                    "Client checkpoint restore source and execution path are not an admitted pair.");
        }

        private static void ValidateCommon(
            ClientAppliedCheckpoint checkpoint,
            ClientEpochBinding epoch,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (checkpoint == null)
                throw new ArgumentNullException(nameof(checkpoint));
            if (epoch == null)
                throw new ArgumentNullException(nameof(epoch));
            if (tailReplayTarget == null)
                throw new ArgumentNullException(nameof(tailReplayTarget));
            ClientAppliedCheckpointIdentity identity = checkpoint.Identity;
            if (identity.CanonicalGeneration != epoch.CanonicalGeneration
                || !string.Equals(identity.SnapshotId, epoch.SnapshotId,
                    StringComparison.Ordinal)
                || !identity.ProposalRegistryFingerprint.Equals(
                    epoch.Lease.ProposalRegistryFingerprint)
                || !identity.RegistryFingerprint.Equals(epoch.Lease.RegistryFingerprint)
                || !identity.SnapshotCommitment.Equals(epoch.SnapshotCommitment))
                throw new InvalidOperationException(
                    "Client checkpoint identity does not match the authenticated epoch.");
            if (checkpoint.AppliedReceipt.CanonicalGeneration
                    != epoch.CanonicalGeneration
                || checkpoint.ReceivedCommitment.CanonicalGeneration
                    != epoch.CanonicalGeneration
                || checkpoint.AppliedReceipt.RequiredJournalCommitment
                    .CanonicalGeneration != epoch.CanonicalGeneration
                || tailReplayTarget.CanonicalGeneration
                    != epoch.CanonicalGeneration)
                throw new InvalidOperationException(
                    "Client checkpoint and tail target use different generations.");
            if (!checkpoint.Identity.Peer.Equals(checkpoint.AppliedReceipt.Peer)
                || !checkpoint.AppliedReceipt.RequiredJournalCommitment.Equals(
                    checkpoint.PendingJournalTail.BaseCommitment)
                || !checkpoint.ReceivedCommitment.Equals(
                    checkpoint.PendingJournalTail.EndCommitment))
                throw new InvalidOperationException(
                    "Client checkpoint frontiers are not internally exact.");
            if (tailReplayTarget.FrameOrdinal < checkpoint.ReceivedCommitment.FrameOrdinal
                || tailReplayTarget.LastPublishedCommandSequence
                    < checkpoint.ReceivedCommitment.LastPublishedCommandSequence
                || (tailReplayTarget.FrameOrdinal
                        == checkpoint.ReceivedCommitment.FrameOrdinal
                    && !tailReplayTarget.Equals(checkpoint.ReceivedCommitment)))
                throw new InvalidOperationException(
                    "Client tail replay target does not extend the checkpoint frontier.");
        }
    }
}
