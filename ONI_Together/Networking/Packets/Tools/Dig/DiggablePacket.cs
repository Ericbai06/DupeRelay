using System;
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Dig
{
    public class DiggablePacket : IPacket, ICellRangeProposalPacket
    {
        private int Cell;
        private int AnimationDelay;
        private PrioritySetting Priority;

        public int WorldId { get; private set; } = -1;
        public int CellStart { get; private set; } = -1;
        public int CellEnd { get; private set; } = -1;
        internal int TargetCell => Cell;
        internal int CapturedAnimationDelay => AnimationDelay;
        internal PrioritySetting CapturedPriority => Priority;

        public DiggablePacket() { }

        public DiggablePacket(int cell, int animationDelay)
        {
            using var _ = Profiler.Scope();
            Cell = cell;
            AnimationDelay = animationDelay;
        }

        internal void SetCellRangeTarget(int worldId, int cellStart, int cellEnd)
        {
            DragToolPacket.ValidateCellRangeTarget(worldId, cellStart, cellEnd);
            WorldId = worldId;
            CellStart = cellStart;
            CellEnd = cellEnd;
        }

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            if (ToolMenu.Instance?.PriorityScreen != null)
                Priority = ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority();
            ValidatePayloadTarget();
            DragToolPacket.ValidateCellRangeTarget(WorldId, CellStart, CellEnd);
            writer.Write(WorldId);
            writer.Write(CellStart);
            writer.Write(CellEnd);
            writer.Write(Cell);
            writer.Write(AnimationDelay);
            writer.Write((int)Priority.priority_class);
            writer.Write(Priority.priority_value);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            WorldId = reader.ReadInt32();
            CellStart = reader.ReadInt32();
            CellEnd = reader.ReadInt32();
            DragToolPacket.ValidateCellRangeTarget(WorldId, CellStart, CellEnd);
            Cell = reader.ReadInt32();
            AnimationDelay = reader.ReadInt32();
            Priority = new PrioritySetting(
                (PriorityScreen.PriorityClass)reader.ReadInt32(), reader.ReadInt32());
            ValidatePayloadTarget();
        }

        public void OnDispatched()
            => throw new InvalidOperationException(
                "DiggablePacket is a decoder-only legacy proposal packet.");

        private void ValidatePayloadTarget()
        {
            if (!DragToolPacket.TryCaptureCellRange(Cell, Cell, out CellRangeProposalTarget target)
                || !DragToolPacket.HasCellRange(this, target))
                throw new InvalidDataException(
                    "Dig payload does not match its cell-range proposal target");
        }
    }
}
