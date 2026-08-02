using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Build
{
	[HarmonyPatch(typeof(BaseUtilityBuildTool), nameof(BaseUtilityBuildTool.BuildPath))]
	public static class UtilityBuildToolPatch
	{
		static bool Prefix(BaseUtilityBuildTool __instance)
		{
			using var _ = Profiler.Scope();
			return ToolProposalSubmission.ShouldRunOriginal(
				() => TryCapture(__instance, out BuildProposal proposal)
					? proposal
					: null,
				utilityBuild: true);
		}

		internal static bool TryCapture(
			BaseUtilityBuildTool tool,
			out BuildProposal proposal)
		{
			proposal = null;
			int worldId = ClusterManager.Instance?.activeWorldId ?? -1;
			if (tool?.def == null || tool.path == null || tool.path.Count == 0
				|| tool.selectedElements == null || tool.selectedElements.Count == 0
				|| worldId < 0)
				return false;

			int[] cells = tool.path.Select(node => node.cell).ToArray();
			if (cells.Distinct().Count() != cells.Length
				|| cells.Any(cell => !Grid.IsValidCell(cell)
					|| !Grid.IsVisible(cell) || Grid.WorldIdx[cell] != worldId))
				return false;

			PrioritySetting priority = PlanScreen.Instance != null
				? PlanScreen.Instance.GetBuildingPriority()
				: new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);
			proposal = new BuildProposal(
				worldId,
				cells,
				BuildOrientation.Neutral,
				tool.def.PrefabID,
				tool.selectedElements.Select(tag => tag.ToString()),
				tool.facadeID,
				(int)priority.priority_class,
				priority.priority_value);
			return true;
		}
	}
}
