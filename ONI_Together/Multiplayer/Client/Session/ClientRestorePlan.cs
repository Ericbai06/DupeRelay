using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;

namespace ONI_Together.Multiplayer.Client.Session
{
    public interface IClientNativeWorldRebindProof
    {
        bool Matches(ClientEpochLease lease, CanonicalSnapshot snapshot);
    }

    public sealed class ClientRestorePlan
    {
        public P13ClientAdmission Admission { get; }
        public P13AdmissionMode AdmissionMode { get; }
        public ClientRestoreSourceKind SourceKind { get; }
        public ClientRestoreExecutionKind ExecutionKind { get; }
        public ClientAppliedCheckpointIdentity ExpectedCheckpointIdentity { get; }
        public ClientAppliedCheckpoint InitialCheckpoint { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public ReconnectCredentialLineage ReconnectCredentialLineage { get; }
        public CanonicalSnapshot Snapshot { get; }
        public IClientNativeWorldRebindProof NativeWorldProof { get; }

        internal ClientRestorePlan(
            P13ClientAdmission admission,
            P13AdmissionMode admissionMode,
            ClientRestoreSourceKind sourceKind,
            ClientRestoreExecutionKind executionKind,
            ClientAppliedCheckpointIdentity expectedCheckpointIdentity,
            ClientAppliedCheckpoint initialCheckpoint,
            JournalPrefixCommitment tailReplayTarget,
            ReconnectCredentialLineage reconnectCredentialLineage,
            CanonicalSnapshot snapshot,
            IClientNativeWorldRebindProof nativeWorldProof)
        {
            Admission = admission ?? throw new ArgumentNullException(nameof(admission));
            AdmissionMode = admissionMode;
            SourceKind = sourceKind;
            ExecutionKind = executionKind;
            ExpectedCheckpointIdentity = expectedCheckpointIdentity
                ?? throw new ArgumentNullException(nameof(expectedCheckpointIdentity));
            InitialCheckpoint = initialCheckpoint;
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            ReconnectCredentialLineage = reconnectCredentialLineage;
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            NativeWorldProof = nativeWorldProof;
            if (!Enum.IsDefined(typeof(P13AdmissionMode), admissionMode)
                || !Enum.IsDefined(typeof(ClientRestoreSourceKind), sourceKind)
                || !Enum.IsDefined(typeof(ClientRestoreExecutionKind), executionKind))
                throw new ArgumentOutOfRangeException(nameof(admissionMode));
            if (Admission.Mode != admissionMode
                || Admission.RestoreDescriptor.Mode != admissionMode)
                throw new ArgumentException(
                    "Restore plan admission mode does not match its admission.",
                    nameof(admission));
            if (ExpectedCheckpointIdentity.CanonicalGeneration
                != TailReplayTarget.CanonicalGeneration)
                throw new ArgumentException(
                    "Restore plan must retain one canonical generation.",
                    nameof(tailReplayTarget));
            if (admissionMode == P13AdmissionMode.Fresh
                && (sourceKind != ClientRestoreSourceKind.AdmissionSnapshot
                    || executionKind != ClientRestoreExecutionKind.ColdNativeSnapshot
                    || initialCheckpoint == null
                    || reconnectCredentialLineage != null))
                throw new ArgumentException(
                    "Fresh restore requires an admission snapshot and a revision-zero checkpoint.",
                    nameof(sourceKind));
            if (admissionMode == P13AdmissionMode.Reconnect
                && reconnectCredentialLineage == null)
                throw new ArgumentNullException(nameof(reconnectCredentialLineage));
            if (executionKind == ClientRestoreExecutionKind.LiveNativeRebind
                && nativeWorldProof == null)
                throw new ArgumentNullException(nameof(nativeWorldProof));
            if (initialCheckpoint != null
                && !initialCheckpoint.Identity.ExactlyEquals(ExpectedCheckpointIdentity))
                throw new ArgumentException(
                    "Restore plan checkpoint identity does not match its descriptor.",
                    nameof(initialCheckpoint));
        }

        internal ClientRestorePlan WithCheckpoint(ClientAppliedCheckpoint checkpoint)
        {
            return new ClientRestorePlan(
                Admission,
                AdmissionMode,
                SourceKind,
                ExecutionKind,
                ExpectedCheckpointIdentity,
                checkpoint ?? throw new ArgumentNullException(nameof(checkpoint)),
                TailReplayTarget,
                ReconnectCredentialLineage,
                Snapshot,
                NativeWorldProof);
        }
    }

