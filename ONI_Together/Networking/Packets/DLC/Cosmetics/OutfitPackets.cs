using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.DLC.Cosmetics;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.DLC.Cosmetics
{
	public sealed class OutfitStateData
	{
		internal const int MaxItemCount = 16;
		internal const int MaxItemIdLength = 256;
		internal const int MaxOutfitIdLength = 128;
		public ClothingOutfitUtility.OutfitType OutfitType;
		public List<string> ItemIds = new();

		internal bool IsWireValid()
		{
			if ((int)OutfitType < 0
			    || OutfitType >= ClothingOutfitUtility.OutfitType.LENGTH
			    || ItemIds == null || ItemIds.Count > MaxItemCount)
				return false;
			var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (string itemId in ItemIds)
			{
				if (string.IsNullOrEmpty(itemId) || itemId.Length > MaxItemIdLength
				    || !seen.Add(itemId))
					return false;
			}
			return true;
		}

		internal void Serialize(BinaryWriter writer)
		{
			if (!IsWireValid())
				throw new InvalidDataException("Invalid outfit state");
			writer.Write((byte)OutfitType);
			writer.Write(ItemIds.Count);
			foreach (string itemId in ItemIds)
				writer.Write(itemId);
		}

		internal static OutfitStateData Deserialize(BinaryReader reader)
		{
			var data = new OutfitStateData
			{
				OutfitType = (ClothingOutfitUtility.OutfitType)reader.ReadByte(),
			};
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxItemCount)
				throw new InvalidDataException("Invalid outfit item count");
			data.ItemIds = new List<string>(count);
			for (int index = 0; index < count; index++)
			{
				string itemId = reader.ReadString();
				if (itemId.Length > MaxItemIdLength)
					throw new InvalidDataException("Outfit item ID is too long");
				data.ItemIds.Add(itemId);
			}
			if (!data.IsWireValid())
				throw new InvalidDataException("Invalid outfit state");
			return data;
		}
	}

	public sealed class OutfitMinionWriteRequestPacket : IPacket, IClientRelayable,
		IPacketSkipsRegistration
	{
		public int WorldId;
		public long NetId;
		public long LifecycleRevision;
		public int StablePrefabHash;
		public OutfitStateData Data = new();

		public SyncTargetId ProposalTarget => SyncTargetId.Entity(
			WorldId, NetId, LifecycleRevision, StablePrefabHash);

		public void Serialize(BinaryWriter writer)
		{
			ValidateWire();
			writer.Write(WorldId);
			writer.Write(NetId);
			writer.Write(LifecycleRevision);
			writer.Write(StablePrefabHash);
			Data.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			WorldId = reader.ReadInt32();
			NetId = reader.ReadInt64();
			LifecycleRevision = reader.ReadInt64();
			StablePrefabHash = reader.ReadInt32();
			Data = OutfitStateData.Deserialize(reader);
			ValidateWire();
		}

		public void OnDispatched() => throw new InvalidOperationException(
			"Legacy outfit packets must enter through the named proposal decoder.");

		private void ValidateWire()
		{
			if (WorldId < 0 || NetId <= 0 || LifecycleRevision <= 0
			    || StablePrefabHash == 0 || Data == null || !Data.IsWireValid())
				throw new InvalidDataException("Invalid minion outfit request");
		}
	}

	public sealed class OutfitTemplateWriteRequestPacket : IPacket, IClientRelayable,
		IPacketSkipsRegistration
	{
		internal const int MaxOutfitIdLength = 128;
		public string OutfitId = string.Empty;
		public OutfitStateData Data = new();

		public SyncTargetId ProposalTarget => SyncTargetId.Global();

		public void Serialize(BinaryWriter writer)
		{
			ValidateWire();
			writer.Write(OutfitId);
			Data.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			OutfitId = reader.ReadString();
			Data = OutfitStateData.Deserialize(reader);
			ValidateWire();
		}

		public void OnDispatched() => throw new InvalidOperationException(
			"Legacy outfit packets must enter through the named proposal decoder.");

		private void ValidateWire()
		{
			if (string.IsNullOrEmpty(OutfitId) || OutfitId.Length > MaxOutfitIdLength
			    || Data == null || !Data.IsWireValid())
				throw new InvalidDataException("Invalid outfit template request");
		}
	}
}
