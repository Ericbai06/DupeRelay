using System;
using System.IO;
using Shared.Interfaces.Networking;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Networking.Packets.World
{
	public enum AssignmentAssigneeKind : byte
	{
		None,
		Entity,
		Group,
		Room
	}

	public sealed class AssignmentData
	{
		internal const int MaxCell = 4 * 1024 * 1024;
		internal const int MaxGroupIdLength = 256;
		internal const int MaxSlotIdLength = 256;

		public SyncTargetId TargetReference;
		public SyncTargetId ProposalTarget => TargetReference;
		public int Cell;
		public AssignmentAssigneeKind AssigneeKind;
		public SyncTargetId AssigneeReference;
		public string GroupId = "";
		public string SlotId = "";

		internal bool IsWireValid()
		{
			if (!WorldLifecycleTargets.IsWireValid(TargetReference)
			    || Cell < 0 || Cell >= MaxCell ||
			    AssigneeKind > AssignmentAssigneeKind.Room || GroupId == null || SlotId == null ||
			    SlotId.Length > MaxSlotIdLength)
				return false;
			return AssigneeKind switch
			{
				AssignmentAssigneeKind.None => AssigneeReference == null && GroupId.Length == 0 && SlotId.Length == 0,
				AssignmentAssigneeKind.Entity => WorldLifecycleTargets.IsWireValid(AssigneeReference)
				                                 && AssigneeReference.Scope == CommandScope.Entity && GroupId.Length == 0,
				AssignmentAssigneeKind.Group => AssigneeReference == null && GroupId.Length > 0 &&
				                                GroupId.Length <= MaxGroupIdLength && SlotId.Length == 0,
				AssignmentAssigneeKind.Room => AssigneeReference == null && GroupId.Length == 0 && SlotId.Length == 0,
				_ => false
			};
		}

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid assignment state");
			WorldLifecycleTargets.Serialize(writer, TargetReference);
			writer.Write(Cell);
			writer.Write((byte)AssigneeKind);
			WorldLifecycleTargets.SerializeOptional(writer, AssigneeReference);
			writer.Write(GroupId);
			writer.Write(SlotId);
		}

		internal static AssignmentData Deserialize(BinaryReader reader)
		{
			var data = new AssignmentData
			{
				TargetReference = WorldLifecycleTargets.Deserialize(reader),
				Cell = reader.ReadInt32(),
				AssigneeKind = (AssignmentAssigneeKind)reader.ReadByte(),
				AssigneeReference = WorldLifecycleTargets.DeserializeOptional(reader),
				GroupId = reader.ReadString(),
				SlotId = reader.ReadString()
			};
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid assignment state");
			return data;
		}
	}

	public sealed class AssignmentRequestPacket : IPacket
	{
		public AssignmentData Data = new();

		public AssignmentRequestPacket()
		{
		}

		internal AssignmentRequestPacket(AssignmentData data) => Data = data;

		public void Serialize(BinaryWriter writer) => Data.Serialize(writer);
		public void Deserialize(BinaryReader reader) => Data = AssignmentData.Deserialize(reader);

		public void OnDispatched()
			=> throw new InvalidOperationException(
				"Assignment packets are named legacy proposal ingress only.");
	}

}
