using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Social
{

	public partial struct ImmigrantOptionEntry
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
		public string OutfitOverrideId;
		public int OutfitTypeValue = -1;
		public List<string> OutfitItemIds = new();

		// Skill aptitudes (SkillGroup ID -> float)
		public Dictionary<string, float> SkillAptitudes;

		// Starting levels (Attribute ID -> int)
		public Dictionary<string, int> StartingLevels;

		// Care Package Data
		public string CarePackageId;
		public float Quantity;
		public string CarePackageFacadeId;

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
				   || !ValidString(OutfitOverrideId)
				   || !HasValidOutfitSnapshot()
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
			       && OutfitOverrideId == other.OutfitOverrideId
			       && OutfitTypeValue == other.OutfitTypeValue
			       && ListsEqual(OutfitItemIds, other.OutfitItemIds)
			       && ListsEqual(TraitIds, other.TraitIds)
			       && DictionariesEqual(SkillAptitudes, other.SkillAptitudes)
			       && DictionariesEqual(StartingLevels, other.StartingLevels);
		}

		internal bool MatchesOfferIdentity(ImmigrantOptionEntry other)
		{
			if (EntryType != other.EntryType)
				return false;
			if (EntryType == 1)
				return ContentEquals(other);
				return EntryType == 0
				       && PersonalityId == other.PersonalityId
				       && StressTraitId == other.StressTraitId
				       && JoyTraitId == other.JoyTraitId
				       && VoiceIdx == other.VoiceIdx
				       && StickerType == other.StickerType
				       && OutfitOverrideId == other.OutfitOverrideId
				       && OutfitTypeValue == other.OutfitTypeValue
				       && ListsEqual(OutfitItemIds, other.OutfitItemIds)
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
				var option = new ImmigrantOptionEntry
				{
					EntryType = 0,
					Name = ms.Name ?? string.Empty,
					PersonalityId = ms.personality.Id ?? string.Empty,
					TraitIds = ms.Traits.Select(t => t.Id).ToList(),
					StressTraitId = ms.stressTrait.Id ?? string.Empty,
					JoyTraitId = ms.joyTrait.Id ?? string.Empty,
						VoiceIdx = ms.voiceIdx ,
						StickerType = ms.stickerType ?? string.Empty,
						OutfitOverrideId = ms.overrideOutfitID ?? string.Empty,
					SkillAptitudes = ms.skillAptitudes.ToDictionary(kvp => kvp.Key.Id, kvp => kvp.Value),
					StartingLevels = ms.StartingLevels
				};
				return option.TryCaptureOutfitSnapshot() ? option : INVALID;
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
			return ImmigrantOfferState.TryCreateDuplicantStats(this, out var stats)
				? stats
				: null;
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
