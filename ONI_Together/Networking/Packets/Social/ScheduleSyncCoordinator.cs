using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ScheduleSyncCoordinator
	{
		private const string ScheduleRequestEntryId = "sync:b9961f5cf1ab0fccf609d98d";
		private static ScheduleManager _trackedManager;
		private static bool _applyingCommand;
		private static ulong _nextClientRequestId;
		private static ulong _trackedHostId;
		private static long _trackedSnapshotGeneration;

		internal static bool IsApplyingCommand => _applyingCommand;

		internal static bool CanAddSchedule()
			=> ScheduleManager.Instance?.schedules != null &&
			   ScheduleManager.Instance.schedules.Count < ScheduleSyncProtocol.MaxSchedules &&
			   GetTotalBlockCount() + ScheduleSyncProtocol.BlocksPerTimetable <=
			   ScheduleSyncProtocol.MaxTotalBlocks;

		internal static bool CanDuplicateRow(Schedule schedule)
			=> schedule?.blocks != null &&
			   schedule.blocks.Count + ScheduleSyncProtocol.BlocksPerTimetable <=
			   ScheduleSyncProtocol.MaxBlocksPerSchedule &&
			   GetTotalBlockCount() + ScheduleSyncProtocol.BlocksPerTimetable <=
			   ScheduleSyncProtocol.MaxTotalBlocks;

		internal static bool CanDuplicateSchedule(Schedule schedule)
			=> schedule?.blocks != null &&
			   ScheduleManager.Instance?.schedules != null &&
			   ScheduleManager.Instance.schedules.Count < ScheduleSyncProtocol.MaxSchedules &&
			   schedule.blocks.Count <= ScheduleSyncProtocol.MaxBlocksPerSchedule &&
			   GetTotalBlockCount() + schedule.blocks.Count <= ScheduleSyncProtocol.MaxTotalBlocks;

		internal static bool IsValidName(string name)
			=> name != null && name.Length <= ScheduleSyncProtocol.MaxScheduleNameLength;

		internal static void SubmitCommand(IPacket packet)
		{
			if (!MultiplayerSession.InSession || IsApplyingCommand ||
			    !TrackCurrentManager() || !PrepareCommand(packet))
				return;
#if DEBUG
			if (TryCreateCurrentScheduleEvidence(packet, out ScheduleTarget target,
			    out ScheduleState state))
				IntegrationScenarioEvidenceCore.Log(TypedEvidenceRuntimeContext.Create(
					"schedule", "command-submitted", 0,
					target, state, ScheduleRequestEntryId));
#endif
			PacketSender.SendToAllOtherPeers(packet);
		}

		private static bool PrepareCommand(IPacket packet)
		{
			if (_nextClientRequestId == ulong.MaxValue)
				return false;
			ulong requestId = ++_nextClientRequestId;
			switch (packet)
			{
				case ScheduleBlockUpdatePacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				case ScheduleAddPacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				case ScheduleDeletePacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				case ScheduleDetailsUpdatePacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				case ScheduleRowPacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				case ScheduleAssignmentPacket value:
					value.ClientRequestId = requestId;
					value.BaseRevision = 0;
					break;
				default:
					return false;
			}
			return true;
		}

		internal static void Handle(ScheduleBlockUpdatePacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyBlock(packet), nameof(ScheduleBlockUpdatePacket));

		internal static void Handle(ScheduleAddPacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyAdd(packet), nameof(ScheduleAddPacket));

		internal static void Handle(ScheduleDeletePacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyDelete(packet), nameof(ScheduleDeletePacket));

		internal static void Handle(ScheduleDetailsUpdatePacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyDetails(packet), nameof(ScheduleDetailsUpdatePacket));

		internal static void Handle(ScheduleRowPacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyRow(packet), nameof(ScheduleRowPacket));

		internal static void Handle(ScheduleAssignmentPacket packet)
			=> RunHostRequest(packet.ClientRequestId, packet.BaseRevision,
				() => ApplyAssignment(packet), nameof(ScheduleAssignmentPacket));

		private static void RunHostRequest(
			ulong requestId,
			long baseRevision,
			Func<bool> mutation,
			string requestName)
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!context.IsDeterministicCommand || !TrackCurrentManager())
				return;

			bool changed = false;
			_applyingCommand = true;
			try
			{
				changed = mutation();
			}
			catch (Exception exception)
			{
				DebugConsole.LogWarning($"[{requestName}] Host mutation failed: {exception}");
			}
			finally
			{
				_applyingCommand = false;
			}
			if (changed)
				RefreshScheduleScreen();
		}

		private static bool ApplyBlock(ScheduleBlockUpdatePacket packet)
		{
			if (!TryGetSchedule(packet.ScheduleIndex, out Schedule schedule) ||
			    packet.BlockIndex >= schedule.blocks.Count)
				return false;
			ScheduleGroup group = Db.Get().ScheduleGroups.resources.Find(item => item.Id == packet.GroupId);
			if (group == null || schedule.blocks[packet.BlockIndex].GroupId == packet.GroupId)
				return false;
			schedule.SetBlockGroup(packet.BlockIndex, group);
			return true;
		}

		private static bool ApplyAdd(ScheduleAddPacket packet)
		{
			ScheduleManager manager = ScheduleManager.Instance;
			if (!packet.Duplicated)
			{
				if (!CanAddSchedule())
					return false;
				manager.AddSchedule(
					Db.Get().ScheduleGroups.allGroups,
					global::STRINGS.UI.SCHEDULESCREEN.SCHEDULE_NAME_NEW,
					alarmOn: false);
				return true;
			}
			if (!TryGetSchedule(packet.SourceScheduleIndex, out Schedule source) ||
			    !CanDuplicateSchedule(source))
				return false;
			manager.DuplicateSchedule(source);
			return true;
		}

		private static bool ApplyDelete(ScheduleDeletePacket packet)
		{
			if (ScheduleManager.Instance.schedules.Count <= 1 ||
			    !TryGetSchedule(packet.ScheduleIndex, out Schedule schedule))
				return false;
			ScheduleManager.Instance.DeleteSchedule(schedule);
			return true;
		}

		private static bool ApplyDetails(ScheduleDetailsUpdatePacket packet)
		{
			if (!TryGetSchedule(packet.ScheduleIndex, out Schedule schedule))
				return false;
			if (packet.UpdateType == ScheduleDetailsUpdatePacket.DetailsUpdateType.NAME)
			{
				if (schedule.name == packet.Name)
					return false;
				schedule.name = packet.Name;
				return true;
			}
			if (schedule.alarmActivated == packet.AlarmActivated)
				return false;
			schedule.alarmActivated = packet.AlarmActivated;
			return true;
		}

		private static bool ApplyRow(ScheduleRowPacket packet)
		{
			if (!TryGetSchedule(packet.ScheduleIndex, out Schedule schedule))
				return false;
			int rowCount = schedule.blocks.Count / ScheduleSyncProtocol.BlocksPerTimetable;
			if (packet.TimetableToIndex < 0 || packet.TimetableToIndex >= rowCount)
				return false;

			return packet.Action switch
			{
				ScheduleRowPacket.RowAction.SHIFT_UP => schedule.ShiftTimetable(true, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.SHIFT_DOWN => schedule.ShiftTimetable(false, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.ROTATE_LEFT => Rotate(schedule, true, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.ROTATE_RIGHT => Rotate(schedule, false, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.DUPLICATE => DuplicateRow(schedule, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.DELETE => DeleteRow(schedule, packet.TimetableToIndex),
				ScheduleRowPacket.RowAction.RESET_DEFAULT => ResetToDefaults(schedule),
				_ => false
			};
		}

		private static bool ResetToDefaults(Schedule schedule)
		{
			List<ScheduleBlock> defaults = Schedule.GetScheduleBlocksFromGroupDefaults(
				Db.Get().ScheduleGroups.allGroups);
			if (schedule.blocks.Count == defaults.Count)
			{
				bool matches = true;
				for (int i = 0; i < defaults.Count; i++)
					matches &= schedule.blocks[i].GroupId == defaults[i].GroupId;
				if (matches)
					return false;
			}
			schedule.SetBlocksToGroupDefaults(Db.Get().ScheduleGroups.allGroups);
			return true;
		}

		private static bool Rotate(Schedule schedule, bool left, int rowIndex)
		{
			schedule.RotateBlocks(left, rowIndex);
			return true;
		}

		private static bool DuplicateRow(Schedule schedule, int rowIndex)
		{
			if (!CanDuplicateRow(schedule))
				return false;
			int start = rowIndex * ScheduleSyncProtocol.BlocksPerTimetable;
			var blocks = new List<ScheduleBlock>(ScheduleSyncProtocol.BlocksPerTimetable);
			for (int i = 0; i < ScheduleSyncProtocol.BlocksPerTimetable; i++)
			{
				ScheduleBlock source = schedule.blocks[start + i];
				blocks.Add(new ScheduleBlock(source.name, source.GroupId));
			}
			schedule.InsertTimetable(rowIndex + 1, blocks);
			schedule.Changed();
			return true;
		}

		private static bool DeleteRow(Schedule schedule, int rowIndex)
		{
			int rowCount = schedule.blocks.Count / ScheduleSyncProtocol.BlocksPerTimetable;
			if (rowCount <= 1)
				return false;
			schedule.blocks.RemoveRange(rowIndex * ScheduleSyncProtocol.BlocksPerTimetable,
				ScheduleSyncProtocol.BlocksPerTimetable);
			bool removingCurrent = rowIndex == schedule.progressTimetableIdx;
			if (rowIndex < schedule.progressTimetableIdx || removingCurrent && rowIndex == rowCount - 1)
				schedule.progressTimetableIdx--;
			schedule.Changed();
			return true;
		}

		private static bool ApplyAssignment(ScheduleAssignmentPacket packet)
		{
			if (!TryGetSchedule(packet.ScheduleIndex, out Schedule target) ||
			    !NetworkIdentityRegistry.TryGet(packet.NetId, out NetworkIdentity identity))
				return false;
			Schedulable schedulable = identity.GetComponent<Schedulable>();
			if (schedulable == null || target.IsAssigned(schedulable))
				return false;
			ScheduleManager.Instance.GetSchedule(schedulable)?.Unassign(schedulable);
			target.Assign(schedulable);
			return true;
		}

#if DEBUG
		private static bool TryCreateCurrentScheduleEvidence(
			IPacket packet, out ScheduleTarget target, out ScheduleState state)
		{
			target = null;
			state = null;
			List<Schedule> schedules = ScheduleManager.Instance?.schedules;
			if (schedules == null || schedules.Count == 0)
				return false;
			int index = GetRequestScheduleIndex(packet);
			if (index < 0 || index >= schedules.Count)
				index = 0;
			Schedule schedule = schedules[index];
			target = new ScheduleTarget { ScheduleId = index + ":" + schedule.name };
			var groups = new List<string>(schedule.blocks.Count);
			foreach (ScheduleBlock block in schedule.blocks)
				groups.Add(block.GroupId);
			state = new ScheduleState
			{
				Revision = 0,
				Blocks = CreateBlockEvidence(groups),
			};
			return true;
		}
		private static int GetRequestScheduleIndex(IPacket packet)
		{
			return packet switch
			{
				ScheduleBlockUpdatePacket value => value.ScheduleIndex,
				ScheduleDeletePacket value => value.ScheduleIndex,
				ScheduleDetailsUpdatePacket value => value.ScheduleIndex,
				ScheduleRowPacket value => value.ScheduleIndex,
				ScheduleAssignmentPacket value => value.ScheduleIndex,
				ScheduleAddPacket value when value.Duplicated => value.SourceScheduleIndex,
				_ => 0,
			};
		}
		private static List<ScheduleBlockState> CreateBlockEvidence(
			IReadOnlyList<string> groups)
		{
			var blocks = new List<ScheduleBlockState>(groups.Count);
			for (int index = 0; index < groups.Count; index++)
				blocks.Add(new ScheduleBlockState { Start = index, Group = groups[index] });
			return blocks;
		}
#endif
		private static bool TrackCurrentManager()
		{
			ScheduleManager manager = ScheduleManager.Instance;
			if (manager == null)
				return false;
			ulong hostId = MultiplayerSession.InSession ? MultiplayerSession.HostUserID : 0;
			long snapshotGeneration = MultiplayerSession.IsClient
				? ReadyManager.ClientSnapshotGeneration
				: 0;
			if (ReferenceEquals(manager, _trackedManager) && hostId == _trackedHostId &&
			    snapshotGeneration == _trackedSnapshotGeneration)
				return true;
			_trackedManager = manager;
			_trackedHostId = hostId;
			_trackedSnapshotGeneration = snapshotGeneration;
			return true;
		}

		private static void RefreshScheduleScreen()
		{
			ScheduleScreen.Instance?.OnSchedulesChanged(ScheduleManager.Instance.schedules);
		}
	}
}
