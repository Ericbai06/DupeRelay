using System;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class P13ClientRestoreDescriptor
    {
        public P13AdmissionMode Mode { get; }
        public ClientRestoreSourceKind SourceKind { get; }
        public ClientRestoreExecutionKind ExecutionKind { get; }
        public ClientAppliedCheckpointIdentity ExpectedCheckpointIdentity { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }
        public ReconnectCredentialLineage ReconnectCredentialLineage { get; }

        public P13ClientRestoreDescriptor(
            P13AdmissionMode mode,
            ClientRestoreSourceKind sourceKind,
            ClientRestoreExecutionKind executionKind,
            ClientAppliedCheckpointIdentity expectedCheckpointIdentity,
            JournalPrefixCommitment tailReplayTarget,
            ReconnectCredentialLineage reconnectCredentialLineage)
        {
            if (!Enum.IsDefined(typeof(P13AdmissionMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (!Enum.IsDefined(typeof(ClientRestoreSourceKind), sourceKind))
                throw new ArgumentOutOfRangeException(nameof(sourceKind));
            if (!Enum.IsDefined(typeof(ClientRestoreExecutionKind), executionKind))
                throw new ArgumentOutOfRangeException(nameof(executionKind));
            Mode = mode;
            SourceKind = sourceKind;
            ExecutionKind = executionKind;
            ExpectedCheckpointIdentity = expectedCheckpointIdentity
                ?? throw new ArgumentNullException(nameof(expectedCheckpointIdentity));
            TailReplayTarget = tailReplayTarget
                ?? throw new ArgumentNullException(nameof(tailReplayTarget));
            ReconnectCredentialLineage = reconnectCredentialLineage;
            Validate();
        }

        public void Validate()
        {
            if (ExpectedCheckpointIdentity.CanonicalGeneration
                != TailReplayTarget.CanonicalGeneration)
                throw new ArgumentException(
                    "Restore descriptor must retain one canonical generation.",
                    nameof(TailReplayTarget));
            bool admissionSnapshot = SourceKind == ClientRestoreSourceKind.AdmissionSnapshot;
            bool checkpointStore = SourceKind == ClientRestoreSourceKind.AppliedCheckpointStore;
            bool coldSnapshot = ExecutionKind == ClientRestoreExecutionKind.ColdNativeSnapshot;
            bool liveRebind = ExecutionKind == ClientRestoreExecutionKind.LiveNativeRebind;
            if (Mode == P13AdmissionMode.Fresh)
            {
                if (!admissionSnapshot || !coldSnapshot
                    || ReconnectCredentialLineage != null)
                    throw new ArgumentException(
                        "Fresh admission requires a cold admission-snapshot restore without reconnect lineage.",
                        nameof(SourceKind));
            }
            else if (Mode == P13AdmissionMode.Reconnect)
            {
                if ((!checkpointStore || !liveRebind)
                    && (!admissionSnapshot || !coldSnapshot))
                    throw new ArgumentException(
                        "Reconnect admission requires applied-checkpoint/live-rebind or cold admission-snapshot restore.",
                        nameof(SourceKind));
                if (ReconnectCredentialLineage == null)
                    throw new ArgumentNullException(nameof(ReconnectCredentialLineage));
                if (ReconnectCredentialLineage.CanonicalGeneration
                        != ExpectedCheckpointIdentity.CanonicalGeneration
                    || ReconnectCredentialLineage.LeaseRevision.Value <= 0)
                    throw new ArgumentException(
                        "Reconnect lineage must retain the descriptor generation and a positive lease revision.",
                        nameof(ReconnectCredentialLineage));
            }
        }
    }
}
