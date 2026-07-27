using System;
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.Bionics;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Bionic
{
	public sealed class BionicAssignmentData
	{
		public int UpgradeNetId;
		public bool HasAssignee;
		public int AssigneeNetId;

		internal bool IsWireValid()
			=> UpgradeNetId != 0 && (!HasAssignee || AssigneeNetId != 0);

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid bionic assignment");
			writer.Write(UpgradeNetId);
			writer.Write(HasAssignee);
			writer.Write(AssigneeNetId);
		}

		internal static BionicAssignmentData Deserialize(BinaryReader reader)
		{
			var data = new BionicAssignmentData
			{
				UpgradeNetId = reader.ReadInt32(),
				HasAssignee = reader.ReadBoolean(),
				AssigneeNetId = reader.ReadInt32()
			};
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid bionic assignment");
			return data;
		}
	}

	public sealed class BionicAssignmentRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public BionicAssignmentData Data = new();

		public BionicAssignmentRequestPacket()
		{
		}

		internal BionicAssignmentRequestPacket(BionicAssignmentData data) => Data = data;

		public void Serialize(BinaryWriter writer) => Data.Serialize(writer);
		public void Deserialize(BinaryReader reader) => Data = BionicAssignmentData.Deserialize(reader);

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			bool protocolVerified = PacketHandler.IsVerifiedCommandSender(context);
			if (ShouldAccept(context, protocolVerified))
				BionicUpgradeAssignmentSync.TryApply(Data);
		}

		internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
	}

}
