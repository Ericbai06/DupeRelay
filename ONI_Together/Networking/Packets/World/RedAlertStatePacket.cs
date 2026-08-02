using System.IO;
using ONI_Together.Networking.Packets.Architecture;

namespace ONI_Together.Networking.Packets.World
{
	public class RedAlertStatePacket : IPacket
	{
		public int ActiveWorldID;
		public bool IsRedAlert;

		public void Serialize(BinaryWriter writer)
		{
			writer.Write(ActiveWorldID);
			writer.Write(IsRedAlert);
		}

		public void Deserialize(BinaryReader reader)
		{
			int worldId = reader.ReadInt32();
			bool isRedAlert = reader.ReadBoolean();
			if (worldId < 0)
				throw new InvalidDataException("Invalid red-alert command");
			ActiveWorldID = worldId;
			IsRedAlert = isRedAlert;
		}

		public void OnDispatched()
			=> throw new InvalidDataException(
				"Red-alert packet is named legacy proposal ingress only.");
	}
}
