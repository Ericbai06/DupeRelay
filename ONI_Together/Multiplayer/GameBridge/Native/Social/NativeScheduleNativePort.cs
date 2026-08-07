using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Native.Social
{
    public sealed class NativeScheduleNativePort : IScheduleNativePort
    {
        private const int BlocksPerTimetable = 24;
        private readonly NativeTargetHandlePort _targets;
        private readonly IHarmonyExecutionPermitIssuer _permits;
        private readonly SocialHarmonyIngressBindings _ingress;

        public NativeScheduleNativePort(
            NativeTargetHandlePort targets,
            IHarmonyExecutionPermitIssuer permits,
            SocialHarmonyIngressBindings ingress)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _permits = permits ?? throw new ArgumentNullException(nameof(permits));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        }

        public void Add(ScheduleAddCommit commit)
        {
            ScheduleManager manager = RequireManager();
            if (!commit.Duplicated)
            {
                manager.AddSchedule(
                    Db.Get().ScheduleGroups.allGroups,
                    global::STRINGS.UI.SCHEDULESCREEN.SCHEDULE_NAME_NEW,
                    false);
                return;
            }
            manager.DuplicateSchedule(RequireSchedule(commit.SourceScheduleIndex));
        }

        public void Delete(ScheduleDeleteCommit commit)
        {
            ScheduleManager manager = RequireManager();
            if (manager.schedules.Count <= 1)
                throw new InvalidOperationException("Native must retain at least one schedule.");
            manager.DeleteSchedule(RequireSchedule(commit.ScheduleIndex));
        }

        public void SetBlock(ScheduleBlockCommit commit)
        {
            Schedule schedule = RequireSchedule(commit.ScheduleIndex);
            if (commit.BlockIndex >= schedule.blocks.Count)
                throw new InvalidOperationException("Schedule block index is unavailable.");
            ScheduleGroup group = Db.Get().ScheduleGroups.resources.Find(
                item => item.Id == commit.GroupId)
                ?? throw new InvalidOperationException("Unknown Native schedule group.");
            schedule.SetBlockGroup(commit.BlockIndex, group);
        }

        public void SetDetails(ScheduleDetailsCommit commit)
        {
            Schedule schedule = RequireSchedule(commit.ScheduleIndex);
            if (commit.Kind == ScheduleDetailsKind.Name)
                schedule.name = commit.Name;
            else
                schedule.alarmActivated = commit.AlarmActivated;
        }

        public void MutateRow(ScheduleRowCommit commit)
        {
            Schedule schedule = RequireSchedule(commit.ScheduleIndex);
            int rowCount = schedule.blocks.Count / BlocksPerTimetable;
            if (commit.TimetableIndex >= rowCount)
                throw new InvalidOperationException("Schedule timetable index is unavailable.");
            switch (commit.Action)
            {
                case ScheduleRowAction.ShiftUp:
                    using (_permits.PermitExecution(_ingress.ScheduleShift))
                        schedule.ShiftTimetable(true, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.ShiftDown:
                    using (_permits.PermitExecution(_ingress.ScheduleShift))
                        schedule.ShiftTimetable(false, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.RotateLeft:
                    using (_permits.PermitExecution(_ingress.ScheduleRotate))
                        schedule.RotateBlocks(true, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.RotateRight:
                    using (_permits.PermitExecution(_ingress.ScheduleRotate))
                        schedule.RotateBlocks(false, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.Duplicate:
                    DuplicateRow(schedule, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.Delete:
                    DeleteRow(schedule, commit.TimetableIndex);
                    return;
                case ScheduleRowAction.ResetDefault:
                    schedule.SetBlocksToGroupDefaults(Db.Get().ScheduleGroups.allGroups);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(commit.Action));
            }
        }

        public void Assign(ScheduleAssignmentCommit commit, ResolvedEntityTarget minion)
        {
            if (commit == null || minion == null || !commit.MinionTarget.Equals(minion.TargetId))
                throw new ArgumentException("Schedule assignment target does not match the commit.");
            Schedulable schedulable = _targets.Require(minion).GetComponent<Schedulable>()
                ?? throw new InvalidOperationException("Native minion has no Schedulable component.");
            Schedule target = RequireSchedule(commit.ScheduleIndex);
            ScheduleManager.Instance.GetSchedule(schedulable)?.Unassign(schedulable);
            target.Assign(schedulable);
        }

        private static ScheduleManager RequireManager()
            => ScheduleManager.Instance
                ?? throw new InvalidOperationException("Native ScheduleManager is unavailable.");

        private static Schedule RequireSchedule(int index)
        {
            ScheduleManager manager = RequireManager();
            if (index < 0 || index >= manager.schedules.Count)
                throw new InvalidOperationException("Native schedule index is unavailable.");
            return manager.schedules[index];
        }

        private static void DuplicateRow(Schedule schedule, int rowIndex)
        {
            int start = rowIndex * BlocksPerTimetable;
            var blocks = new List<ScheduleBlock>(BlocksPerTimetable);
            for (int index = 0; index < BlocksPerTimetable; index++)
            {
                ScheduleBlock source = schedule.blocks[start + index];
                blocks.Add(new ScheduleBlock(source.name, source.GroupId));
            }
            schedule.InsertTimetable(rowIndex + 1, blocks);
            schedule.Changed();
        }

        private static void DeleteRow(Schedule schedule, int rowIndex)
        {
            int rowCount = schedule.blocks.Count / BlocksPerTimetable;
            if (rowCount <= 1)
                throw new InvalidOperationException("Native schedule must retain one timetable.");
            schedule.blocks.RemoveRange(rowIndex * BlocksPerTimetable, BlocksPerTimetable);
            if (rowIndex < schedule.progressTimetableIdx
                || rowIndex == schedule.progressTimetableIdx && rowIndex == rowCount - 1)
                schedule.progressTimetableIdx--;
            schedule.Changed();
        }
    }
}
