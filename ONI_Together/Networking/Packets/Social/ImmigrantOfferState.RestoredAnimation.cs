using Klei.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ImmigrantOfferState
	{
		private static bool ConfigureRestoredAnimations(
			CharacterContainer character,
			MinionStartingStats stats)
		{
			SetDeterministicAnimationOffsets(character);
			character.idle_anim = Assets.GetAnim(ChooseDeterministicIdle(stats));
			if (character.idle_anim != null)
				character.animController.AddAnimOverrides(character.idle_anim, 0f);
			KAnimFile effect = Assets.GetAnim(new HashedString("crewSelect_fx_kanim"));
			CharacterContainer.PortraitBgAnimInfo background =
				character.GetBGAnimInfo(stats);
			if (!ConfigureBackgroundAnimations(character, background))
				return false;
			if (effect != null)
				character.animController.AddAnimOverrides(effect, 0f);
			character.animController.Queue(
				"idle_default", KAnim.PlayMode.Loop, 1f, 0f);
			return true;
		}

		internal static void SetDeterministicAnimationOffsets(
			CharacterContainer character)
		{
			if (character?.animController != null)
				character.animController.randomiseLoopedOffset = false;
			if (character?.bgAnimController != null)
				character.bgAnimController.randomiseLoopedOffset = false;
			if (character?.fgAnimController != null)
				character.fgAnimController.randomiseLoopedOffset = false;
			if (character?.fxAnim != null)
				character.fxAnim.randomiseLoopedOffset = false;
		}

		private static HashedString ChooseDeterministicIdle(
			MinionStartingStats stats)
		{
			foreach (var pair in CharacterContainer.traitForcedIdleAnims)
				if (MatchesIdleTrait(stats, pair.Value))
					return pair.Key;
			List<HashedString> matches = CharacterContainer.traitIdleAnims
				.Where(pair => MatchesIdleTrait(stats, pair.Value))
				.Select(pair => pair.Key)
				.OrderBy(value => value.hash)
				.ToList();
			return matches.Count == 0
				? CharacterContainer.idleAnims[0]
				: matches[0];
		}

		private static bool MatchesIdleTrait(
			MinionStartingStats stats,
			IReadOnlyCollection<string> traitIds)
			=> stats.Traits.Any(trait => traitIds.Contains(trait.Id))
			   || traitIds.Contains(stats.joyTrait.Id)
			   || traitIds.Contains(stats.stressTrait.Id);

		private static bool ConfigureBackgroundAnimations(
			CharacterContainer character,
			CharacterContainer.PortraitBgAnimInfo info)
		{
			KAnimFile background = Assets.GetAnim(info.animFileName);
			KAnimFile foreground = string.IsNullOrEmpty(info.foregroundAnimFileName)
				? null
				: Assets.GetAnim(info.foregroundAnimFileName);
			if (background == null)
				return false;
			character.bgAnimController.SwapAnims(new[] { background });
			bool hasForeground = foreground != null;
			character.fgAnimController.gameObject.SetActive(hasForeground);
			if (hasForeground)
				character.fgAnimController.SwapAnims(new[] { foreground });
			PlayBackground(
				character.bgAnimController, info.hasPreAnim, background);
			if (hasForeground)
				PlayBackground(
					character.fgAnimController, info.hasPreAnim, foreground);
			return true;
		}

		private static void PlayBackground(
			KBatchedAnimController controller,
			bool hasPreAnimation,
			KAnimFile file)
		{
			controller.randomiseLoopedOffset = false;
			if (hasPreAnimation)
			{
				controller.Play(
					FindPreAnimation(file), KAnim.PlayMode.Once, 1f, 0f);
				controller.Queue("crewSelect_bg", KAnim.PlayMode.Loop, 1f, 0f);
				return;
			}
			controller.Play("crewSelect_bg", KAnim.PlayMode.Loop, 1f, 0f);
		}

		private static HashedString FindPreAnimation(KAnimFile file)
		{
			KAnimFileData data = file.GetData();
			for (int index = 0; index < data.animCount; index++)
			{
				KAnim.Anim animation = data.GetAnim(index);
				if (animation.name.EndsWith("_pre", StringComparison.Ordinal))
					return animation.name;
			}
			throw new InvalidOperationException(
				"Portrait background is missing its pre-animation");
		}

		private static bool InitializeRestoredOutfitSelector(
			CharacterContainer character,
			MinionStartingStats stats)
		{
			if (character.allAvailableClothingOutfits == null)
				return false;
			SetDeterministicAnimationOffsets(character);
			string selectedId = stats.overrideOutfitID;
			character.outfitSelectorIndex =
				character.allAvailableClothingOutfits.FindIndex(option =>
				{
					if (string.IsNullOrEmpty(selectedId))
						return !option.HasValue;
					return option.HasValue
					       && string.Equals(option.Value.OutfitId, selectedId,
						       StringComparison.Ordinal);
				});
			if (character.outfitSelectorIndex < 0)
				return false;
			character.RefreshOutfitSelector();
			return string.Equals(
				stats.overrideOutfitID, selectedId, StringComparison.Ordinal);
		}

		private static void PlayRestoredSelectionFeedback(
			CharacterContainer character)
		{
			if (MusicManager.instance.SongIsPlaying("Music_SelectDuplicant"))
				MusicManager.instance.SetSongParameter(
					"Music_SelectDuplicant", "songSection", 1f, true);
			SetDeterministicAnimationOffsets(character);
			character.animController.Play(
				"cheer_pre", KAnim.PlayMode.Once, 1f, 0f);
			character.animController.Queue(
				"cheer_loop", KAnim.PlayMode.Loop, 1f, 0f);
		}

		private static void PlayRestoredDeselectionFeedback(
			CharacterContainer character)
		{
			SetDeterministicAnimationOffsets(character);
			character.animController.Queue(
				"cheer_pst", KAnim.PlayMode.Once, 1f, 0f);
			character.animController.Queue(
				"idle_default", KAnim.PlayMode.Loop, 1f, 0f);
		}
	}
}
