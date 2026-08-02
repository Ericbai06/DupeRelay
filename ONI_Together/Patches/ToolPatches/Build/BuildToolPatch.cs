using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Patches.ToolPatches;
using Shared.Profiling;

namespace ONI_Together.Patches.ToolPatches.Build
{
	[HarmonyPatch(typeof(BuildTool), nameof(BuildTool.TryBuild), new[] { typeof(int) })]
	public static class BuildToolPatch
	{
		static bool Prefix(BuildTool __instance, int cell)
		{
			using var _ = Profiler.Scope();
				bool runOriginal = ToolProposalSubmission.ShouldRunOriginal(
					() => CanIssueClientProposal(__instance, cell)
						&& TryCapture(__instance, cell, out BuildProposal proposal)
						? proposal
						: null);
			if (!runOriginal)
				AdvanceClientToolState(__instance, cell);
			return runOriginal;
		}

		internal static bool TryCapture(
			BuildTool tool,
			int cell,
			out BuildProposal proposal)
		{
			proposal = null;
			int worldId = ClusterManager.Instance?.activeWorldId ?? -1;
			if (tool?.def == null || tool.selectedElements == null
				|| tool.selectedElements.Count == 0 || worldId < 0
				|| !Grid.IsValidCell(cell) || !Grid.IsVisible(cell)
				|| Grid.WorldIdx[cell] != worldId)
				return false;

			PrioritySetting priority = PlanScreen.Instance != null
				? PlanScreen.Instance.GetBuildingPriority()
				: new PrioritySetting(PriorityScreen.PriorityClass.basic, 5);
			proposal = new BuildProposal(
				worldId,
				new[] { cell },
				new BuildOrientation((int)tool.GetBuildingOrientation),
				tool.def.PrefabID,
				tool.selectedElements.Select(tag => tag.ToString()),
				tool.facadeID,
				(int)priority.priority_class,
				priority.priority_value);
			return true;
		}

		private static bool CanIssueClientProposal(BuildTool tool, int cell)
		{
			if (tool?.def == null || tool.visualizer == null || tool.selectedElements == null
				|| !Grid.IsValidCell(cell) || !Grid.IsVisible(cell))
				return false;
			if (cell == tool.lastDragCell && tool.buildingOrientation == tool.lastDragOrientation)
				return false;
			bool positionBound = tool.def.BuildingComplete.GetComponent<LogicPorts>() != null
				|| tool.def.BuildingComplete.GetComponent<LogicGateBase>() != null;
			return !positionBound || Grid.PosToCell(tool.visualizer) == cell;
		}

		private static void AdvanceClientToolState(BuildTool tool, int cell)
		{
			tool.lastDragCell = cell;
			tool.lastDragOrientation = tool.buildingOrientation;
			tool.ClearTilePreview();
			if (PlanScreen.Instance != null)
				PlanScreen.Instance.LastSelectedBuildingFacade = tool.facadeID;
		}
	}
}
