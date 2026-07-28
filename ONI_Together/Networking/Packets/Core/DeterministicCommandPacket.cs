using System;
using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicCommandPacket : IPacket, IHostOnlyPacket
	{
		public const int MaxPayloadBytes = 1024 * 1024;

		public long Tick;
		public ulong Sequence;
		public ulong SenderId;
		public int PacketId;
		public byte[] Payload = Array.Empty<byte>();
		public bool ControlOnly;

		public DeterministicCommandPacket()
		{
		}

		internal DeterministicCommandPacket(DeterministicCommand command)
		{
			Tick = command.Tick;
			Sequence = command.Sequence;
			SenderId = command.SenderId;
			PacketId = command.PacketId;
			Payload = command.Payload;
			ControlOnly = command.ControlOnly;
		}

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(Tick);
			writer.Write(Sequence);
			writer.Write(SenderId);
			writer.Write(PacketId);
			writer.Write(Payload.Length);
			writer.Write(Payload);
			writer.Write(ControlOnly);
		}

		public void Deserialize(BinaryReader reader)
		{
			Tick = reader.ReadInt64();
			Sequence = reader.ReadUInt64();
			SenderId = reader.ReadUInt64();
			PacketId = reader.ReadInt32();
			int length = reader.ReadInt32();
			if (length < 0 || length > MaxPayloadBytes)
				throw new InvalidDataException("Invalid deterministic command payload length");
			Payload = reader.ReadBytes(length);
			if (Payload.Length != length)
				throw new EndOfStreamException("Deterministic command payload is truncated");
			try
			{
				ControlOnly = reader.ReadBoolean();
			}
			catch (EndOfStreamException exception)
			{
				throw new InvalidDataException(
					"Deterministic command control flag is truncated", exception);
			}
			Validate();
		}

		public void OnDispatched()
		{
			if (!PacketHandler.CurrentContext.SenderIsHost)
				return;
			DeterministicSimulation.AcceptCommand(ToCommand());
		}

		internal DeterministicCommand ToCommand()
			=> new(Tick, Sequence, SenderId, PacketId, Payload, ControlOnly);

		private void Validate()
		{
			if (Tick < 0 || Sequence == 0 || SenderId == 0
			    || !PacketRegistry.HasRegisteredPacket(PacketId)
			    || Payload == null || Payload.Length > MaxPayloadBytes)
				throw new InvalidDataException("Invalid deterministic command");
		}
	}
}
