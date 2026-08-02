using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;

namespace ONI_Together.Networking.Packets.Social
{
	public sealed class ScheduleAssignmentPacket : IPacket, IClientRelayable
	{
		public ulong ClientRequestId;
		public long BaseRevision;
		public int MinionWorldId;
		public long MinionNetId;
		public long MinionLifecycleRevision;
		public int MinionStablePrefabHash;
		public int ScheduleIndex;

		public SyncTargetId ProposalTarget => MinionTarget;
		public SyncTargetId MinionTarget => SyncTargetId.Entity(
			MinionWorldId, MinionNetId, MinionLifecycleRevision,
			MinionStablePrefabHash);

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid schedule assignment request");
			writer.Write(ClientRequestId);
			writer.Write(BaseRevision);
			writer.Write(MinionWorldId);
			writer.Write(MinionNetId);
			writer.Write(MinionLifecycleRevision);
			writer.Write(MinionStablePrefabHash);
			writer.Write(ScheduleIndex);
		}

		public void Deserialize(BinaryReader reader)
		{
			ClientRequestId = reader.ReadUInt64();
			BaseRevision = reader.ReadInt64();
			MinionWorldId = reader.ReadInt32();
			MinionNetId = reader.ReadInt64();
			MinionLifecycleRevision = reader.ReadInt64();
			MinionStablePrefabHash = reader.ReadInt32();
			ScheduleIndex = reader.ReadInt32();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid schedule assignment request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy schedule packets must enter through the named proposal decoder.");

		internal bool IsWireValid()
			=> ClientRequestId != 0 && BaseRevision >= 0
			   && MinionWorldId >= 0 && MinionNetId > 0
			   && MinionLifecycleRevision > 0 && MinionStablePrefabHash != 0 &&
			   ScheduleIndex >= 0 && ScheduleIndex < ScheduleSyncProtocol.MaxSchedules;
	}
}
