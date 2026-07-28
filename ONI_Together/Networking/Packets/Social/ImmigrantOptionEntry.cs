using ONI_Together.DebugTools;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Social
{

	public struct ImmigrantOptionEntry
	{
		private const int MaxTraits = 64;
		private const int MaxSkillAptitudes = 64;
		private const int MaxStartingLevels = 64;
		private const int MaxStringLength = 1024;
		private const float MaxCarePackageQuantity = 1000000f;
		private const float MaxAbsoluteSkillAptitude = 1000f;
		private const int MaxAbsoluteStartingLevel = 1000;
		private const int MaxVoiceIndex = 1024;

		public ImmigrantOptionEntry()
		{

		}


		public static readonly ImmigrantOptionEntry INVALID = new ImmigrantOptionEntry() { EntryType = -1 };
		public bool IsValid => EntryType >= 0;

		public int EntryType = -1; //-1 for invalid, 0 for duplicant, 1 for care package
		public bool IsDuplicant => EntryType == 0;

		// Duplicant Data
		public string Name;
		public string PersonalityId;

		// Traits (stored as IDs)
		public List<string> TraitIds;
		public string StressTraitId;
		public string JoyTraitId;

		// Other stats
		public int VoiceIdx;
		public string StickerType;

		// Skill aptitudes (SkillGroup ID -> float)
		public Dictionary<string, float> SkillAptitudes;

		// Starting levels (Attribute ID -> int)
		public Dictionary<string, int> StartingLevels;

		// Care Package Data
		public string CarePackageId;
		public float Quantity;
		public string CarePackageFacadeId;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			if (!HasValidWireShape())
				throw new InvalidDataException("Invalid immigrant option payload");
			writer.Write(EntryType);
			if (EntryType == 0)
			{
				writer.Write(Name ?? "Unknown");
				writer.Write(PersonalityId ?? "Hassan");

				// Traits list
				int traitCount = TraitIds?.Count ?? 0;
				ValidateCount(traitCount, MaxTraits, "traits");
				writer.Write(traitCount);
				if (TraitIds != null)
				{
					foreach (var traitId in TraitIds)
					{
						writer.Write(traitId ?? "");
					}
				}

				// Special traits
				writer.Write(StressTraitId ?? "");
				writer.Write(JoyTraitId ?? "");

				// Other stats
				writer.Write(VoiceIdx);
				writer.Write(StickerType ?? "");

				// Skill aptitudes
				int aptCount = SkillAptitudes?.Count ?? 0;
				ValidateCount(aptCount, MaxSkillAptitudes, "skill aptitudes");
				writer.Write(aptCount);
				if (SkillAptitudes != null)
				{
					foreach (var kvp in SkillAptitudes.OrderBy(
						         pair => pair.Key, StringComparer.Ordinal))
					{
						writer.Write(kvp.Key ?? "");
						writer.Write(kvp.Value);
					}
				}

				// Starting levels
				int levelCount = StartingLevels?.Count ?? 0;
				ValidateCount(levelCount, MaxStartingLevels, "starting levels");
				writer.Write(levelCount);
				if (StartingLevels != null)
				{
					foreach (var kvp in StartingLevels.OrderBy(
						         pair => pair.Key, StringComparer.Ordinal))
					{
						writer.Write(kvp.Key ?? "");
						writer.Write(kvp.Value);
					}
				}
			}
			else if (EntryType == 1)
			{
				writer.Write(CarePackageId ?? "None");
				writer.Write(Quantity);
				writer.Write(CarePackageFacadeId ?? string.Empty);
			}

		}
		public static ImmigrantOptionEntry Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			var opt = new ImmigrantOptionEntry();
			opt.EntryType = reader.ReadInt32();
			if (opt.EntryType != 0 && opt.EntryType != 1)
				throw new InvalidDataException($"Invalid immigrant option type: {opt.EntryType}");
			if (opt.EntryType == 0)
			{
				opt.Name = reader.ReadString();
				opt.PersonalityId = reader.ReadString();

				// Traits list
				int traitCount = reader.ReadInt32();
				ValidateCount(traitCount, MaxTraits, "traits");
				opt.TraitIds = new List<string>(traitCount);
				for (int t = 0; t < traitCount; t++)
				{
					opt.TraitIds.Add(reader.ReadString());
				}

				// Special traits
				opt.StressTraitId = reader.ReadString();
				opt.JoyTraitId = reader.ReadString();

				// Other stats
				opt.VoiceIdx = reader.ReadInt32();
				opt.StickerType = reader.ReadString();

				// Skill aptitudes
				int aptCount = reader.ReadInt32();
				ValidateCount(aptCount, MaxSkillAptitudes, "skill aptitudes");
				opt.SkillAptitudes = new Dictionary<string, float>(aptCount);
				for (int a = 0; a < aptCount; a++)
				{
					string key = reader.ReadString();
					float val = reader.ReadSingle();
					if (!opt.SkillAptitudes.TryAdd(key, val))
						throw new InvalidDataException(
							$"Duplicate immigrant skill aptitude: {key}");
				}

				// Starting levels
				int levelCount = reader.ReadInt32();
				ValidateCount(levelCount, MaxStartingLevels, "starting levels");
				opt.StartingLevels = new Dictionary<string, int>(levelCount);
				for (int l = 0; l < levelCount; l++)
				{
					string key = reader.ReadString();
					int val = reader.ReadInt32();
					if (!opt.StartingLevels.TryAdd(key, val))
						throw new InvalidDataException(
							$"Duplicate immigrant starting level: {key}");
				}
			}
			else if (opt.EntryType == 1)
			{
				opt.CarePackageId = reader.ReadString();
				opt.Quantity = reader.ReadSingle();
				opt.CarePackageFacadeId = reader.ReadString();
			}
			if (!opt.HasValidWireShape())
				throw new InvalidDataException("Invalid immigrant option payload");
			return opt;
		}

		internal bool HasValidWireShape()
		{
			if (EntryType == 1)
				return ValidId(CarePackageId)
				       && ValidString(CarePackageFacadeId)
				       && Quantity > 0f
				       && Quantity <= MaxCarePackageQuantity
				       && !float.IsNaN(Quantity)
				       && !float.IsInfinity(Quantity);
			if (EntryType != 0 || !ValidId(Name)
			                   || !ValidId(PersonalityId)
			                   || !ValidId(StressTraitId)
			                   || !ValidId(JoyTraitId)
			                   || !ValidString(StickerType)
			                   || TraitIds == null
			                   || SkillAptitudes == null
			                   || StartingLevels == null
			                   || VoiceIdx < 0
			                   || VoiceIdx > MaxVoiceIndex)
				return false;
			if (TraitIds.Count > MaxTraits
			    || SkillAptitudes.Count > MaxSkillAptitudes
			    || StartingLevels.Count > MaxStartingLevels)
				return false;
			return TraitIds.All(ValidId)
			       && TraitIds.Distinct(StringComparer.Ordinal).Count()
			       == TraitIds.Count
			       && SkillAptitudes.All(pair =>
				       ValidId(pair.Key)
				       && !float.IsNaN(pair.Value)
				       && !float.IsInfinity(pair.Value)
				       && Math.Abs(pair.Value) <= MaxAbsoluteSkillAptitude)
			       && StartingLevels.All(pair =>
				       ValidId(pair.Key)
				       && Math.Abs((long)pair.Value) <= MaxAbsoluteStartingLevel);
		}

		private static bool ValidString(string value) =>
			value != null && value.Length <= MaxStringLength;

		private static bool ValidId(string value) =>
			!string.IsNullOrWhiteSpace(value)
			&& value.Length <= MaxStringLength;

		private static void ValidateCount(int count, int maximum, string field)
		{
			if (count < 0 || count > maximum)
				throw new InvalidDataException($"Invalid immigrant {field} count: {count}");
		}

		internal bool ContentEquals(ImmigrantOptionEntry other)
		{
			if (EntryType != other.EntryType)
				return false;
			if (EntryType == 1)
				return CarePackageId == other.CarePackageId
				       && Quantity.Equals(other.Quantity)
				       && CarePackageFacadeId == other.CarePackageFacadeId;
			if (EntryType != 0)
				return false;

			return Name == other.Name
			       && PersonalityId == other.PersonalityId
			       && StressTraitId == other.StressTraitId
			       && JoyTraitId == other.JoyTraitId
			       && VoiceIdx == other.VoiceIdx
			       && StickerType == other.StickerType
			       && ListsEqual(TraitIds, other.TraitIds)
			       && DictionariesEqual(SkillAptitudes, other.SkillAptitudes)
			       && DictionariesEqual(StartingLevels, other.StartingLevels);
		}

		private static bool ListsEqual<T>(IReadOnlyList<T> left, IReadOnlyList<T> right)
		{
			if (ReferenceEquals(left, right)) return true;
			if (left == null || right == null || left.Count != right.Count) return false;
			for (int i = 0; i < left.Count; i++)
				if (!EqualityComparer<T>.Default.Equals(left[i], right[i])) return false;
			return true;
		}

		private static bool DictionariesEqual<TKey, TValue>(
			IReadOnlyDictionary<TKey, TValue> left,
			IReadOnlyDictionary<TKey, TValue> right)
		{
			if (ReferenceEquals(left, right)) return true;
			if (left == null || right == null || left.Count != right.Count) return false;
			foreach (KeyValuePair<TKey, TValue> pair in left)
				if (!right.TryGetValue(pair.Key, out TValue value)
				    || !EqualityComparer<TValue>.Default.Equals(pair.Value, value)) return false;
			return true;
		}

		public static ImmigrantOptionEntry FromGameDeliverable(ITelepadDeliverable deliverable)
		{
			using var _ = Profiler.Scope();

			DebugConsole.Log("FromGameDeliverable type: " + (deliverable.GetType()));

			if (deliverable is CarePackageInfo ci)
			{
				return new()
				{
					EntryType = 1,
					CarePackageId = ci.id,
					Quantity = ci.quantity,
					CarePackageFacadeId = ci.facadeID ?? string.Empty
				};
			}
			else if (deliverable is CarePackageContainer.CarePackageInstanceData cpid)
			{
				return new()
				{
					EntryType = 1,
					CarePackageId = cpid.info.id,
					Quantity = cpid.info.quantity,
					CarePackageFacadeId = cpid.facadeID ?? string.Empty
				};
			}
			else if (deliverable is MinionStartingStats ms)
			{
				return new()
				{
					EntryType = 0,
					Name = ms.Name ?? string.Empty,
					PersonalityId = ms.personality.Id ?? string.Empty,
					TraitIds = ms.Traits.Select(t => t.Id).ToList(),
					StressTraitId = ms.stressTrait.Id ?? string.Empty,
					JoyTraitId = ms.joyTrait.Id ?? string.Empty,
					VoiceIdx = ms.voiceIdx ,
					StickerType = ms.stickerType ?? string.Empty,
					SkillAptitudes = ms.skillAptitudes.ToDictionary(kvp => kvp.Key.Id, kvp => kvp.Value),
					StartingLevels = ms.StartingLevels
				};
			}
			return INVALID;
		}
		public static void ListAllFieldValues(object s)
		{
			using var _ = Profiler.Scope();

			Console.WriteLine("Listing all fields of: " + s.ToString());

			foreach (var p in s.GetType().GetFields())
			{
				Console.WriteLine(p + ": " + p.GetValue(s));
			}
		}
		public ITelepadDeliverable ToGameDeliverable()
		{
			using var _ = Profiler.Scope();

			//Console.WriteLine("ToDeliverable: " + EntryType);
			//ListAllFieldValues(this);
			if (EntryType < 0)
				return null;
			if (EntryType == 1)
				return MaterializeCarePackage();
			if (EntryType == 0)
				return MaterializeDuplicant();

			return null;
		}

		private ITelepadDeliverable MaterializeDuplicant()
		{
			Db db = Db.Get();
			var personality = db.Personalities.TryGet(PersonalityId);
			var stressTrait = db.traits.TryGet(StressTraitId);
			var joyTrait = db.traits.TryGet(JoyTraitId);
			var resolvedTraits = TraitIds
				.Select(db.traits.TryGet).ToList();
			var resolvedSkills = SkillAptitudes
				.OrderBy(pair => pair.Key, StringComparer.Ordinal)
				.Select(pair => (Group: db.SkillGroups.TryGet(pair.Key), pair.Value))
				.ToList();
			if (personality == null || stressTrait == null || joyTrait == null
			    || resolvedTraits.Any(trait => trait == null)
			    || resolvedSkills.Any(skill => skill.Group == null)
			    || StartingLevels.Keys.Any(key =>
				    !TUNING.DUPLICANTSTATS.ALL_ATTRIBUTES.Contains(key)))
				return null;

			var stats = new MinionStartingStats(personality)
			{
				Name = Name,
				voiceIdx = VoiceIdx,
				stickerType = StickerType,
				stressTrait = stressTrait,
				joyTrait = joyTrait,
				StartingLevels = StartingLevels
					.OrderBy(pair => pair.Key, StringComparer.Ordinal)
					.ToDictionary(pair => pair.Key, pair => pair.Value),
			};
			stats.Traits.Clear();
			stats.Traits.AddRange(resolvedTraits);
			stats.skillAptitudes.Clear();
			foreach (var skill in resolvedSkills)
				stats.skillAptitudes[skill.Group] = skill.Value;
			return stats;
		}

		private ITelepadDeliverable MaterializeCarePackage()
		{
			string packageId = CarePackageId;
			float quantity = Quantity;
			string facadeId = CarePackageFacadeId;
			List<CarePackageInfo> configured = Immigration.Instance?.carePackages;
			if (configured == null || !configured.Any(package =>
				    package.id == packageId
				    && package.quantity.Equals(quantity)))
				return null;
			if (!string.IsNullOrEmpty(facadeId)
			    && facadeId != Immigration.FACADE_SELECT_RANDOM
			    && !Db.GetEquippableFacades().resources.Any(facade =>
				    facade.Id == facadeId
				    && facade.DefID == packageId))
				return null;
			return new CarePackageInfo(
				packageId, quantity, null, facadeId);
		}

		internal string GetId()
		{
			using var _ = Profiler.Scope();

			if(EntryType == 0)
			{
				return PersonalityId;
			}
			else if (EntryType == 1)
			{
				return CarePackageId;
			}
			return "Invalid";
		}
	}
}
