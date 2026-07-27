using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class TemporalTearRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int OpenerNetId;

		public void Serialize(BinaryWriter writer)
		{
			if (OpenerNetId == 0)
				throw new InvalidDataException("Invalid temporal tear opener");
			writer.Write(OpenerNetId);
		}

		public void Deserialize(BinaryReader reader)
		{
			OpenerNetId = reader.ReadInt32();
			if (OpenerNetId == 0)
				throw new InvalidDataException("Invalid temporal tear opener");
		}

		public void OnDispatched()
		{
			if (ShouldAccept(PacketHandler.CurrentContext))
				TemporalTearSync.TryFire(OpenerNetId);
		}

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
