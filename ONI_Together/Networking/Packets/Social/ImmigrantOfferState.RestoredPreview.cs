using Klei.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ImmigrantOfferState
	{
			internal static bool BindRestoredDuplicantPreview(
				CharacterContainer character,
				MinionStartingStats stats)
			{
				if (character == null || stats == null
				    || !TryConfigureRestoredPortrait(character, stats))
					return false;
				character.stats = stats;
				character.SetInfoText();
				BindRestoredAttributes(character);
				if (!InitializeRestoredOutfitSelector(character, stats))
					return false;
				ConfigureRestoredSelection(character);
				return true;
			}

			private static void BindRestoredAttributes(CharacterContainer character)
			{
				var attributes = character.SetAttributes();
				while (attributes.MoveNext())
				{
				}
			}

		private static bool TryConfigureRestoredPortrait(
			CharacterContainer character,
			MinionStartingStats stats)
		{
			GameObject prefab = Assets.GetPrefab(GameTags.MinionSelectPreview);
			if (prefab == null)
				return false;
			if (character.animController != null)
				UnityEngine.Object.Destroy(character.animController.gameObject);
			GameObject preview = Util.KInstantiateUI(
				prefab, character.contentBody.gameObject, false);
				character.animController = preview?.GetComponent<KBatchedAnimController>();
				if (character.animController == null)
					return false;
				preview.SetActive(true);
				character.animController.animScale = character.baseCharacterScale;
				ApplyRestoredPreviewStats(character, stats);
				if (!ConfigureRestoredAnimations(character, stats))
					return false;
				return true;
			}

		private static void ApplyRestoredPreviewStats(
			CharacterContainer character,
			MinionStartingStats stats)
		{
			GameObject preview = character.animController.gameObject;
			BaseMinionConfig.ConfigureSymbols(preview, true);
			stats.ApplyTraits(preview);
			stats.ApplyRace(preview);
			stats.ApplyAccessories(preview);
			stats.ApplyOutfit(stats.personality, preview, stats.GetSelectedOutfitOption());
			stats.ApplyJoyResponseOutfit(stats.personality, preview);
			stats.ApplyExperience(preview);
		}

			internal static bool BindRestoredCarePackagePreview(
			CarePackageContainer carePackage,
			CarePackageInfo info,
			string facadeId)
		{
			if (carePackage == null || info == null)
				return false;
			carePackage.info = info;
			carePackage.carePackageInstanceData =
				new CarePackageContainer.CarePackageInstanceData
				{
					info = info,
					facadeID = facadeId,
				};
			carePackage.SetAnimator();
			carePackage.SetInfoText();
			ConfigureRestoredSelection(carePackage);
			carePackage.SetReshufflingState(false);
			return true;
		}

		private static void ConfigureRestoredSelection(
			CharacterContainer character)
		{
			character.selectButton.ClearOnClick();
			character.selectButton.enabled = true;
			character.selectButton.onClick += () =>
				SelectRestoredDuplicant(character);
		}

		private static void SelectRestoredDuplicant(CharacterContainer character)
		{
			character.controller.AddDeliverable(character.stats);
			if (!character.controller.IsSelected(character.stats))
				return;
			character.selectButton.GetComponent<ImageToggleState>().SetActive();
			character.selectButton.ClearOnClick();
			character.selectButton.onClick += () =>
				DeselectRestoredDuplicant(character);
			character.selectedBorder.SetActive(true);
			character.titleBar.color = character.selectedTitleColor;
			PlayRestoredSelectionFeedback(character);
		}

		private static void DeselectRestoredDuplicant(CharacterContainer character)
		{
			character.controller.RemoveDeliverable(character.stats);
			character.selectButton.GetComponent<ImageToggleState>().SetInactive();
			character.selectButton.Deselect();
			ConfigureRestoredSelection(character);
			character.selectedBorder.SetActive(false);
			character.titleBar.color = character.deselectedTitleColor;
			PlayRestoredDeselectionFeedback(character);
		}

		private static void ConfigureRestoredSelection(
			CarePackageContainer carePackage)
		{
			carePackage.selectButton.ClearOnClick();
			carePackage.selectButton.enabled = true;
			carePackage.selectButton.onClick += () =>
				SelectRestoredCarePackage(carePackage);
		}

		private static void SelectRestoredCarePackage(
			CarePackageContainer carePackage)
		{
			var delivery = carePackage.carePackageInstanceData;
			carePackage.controller.AddDeliverable(delivery);
			if (!carePackage.controller.IsSelected(delivery))
				return;
			carePackage.selectButton.GetComponent<ImageToggleState>().SetActive();
			carePackage.selectButton.ClearOnClick();
			carePackage.selectButton.onClick += () =>
				DeselectRestoredCarePackage(carePackage);
			carePackage.selectedBorder.SetActive(true);
			carePackage.titleBar.color = carePackage.selectedTitleColor;
		}

		private static void DeselectRestoredCarePackage(
			CarePackageContainer carePackage)
		{
			carePackage.controller.RemoveDeliverable(
				carePackage.carePackageInstanceData);
			carePackage.selectButton.GetComponent<ImageToggleState>().SetInactive();
			carePackage.selectButton.Deselect();
			ConfigureRestoredSelection(carePackage);
			carePackage.selectedBorder.SetActive(false);
			carePackage.titleBar.color = carePackage.deselectedTitleColor;
		}
	}
}
