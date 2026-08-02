using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.Host.Admission;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class ScheduleAddProposal : ICommandProposal
    {
        public bool Duplicated { get; }
        public int SourceScheduleIndex { get; }
        public ScheduleAddProposal(bool duplicated, int sourceScheduleIndex)
        {
            if (sourceScheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(sourceScheduleIndex));
            Duplicated = duplicated; SourceScheduleIndex = sourceScheduleIndex;
        }
    }

    public sealed class ScheduleDeleteProposal : ICommandProposal
    {
        public int ScheduleIndex { get; }
        public ScheduleDeleteProposal(int scheduleIndex)
        {
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            ScheduleIndex = scheduleIndex;
        }
    }

    public sealed class ScheduleBlockProposal : ICommandProposal
    {
        public int ScheduleIndex { get; }
        public int BlockIndex { get; }
        public string GroupId { get; }
        public ScheduleBlockProposal(int scheduleIndex, int blockIndex, string groupId)
        {
            if (scheduleIndex < 0 || blockIndex < 0)
                throw new ArgumentOutOfRangeException(
                    scheduleIndex < 0 ? nameof(scheduleIndex) : nameof(blockIndex));
            if (string.IsNullOrWhiteSpace(groupId))
                throw new ArgumentException("Schedule group id is required.", nameof(groupId));
            ScheduleIndex = scheduleIndex; BlockIndex = blockIndex; GroupId = groupId;
        }
    }

    public sealed class ScheduleDetailsProposal : ICommandProposal
    {
        public int ScheduleIndex { get; }
        public ScheduleDetailsKind Kind { get; }
        public string Name { get; }
        public bool AlarmActivated { get; }
        public ScheduleDetailsProposal(int scheduleIndex, ScheduleDetailsKind kind, string name, bool alarmActivated)
        {
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            if (!Enum.IsDefined(typeof(ScheduleDetailsKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (kind == ScheduleDetailsKind.Name && string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Schedule name is required.", nameof(name));
            ScheduleIndex = scheduleIndex; Kind = kind; Name = name ?? string.Empty; AlarmActivated = alarmActivated;
        }
    }

    public sealed class ScheduleRowProposal : ICommandProposal
    {
        public int ScheduleIndex { get; }
        public ScheduleRowAction Action { get; }
        public int TimetableIndex { get; }
        public ScheduleRowProposal(int scheduleIndex, ScheduleRowAction action, int timetableIndex)
        {
            if (scheduleIndex < 0 || timetableIndex < 0)
                throw new ArgumentOutOfRangeException(
                    scheduleIndex < 0 ? nameof(scheduleIndex) : nameof(timetableIndex));
            if (!Enum.IsDefined(typeof(ScheduleRowAction), action))
                throw new ArgumentOutOfRangeException(nameof(action));
            ScheduleIndex = scheduleIndex; Action = action; TimetableIndex = timetableIndex;
        }
    }

    public sealed class ScheduleAssignmentProposal : ICommandProposal
    {
        public SyncTargetId MinionTarget { get; }
        public int ScheduleIndex { get; }
        public ScheduleAssignmentProposal(SyncTargetId minionTarget, int scheduleIndex)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Schedule assignment requires an entity target.", nameof(minionTarget));
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            MinionTarget = minionTarget; ScheduleIndex = scheduleIndex;
        }
    }

    public interface IPolicyRevisionPlanningPort
    {
        PolicyRevisionTransition Reserve(
            string stateKey,
            IAuthorityPlanReservationCollector reservations);
    }

    public sealed class SchedulePlannerCatalog
    {
        private readonly IPolicyRevisionPlanningPort _revisions;
        public SchedulePlannerCatalog(IPolicyRevisionPlanningPort revisions)
            => _revisions = revisions ?? throw new ArgumentNullException(nameof(revisions));

        public void Register(HostCommandPlannerRegistryBuilder builder)
        {
            builder.Add(SocialContractIds.ScheduleAddProposal, new AddPlanner(_revisions));
            builder.Add(SocialContractIds.ScheduleDeleteProposal, new DeletePlanner(_revisions));
            builder.Add(SocialContractIds.ScheduleBlockProposal, new BlockPlanner(_revisions));
            builder.Add(SocialContractIds.ScheduleDetailsProposal, new DetailsPlanner(_revisions));
            builder.Add(SocialContractIds.ScheduleRowProposal, new RowPlanner(_revisions));
            builder.Add(SocialContractIds.ScheduleAssignmentProposal, new AssignmentPlanner(_revisions));
        }

        private static HostCommandPlan Plan(RegistryId id, SyncTargetId target, ICommandPayload payload)
            => new(new[] { new PreparedCommand(id, target, payload) });

        private sealed class AddPlanner : IHostCommandPlanner<ScheduleAddProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal AddPlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleAddProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleAddCommit, SyncTargetId.Global(), new ScheduleAddCommit(p.Duplicated, p.SourceScheduleIndex, _r.Reserve("schedule", c)));
        }
        private sealed class DeletePlanner : IHostCommandPlanner<ScheduleDeleteProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal DeletePlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleDeleteProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleDeleteCommit, SyncTargetId.Global(), new ScheduleDeleteCommit(p.ScheduleIndex, _r.Reserve("schedule", c)));
        }
        private sealed class BlockPlanner : IHostCommandPlanner<ScheduleBlockProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal BlockPlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleBlockProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleBlockCommit, SyncTargetId.Global(), new ScheduleBlockCommit(p.ScheduleIndex, p.BlockIndex, p.GroupId, _r.Reserve("schedule", c)));
        }
        private sealed class DetailsPlanner : IHostCommandPlanner<ScheduleDetailsProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal DetailsPlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleDetailsProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleDetailsCommit, SyncTargetId.Global(), new ScheduleDetailsCommit(p.ScheduleIndex, p.Kind, p.Name, p.AlarmActivated, _r.Reserve("schedule", c)));
        }
        private sealed class RowPlanner : IHostCommandPlanner<ScheduleRowProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal RowPlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleRowProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleRowCommit, SyncTargetId.Global(), new ScheduleRowCommit(p.ScheduleIndex, p.Action, p.TimetableIndex, _r.Reserve("schedule", c)));
        }
        private sealed class AssignmentPlanner : IHostCommandPlanner<ScheduleAssignmentProposal>
        {
            private readonly IPolicyRevisionPlanningPort _r; internal AssignmentPlanner(IPolicyRevisionPlanningPort r) => _r = r;
            public HostCommandPlan Plan(TrustedProposalIngress i, ScheduleAssignmentProposal p, HostPlanningSnapshot s, IAuthorityPlanReservationCollector c)
                => SchedulePlannerCatalog.Plan(SocialContractIds.ScheduleAssignmentCommit, p.MinionTarget, new ScheduleAssignmentCommit(p.MinionTarget, p.ScheduleIndex, _r.Reserve(SocialRevisionKeys.ForEntity("schedule-assignment", p.MinionTarget), c)));
        }
    }
}
