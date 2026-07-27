using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicCoroutineReadyPacket : IPacket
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
			DispatchContext context = PacketHandler.CurrentContext;
			if (!MultiplayerSession.IsTransportHost
			    || context.SenderIsHost
			    || MultiplayerSession.GetPlayer(context.SenderId)
				    ?.ProtocolVerified != true)
				return;
			DeterministicGameplayCoroutineScheduler.AcceptReady(
				context.SenderId, _sequence);
		}

		internal static void Submit(ulong sequence)
		{
			var packet = new DeterministicCoroutineReadyPacket
			{
				_sequence = sequence,
			};
			if (!PacketSender.SendToHost(
				    packet, PacketSendMode.ReliableImmediate))
				throw new InvalidDataException(
					"Failed to report deterministic coroutine readiness");
		}
	}
}
