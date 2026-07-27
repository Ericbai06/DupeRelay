using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class HighEnergyParticleDirectionRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int TargetNetId;
		public EightDirection ExpectedDirection;
		public EightDirection DesiredDirection;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid HEP direction request");
			writer.Write(TargetNetId);
			writer.Write((byte)ExpectedDirection);
			writer.Write((byte)DesiredDirection);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			ExpectedDirection = (EightDirection)reader.ReadByte();
			DesiredDirection = (EightDirection)reader.ReadByte();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid HEP direction request");
		}

		public void OnDispatched()
		{
			if (ShouldAccept(PacketHandler.CurrentContext))
				HighEnergyParticleDirectionSync.TryHandleRequest(this);
		}

		internal bool IsWireValid()
			=> TargetNetId != 0 && ExpectedDirection != DesiredDirection &&
			   HighEnergyParticleDirectionSync.IsDirectionValid(ExpectedDirection) &&
			   HighEnergyParticleDirectionSync.IsDirectionValid(DesiredDirection);

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
