using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.Social
{
	[HarmonyPatch(typeof(ScheduleMinionWidget), nameof(ScheduleMinionWidget.ChangeAssignment))]
	public static class ScheduleChangeAssignmentPatch
	{
		public static bool Prefix(Schedule targetSchedule, Schedulable schedulable)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
					out SocialHarmonyIngressBindings bindings))
				return true;
			if (targetSchedule == null || schedulable == null || targetSchedule.IsAssigned(schedulable))
				return false;

			int scheduleIndex = targetSchedule.GetScheduleIndex();
			if (scheduleIndex < 0
			    || !SocialProposalSubmission.TryCapture(
				    schedulable.gameObject, CommandScope.Entity, out SyncTargetId target))
				return false;
			return SocialProposalSubmission.ShouldRunOriginal(
				bindings.ScheduleAssignment,
				SocialContractIds.ScheduleAssignmentProposal,
				new ScheduleAssignmentProposal(target, scheduleIndex));
		}
	}

	[HarmonyPatch(typeof(Schedule), nameof(Schedule.ShiftTimetable))]
	public static class ScheduleShiftTimetablePatch
	{
		public static bool Prefix(Schedule __instance, bool up, int timetableToShiftIdx)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
					out SocialHarmonyIngressBindings bindings))
				return true;

			int scheduleIndex = __instance?.GetScheduleIndex() ?? -1;
			if (scheduleIndex < 0 || timetableToShiftIdx < 0)
				return false;
			return SocialProposalSubmission.ShouldRunOriginal(
				bindings.ScheduleShift,
				SocialContractIds.ScheduleRowProposal,
				new ScheduleRowProposal(
					scheduleIndex,
					up ? ScheduleRowAction.ShiftUp : ScheduleRowAction.ShiftDown,
					timetableToShiftIdx));
		}

	}

	[HarmonyPatch(typeof(Schedule), nameof(Schedule.RotateBlocks))]
	public static class ScheduleRotateBlocksPatch
	{
		public static bool Prefix(Schedule __instance, bool directionLeft, int timetableToRotateIdx)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
					out SocialHarmonyIngressBindings bindings))
				return true;

			int scheduleIndex = __instance?.GetScheduleIndex() ?? -1;
			if (scheduleIndex < 0 || timetableToRotateIdx < 0)
				return false;
			return SocialProposalSubmission.ShouldRunOriginal(
				bindings.ScheduleRotate,
				SocialContractIds.ScheduleRowProposal,
				new ScheduleRowProposal(
					scheduleIndex,
					directionLeft ? ScheduleRowAction.RotateLeft : ScheduleRowAction.RotateRight,
					timetableToRotateIdx));
		}

	}
}
