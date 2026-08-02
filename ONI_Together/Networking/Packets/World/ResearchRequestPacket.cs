using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.World
{
	public sealed class ResearchRequestPacket : IPacket
	{
		public string TechId = string.Empty;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid research request");
			ResearchSyncProtocol.WriteId(writer, TechId, ResearchSyncProtocol.MaxTechIdLength);
		}

		public void Deserialize(BinaryReader reader)
		{
			TechId = ResearchSyncProtocol.ReadId(reader, ResearchSyncProtocol.MaxTechIdLength);
			if (!IsWireValid())
				throw new InvalidDataException("Invalid research request");
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"Research packet is named legacy proposal ingress only.");

		internal bool IsWireValid()
			=> !string.IsNullOrEmpty(TechId)
			   && TechId.Length <= ResearchSyncProtocol.MaxTechIdLength;
	}
}
