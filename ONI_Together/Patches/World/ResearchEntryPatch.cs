using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(ResearchEntry), "OnResearchClicked")]
	public static class ResearchEntryPatch
	{
		public static bool Prefix(ResearchEntry __instance)
		{
			using var _ = Profiler.Scope();

			if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var ignoredBindings))
				return true;
			var targetTech = __instance.targetTech;
			if (targetTech == null)
				return false;
			bool runOriginal = WorldProposalSubmission.SubmitResearch(targetTech.Id);
			if (!runOriginal)
				ONI_Together.Diagnostics.ProductionLog.Log($"[Client] Requested research: {targetTech.Id}");
			return runOriginal;
		}
	}
}
