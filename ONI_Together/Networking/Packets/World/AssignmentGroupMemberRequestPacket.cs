using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Networking.Packets.World
{
	public sealed class AssignmentGroupMemberRequestPacket : IPacket
	{
		public SyncTargetId ControllerReference;
		public SyncTargetId ProposalTarget => ControllerReference;
		public int Cell;
		public SyncTargetId MinionReference;
		public bool IsMember;

		public void Serialize(BinaryWriter writer) => Write(writer);

		public void Deserialize(BinaryReader reader)
		{
			Read(reader);
			if (!IsWireValid())
				throw new InvalidDataException("Invalid assignment group request");
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"Assignment-group packet ingress has no typed proposal registration.");

		private bool IsWireValid()
			=> ControllerReference?.Scope == CommandScope.Building
			   && MinionReference?.Scope == CommandScope.Entity
			   && WorldLifecycleTargets.IsWireValid(ControllerReference)
			   && WorldLifecycleTargets.IsWireValid(MinionReference)
			   && Cell >= 0 && Cell < AssignmentData.MaxCell;

		private void Write(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid assignment group request");
			WorldLifecycleTargets.Serialize(writer, ControllerReference);
			writer.Write(Cell);
			WorldLifecycleTargets.Serialize(writer, MinionReference);
			writer.Write(IsMember);
		}

		private void Read(BinaryReader reader)
		{
			ControllerReference = WorldLifecycleTargets.Deserialize(reader);
			Cell = reader.ReadInt32();
			MinionReference = WorldLifecycleTargets.Deserialize(reader);
			IsMember = reader.ReadBoolean();
		}
	}
}
