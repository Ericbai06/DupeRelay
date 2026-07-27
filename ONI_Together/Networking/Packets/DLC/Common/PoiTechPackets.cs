using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.Common;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Common
{
	public enum PoiTechRequestKind : byte
	{
		SetPendingChore,
		AcknowledgeNotification
	}

	public sealed class PoiTechRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int TargetNetId;
		public PoiTechRequestKind Kind;
		public bool ExpectedValue;
		public bool DesiredValue;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid POI tech request");
			writer.Write(TargetNetId);
			writer.Write((byte)Kind);
			writer.Write(ExpectedValue);
			writer.Write(DesiredValue);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			Kind = (PoiTechRequestKind)reader.ReadByte();
			ExpectedValue = reader.ReadBoolean();
			DesiredValue = reader.ReadBoolean();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid POI tech request");
		}

		public void OnDispatched()
		{
			if (ShouldAccept(PacketHandler.CurrentContext))
				PoiTechSync.TryApplyRequest(this);
		}

		internal bool IsWireValid()
			=> TargetNetId != 0 && Kind <= PoiTechRequestKind.AcknowledgeNotification &&
			   ExpectedValue != DesiredValue &&
			   (Kind != PoiTechRequestKind.AcknowledgeNotification ||
			    (!ExpectedValue && DesiredValue));

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}
}
