using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    public static partial class DupeOperations
    {
        private static readonly Dictionary<Schedule, string> scheduleReferences = new Dictionary<Schedule, string>();
        private static string scheduleReferenceScope;
        private static int nextScheduleReference;

        private static ScheduleManager RequireSchedules() => ScheduleManager.Instance ?? throw new BridgeException("unavailable", "Native schedule manager is unavailable.");

        private static void RefreshScheduleReferences()
        {
            string scope = BridgeRuntime.SessionId + ":" + BridgeRuntime.WorldGeneration + ":schedule:";
            if (scheduleReferenceScope != scope)
            {
                scheduleReferences.Clear();
                scheduleReferenceScope = scope;
                nextScheduleReference = 0;
            }
            List<Schedule> current = RequireSchedules().GetSchedules();
            foreach (Schedule removed in scheduleReferences.Keys.Where(s => !current.Contains(s)).ToArray()) scheduleReferences.Remove(removed);
        }

        private static string ScheduleReference(Schedule schedule)
        {
            RefreshScheduleReferences();
            if (!scheduleReferences.TryGetValue(schedule, out string reference))
            {
                if (scheduleReferences.Count >= 4096) throw new BridgeException("reference_limit", "Schedule reference limit reached.");
                reference = scheduleReferenceScope + (++nextScheduleReference);
                scheduleReferences.Add(schedule, reference);
            }
            return reference;
        }

        private static Schedule ResolveSchedule(JObject args)
        {
            string reference = RequireText(args, "scheduleRef");
            RefreshScheduleReferences();
            Schedule schedule = scheduleReferences.FirstOrDefault(pair => pair.Value == reference).Key;
            if (schedule == null) throw new BridgeException("stale_reference", "Schedule reference expired or was deleted. List schedules again.");
            return schedule;
        }

        private static JObject DescribeSchedule(Schedule schedule, int offset, int limit)
        {
            List<ScheduleBlock> blocks = schedule.GetBlocks();
            return new JObject
            {
                ["scheduleRef"] = ScheduleReference(schedule), ["name"] = schedule.name, ["alarm"] = schedule.alarmActivated,
                ["currentBlockIndex"] = schedule.GetCurrentBlockIdx(), ["currentTimetableIndex"] = schedule.ProgressTimetableIdx,
                ["assignedCount"] = schedule.GetAssigned().Count, ["totalBlocks"] = blocks.Count, ["blockOffset"] = offset,
                ["nextBlockOffset"] = offset + limit < blocks.Count ? (JToken)(offset + limit) : JValue.CreateNull(),
                ["blocks"] = new JArray(blocks.Skip(offset).Take(limit).Select((block, i) => new JObject { ["index"] = offset + i,
                    ["timetableIndex"] = (offset + i) / 24, ["hour"] = (offset + i) % 24, ["groupId"] = block.GroupId,
                    ["name"] = Db.Get().ScheduleGroups.Get(block.GroupId).Name }))
            };
        }

        private static JObject ScheduleOperation(JObject args)
        {
            ScheduleManager manager = RequireSchedules();
            string action = args["action"] == null ? "list" : RequireText(args, "action");
            int blockOffset = ReadInt(args, "blockOffset", 0, 0, 100000);
            int blockLimit = ReadInt(args, "blockLimit", 96, 1, 240);
            if (action == "list")
            {
                int offset = ReadInt(args, "offset", 0, 0, 100000);
                int limit = ReadInt(args, "limit", 16, 1, 64);
                List<Schedule> schedules = manager.GetSchedules();
                return new JObject
                {
                    ["schedules"] = new JArray(schedules.Skip(offset).Take(limit).Select(s => DescribeSchedule(s, blockOffset, blockLimit))),
                    ["total"] = schedules.Count, ["offset"] = offset,
                    ["nextOffset"] = offset + limit < schedules.Count ? (JToken)(offset + limit) : JValue.CreateNull(),
                    ["groups"] = new JArray(Db.Get().ScheduleGroups.allGroups.Select(g => new JObject { ["id"] = g.Id, ["name"] = g.Name, ["description"] = g.description })),
                    ["semantics"] = "Schedule edits affect all assigned duplicants. Every timetable contains 24 hour blocks. Handles survive renames and list reordering but expire after loading another game."
                };
            }
            if (action == "create")
            {
                if (manager.GetSchedules().Count >= 128) throw new BridgeException("schedule_limit", "Bridge-created schedules are limited to 128.");
                string name = args["name"] == null ? null : RequireText(args, "name", 64);
                if (NativePolicyApi.DispatchSchedule(action, null, value: name, flag: ReadBool(args, "alarm", false)))
                    return new JObject { ["action"] = action, ["dispatchStatus"] = "canonical_boundary_dispatched", ["requestSatisfied"] = false,
                        ["note"] = "Schedule creation was dispatched. List schedules after canonical execution to obtain its reference." };
                Schedule created = manager.AddSchedule(Db.Get().ScheduleGroups.allGroups, name, ReadBool(args, "alarm", false));
                JObject result = DescribeSchedule(created, blockOffset, blockLimit);
                result["requestSatisfied"] = manager.GetSchedules().Contains(created);
                return result;
            }
            Schedule schedule = ResolveSchedule(args);
            if (action == "inspect") return DescribeSchedule(schedule, blockOffset, blockLimit);
            if (action == "assign") return AssignSchedule(schedule, args, blockOffset, blockLimit);
            if (action == "duplicate")
            {
                if (manager.GetSchedules().Count >= 128) throw new BridgeException("schedule_limit", "Bridge-created schedules are limited to 128.");
                if (NativePolicyApi.DispatchSchedule(action, schedule))
                    return new JObject { ["action"] = action, ["sourceScheduleRef"] = args["scheduleRef"], ["dispatchStatus"] = "canonical_boundary_dispatched", ["requestSatisfied"] = false,
                        ["note"] = "Schedule duplication was dispatched. List schedules after canonical execution to obtain the new reference." };
                Schedule duplicate = manager.DuplicateSchedule(schedule);
                JObject result = DescribeSchedule(duplicate, blockOffset, blockLimit);
                result["sourceScheduleRef"] = args["scheduleRef"];
                result["requestSatisfied"] = manager.GetSchedules().Contains(duplicate);
                return result;
            }
            if (action == "delete")
            {
                if (manager.GetSchedules().Count <= 1) throw new BridgeException("last_schedule", "The game must retain at least one schedule.");
                int reassigned = schedule.GetAssigned().Count;
                bool dispatched = NativePolicyApi.DispatchSchedule(action, schedule);
                if (!dispatched) manager.DeleteSchedule(schedule);
                RefreshScheduleReferences();
                return new JObject { ["scheduleRef"] = args["scheduleRef"], ["deleted"] = !manager.GetSchedules().Contains(schedule),
                    ["requestSatisfied"] = !manager.GetSchedules().Contains(schedule), ["dispatchStatus"] = dispatched ? "canonical_boundary_dispatched" : "native_applied",
                    ["reassignedDuplicants"] = dispatched ? (JToken)JValue.CreateNull() : reassigned, ["fallbackSchedule"] = DescribeSchedule(manager.GetSchedules()[0], blockOffset, blockLimit) };
            }
            return EditSchedule(schedule, action, args, blockOffset, blockLimit);
        }

        private static JObject AssignSchedule(Schedule schedule, JObject args, int offset, int limit)
        {
            Schedulable schedulable = ResolveDupe(args).GetComponent<Schedulable>();
            if (schedulable == null) throw new BridgeException("unavailable", "Duplicant has no native schedule component.");
            Schedule previous = RequireSchedules().GetSchedule(schedulable);
            bool dispatched = NativePolicyApi.DispatchSchedule("assign", schedule, minion: schedulable.gameObject);
            if (!dispatched && previous != schedule)
            {
                previous?.Unassign(schedulable);
                schedule.Assign(schedulable);
            }
            JObject result = DescribeSchedule(schedule, offset, limit);
            DescribeCanonicalDispatch(result, dispatched);
            result["objectRef"] = args["objectRef"];
            result["requestSatisfied"] = RequireSchedules().GetSchedule(schedulable) == schedule;
            return result;
        }

        private static JObject EditSchedule(Schedule schedule, string action, JObject args, int offset, int limit)
        {
            bool satisfied;
            bool dispatched;
            JObject changedBlock = null;
            switch (action)
            {
                case "setBlock":
                    int index = ReadInt(args, "blockIndex", -1, 0, schedule.GetBlocks().Count - 1);
                    string id = RequireText(args, "groupId");
                    ScheduleGroup group = Db.Get().ScheduleGroups.allGroups.FirstOrDefault(g => g.Id == id);
                    if (group == null) throw new BridgeException("invalid_schedule_group", "groupId must be one of the advertised native schedule groups.");
                    dispatched = NativePolicyApi.DispatchSchedule(action, schedule, index, id);
                    if (!dispatched) schedule.SetBlockGroup(index, group);
                    satisfied = schedule.GetBlock(index).GroupId == id;
                    changedBlock = new JObject { ["index"] = index, ["requestedGroupId"] = id, ["groupId"] = schedule.GetBlock(index).GroupId };
                    break;
                case "rename":
                    string name = RequireText(args, "name", 64);
                    dispatched = NativePolicyApi.DispatchSchedule(action, schedule, value: name);
                    if (!dispatched) schedule.name = name;
                    satisfied = schedule.name == name;
                    break;
                case "alarm":
                    if (args["enabled"] == null) throw new BridgeException("invalid_argument", "enabled is required.");
                    bool enabled = ReadBool(args, "enabled");
                    dispatched = NativePolicyApi.DispatchSchedule(action, schedule, flag: enabled);
                    if (!dispatched) schedule.alarmActivated = enabled;
                    satisfied = schedule.alarmActivated == enabled;
                    break;
                case "rotate":
                case "shift":
                    int row = ReadInt(args, "timetableIndex", 0, 0, schedule.GetBlocks().Count / 24 - 1);
                    string direction = RequireText(args, "direction");
                    if (action == "rotate")
                    {
                        if (direction != "left" && direction != "right") throw new BridgeException("invalid_argument", "Rotation direction must be left or right.");
                        string[] before = schedule.GetBlocks().Skip(row * 24).Take(24).Select(b => b.GroupId).ToArray();
                        string[] expected = direction == "left" ? before.Skip(1).Concat(before.Take(1)).ToArray() : before.Skip(23).Concat(before.Take(23)).ToArray();
                        dispatched = NativePolicyApi.DispatchSchedule(action, schedule, row, flag: direction == "left");
                        if (!dispatched) schedule.RotateBlocks(direction == "left", row);
                        satisfied = schedule.GetBlocks().Skip(row * 24).Take(24).Select(b => b.GroupId).SequenceEqual(expected);
                    }
                    else
                    {
                        if (direction != "up" && direction != "down") throw new BridgeException("invalid_argument", "Shift direction must be up or down.");
                        dispatched = NativePolicyApi.DispatchSchedule(action, schedule, row, flag: direction == "up");
                        satisfied = !dispatched && schedule.ShiftTimetable(direction == "up", row);
                    }
                    break;
                default: throw new BridgeException("invalid_argument", "Unsupported schedule action. See dupe.schedule capabilities.");
            }
            JObject result = DescribeSchedule(schedule, offset, limit);
            DescribeCanonicalDispatch(result, dispatched);
            result["action"] = action;
            result["requestSatisfied"] = satisfied;
            if (changedBlock != null) result["changedBlock"] = changedBlock;
            return result;
        }
    }
}
