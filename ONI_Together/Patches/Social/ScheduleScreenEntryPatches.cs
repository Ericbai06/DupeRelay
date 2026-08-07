using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using UnityEngine;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.Social
{
	internal static class ScheduleScreenEntryPatches
	{
		private const int BlocksPerTimetable = 24;

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.DuplicateSchedule))]
		public static class DuplicateSchedulePatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out _, out int index))
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleDuplicate,
					SocialContractIds.ScheduleAddProposal,
					new ScheduleAddProposal(true, index));
			}
		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.DeleteSchedule))]
		public static class DeleteSchedulePatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance)
				=> RequestDeleteOrRun(__instance, false);
		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.OnDeleteClicked))]
		public static class OnDeleteClickedPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance)
				=> RequestDeleteOrRun(__instance, true);
		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.DuplicateTimetableRow))]
		public static class DuplicateTimetableRowPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance, int sourceTimetableIdx)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out _, out int index) ||
				    sourceTimetableIdx < 0)
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleDuplicateRow,
					SocialContractIds.ScheduleRowProposal,
					new ScheduleRowProposal(
						index, ScheduleRowAction.Duplicate, sourceTimetableIdx));
			}

		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.RemoveTimetableRow))]
		public static class RemoveTimetableRowPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance, GameObject row)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out _, out int index))
					return false;
				int timetableIndex = __instance.timetableRows?.IndexOf(row) ?? -1;
				if (timetableIndex < 0)
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleRemoveRow,
					SocialContractIds.ScheduleRowProposal,
					new ScheduleRowProposal(
						index, ScheduleRowAction.Delete, timetableIndex));
			}

		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.OnNameChanged))]
		public static class OnNameChangedPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance, string newName)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out _, out int index) ||
				    string.IsNullOrWhiteSpace(newName))
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleName,
					SocialContractIds.ScheduleDetailsProposal,
					new ScheduleDetailsProposal(
						index, ScheduleDetailsKind.Name, newName, false));
			}

		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.OnAlarmClicked))]
		public static class OnAlarmClickedPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out Schedule schedule, out int index))
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleAlarm,
					SocialContractIds.ScheduleDetailsProposal,
					new ScheduleDetailsProposal(
						index,
						ScheduleDetailsKind.AlarmState,
						string.Empty,
						!schedule.alarmActivated));
			}

		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.PaintBlock))]
		public static class PaintBlockPatch
		{
			public static bool Prefix(
				ScheduleScreenEntry __instance,
				ScheduleBlockButton blockButton,
				ref bool __result)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetPaintProposal(
						__instance, blockButton, out ScheduleBlockProposal proposal))
				{
					__result = false;
					return false;
				}
				bool runOriginal = SocialProposalSubmission.ShouldRunOriginal(
					bindings.SchedulePaint,
					SocialContractIds.ScheduleBlockProposal,
					proposal);
				if (!runOriginal)
					__result = true;
				return runOriginal;
			}

		}

		[HarmonyPatch(typeof(ScheduleScreenEntry), nameof(ScheduleScreenEntry.OnResetClicked))]
		public static class OnResetClickedPatch
		{
			public static bool Prefix(ScheduleScreenEntry __instance)
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				if (!TryGetSchedule(__instance, out _, out int index))
					return false;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleReset,
					SocialContractIds.ScheduleRowProposal,
					new ScheduleRowProposal(index, ScheduleRowAction.ResetDefault, 0));
			}

		}

		private static bool RequestDeleteOrRun(
			ScheduleScreenEntry entry,
			bool fromDeleteClick)
		{
			using var _ = Profiler.Scope();
			if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
					out SocialHarmonyIngressBindings bindings))
				return true;
			if (!TryGetSchedule(entry, out _, out int index))
				return false;
			return SocialProposalSubmission.ShouldRunOriginal(
				fromDeleteClick ? bindings.ScheduleDeleteClick : bindings.ScheduleDelete,
				SocialContractIds.ScheduleDeleteProposal,
				new ScheduleDeleteProposal(index));
		}

		private static bool TryGetPaintProposal(
			ScheduleScreenEntry entry,
			ScheduleBlockButton blockButton,
			out ScheduleBlockProposal proposal)
		{
			proposal = null;
			if (!TryGetSchedule(entry, out Schedule schedule, out int scheduleIndex) ||
			    blockButton == null || ScheduleScreen.Instance == null)
				return false;
			ScheduleGroup group = Db.Get().ScheduleGroups.resources.Find(
				item => item.Id == ScheduleScreen.Instance.SelectedPaint);
			if (group == null)
				return false;

			foreach (var pair in entry.blockButtonsByTimetableRow)
			{
				for (int i = 0; i < pair.Value.Count; i++)
				{
					if (!object.ReferenceEquals(pair.Value[i], blockButton))
						continue;
					int row = entry.timetableRows.IndexOf(pair.Key);
					int blockIndex = row * BlocksPerTimetable + i;
					if (row < 0 || blockIndex < 0 || blockIndex >= schedule.blocks.Count ||
					    schedule.blocks[blockIndex].GroupId == group.Id)
						return false;
					proposal = new ScheduleBlockProposal(scheduleIndex, blockIndex, group.Id);
					return true;
				}
			}
			return false;
		}

		private static bool TryGetSchedule(
			ScheduleScreenEntry entry,
			out Schedule schedule,
			out int scheduleIndex)
		{
			schedule = entry?.schedule;
			scheduleIndex = schedule?.GetScheduleIndex() ?? -1;
			return schedule != null && scheduleIndex >= 0;
		}

	}
}
