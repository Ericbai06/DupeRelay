using System;
using System.IO;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Core
{
	internal class HostBroadcastPacket : IPacket
	{
		public const int MaxInnerPacketBytes = 1024 * 1024;

		public HostBroadcastPacket()
		{
		}

		public HostBroadcastPacket(IPacket innerPacket, ulong sender)
		{
			if (innerPacket == null)
				throw new ArgumentNullException(nameof(innerPacket));

			using var _ = Profiler.Scope();
			InnerPacketId = API_Helper.GetHashCode(innerPacket.GetType());
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			innerPacket.Serialize(writer);
			InnerPacketData = stream.ToArray();
			SenderId = sender;
		}

		private int InnerPacketId;
		public ulong SenderId;
		public ulong RequestId;
		private byte[] InnerPacketData = Array.Empty<byte>();

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateEnvelope();
			writer.Write(InnerPacketId);
			writer.Write(SenderId);
			writer.Write(RequestId);
			writer.Write(InnerPacketData.Length);
			writer.Write(InnerPacketData);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			InnerPacketId = reader.ReadInt32();
			SenderId = reader.ReadUInt64();
			RequestId = reader.ReadUInt64();
			int dataLength = reader.ReadInt32();
			if (dataLength < 0 || dataLength > MaxInnerPacketBytes)
				throw new InvalidDataException(
					$"Invalid host-broadcast payload length: {dataLength}");
			if (reader.BaseStream.CanSeek
				&& reader.BaseStream.Length - reader.BaseStream.Position < dataLength)
				throw new EndOfStreamException("Host-broadcast payload is truncated.");
			InnerPacketData = reader.ReadBytes(dataLength);
			if (InnerPacketData.Length != dataLength)
				throw new EndOfStreamException("Host-broadcast payload is truncated.");
			ValidateEnvelope();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			ValidateEnvelope();
			throw new InvalidDataException(
				"Host-broadcast relay wrappers are not admitted P13 ingress.");
		}

		private void ValidateEnvelope()
		{
			if (InnerPacketData == null || InnerPacketData.Length > MaxInnerPacketBytes)
				throw new InvalidDataException("Invalid host-broadcast payload.");
		}
	}
}
