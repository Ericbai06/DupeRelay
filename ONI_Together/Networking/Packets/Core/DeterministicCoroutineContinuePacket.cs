using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicCoroutineContinuePacket :
		IPacket, IDeterministicGameCommand, IHostOnlyPacket
	{
		private ulong _sequence;

		public void Serialize(BinaryWriter writer)
			=> writer.Write(_sequence);

		public void Deserialize(BinaryReader reader)
		{
			_sequence = reader.ReadUInt64();
			if (_sequence == 0)
				throw new InvalidDataException(
					"Deterministic coroutine sequence must be positive");
		}

		public void OnDispatched()
		{
			if (!PacketHandler.CurrentContext.IsDeterministicCommand)
				return;
			DeterministicGameplayCoroutineScheduler.Continue(_sequence);
		}

		internal static void Submit(ulong sequence)
		{
			var packet = new DeterministicCoroutineContinuePacket
			{
				_sequence = sequence,
			};
			if (!DeterministicSimulation.ScheduleHostCommand(packet))
				throw new InvalidDataException(
					"Failed to schedule deterministic coroutine continuation");
		}
	}
}