    public interface IClientRestorePlanFactory
    {
        ClientRestorePlan CreateFresh(
            P13ClientAdmission admission,
            CanonicalSnapshot snapshot);

        ClientRestorePlan CreateReconnect(
            P13ClientAdmission admission,
            CanonicalSnapshot snapshot,
            IClientNativeWorldRebindProof nativeWorldProof);
    }

    public sealed class ClientRestorePlanFactory : IClientRestorePlanFactory
    {
        public ClientRestorePlan CreateFresh(
            P13ClientAdmission admission,
            CanonicalSnapshot snapshot)
        {
            RequireAdmission(admission, P13AdmissionMode.Fresh);
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            P13ClientRestoreDescriptor descriptor = admission.RestoreDescriptor;
            ClientAppliedCheckpoint checkpoint = CreateAdmissionCheckpoint(admission);
            if (checkpoint.Revision != 0)
                throw new InvalidOperationException(
                    "Fresh restore checkpoint must have revision zero.");
            return new ClientRestorePlan(
                admission,
                admission.Mode,
                descriptor.SourceKind,
                descriptor.ExecutionKind,
                descriptor.ExpectedCheckpointIdentity,
                checkpoint,
                descriptor.TailReplayTarget,
                descriptor.ReconnectCredentialLineage,
                snapshot,
                null);
        }

        public ClientRestorePlan CreateReconnect(
            P13ClientAdmission admission,
            CanonicalSnapshot snapshot,
            IClientNativeWorldRebindProof nativeWorldProof)
        {
            RequireAdmission(admission, P13AdmissionMode.Reconnect);
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (nativeWorldProof == null)
                throw new ArgumentNullException(nameof(nativeWorldProof));
            P13ClientRestoreDescriptor descriptor = admission.RestoreDescriptor;
            return new ClientRestorePlan(
                admission,
                admission.Mode,
                descriptor.SourceKind,
                descriptor.ExecutionKind,
                descriptor.ExpectedCheckpointIdentity,
                null,
                descriptor.TailReplayTarget,
                descriptor.ReconnectCredentialLineage,
                snapshot,
                nativeWorldProof);
        }

        private static void RequireAdmission(
            P13ClientAdmission admission,
            P13AdmissionMode expectedMode)
        {
            if (admission == null) throw new ArgumentNullException(nameof(admission));
            if (admission.Mode != expectedMode
                || admission.RestoreDescriptor.Mode != expectedMode)
                throw new InvalidOperationException(
                    "Admission mode does not match the requested restore plan.");
        }

        private static ClientAppliedCheckpoint CreateAdmissionCheckpoint(
            P13ClientAdmission admission)
        {
            P13SnapshotManifestIdentity manifest = admission.SnapshotTransfer.Manifest;
            var identity = new ClientAppliedCheckpointIdentity(
                admission.Peer,
                manifest.CanonicalGeneration,
                manifest.SnapshotId,
                manifest.ProposalRegistryFingerprint,
                manifest.ExecutionRegistryFingerprint,
                manifest.PrefixAnchor.PrefixCommitment);
            var emptyTail = new ClientPendingJournalTail(
                admission.InitialPrefix,
                admission.InitialPrefix,
                Array.Empty<ImmutablePayload>());
            return new ClientAppliedCheckpoint(
                identity,
                admission.InitialReceipt,
                admission.InitialPrefix,
                emptyTail,
                0);
        }
    }
}
