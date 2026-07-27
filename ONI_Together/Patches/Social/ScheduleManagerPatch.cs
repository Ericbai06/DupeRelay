using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Social;
using Shared.Profiling;

namespace ONI_Together.Patches.Social
{
	public static class SchedulePatch
	{
		[HarmonyPatch(typeof(ScheduleScreen), nameof(ScheduleScreen.OnAddScheduleClick))]
		public static class OnAddScheduleClickPatch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.InSession)
					return true;
				if (ScheduleSyncCoordinator.IsApplyingCommand)
					return true;
				if (!ScheduleSyncCoordinator.CanAddSchedule())
					return false;

				ScheduleSyncCoordinator.SubmitCommand(new ScheduleAddPacket
				{
					Duplicated = false,
					SourceScheduleIndex = -1
				});
				return false;
			}
		}
	}
}
