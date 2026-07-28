using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ONI_Together.Networking.Packets.Social
{
	public partial struct ImmigrantOptionEntry
	{
		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			if (!HasValidWireShape())
				throw new InvalidDataException("Invalid immigrant option payload");
			writer.Write(EntryType);
			if (EntryType == 0)
				SerializeDuplicant(writer);
			else
				SerializeCarePackage(writer);
		}

		public static ImmigrantOptionEntry Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			int entryType = reader.ReadInt32();
			ImmigrantOptionEntry option = entryType switch
			{
				0 => DeserializeDuplicant(reader),
				1 => DeserializeCarePackage(reader),
				_ => throw new InvalidDataException(
					$"Invalid immigrant option type: {entryType}"),
			};
			if (!option.HasValidWireShape())
				throw new InvalidDataException("Invalid immigrant option payload");
			return option;
		}

		private void SerializeDuplicant(BinaryWriter writer)
		{
			writer.Write(Name ?? "Unknown");
			writer.Write(PersonalityId ?? "Hassan");
			WriteStrings(writer, TraitIds);
			writer.Write(StressTraitId ?? "");
			writer.Write(JoyTraitId ?? "");
			writer.Write(VoiceIdx);
			writer.Write(StickerType ?? "");
			writer.Write(OutfitOverrideId ?? "");
			writer.Write(OutfitTypeValue);
			WriteOutfitItems(writer);
			WriteSkillAptitudes(writer);
			WriteStartingLevels(writer);
		}

		private void SerializeCarePackage(BinaryWriter writer)
		{
			writer.Write(CarePackageId ?? "None");
			writer.Write(Quantity);
			writer.Write(CarePackageFacadeId ?? string.Empty);
		}

		private static ImmigrantOptionEntry DeserializeDuplicant(BinaryReader reader)
			=> new()
			{
				EntryType = 0,
				Name = ReadString(reader, "name"),
				PersonalityId = ReadString(reader, "personality id"),
				TraitIds = ReadStrings(reader),
				StressTraitId = ReadString(reader, "stress trait id"),
				JoyTraitId = ReadString(reader, "joy trait id"),
					VoiceIdx = reader.ReadInt32(),
					StickerType = ReadString(reader, "sticker type"),
					OutfitOverrideId = ReadString(reader, "outfit override id"),
					OutfitTypeValue = reader.ReadInt32(),
					OutfitItemIds = ReadOutfitItems(reader),
					SkillAptitudes = ReadSkillAptitudes(reader),
				StartingLevels = ReadStartingLevels(reader),
			};

		private static ImmigrantOptionEntry DeserializeCarePackage(BinaryReader reader)
			=> new()
			{
				EntryType = 1,
				CarePackageId = ReadString(reader, "care package id"),
				Quantity = reader.ReadSingle(),
				CarePackageFacadeId = ReadString(
					reader, "care package facade id"),
			};

		private static void WriteStrings(
			BinaryWriter writer,
			IReadOnlyCollection<string> values)
		{
			int count = values?.Count ?? 0;
			ValidateCount(count, MaxTraits, "traits");
			writer.Write(count);
			if (values == null)
				return;
			foreach (string value in values)
				writer.Write(value ?? "");
		}

		private void WriteSkillAptitudes(BinaryWriter writer)
		{
			int count = SkillAptitudes?.Count ?? 0;
			ValidateCount(count, MaxSkillAptitudes, "skill aptitudes");
			writer.Write(count);
			if (SkillAptitudes == null)
				return;
			foreach (KeyValuePair<string, float> pair in SkillAptitudes.OrderBy(
				         pair => pair.Key, StringComparer.Ordinal))
			{
				writer.Write(pair.Key ?? "");
				writer.Write(pair.Value);
			}
		}

		private void WriteOutfitItems(BinaryWriter writer)
		{
			int count = OutfitItemIds?.Count ?? 0;
			ValidateCount(count, MaxOutfitItems, "outfit items");
			writer.Write(count);
			if (OutfitItemIds == null)
				return;
			foreach (string itemId in OutfitItemIds)
				writer.Write(itemId ?? string.Empty);
		}

		private void WriteStartingLevels(BinaryWriter writer)
		{
			int count = StartingLevels?.Count ?? 0;
			ValidateCount(count, MaxStartingLevels, "starting levels");
			writer.Write(count);
			if (StartingLevels == null)
				return;
			foreach (KeyValuePair<string, int> pair in StartingLevels.OrderBy(
				         pair => pair.Key, StringComparer.Ordinal))
			{
				writer.Write(pair.Key ?? "");
				writer.Write(pair.Value);
			}
		}

		private static List<string> ReadStrings(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			ValidateCount(count, MaxTraits, "traits");
			var values = new List<string>(count);
			for (int index = 0; index < count; index++)
				values.Add(ReadString(reader, "trait id"));
			return values;
		}

		private static Dictionary<string, float> ReadSkillAptitudes(
			BinaryReader reader)
		{
			int count = reader.ReadInt32();
			ValidateCount(count, MaxSkillAptitudes, "skill aptitudes");
			var values = new Dictionary<string, float>(count);
			for (int index = 0; index < count; index++)
			{
				string key = ReadString(reader, "skill aptitude id");
				if (!values.TryAdd(key, reader.ReadSingle()))
					throw new InvalidDataException(
						$"Duplicate immigrant skill aptitude: {key}");
			}
			return values;
		}

		private static List<string> ReadOutfitItems(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			ValidateCount(count, MaxOutfitItems, "outfit items");
			var items = new List<string>(count);
			for (int index = 0; index < count; index++)
				items.Add(BoundedUtf8StringReader.Read(
					reader, MaxOutfitItemIdLength * 4, "immigrant outfit item id"));
			return items;
		}

		private static Dictionary<string, int> ReadStartingLevels(
			BinaryReader reader)
		{
			int count = reader.ReadInt32();
			ValidateCount(count, MaxStartingLevels, "starting levels");
			var values = new Dictionary<string, int>(count);
			for (int index = 0; index < count; index++)
			{
				string key = ReadString(reader, "starting level id");
				if (!values.TryAdd(key, reader.ReadInt32()))
					throw new InvalidDataException(
						$"Duplicate immigrant starting level: {key}");
			}
			return values;
		}

		private static string ReadString(BinaryReader reader, string fieldName)
			=> BoundedUtf8StringReader.Read(
				reader, MaxStringLength * 4, $"immigrant {fieldName}");
	}
}
