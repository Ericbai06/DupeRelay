using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicDesyncReportPacket : IPacket
	{
		public long Tick;
		public string Reason = string.Empty;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(Tick);
			writer.Write(Reason);
		}

		public void Deserialize(BinaryReader reader)
		{
			Tick = reader.ReadInt64();
			Reason = reader.ReadString();
			Validate();
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (MultiplayerSession.IsTransportHost && !context.SenderIsHost
			    && MultiplayerSession.GetPlayer(context.SenderId)?.ProtocolVerified == true)
				DeterministicSimulation.AcceptRemoteDesync(
					context.SenderId, Tick, Reason);
		}

		private void Validate()
		{
			if (Tick < 0 || string.IsNullOrEmpty(Reason) || Reason.Length > 1024)
				throw new InvalidDataException("Invalid deterministic desync report");
		}
	}

	public sealed class DeterministicSessionDesyncPacket : IPacket, IHostOnlyPacket
	{
		public long Tick;
		public ulong ReporterId;
		public string Reason = string.Empty;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(Tick);
			writer.Write(ReporterId);
			writer.Write(Reason);
		}

		public void Deserialize(BinaryReader reader)
		{
			Tick = reader.ReadInt64();
			ReporterId = reader.ReadUInt64();
			Reason = reader.ReadString();
			Validate();
		}

		public void OnDispatched()
		{
			if (PacketHandler.CurrentContext.SenderIsHost)
				DeterministicSimulation.AcceptSessionDesync(
					ReporterId, Tick, Reason);
		}

		private void Validate()
		{
			if (Tick < 0 || ReporterId == 0
			    || string.IsNullOrEmpty(Reason) || Reason.Length > 1024)
				throw new InvalidDataException("Invalid deterministic session desync");
		}
	}
}
