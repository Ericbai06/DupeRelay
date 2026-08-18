using System;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Multiplayer.Common.Session
{
    public sealed class ClientRestoreDescriptor
    {
        public AdmissionMode Mode { get; }
        public ClientRestoreSourceKind SourceKind { get; }
        public ClientRestoreExecutionKind ExecutionKind { get; }
        public ClientAppliedCheckpointIdentity ExpectedCheckpointIdentity { get; }
        public JournalPrefixCommitment TailReplayTarget { get; }

        public ClientRestoreDescriptor(
            AdmissionMode mode,
            ClientRestoreSourceKind sourceKind,
            ClientRestoreExecutionKind executionKind,
            ClientAppliedCheckpointIdentity expectedCheckpointIdentity,
            JournalPrefixCommitment tailReplayTarget)
        {
            if (!Enum.IsDefined(typeof(AdmissionMode), mode))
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
            Validate();
        }

        public void Validate()
        {
            if (ExpectedCheckpointIdentity.CanonicalGeneration
                != TailReplayTarget.CanonicalGeneration)
                throw new ArgumentException(
                    "Restore descriptor must retain one canonical generation.",
                    nameof(TailReplayTarget));
            if (SourceKind != ClientRestoreSourceKind.AdmissionSnapshot
                || ExecutionKind != ClientRestoreExecutionKind.ColdNativeSnapshot)
                throw new ArgumentException(
                    "A restore is a cold load of the admission snapshot.",
                    nameof(SourceKind));
        }
    }
}
