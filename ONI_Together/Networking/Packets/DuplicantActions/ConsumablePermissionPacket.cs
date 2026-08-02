using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DuplicantActions
{
	public abstract class ConsumablePermissionPacket : IPacket, IClientRelayable
	{
		public string ConsumableId = string.Empty;
		public TableScreen.ResultValues NewValue;

		public abstract SyncTargetId ProposalTarget { get; }

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid consumable permission request");
			SerializeTarget(writer);
			writer.Write(ConsumableId);
			writer.Write((int)NewValue);
		}

		public void Deserialize(BinaryReader reader)
		{
			DeserializeTarget(reader);
			ConsumableId = reader.ReadString();
			NewValue = (TableScreen.ResultValues)reader.ReadInt32();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid consumable permission request");
		}

		public void OnDispatched() => throw new System.InvalidOperationException(
			"Legacy consumable packets must enter through the named proposal decoder.");

		protected abstract bool IsTargetWireValid();
		protected abstract void SerializeTarget(BinaryWriter writer);
		protected abstract void DeserializeTarget(BinaryReader reader);

		private bool IsWireValid()
			=> !string.IsNullOrEmpty(ConsumableId) && IsTargetWireValid();
	}

	public sealed class ConsumableDefaultPermissionPacket : ConsumablePermissionPacket
	{
		public override SyncTargetId ProposalTarget => SyncTargetId.Global();

		protected override bool IsTargetWireValid() => true;
		protected override void SerializeTarget(BinaryWriter writer) { }
		protected override void DeserializeTarget(BinaryReader reader) { }

	}

	public sealed class ConsumableMinionPermissionPacket : ConsumablePermissionPacket
	{
		public int WorldId;
		public long NetId;
		public long LifecycleRevision;
		public int StablePrefabHash;

		public override SyncTargetId ProposalTarget => SyncTargetId.Entity(
			WorldId, NetId, LifecycleRevision, StablePrefabHash);

		protected override bool IsTargetWireValid()
			=> WorldId >= 0 && NetId > 0 && LifecycleRevision > 0 && StablePrefabHash != 0;

		protected override void SerializeTarget(BinaryWriter writer)
		{
			writer.Write(WorldId);
			writer.Write(NetId);
			writer.Write(LifecycleRevision);
			writer.Write(StablePrefabHash);
		}

		protected override void DeserializeTarget(BinaryReader reader)
		{
			WorldId = reader.ReadInt32();
			NetId = reader.ReadInt64();
			LifecycleRevision = reader.ReadInt64();
			StablePrefabHash = reader.ReadInt32();
		}

	}
}
