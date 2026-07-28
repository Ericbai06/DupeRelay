using System;

namespace ONI_Together.Networking.Determinism
{
	internal enum CommandAdmissionResult
	{
		Accepted,
		Duplicate,
		LateTick,
		SequenceGap,
		Invalid,
	}

	internal readonly struct DeterministicCommand
	{
		internal long Tick { get; }
		internal ulong Sequence { get; }
		internal ulong SenderId { get; }
		internal int PacketId { get; }
		internal byte[] Payload { get; }
		internal bool ControlOnly { get; }

		internal DeterministicCommand(
			long tick,
			ulong sequence,
			ulong senderId,
			int packetId,
			byte[] payload,
			bool controlOnly = false)
		{
			Tick = tick;
			Sequence = sequence;
			SenderId = senderId;
			PacketId = packetId;
			Payload = payload ?? Array.Empty<byte>();
			ControlOnly = controlOnly;
		}
	}
}
