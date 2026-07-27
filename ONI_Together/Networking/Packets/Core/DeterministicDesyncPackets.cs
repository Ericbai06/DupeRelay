using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicDesyncReportPacket : IPacket
	{
		internal DeterministicSyncOpinion Expected;
		internal DeterministicSyncOpinion Actual;
		public string Reason = string.Empty;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			WriteOpinion(writer, Expected);
			WriteOpinion(writer, Actual);
			writer.Write(Reason);
		}

		public void Deserialize(BinaryReader reader)
		{
			Expected = ReadOpinion(reader);
			Actual = ReadOpinion(reader);
			Reason = reader.ReadString();
			Validate();
		}

		public void OnDispatched()
		{
			DispatchContext context = PacketHandler.CurrentContext;
			if (!MultiplayerSession.IsTransportHost || context.SenderIsHost)
				return;
			if (MultiplayerSession.GetPlayer(context.SenderId)?.ProtocolVerified != true)
			{
				NetworkConfig.TransportServer?.KickClient(context.SenderId);
				return;
			}
			DeterministicSimulation.AcceptRemoteDesync(
				context.SenderId, Expected, Actual, Reason);
		}

		private void Validate()
		{
			if (!IsValidOpinion(Expected) || !IsValidOpinion(Actual)
			    || Actual.Tick != Expected.Tick
			    || string.IsNullOrEmpty(Reason) || Reason.Length > 1024)
				throw new InvalidDataException("Invalid deterministic desync report");
		}

		private static bool IsValidOpinion(DeterministicSyncOpinion opinion)
			=> opinion.Tick > 0 && opinion.RandomStateHash != 0
			   && opinion.DeltaTime
			   == DeterministicSimulation.ProtocolSimulationDeltaTime;

		private static void WriteOpinion(
			BinaryWriter writer, DeterministicSyncOpinion opinion)
		{
			writer.Write(opinion.Tick);
			writer.Write(opinion.CommandSequence);
			writer.Write(opinion.RandomStateHash);
			writer.Write(opinion.DeltaTime);
			writer.Write(opinion.StateHashes != null);
			opinion.StateHashes?.Serialize(writer);
		}

		private static DeterministicSyncOpinion ReadOpinion(BinaryReader reader)
		{
			long tick = reader.ReadInt64();
			ulong sequence = reader.ReadUInt64();
			ulong randomHash = reader.ReadUInt64();
			float deltaTime = reader.ReadSingle();
			ProductionStateHashes hashes = reader.ReadBoolean()
				? ProductionStateHashes.Deserialize(reader)
				: null;
			return new DeterministicSyncOpinion(
				tick, sequence, randomHash, deltaTime, hashes);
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
