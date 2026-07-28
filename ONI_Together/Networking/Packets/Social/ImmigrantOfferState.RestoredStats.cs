using Klei.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ImmigrantOfferState
	{
		private sealed class RestoredDuplicantResources
		{
			internal Personality Personality;
			internal List<Trait> Traits;
			internal Trait StressTrait;
			internal Trait JoyTrait;
			internal Dictionary<Database.SkillGroup, float> SkillAptitudes;
		}

		private static bool TryCreateRestoredDuplicantStats(
			ImmigrantOptionEntry offer,
			out MinionStartingStats stats)
			=> TryCreateDuplicantStats(offer, out stats);

		internal static bool TryCreateDuplicantStats(
			ImmigrantOptionEntry offer,
			out MinionStartingStats stats)
		{
			stats = null;
			if (!TryResolveRestoredDuplicant(offer, out RestoredDuplicantResources resolved))
				return false;
			stats = (MinionStartingStats)FormatterServices.GetUninitializedObject(
				typeof(MinionStartingStats));
			stats.Name = offer.Name;
			stats.NameStringKey = resolved.Personality.nameStringKey;
			stats.GenderStringKey = resolved.Personality.genderStringKey;
			stats.Traits = resolved.Traits;
			stats.rarityBalance = 0;
			stats.stressTrait = resolved.StressTrait;
			stats.joyTrait = resolved.JoyTrait;
			stats.congenitaltrait = null;
			stats.stickerType = offer.StickerType;
			stats.voiceIdx = offer.VoiceIdx;
			stats.StartingLevels = OrderedCopy(offer.StartingLevels);
			stats.personality = resolved.Personality;
			stats.accessories = new List<Accessory>();
			stats.IsValid = true;
			stats.overrideOutfitID = string.IsNullOrEmpty(offer.OutfitOverrideId)
				? null
				: offer.OutfitOverrideId;
			stats.skillAptitudes = resolved.SkillAptitudes;
			return offer.TryApplyOutfitSnapshot();
		}

		private static bool TryResolveRestoredDuplicant(
			ImmigrantOptionEntry offer,
			out RestoredDuplicantResources resolved)
		{
			resolved = null;
			Db db = Db.Get();
			Personality personality = db.Personalities.TryGet(offer.PersonalityId);
			Trait stressTrait = db.traits.TryGet(offer.StressTraitId);
			Trait joyTrait = db.traits.TryGet(offer.JoyTraitId);
			List<Trait> traits = offer.TraitIds.Select(db.traits.TryGet).ToList();
			if (personality == null || stressTrait == null || joyTrait == null
			    || traits.Any(trait => trait == null)
			    || !TryResolveSkillAptitudes(offer, db, out var aptitudes)
			    || offer.StartingLevels.Keys.Any(attribute =>
				    !TUNING.DUPLICANTSTATS.ALL_ATTRIBUTES.Contains(attribute)))
				return false;
			resolved = new RestoredDuplicantResources
			{
				Personality = personality,
				Traits = traits,
				StressTrait = stressTrait,
				JoyTrait = joyTrait,
				SkillAptitudes = aptitudes,
			};
			return true;
		}

		private static bool TryResolveSkillAptitudes(
			ImmigrantOptionEntry offer,
			Db db,
			out Dictionary<Database.SkillGroup, float> aptitudes)
		{
			aptitudes = new Dictionary<Database.SkillGroup, float>();
			foreach (KeyValuePair<string, float> pair in offer.SkillAptitudes.OrderBy(
				         pair => pair.Key, StringComparer.Ordinal))
			{
				Database.SkillGroup group = db.SkillGroups.TryGet(pair.Key);
				if (group == null)
					return false;
				aptitudes.Add(group, pair.Value);
			}
			return true;
		}

		private static Dictionary<string, int> OrderedCopy(
			IReadOnlyDictionary<string, int> values)
			=> values.OrderBy(pair => pair.Key, StringComparer.Ordinal)
				.ToDictionary(pair => pair.Key, pair => pair.Value);

		private static bool TryResolveRestoredCarePackage(
			ImmigrantOptionEntry offer,
			out CarePackageInfo info)
		{
			info = Immigration.Instance?.carePackages?.FirstOrDefault(package =>
				package.id == offer.CarePackageId
				&& package.quantity.Equals(offer.Quantity));
			if (info == null)
				return false;
			string facadeId = offer.CarePackageFacadeId;
			return string.IsNullOrEmpty(facadeId)
			       || facadeId == Immigration.FACADE_SELECT_RANDOM
			       || Db.GetEquippableFacades().resources.Any(facade =>
				       facade.Id == facadeId && facade.DefID == offer.CarePackageId);
		}
	}
}
