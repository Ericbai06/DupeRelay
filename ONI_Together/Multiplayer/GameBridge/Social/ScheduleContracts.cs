using System;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class PolicyRevisionTransition
    {
        public long ExpectedRevision { get; }
        public long CommittedRevision { get; }

        public PolicyRevisionTransition(long expectedRevision, long committedRevision)
        {
            if (expectedRevision < 0)
                throw new ArgumentOutOfRangeException(nameof(expectedRevision));
            if (committedRevision != checked(expectedRevision + 1))
                throw new ArgumentException(
                    "Committed policy revision must immediately follow expected revision.",
                    nameof(committedRevision));
            ExpectedRevision = expectedRevision;
            CommittedRevision = committedRevision;
        }
    }

    public sealed class ScheduleAddCommit : ICommandPayload
    {
        public bool Duplicated { get; }
        public int SourceScheduleIndex { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleAddCommit(
            bool duplicated,
            int sourceScheduleIndex,
            PolicyRevisionTransition revision)
        {
            if (sourceScheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(sourceScheduleIndex));
            Duplicated = duplicated;
            SourceScheduleIndex = sourceScheduleIndex;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class ScheduleDeleteCommit : ICommandPayload
    {
        public int ScheduleIndex { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleDeleteCommit(int scheduleIndex, PolicyRevisionTransition revision)
        {
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            ScheduleIndex = scheduleIndex;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class ScheduleBlockCommit : ICommandPayload
    {
        public int ScheduleIndex { get; }
        public int BlockIndex { get; }
        public string GroupId { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleBlockCommit(
            int scheduleIndex,
            int blockIndex,
            string groupId,
            PolicyRevisionTransition revision)
        {
            if (scheduleIndex < 0 || blockIndex < 0)
                throw new ArgumentOutOfRangeException(
                    scheduleIndex < 0 ? nameof(scheduleIndex) : nameof(blockIndex));
            if (string.IsNullOrWhiteSpace(groupId))
                throw new ArgumentException("Schedule group id is required.", nameof(groupId));
            ScheduleIndex = scheduleIndex;
            BlockIndex = blockIndex;
            GroupId = groupId;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public enum ScheduleDetailsKind { Name = 1, AlarmState = 2 }

    public sealed class ScheduleDetailsCommit : ICommandPayload
    {
        public int ScheduleIndex { get; }
        public ScheduleDetailsKind Kind { get; }
        public string Name { get; }
        public bool AlarmActivated { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleDetailsCommit(
            int scheduleIndex,
            ScheduleDetailsKind kind,
            string name,
            bool alarmActivated,
            PolicyRevisionTransition revision)
        {
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            if (!Enum.IsDefined(typeof(ScheduleDetailsKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (kind == ScheduleDetailsKind.Name && string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Schedule name is required.", nameof(name));
            ScheduleIndex = scheduleIndex;
            Kind = kind;
            Name = name ?? string.Empty;
            AlarmActivated = alarmActivated;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public enum ScheduleRowAction
    {
        ShiftUp = 1,
        ShiftDown = 2,
        RotateLeft = 3,
        RotateRight = 4,
        Duplicate = 5,
        Delete = 6,
        ResetDefault = 7
    }

    public sealed class ScheduleRowCommit : ICommandPayload
    {
        public int ScheduleIndex { get; }
        public ScheduleRowAction Action { get; }
        public int TimetableIndex { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleRowCommit(
            int scheduleIndex,
            ScheduleRowAction action,
            int timetableIndex,
            PolicyRevisionTransition revision)
        {
            if (scheduleIndex < 0 || timetableIndex < 0)
                throw new ArgumentOutOfRangeException(
                    scheduleIndex < 0 ? nameof(scheduleIndex) : nameof(timetableIndex));
            if (!Enum.IsDefined(typeof(ScheduleRowAction), action))
                throw new ArgumentOutOfRangeException(nameof(action));
            ScheduleIndex = scheduleIndex;
            Action = action;
            TimetableIndex = timetableIndex;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public sealed class ScheduleAssignmentCommit : ICommandPayload
    {
        public SyncTargetId MinionTarget { get; }
        public int ScheduleIndex { get; }
        public PolicyRevisionTransition Revision { get; }

        public ScheduleAssignmentCommit(
            SyncTargetId minionTarget,
            int scheduleIndex,
            PolicyRevisionTransition revision)
        {
            if (minionTarget?.Scope != CommandScope.Entity)
                throw new ArgumentException("Schedule assignment requires an entity target.", nameof(minionTarget));
            if (scheduleIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(scheduleIndex));
            MinionTarget = minionTarget;
            ScheduleIndex = scheduleIndex;
            Revision = revision ?? throw new ArgumentNullException(nameof(revision));
        }
    }

    public interface IScheduleNativePort
    {
        void Add(ScheduleAddCommit commit);
        void Delete(ScheduleDeleteCommit commit);
        void SetBlock(ScheduleBlockCommit commit);
        void SetDetails(ScheduleDetailsCommit commit);
        void MutateRow(ScheduleRowCommit commit);
        void Assign(ScheduleAssignmentCommit commit, ResolvedEntityTarget minion);
    }

}
