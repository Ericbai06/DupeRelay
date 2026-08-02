using System.Collections.Generic;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ScheduleSyncCoordinator
	{
		private static long GetTotalBlockCount()
		{
			long total = 0;
			List<Schedule> schedules = ScheduleManager.Instance?.schedules;
			if (schedules == null)
				return int.MaxValue;
			foreach (Schedule schedule in schedules)
			{
				total += schedule?.blocks?.Count ?? 0;
				if (total > ScheduleSyncProtocol.MaxTotalBlocks)
					return total;
			}
			return total;
		}
	}
}
