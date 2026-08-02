using System;
using ONI_Together.Multiplayer.Client.Joining;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Client.Session
{
    public interface IAuthenticatedClientSessionProjectionSource
    {
        AuthenticatedClientSessionProjection Capture();
    }

    public sealed class ImmutableAuthenticatedClientSessionProjectionSource
        : IAuthenticatedClientSessionProjectionSource
    {
        private readonly AuthenticatedClientSessionProjection _projection;

        public ImmutableAuthenticatedClientSessionProjectionSource(
            AuthenticatedClientSessionProjection projection)
        {
            _projection = projection
                ?? throw new ArgumentNullException(nameof(projection));
        }

        public AuthenticatedClientSessionProjection Capture()
            => _projection;
    }

    public sealed class AuthenticatedClientSessionProjection
    {
        public P13ClientAdmission Admission { get; }
        public ClientEpochLease Lease { get; }
        public ClientAppliedCheckpoint InitialCheckpoint { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public ClientSessionCapacities Capacities { get; }
        public ReadyCommitToken ExpectedReadyToken { get; }

        public AuthenticatedClientSessionProjection(
            P13ClientAdmission admission,
            ClientEpochLease lease,
            ClientAppliedCheckpoint initialCheckpoint,
            JournalPrefixCommitment tailReplayTarget,
            ClientSessionCapacities capacities,
            ReadyCommitToken expectedReadyToken)
        {
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            Lease = lease ?? throw new ArgumentNullException(nameof(lease));
            if (initialCheckpoint == null && admission?.Mode != P13AdmissionMode.Reconnect)
                throw new ArgumentNullException(nameof(initialCheckpoint));
            InitialCheckpoint = initialCheckpoint;
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            Capacities = capacities
                ?? throw new ArgumentNullException(nameof(capacities));
            ExpectedReadyToken = expectedReadyToken
                ?? throw new ArgumentNullException(nameof(expectedReadyToken));
            ValidateAdmission();
        }

        public AuthenticatedClientSessionProjection(
            P13ClientAdmission admission,
            ClientEpochLease lease,
            ClientSessionCapacities capacities,
            ReadyCommitToken expectedReadyToken)
            : this(
                admission,
                lease,
                null,
                admission?.TailReplayTarget,
                capacities,
                expectedReadyToken)
        {
            if (admission == null)
                throw new ArgumentNullException(nameof(admission));
            if (admission.Mode != P13AdmissionMode.Reconnect)
                throw new ArgumentException(
                    "Checkpoint-free projection construction is only valid for reconnect.",
                    nameof(admission));
        }

        public AuthenticatedClientSessionPreload CreatePreload(
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            if (Admission.Mode != P13AdmissionMode.Fresh)
                throw new InvalidOperationException(
                    "Reconnect admission cannot create a cold snapshot preload.");
            ValidateSnapshot(snapshot);
            P13SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;
            if (snapshotGeneration.Value != transfer.SnapshotGeneration.Value)
                throw new InvalidOperationException(
                    "Authenticated snapshot generation does not match admission.");
            return new AuthenticatedClientSessionPreload(
                this, snapshot, snapshotGeneration);
        }

        public ClientSessionStart CreateStart(
            CanonicalSnapshot snapshot,
            SnapshotLoadCoordinator loader,
            ClientWorldLoadFence worldLoadFence)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (worldLoadFence == null)
                throw new ArgumentNullException(nameof(worldLoadFence));
            if (Admission.Mode != P13AdmissionMode.Fresh)
                throw new InvalidOperationException(
                    "Reconnect admission requires an explicit restore plan.");
            ValidateSnapshot(snapshot);
            ClientRestorePlan plan = new ClientRestorePlanFactory()
                .CreateFresh(Admission, snapshot);
            P13SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;
            return new ClientSessionStart(
                new ClientEpochStart(
                    Lease,
                    snapshot,
                    transfer.SnapshotGeneration,
                    loader,
                    worldLoadFence),
                new ClientSimulationStart(
                    InitialCheckpoint,
                    TailReplayTarget,
                    Capacities),
                ExpectedReadyToken,
                plan);
        }

        public ClientSessionStart CreateReconnectRebindStart(
            CanonicalSnapshot snapshot,
            SnapshotLoadCoordinator loader,
            ClientWorldLoadFence worldLoadFence,
            IClientNativeWorldRebindProof nativeWorldProof,
            IClientAppliedCheckpointStore checkpointStore)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            if (worldLoadFence == null)
                throw new ArgumentNullException(nameof(worldLoadFence));
            if (checkpointStore == null)
                throw new ArgumentNullException(nameof(checkpointStore));
            if (Admission.Mode != P13AdmissionMode.Reconnect)
                throw new InvalidOperationException(
                    "Fresh admission cannot use a reconnect restore plan.");
            ValidateSnapshotIdentity(snapshot);
            ClientRestorePlan plan = new ClientRestorePlanFactory()
                .CreateReconnect(Admission, snapshot, nativeWorldProof);
            ClientCheckpointReadResult read = checkpointStore.Read(
                plan.ExpectedCheckpointIdentity);
            if (read == null || !read.Found || read.Checkpoint == null)
                throw new InvalidOperationException(
                    "The admitted client checkpoint is not available.");
            plan = plan.WithCheckpoint(read.Checkpoint);
            ClientEpochTransaction epoch = new ClientEpochTransaction();
            ClientStepResult prepared = epoch.Prepare(Lease, snapshot);
            if (prepared.Status != ClientStepStatus.Accepted)
                throw new InvalidOperationException(
                    "Client reconnect epoch could not be prepared.");
            ClientCheckpointRestoreValidator.ValidateForPlan(
                read.Checkpoint,
                epoch.Binding,
                plan.TailReplayTarget,
                plan.SourceKind,
                plan.ExecutionKind);
            return new ClientSessionStart(
                new ClientEpochStart(
                    Lease,
                    snapshot,
                    Admission.SnapshotTransfer.Manifest.SnapshotGeneration,
                    loader,
                    worldLoadFence),
                new ClientSimulationStart(
                    read.Checkpoint,
                    plan.TailReplayTarget,
                    Capacities),
                ExpectedReadyToken,
                plan);
        }

        private void ValidateSnapshotIdentity(CanonicalSnapshot snapshot)
        {
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            P13SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;
            if (manifest.SnapshotId != transfer.SnapshotId
                || manifest.GameBuildId != transfer.GameBuildId
                || manifest.PrefixAnchor.CanonicalGeneration
                    != transfer.CanonicalGeneration
                || !CommitmentsEqual(
                    manifest.PrefixAnchor.PrefixCommitment,
                    transfer.PrefixAnchor.PrefixCommitment)
                || !Lease.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                || !Lease.RegistryFingerprint.Equals(manifest.RegistryFingerprint)
                || !manifest.ProposalRegistryFingerprint.Equals(
                    transfer.ProposalRegistryFingerprint)
                || !manifest.RegistryFingerprint.Equals(
                    transfer.ExecutionRegistryFingerprint))
                throw new InvalidOperationException(
                    "Authenticated lease does not match the snapshot registries.");
        }

        private void ValidateSnapshot(CanonicalSnapshot snapshot)
        {
            CanonicalSnapshotManifest manifest = snapshot.Manifest;
            CommandPrefixAnchor anchor = manifest.PrefixAnchor;
            P13SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;
            if (manifest.SnapshotId != transfer.SnapshotId
                || anchor.CanonicalGeneration != transfer.CanonicalGeneration
                || !Lease.ProposalRegistryFingerprint.Equals(
                    manifest.ProposalRegistryFingerprint)
                || !Lease.RegistryFingerprint.Equals(manifest.RegistryFingerprint)
                || !manifest.ProposalRegistryFingerprint.Equals(
                    transfer.ProposalRegistryFingerprint)
                || !manifest.RegistryFingerprint.Equals(
                    transfer.ExecutionRegistryFingerprint)
                || !string.Equals(
                    manifest.GameBuildId,
                    transfer.GameBuildId,
                    StringComparison.Ordinal)
                || !CommitmentsEqual(
                    anchor.PrefixCommitment,
                    transfer.PrefixAnchor.PrefixCommitment))
                throw new InvalidOperationException(
                    "Authenticated lease does not match the snapshot identity.");
            AppliedSimulationReceipt appliedReceipt = InitialCheckpoint.AppliedReceipt;
            if (appliedReceipt.CanonicalGeneration != anchor.CanonicalGeneration
                || appliedReceipt.CompletedTick != anchor.CutTick
                || appliedReceipt.LastExecutedSequence != anchor.CutSequence
                || !CommitmentsEqual(
                    appliedReceipt.RequiredJournalCommitment,
                    anchor.PrefixCommitment)
                || !CommitmentsEqual(
                    InitialCheckpoint.ReceivedCommitment,
                    appliedReceipt.RequiredJournalCommitment)
                || InitialCheckpoint.PendingJournalTail.ExactEnvelopeBytes.Count != 0)
                throw new InvalidOperationException(
                    "Fresh client checkpoint does not identify the snapshot cut.");
        }

        private void ValidateAdmission()
        {
            P13SnapshotManifestIdentity transfer = Admission.SnapshotTransfer.Manifest;
            if (!Lease.LeaseBinding.Equals(Admission.LeaseBinding)
                || Lease.LeaseRevision != Admission.LeaseRevision
                || !string.Equals(
                    Lease.CapabilityId,
                    Admission.ReadyBinding.CapabilityId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    Lease.BarrierOwnerId,
                    Admission.ReadyBinding.BarrierOwnerId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    Lease.TailOwnerId,
                    Admission.ReadyBinding.TailOwnerId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    Lease.WorldFenceId,
                    Admission.WorldFenceId,
                    StringComparison.Ordinal)
                || !Lease.ProposalRegistryFingerprint.Equals(
                    transfer.ProposalRegistryFingerprint)
                || !Lease.RegistryFingerprint.Equals(
                    transfer.ExecutionRegistryFingerprint)
                || !ExpectedReadyToken.Equals(Admission.ReadyToken))
            {
                throw new ArgumentException(
                    "Authenticated client projection does not retain the exact P13 admission.",
                    nameof(Admission));
            }
            if (Admission.Mode == P13AdmissionMode.Fresh
                && (InitialCheckpoint == null
                    || !ReceiptsEqual(
                    InitialCheckpoint.AppliedReceipt,
                    Admission.InitialReceipt)
                    || !CommitmentsEqual(
                    InitialCheckpoint.ReceivedCommitment,
                    Admission.InitialPrefix)))
            {
                throw new ArgumentException(
                    "Authenticated fresh checkpoint does not match the initial prefix.",
                    nameof(TailReplayTarget));
            }
            if (!CommitmentsEqual(
                    TailReplayTarget,
                    Admission.TailReplayTarget))
                throw new ArgumentException(
                    "Authenticated tail replay target does not match admission.",
                    nameof(TailReplayTarget));
            JournalPrefixCommitment initial = InitialCheckpoint == null
                ? Admission.InitialPrefix
                : InitialCheckpoint.ReceivedCommitment;
            if (TailReplayTarget.CanonicalGeneration != initial.CanonicalGeneration
                || TailReplayTarget.FrameOrdinal < initial.FrameOrdinal
                || TailReplayTarget.LastPublishedCommandSequence
                    < initial.LastPublishedCommandSequence
                || (TailReplayTarget.FrameOrdinal == initial.FrameOrdinal
                    && !CommitmentsEqual(TailReplayTarget, initial)))
                throw new ArgumentException(
                    "Authenticated tail replay target does not extend the initial prefix.",
                    nameof(TailReplayTarget));
        }

        private static bool CommitmentsEqual(
            JournalPrefixCommitment left,
            JournalPrefixCommitment right)
        {
            return left != null
                && right != null
                && left.CanonicalGeneration == right.CanonicalGeneration
                && left.FrameOrdinal == right.FrameOrdinal
                && left.LastPublishedCommandSequence
                    == right.LastPublishedCommandSequence
                && left.PrefixDigest.Equals(right.PrefixDigest);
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
                && CommitmentsEqual(
                    left.RequiredJournalCommitment,
                    right.RequiredJournalCommitment);
        }
    }

    public sealed class AuthenticatedClientSessionPreload
    {
        public AuthenticatedClientSessionProjection Projection { get; }
        public CanonicalSnapshot Snapshot { get; }
        public SnapshotGeneration SnapshotGeneration { get; }
        public CanonicalEpochGeneration CanonicalGeneration
            => Snapshot.Manifest.PrefixAnchor.CanonicalGeneration;

        internal AuthenticatedClientSessionPreload(
            AuthenticatedClientSessionProjection projection,
            CanonicalSnapshot snapshot,
            SnapshotGeneration snapshotGeneration)
        {
            Projection = projection
                ?? throw new ArgumentNullException(nameof(projection));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            if (snapshotGeneration.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(snapshotGeneration));
            SnapshotGeneration = snapshotGeneration;
        }

        public ClientSessionStart CreateStart(
            SnapshotLoadCoordinator loader,
            ClientWorldLoadFence worldLoadFence)
            => Projection.CreateStart(
                Snapshot,
                loader ?? throw new ArgumentNullException(nameof(loader)),
                worldLoadFence
                    ?? throw new ArgumentNullException(nameof(worldLoadFence)));
    }
}
