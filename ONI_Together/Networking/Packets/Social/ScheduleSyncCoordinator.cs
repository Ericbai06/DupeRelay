using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.Social;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ScheduleSyncCoordinator
	{
		internal static bool IsApplyingCommand => false;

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

		internal static void SubmitCommand(
			IPacket packet,
			HarmonyIngressBinding exactIngress = null)
		{
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus status) || !status.IsLive || packet == null)
				return;
			SocialHarmonyIngressBindings bindings = SocialProposalSubmission.RequireBindings();
			switch (packet)
			{
				case ScheduleBlockUpdatePacket value:
					Submit(exactIngress ?? bindings.SchedulePaint,
						SocialContractIds.ScheduleBlockProposal,
						new ScheduleBlockProposal(
							value.ScheduleIndex, value.BlockIndex, value.GroupId));
					return;
				case ScheduleAddPacket value:
					Submit(exactIngress ?? (value.Duplicated
							? bindings.ScheduleDuplicate : bindings.ScheduleAdd),
						SocialContractIds.ScheduleAddProposal,
						new ScheduleAddProposal(
							value.Duplicated,
							value.Duplicated ? value.SourceScheduleIndex : 0));
					return;
				case ScheduleDeletePacket value:
					Submit(exactIngress ?? bindings.ScheduleDelete,
						SocialContractIds.ScheduleDeleteProposal,
						new ScheduleDeleteProposal(value.ScheduleIndex));
					return;
				case ScheduleDetailsUpdatePacket value:
					Submit(exactIngress ?? (value.UpdateType
							== ScheduleDetailsUpdatePacket.DetailsUpdateType.NAME
							? bindings.ScheduleName : bindings.ScheduleAlarm),
						SocialContractIds.ScheduleDetailsProposal,
						new ScheduleDetailsProposal(
							value.ScheduleIndex,
							value.UpdateType == ScheduleDetailsUpdatePacket.DetailsUpdateType.NAME
								? ScheduleDetailsKind.Name : ScheduleDetailsKind.AlarmState,
							value.Name,
							value.AlarmActivated));
					return;
				case ScheduleRowPacket value:
					Submit(exactIngress ?? RowIngress(bindings, value.Action),
						SocialContractIds.ScheduleRowProposal,
						new ScheduleRowProposal(
							value.ScheduleIndex,
							(ScheduleRowAction)((int)value.Action + 1),
							value.TimetableToIndex));
					return;
				case ScheduleAssignmentPacket value:
					Submit(exactIngress ?? bindings.ScheduleAssignment,
						SocialContractIds.ScheduleAssignmentProposal,
						new ScheduleAssignmentProposal(
							value.MinionTarget, value.ScheduleIndex));
					return;
				default:
					throw new System.InvalidOperationException(
						"Unsupported schedule proposal packet.");
			}
		}

		private static void Submit<TProposal>(
			HarmonyIngressBinding ingress,
			ProposalRegistryId proposalId,
			TProposal proposal)
			where TProposal : ICommandProposal
			=> SocialProposalSubmission.ShouldRunOriginal(ingress, proposalId, proposal);

		private static HarmonyIngressBinding RowIngress(
			SocialHarmonyIngressBindings bindings,
			ScheduleRowPacket.RowAction action)
			=> action switch
			{
				ScheduleRowPacket.RowAction.SHIFT_UP or ScheduleRowPacket.RowAction.SHIFT_DOWN
					=> bindings.ScheduleShift,
				ScheduleRowPacket.RowAction.ROTATE_LEFT or ScheduleRowPacket.RowAction.ROTATE_RIGHT
					=> bindings.ScheduleRotate,
				ScheduleRowPacket.RowAction.DUPLICATE => bindings.ScheduleDuplicateRow,
				ScheduleRowPacket.RowAction.DELETE => bindings.ScheduleRemoveRow,
				ScheduleRowPacket.RowAction.RESET_DEFAULT => bindings.ScheduleReset,
				_ => throw new System.ArgumentOutOfRangeException(nameof(action))
			};
	}
}
