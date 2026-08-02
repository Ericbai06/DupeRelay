using System;
using System.Collections.Generic;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.Patches.ToolPatches
{
	internal readonly struct CapturedCellRange
	{
		internal int WorldId { get; }
		internal int CellStart { get; }
		internal int CellEnd { get; }

		internal CapturedCellRange(int worldId, int cellStart, int cellEnd)
		{
			WorldId = worldId;
			CellStart = cellStart;
			CellEnd = cellEnd;
		}
	}

	internal static class ToolProposalCapture
	{
		internal static bool TryCaptureCellRange(
			int firstCell,
			int secondCell,
			out CapturedCellRange range)
		{
			range = default;
			int cellStart = Math.Min(firstCell, secondCell);
			int cellEnd = Math.Max(firstCell, secondCell);
			if (!Grid.IsValidCell(cellStart) || !Grid.IsValidCell(cellEnd))
				return false;

			int worldId = Grid.WorldIdx[cellStart];
			if (worldId == byte.MaxValue)
				return false;
			for (int cell = cellStart; cell <= cellEnd; cell++)
				if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != worldId)
					return false;

			range = new CapturedCellRange(worldId, cellStart, cellEnd);
			return true;
		}

		internal static bool TryCaptureCellPosition(
			int cell,
			out WorldPosition position)
		{
			position = default;
			if (!Grid.IsValidCell(cell))
				return false;

			Vector3 nativePosition = Grid.CellToPosCBC(cell, Grid.SceneLayer.Building);
			position = new WorldPosition(
				nativePosition.x,
				nativePosition.y,
				nativePosition.z);
			return true;
		}

		internal static bool TryCapturePriority(out ToolPriority priority)
		{
			priority = null;
			PriorityScreen screen = ToolMenu.Instance?.PriorityScreen;
			if (screen == null)
				return false;

			PrioritySetting selected = screen.GetLastSelectedPriority();
			priority = new ToolPriority(
				(int)selected.priority_class,
				selected.priority_value);
			return true;
		}

		internal static bool IsValidClientPriority(PrioritySetting priority)
		{
			switch (priority.priority_class)
			{
				case PriorityScreen.PriorityClass.basic:
				case PriorityScreen.PriorityClass.high:
					return priority.priority_value >= 1 && priority.priority_value <= 9;
				case PriorityScreen.PriorityClass.topPriority:
					return priority.priority_value == 1;
				default:
					return false;
			}
		}

		internal static bool TryCreateCellRangeProposal(
			CellRangeToolAction action,
			int firstCell,
			int secondCell,
			WorldPosition min,
			WorldPosition max,
			int distanceFromOrigin,
			int animationDelay,
			DragTool tool,
			out CellRangeToolProposal proposal)
		{
			proposal = null;
			if (distanceFromOrigin < 0 || animationDelay < 0
				|| !TryCaptureCellRange(firstCell, secondCell, out CapturedCellRange range)
				|| !TryCapturePriority(out ToolPriority priority))
				return false;

			proposal = new CellRangeToolProposal(
				action,
				range.WorldId,
				range.CellStart,
				range.CellEnd,
				min,
				max,
				distanceFromOrigin,
				animationDelay,
				priority,
				CaptureEnabledFilters(tool));
			return true;
		}

		internal static bool TryCreatePointToolProposal(
			CellRangeToolAction action,
			int cell,
			int distanceFromOrigin,
			int animationDelay,
			DragTool tool,
			out CellRangeToolProposal proposal)
		{
			proposal = null;
			return TryCaptureCellPosition(cell, out WorldPosition position)
				&& TryCreateCellRangeProposal(
					action,
					cell,
					cell,
					position,
					position,
					distanceFromOrigin,
					animationDelay,
					tool,
					out proposal);
		}

		internal static IReadOnlyList<string> CaptureEnabledFilters(DragTool tool)
		{
			if (tool is not FilteredDragTool filteredTool)
				return Array.Empty<string>();

			var filters = new List<string>();
			foreach (var toggle in filteredTool.currentFilters)
				if (toggle.state == ToolParameterMenu.ToggleState.On)
					filters.Add(toggle.name);
			return filters;
		}

		internal static bool TryCaptureLifecycleTarget(
			NetworkIdentity identity,
			CommandScope scope,
			out SyncTargetId target)
		{
			target = null;
			if (identity?.gameObject == null || identity.NetId <= 0
				|| identity.LifecycleRevision <= 0)
				return false;

			int worldId = identity.gameObject.GetMyWorldId();
			int prefabHash = DeterministicEntityRegistry.StablePrefabHash(identity.gameObject);
			if (worldId < 0 || prefabHash == 0)
				return false;

			target = scope switch
			{
				CommandScope.Entity => SyncTargetId.Entity(
					worldId, identity.NetId, (long)identity.LifecycleRevision, prefabHash),
				CommandScope.Building => SyncTargetId.Building(
					worldId, identity.NetId, (long)identity.LifecycleRevision, prefabHash),
				_ => null
			};
			return target != null;
		}

		internal static bool TryCreateBuildingLifecycleProposal(
			NetworkIdentity identity,
			BuildingLifecycleAction action,
			out BuildingLifecycleProposal proposal)
		{
			proposal = null;
			if (!TryCaptureLifecycleTarget(
					identity, CommandScope.Building, out SyncTargetId target))
				return false;

			proposal = new BuildingLifecycleProposal(target, action);
			return true;
		}

		internal static bool TryCreateCopySettingsProposal(
			NetworkIdentity source,
			NetworkIdentity destination,
			out CopySettingsProposal proposal)
		{
			proposal = null;
			if (!TryCaptureLifecycleTarget(
					source, CommandScope.Building, out SyncTargetId sourceTarget)
				|| !TryCaptureLifecycleTarget(
					destination, CommandScope.Building, out SyncTargetId destinationTarget))
				return false;

			proposal = new CopySettingsProposal(sourceTarget, destinationTarget);
			return true;
		}

		internal static bool TryCreateMoveProposal(
			NetworkIdentity identity,
			int destinationCell,
			out MoveProposal proposal)
		{
			proposal = null;
			if (!TryCaptureLifecycleTarget(
					identity, CommandScope.Entity, out SyncTargetId target)
				|| !TryCaptureCellRange(
					destinationCell, destinationCell, out CapturedCellRange destination)
				|| destination.WorldId != target.WorldId)
				return false;

			proposal = new MoveProposal(target, destination.WorldId, destinationCell);
			return true;
		}

		internal static bool TryCreateEntityPriorityProposal(
			NetworkIdentity identity,
			PrioritySetting priority,
			out EntityPriorityProposal proposal)
		{
			proposal = null;
			if (!IsValidClientPriority(priority)
				|| !TryCaptureLifecycleTarget(
					identity, CommandScope.Entity, out SyncTargetId target))
				return false;

			proposal = new EntityPriorityProposal(target, new ToolPriority(
				(int)priority.priority_class, priority.priority_value));
			return true;
		}
	}
}
