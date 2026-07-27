using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.SpacedOut;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.SpacedOut
{
	public sealed class SetLockerRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int TargetNetId;
		public bool ExpectedPending;
		public bool DesiredPending;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid set locker request");
			writer.Write(TargetNetId);
			writer.Write(ExpectedPending);
			writer.Write(DesiredPending);
		}

		public void Deserialize(BinaryReader reader)
		{
			TargetNetId = reader.ReadInt32();
			ExpectedPending = reader.ReadBoolean();
			DesiredPending = reader.ReadBoolean();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid set locker request");
		}

		public void OnDispatched()
		{
			if (ShouldAccept(PacketHandler.CurrentContext))
				SetLockerSync.TrySetPending(TargetNetId, ExpectedPending, DesiredPending);
		}

		internal bool IsWireValid()
			=> TargetNetId != 0 && ExpectedPending != DesiredPending;

		internal static bool ShouldAccept(DispatchContext context)
			=> context.IsDeterministicCommand;
	}

}
