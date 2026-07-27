using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(ResearchEntry), "OnResearchClicked")]
	public static class ResearchEntryPatch
	{
		public static bool Prefix(ResearchEntry __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InSession) return true; // Offline, operate normally
			var targetTech = __instance.targetTech;
			if (MultiplayerSession.IsTransportHost)
			{
				if (targetTech != null)
					ResearchSyncCoordinator.TryScheduleHostRequest(targetTech.Id);
				return false;
			}
			if (targetTech != null && ResearchSyncCoordinator.TrySendRequest(targetTech.Id))
				ONI_Together.DebugTools.DebugConsole.Log($"[Client] Requested research: {targetTech.Id}");
			return false;
		}
	}
}
