using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicTickAckPacket : IPacket
	{
		public long Tick;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(Tick);
		}

		public void Deserialize(BinaryReader reader)
		{
			Tick = reader.ReadInt64();
			Validate();
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!context.SenderIsHost
			    && MultiplayerSession.GetPlayer(context.SenderId)?.ProtocolVerified == true)
				DeterministicSimulation.AcceptClientTickAck(context.SenderId, Tick);
		}

		private void Validate()
		{
			if (Tick < 0)
				throw new InvalidDataException("Invalid deterministic tick acknowledgement");
		}
	}
}
