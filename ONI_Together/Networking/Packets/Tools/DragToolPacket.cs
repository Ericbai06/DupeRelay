using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Tools
{
	public interface ICellRangeProposalPacket
	{
		int WorldId { get; }
		int CellStart { get; }
		int CellEnd { get; }
	}

	public readonly struct CellRangeProposalTarget
	{
		public int WorldId { get; }
		public int CellStart { get; }
		public int CellEnd { get; }

		internal CellRangeProposalTarget(int worldId, int cellStart, int cellEnd)
		{
			WorldId = worldId;
			CellStart = cellStart;
			CellEnd = cellEnd;
		}
	}

	public abstract class DragToolPacket : IPacket, ICellRangeProposalPacket
	{
		internal const int MaxFilterCount = 256;
		private const int MaxFilterNameLength = 256;

		public enum DragToolMode
		{
			Invalid = -1,
			OnDragTool = 0,
			OnDragComplete = 1
		}

		protected DragToolMode ToolMode = DragToolMode.Invalid;
		protected DragTool ToolInstance;

		private HashSet<string> _currentFilterTargets = [];
		public Vector3 downPos;
		public Vector3 upPos;
		public int cell;
		public int distFromOrigin;
		public int WorldId { get; private set; } = -1;
		public int CellStart { get; private set; } = -1;
		public int CellEnd { get; private set; } = -1;
		protected PrioritySetting Priority;

		internal DragToolMode Mode => ToolMode;
		internal PrioritySetting CapturedPriority => Priority;
		internal IReadOnlyCollection<string> EnabledFilters
			=> _currentFilterTargets.ToArray();

		internal void SetCellRangeTarget(int worldId, int cellStart, int cellEnd)
		{
			ValidateCellRangeTarget(worldId, cellStart, cellEnd);
			WorldId = worldId;
			CellStart = cellStart;
			CellEnd = cellEnd;
		}

		internal static bool TryCaptureCellRange(
			int firstCell, int secondCell, out CellRangeProposalTarget target)
		{
			target = default;
			int cellStart = Math.Min(firstCell, secondCell);
			int cellEnd = Math.Max(firstCell, secondCell);
			if (!Grid.IsValidCell(cellStart) || !Grid.IsValidCell(cellEnd))
				return false;

			int worldId = Grid.WorldIdx[cellStart];
			if (worldId == byte.MaxValue)
				return false;
			for (int candidate = cellStart; candidate <= cellEnd; candidate++)
			{
				if (!Grid.IsValidCell(candidate) || Grid.WorldIdx[candidate] != worldId)
					return false;
			}
			target = new CellRangeProposalTarget(worldId, cellStart, cellEnd);
			return true;
		}

		internal static bool HasCellRange(
			ICellRangeProposalPacket packet, CellRangeProposalTarget target)
			=> packet.WorldId == target.WorldId
				&& packet.CellStart == target.CellStart
				&& packet.CellEnd == target.CellEnd;

		internal static void ValidateCellRangeTarget(
			int worldId, int cellStart, int cellEnd)
		{
			if (!TryCaptureCellRange(cellStart, cellEnd, out CellRangeProposalTarget target)
				|| target.WorldId != worldId
				|| target.CellStart != cellStart
				|| target.CellEnd != cellEnd)
				throw new InvalidDataException("Invalid cell-range proposal target");
		}

		public virtual void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateCellRangeTarget(WorldId, CellStart, CellEnd);
			ValidatePayloadTarget();
			writer.Write(WorldId);
			writer.Write(CellStart);
			writer.Write(CellEnd);

			if (ToolMenu.Instance?.PriorityScreen != null)
				Priority = ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority();
			if (ToolInstance is FilteredDragTool filteredTool)
				StoreFilterData(filteredTool);
			if (ToolInstance is FilteredDragTool)
			{
				writer.Write(_currentFilterTargets.Count);
				foreach (string target in _currentFilterTargets)
					writer.Write(target);
			}

			switch (ToolMode)
			{
				case DragToolMode.OnDragTool:
					writer.Write(cell);
					writer.Write(distFromOrigin);
					break;
				case DragToolMode.OnDragComplete:
					writer.Write(downPos.x); writer.Write(downPos.y); writer.Write(downPos.z);
					writer.Write(upPos.x); writer.Write(upPos.y); writer.Write(upPos.z);
					break;
				default:
					throw new InvalidDataException("Invalid drag tool mode");
			}

			writer.Write((int)Priority.priority_class);
			writer.Write(Priority.priority_value);
		}

		public virtual void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			WorldId = reader.ReadInt32();
			CellStart = reader.ReadInt32();
			CellEnd = reader.ReadInt32();
			ValidateCellRangeTarget(WorldId, CellStart, CellEnd);

			if (ToolInstance is FilteredDragTool)
			{
				int count = reader.ReadInt32();
				if (count < 0 || count > MaxFilterCount)
					throw new InvalidDataException("Invalid drag tool filter count");
				_currentFilterTargets = new HashSet<string>(count);
				for (int index = 0; index < count; index++)
				{
					string filter = reader.ReadString();
					if (filter.Length > MaxFilterNameLength)
						throw new InvalidDataException("Drag tool filter name is too long");
					_currentFilterTargets.Add(filter);
				}
			}

			switch (ToolMode)
			{
				case DragToolMode.OnDragTool:
					cell = reader.ReadInt32();
					distFromOrigin = reader.ReadInt32();
					break;
				case DragToolMode.OnDragComplete:
					downPos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
					upPos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
					break;
				default:
					throw new InvalidDataException("Invalid drag tool mode");
			}

			Priority = new PrioritySetting(
				(PriorityScreen.PriorityClass)reader.ReadInt32(), reader.ReadInt32());
			ValidatePayloadTarget();
		}

		public virtual void OnDispatched()
			=> throw new InvalidOperationException(
				"DragToolPacket is a decoder-only legacy proposal packet.");

		private void ValidatePayloadTarget()
		{
			int firstCell;
			int secondCell;
			switch (ToolMode)
			{
				case DragToolMode.OnDragTool:
					firstCell = cell;
					secondCell = cell;
					break;
				case DragToolMode.OnDragComplete:
					firstCell = Grid.PosToCell(downPos);
					secondCell = Grid.PosToCell(upPos);
					break;
				default:
					throw new InvalidDataException("Invalid drag tool mode");
			}

			if (!TryCaptureCellRange(firstCell, secondCell, out CellRangeProposalTarget target)
				|| !HasCellRange(this, target))
				throw new InvalidDataException(
					"Drag payload does not match its cell-range proposal target");
		}

		private void StoreFilterData(FilteredDragTool tool)
		{
			foreach (var toggle in tool.currentFilters)
				if (toggle.state == ToolParameterMenu.ToggleState.On)
					_currentFilterTargets.Add(toggle.name);
		}
	}
}
