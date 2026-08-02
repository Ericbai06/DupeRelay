using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.Dlc
{
    public sealed class BionicAssignmentProposal : ICommandProposal
    {
        public SyncTargetId UpgradeTarget { get; }
        public SyncTargetId DesiredAssigneeTarget { get; }
        public BionicAssignmentProposal(SyncTargetId upgradeTarget, SyncTargetId desiredAssigneeTarget)
        {
            UpgradeTarget = DlcTargetInvariant.RequireEntity(upgradeTarget, nameof(upgradeTarget));
            if (desiredAssigneeTarget != null)
                DlcTargetInvariant.RequireEntity(desiredAssigneeTarget, nameof(desiredAssigneeTarget));
            DesiredAssigneeTarget = desiredAssigneeTarget;
        }
    }

    public sealed class RemoteWorkerDockProposal : ICommandProposal
    {
        public SyncTargetId TerminalTarget { get; }
        public SyncTargetId DesiredDockTarget { get; }
        public RemoteWorkerDockProposal(SyncTargetId terminalTarget, SyncTargetId desiredDockTarget)
        {
            TerminalTarget = DlcTargetInvariant.RequireEntity(terminalTarget, nameof(terminalTarget));
            DesiredDockTarget = DlcTargetInvariant.RequireOptionalBuilding(desiredDockTarget, nameof(desiredDockTarget));
        }
    }

    public sealed class PoiTechProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public PoiTechMutationKind Kind { get; }
        public bool Desired { get; }
        public PoiTechProposal(SyncTargetId target, PoiTechMutationKind kind, bool desired)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(PoiTechMutationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Desired = desired;
        }
    }

    public sealed class GeothermalProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public float DesiredProgress { get; }
        public GeothermalProposal(SyncTargetId target, float desiredProgress)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (float.IsNaN(desiredProgress) || float.IsInfinity(desiredProgress))
                throw new ArgumentOutOfRangeException(nameof(desiredProgress));
            DesiredProgress = desiredProgress;
        }
    }

    public sealed class FossilMarkerProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public FossilMarkerKind Kind { get; }
        public bool DesiredMarked { get; }
        public FossilMarkerProposal(SyncTargetId target, FossilMarkerKind kind, bool desiredMarked)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(FossilMarkerKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            DesiredMarked = desiredMarked;
        }
    }

    public sealed class CryoTankActivationProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public CryoTankActivationProposal(SyncTargetId target)
            => Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
    }

    public sealed class ParticleDirectionProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public int DesiredDirection { get; }
        public ParticleDirectionProposal(SyncTargetId target, int desiredDirection)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            DesiredDirection = desiredDirection;
        }
    }

    public sealed class RocketSettingsProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public RocketSettingsTargetKind Kind { get; }
        public RocketSettingsValue Settings { get; }
        public RocketSettingsProposal(
            SyncTargetId target,
            RocketSettingsTargetKind kind,
            RocketSettingsValue settings)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            if (!Enum.IsDefined(typeof(RocketSettingsTargetKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }
    }

    public sealed class ClusterLocationFilterProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public ClusterLocationFilterValue Filter { get; }
        public ClusterLocationFilterProposal(SyncTargetId target, ClusterLocationFilterValue filter)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            Filter = filter ?? throw new ArgumentNullException(nameof(filter));
        }
    }

    public sealed class SetLockerProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public bool DesiredPending { get; }
        public SetLockerProposal(SyncTargetId target, bool desiredPending)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            DesiredPending = desiredPending;
        }
    }

    public sealed class StudyableProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public bool DesiredMarked { get; }
        public StudyableProposal(SyncTargetId target, bool desiredMarked)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            DesiredMarked = desiredMarked;
        }
    }

    public sealed class TemporalTearProposal : ICommandProposal
    {
        public SyncTargetId OpenerTarget { get; }
        public TemporalTearProposal(SyncTargetId openerTarget)
            => OpenerTarget = DlcTargetInvariant.RequireEntity(openerTarget, nameof(openerTarget));
    }

    public sealed class MinnowDeliveryProposal : ICommandProposal
    {
        public SyncTargetId Target { get; }
        public bool DesiredEnabled { get; }
        public MinnowDeliveryProposal(SyncTargetId target, bool desiredEnabled)
        {
            Target = DlcTargetInvariant.RequireEntity(target, nameof(target));
            DesiredEnabled = desiredEnabled;
        }
    }
}
