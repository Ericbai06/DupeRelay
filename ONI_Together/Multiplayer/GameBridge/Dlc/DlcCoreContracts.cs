using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class BionicAssignmentCommit : ICommandPayload
    {
        public SyncTargetId UpgradeTarget { get; }
        public SyncTargetId ExpectedAssigneeTarget { get; }
        public SyncTargetId DesiredAssigneeTarget { get; }

        public BionicAssignmentCommit(
            SyncTargetId upgradeTarget,
            SyncTargetId expectedAssigneeTarget,
            SyncTargetId desiredAssigneeTarget)
        {
            UpgradeTarget = DlcTargetInvariant.RequireEntity(upgradeTarget, nameof(upgradeTarget));
            if (expectedAssigneeTarget != null)
                DlcTargetInvariant.RequireEntity(expectedAssigneeTarget, nameof(expectedAssigneeTarget));
            if (desiredAssigneeTarget != null)
                DlcTargetInvariant.RequireEntity(desiredAssigneeTarget, nameof(desiredAssigneeTarget));
            if (Equals(expectedAssigneeTarget, desiredAssigneeTarget))
                throw new ArgumentException("Bionic assignment must change the assignee.");
            ExpectedAssigneeTarget = expectedAssigneeTarget;
            DesiredAssigneeTarget = desiredAssigneeTarget;
        }
    }

    public sealed class RemoteWorkerDockCommit : ICommandPayload
    {
        public SyncTargetId TerminalTarget { get; }
        public SyncTargetId ExpectedDockTarget { get; }
        public SyncTargetId DesiredDockTarget { get; }

        public RemoteWorkerDockCommit(
            SyncTargetId terminalTarget,
            SyncTargetId expectedDockTarget,
            SyncTargetId desiredDockTarget)
        {
            TerminalTarget = DlcTargetInvariant.RequireEntity(terminalTarget, nameof(terminalTarget));
            ExpectedDockTarget = DlcTargetInvariant.RequireOptionalBuilding(
                expectedDockTarget, nameof(expectedDockTarget));
            DesiredDockTarget = DlcTargetInvariant.RequireOptionalBuilding(
                desiredDockTarget, nameof(desiredDockTarget));
            if (Equals(expectedDockTarget, desiredDockTarget))
                throw new ArgumentException("Remote worker dock selection must change.");
        }
    }

    public enum PoiTechMutationKind
    {
        SetPendingChore = 1,
        AcknowledgeNotification = 2
    }

    public sealed class PoiTechCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public PoiTechMutationKind Kind { get; }
        public ExpectedBooleanTransition State { get; }

        public PoiTechCommit(
            SyncTargetId target,
            PoiTechMutationKind kind,
            ExpectedBooleanTransition state)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(PoiTechMutationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            State = state ?? throw new ArgumentNullException(nameof(state));
            if (kind == PoiTechMutationKind.AcknowledgeNotification
                && (state.Expected || !state.Desired))
                throw new ArgumentException("Notification acknowledgement is a false-to-true transition.");
        }
    }

    public sealed class GeothermalControllerCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public float ExpectedProgress { get; }
        public float DesiredProgress { get; }

        public GeothermalControllerCommit(
            SyncTargetId target,
            float expectedProgress,
            float desiredProgress)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (float.IsNaN(expectedProgress) || float.IsInfinity(expectedProgress)
                || float.IsNaN(desiredProgress) || float.IsInfinity(desiredProgress)
                || expectedProgress.Equals(desiredProgress))
                throw new ArgumentException("Geothermal progress transition is invalid.");
            ExpectedProgress = expectedProgress;
            DesiredProgress = desiredProgress;
        }
    }

    public enum FossilMarkerKind
    {
        FossilBits = 1,
        MinorFossilDigSite = 2,
        MajorFossilDigSite = 3
    }

    public sealed class FossilMarkerCommit : ICommandPayload
    {
        public SyncTargetId Target { get; }
        public FossilMarkerKind Kind { get; }
        public ExpectedBooleanTransition Marked { get; }
        public DlcRevisionTransition Revision { get; }

        public FossilMarkerCommit(
            SyncTargetId target,
            FossilMarkerKind kind,
            ExpectedBooleanTransition marked,
            DlcRevisionTransition revision)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(FossilMarkerKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Marked = marked ?? throw new ArgumentNullException(nameof(marked));
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }
}
