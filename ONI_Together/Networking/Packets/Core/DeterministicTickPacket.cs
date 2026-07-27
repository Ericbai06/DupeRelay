using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicTickPacket : IPacket, IHostOnlyPacket
	{
		public long Tick;
		public ulong CommandSequence;
		public ulong RandomStateHash;
		public float DeltaTime;
		public ProductionStateHashes StateHashes;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(Tick);
			writer.Write(CommandSequence);
			writer.Write(RandomStateHash);
			writer.Write(DeltaTime);
			writer.Write(StateHashes != null);
			StateHashes?.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			Tick = reader.ReadInt64();
			CommandSequence = reader.ReadUInt64();
			RandomStateHash = reader.ReadUInt64();
			DeltaTime = reader.ReadSingle();
			if (reader.ReadBoolean())
				StateHashes = ProductionStateHashes.Deserialize(reader);
			Validate();
		}

		public void OnDispatched()
		{
			if (!PacketHandler.CurrentContext.SenderIsHost)
				return;
			DeterministicSimulation.ObserveHostOpinion(new DeterministicSyncOpinion(
					Tick, CommandSequence, RandomStateHash, DeltaTime, StateHashes));
		}

		private void Validate()
		{
			if (Tick <= 0 || RandomStateHash == 0 || float.IsNaN(DeltaTime)
			    || float.IsInfinity(DeltaTime) || DeltaTime < 0f || DeltaTime > 0.2f)
				throw new InvalidDataException("Invalid deterministic tick opinion");
		}
	}
}
