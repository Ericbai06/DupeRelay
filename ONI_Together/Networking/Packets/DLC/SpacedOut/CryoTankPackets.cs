using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class CryoTankActivationRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int TargetNetId;

		public void Serialize(BinaryWriter writer)
		{
			if (TargetNetId == 0)
				throw new InvalidDataException("Invalid cryo tank request");
			writer.Write(TargetNetId);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			if (TargetNetId == 0)
				throw new InvalidDataException("Invalid cryo tank request");
		}

		public void OnDispatched()
		{
			if (!ShouldAccept(PacketHandler.CurrentContext) ||
			    !NetworkIdentityRegistry.TryGetComponent(TargetNetId, out CryoTank tank) ||
			    !tank.HasDefrostedFriend())
				return;
			tank.ActivateChore();
		}

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}
}
