using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Core
{
	internal class BulkSenderPacket : IPacket
	{
		public const int MaxPacketCount = 1024;
		public const int MaxInnerPacketBytes = 1024 * 1024;

		public BulkSenderPacket()
		{
		}

		public BulkSenderPacket(int packetId, List<byte[]> innerData)
		{
			using var _ = Profiler.Scope();
			InnerPacketId = packetId;
			SerializedInnerPackets = new List<byte[]>(innerData);
		}

		public int InnerPacketId;
		public List<byte[]> SerializedInnerPackets = [];

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidatePayloads();
			writer.Write(InnerPacketId);
			writer.Write(SerializedInnerPackets.Count);
			foreach (byte[] serializedPacket in SerializedInnerPackets)
			{
				writer.Write(serializedPacket.Length);
				writer.Write(serializedPacket);
			}
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			InnerPacketId = reader.ReadInt32();
			int packetCount = reader.ReadInt32();
			if (packetCount <= 0 || packetCount > MaxPacketCount)
				throw new InvalidDataException($"Invalid bulk packet count: {packetCount}");

			SerializedInnerPackets = new List<byte[]>(packetCount);
			int totalBytes = 0;
			for (int index = 0; index < packetCount; index++)
			{
				int packetDataLength = reader.ReadInt32();
				if (packetDataLength < 0 || packetDataLength > MaxInnerPacketBytes)
					throw new InvalidDataException(
						$"Invalid bulk inner length: {packetDataLength}");
				totalBytes = checked(totalBytes + packetDataLength);
				if (totalBytes > MultiplayerPersistentRoot.MaximumWireBytes)
					throw new InvalidDataException("Bulk payload exceeds its bound.");
				if (reader.BaseStream.CanSeek
					&& reader.BaseStream.Length - reader.BaseStream.Position < packetDataLength)
					throw new EndOfStreamException("Bulk inner payload is truncated.");
				byte[] packetData = reader.ReadBytes(packetDataLength);
				if (packetData.Length != packetDataLength)
					throw new EndOfStreamException("Bulk inner payload is truncated.");
				SerializedInnerPackets.Add(packetData);
			}
			ValidatePayloads();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			ValidatePayloads();
			throw new InvalidDataException(
				"Bulk relay wrappers are not admitted P13 ingress.");
		}

		private void ValidatePayloads()
		{
			if (SerializedInnerPackets == null
				|| SerializedInnerPackets.Count <= 0
				|| SerializedInnerPackets.Count > MaxPacketCount)
				throw new InvalidDataException("Invalid bulk packet count.");

			int totalBytes = 0;
			foreach (byte[] packet in SerializedInnerPackets)
			{
				if (packet == null || packet.Length <= 0 || packet.Length > MaxInnerPacketBytes)
					throw new InvalidDataException("Invalid bulk inner length.");
				totalBytes = checked(totalBytes + packet.Length);
				if (totalBytes > MultiplayerPersistentRoot.MaximumWireBytes)
					throw new InvalidDataException("Bulk payload exceeds its bound.");
			}
		}
	}
}
