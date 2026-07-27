using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.Bionic;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Bionic
{
	public sealed class RemoteWorkerDockSelectionRequestPacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public int TerminalNetId;
		public int ExpectedDockNetId;
		public int DesiredDockNetId;

		public void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid remote worker dock selection request");
			writer.Write(TerminalNetId);
			writer.Write(ExpectedDockNetId);
			writer.Write(DesiredDockNetId);
		}

		public void Deserialize(BinaryReader reader)
		{
			TerminalNetId = reader.ReadInt32();
			ExpectedDockNetId = reader.ReadInt32();
			DesiredDockNetId = reader.ReadInt32();
			if (!IsWireValid())
				throw new InvalidDataException("Invalid remote worker dock selection request");
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (ShouldAccept(context, PacketHandler.IsVerifiedCommandSender(context)))
				RemoteWorkerDockSelectionSync.TryApplyRequest(this);
		}

		internal bool IsWireValid()
			=> TerminalNetId != 0 && ExpectedDockNetId != DesiredDockNetId &&
			   TerminalNetId != ExpectedDockNetId && TerminalNetId != DesiredDockNetId;

		internal static bool ShouldAccept(DispatchContext context, bool protocolVerified)
			=> context.IsDeterministicCommand && protocolVerified;
	}
}
