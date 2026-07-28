using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ImmigrantOfferState
	{
		internal static bool ApplyingReshuffle { get; private set; }

		internal static bool TryCreateReshuffle(
			CharacterContainer container,
			bool isStarter,
			string aptitudeId,
			IReadOnlyList<Tag> models,
			out ImmigrantReshufflePacket packet)
			=> TryCreateReshuffle(
				container,
				CreateCharacterTarget(container, isStarter, aptitudeId, models),
				out packet);

		internal static bool TryCreateReshuffle(
			CarePackageContainer container,
			bool isStarter,
			out ImmigrantReshufflePacket packet)
			=> TryCreateReshuffle(
				container,
				new ImmigrantReshuffleTarget
				{
					EntryType = ImmigrantReshuffleEntryType.CarePackage,
					IsStarter = isStarter,
				},
				out packet);

		internal static bool TryCreateReshuffleAll(
			MinionSelectScreen screen,
			out ImmigrantReshufflePacket packet)
		{
			packet = null;
			if (_current?.Screen == null
			    || !ReferenceEquals(_current.Screen, screen)
			    || !TryResolveCurrentTelepad(out _))
				return false;
			var targets = new List<ImmigrantReshuffleTarget>(
				_current.Screen.containers.Count);
			for (int index = 0; index < _current.Screen.containers.Count; index++)
			{
				ITelepadDeliverableContainer container =
					_current.Screen.containers[index];
				ImmigrantReshuffleTarget target;
				if (container is CharacterContainer character)
					target = CreateCharacterTarget(
						character, screen.IsStarterMinion,
						character.guaranteedAptitudeID,
						character.permittedModels);
				else if (container is CarePackageContainer)
					target = new ImmigrantReshuffleTarget
					{
						EntryType = ImmigrantReshuffleEntryType.CarePackage,
						IsStarter = screen.IsStarterMinion,
					};
				else
					return false;
				target.OptionIndex = index;
				targets.Add(target);
			}
			packet = CreateReshufflePacket(targets);
			return packet != null;
		}

		internal static bool TryReshuffle(ImmigrantReshufflePacket packet)
		{
			if (!IsCurrentReshuffleAdmissionValid(packet)
			    || !TryResolveReshuffleTargets(
				    packet.Targets, out List<ResolvedReshuffleTarget> targets))
				return false;
			var replacements = new List<ImmigrantOfferReplacement>(targets.Count);
			foreach (ResolvedReshuffleTarget target in targets)
			{
				ImmigrantOptionEntry offer = ApplyReshuffle(target);
				if (!offer.HasValidWireShape())
					throw new InvalidOperationException(
						"Deterministic immigrant reshuffle produced an invalid offer");
				replacements.Add(new ImmigrantOfferReplacement(
					target.Request.OptionIndex, offer));
			}
			var input = new ImmigrantOfferTransactionInput(
				new ImmigrantOfferIdentity(
					_current.TelepadNetId, _current.Generation),
				_current.Offers,
				replacements);
			if (!TryApplyReshuffleTransaction(input, out var result))
				throw new InvalidOperationException(
					"Deterministic immigrant reshuffle produced an invalid transaction");
			_current.Offers = result.Offers;
			_current.Commitment = result.Commitment;
			return true;
		}

		private static bool TryCreateReshuffle(
			ITelepadDeliverableContainer container,
			ImmigrantReshuffleTarget target,
			out ImmigrantReshufflePacket packet)
		{
			packet = null;
			if (_current?.Screen?.containers == null
			    || !TryResolveCurrentTelepad(out _))
				return false;
			int index = _current.Screen.containers.IndexOf(container);
			if (index < 0)
				return false;
			target.OptionIndex = index;
			packet = CreateReshufflePacket(new[] { target });
			return packet != null;
		}

		private static ImmigrantReshufflePacket CreateReshufflePacket(
			IEnumerable<ImmigrantReshuffleTarget> targets)
			=> _current == null
				? null
				: ImmigrantReshufflePacket.Create(
					_current.TelepadNetId,
					_current.Generation,
					_current.Commitment,
					targets);

		private static ImmigrantReshuffleTarget CreateCharacterTarget(
			CharacterContainer container,
			bool isStarter,
			string aptitudeId,
			IReadOnlyList<Tag> models)
			=> new()
			{
				EntryType = ImmigrantReshuffleEntryType.Character,
				IsStarter = isStarter,
				GuaranteedAptitudeId = aptitudeId ?? string.Empty,
				PermittedModelIds = models?
					.Select(model => model.ToString()).ToList()
					?? new List<string>(),
			};

		private static bool IsCurrentReshuffleAdmissionValid(
			ImmigrantReshufflePacket packet)
			=> _current != null
			   && packet.PrintingPodNetId == _current.TelepadNetId
			   && packet.OfferGeneration == _current.Generation
			   && string.Equals(
				   packet.OfferCommitment, _current.Commitment,
				   StringComparison.Ordinal)
			   && TryResolveCurrentTelepad(out _);

		private static bool TryResolveReshuffleTargets(
			IReadOnlyList<ImmigrantReshuffleTarget> requests,
			out List<ResolvedReshuffleTarget> targets)
		{
			targets = new List<ResolvedReshuffleTarget>(requests.Count);
			if (_current.Screen?.containers == null)
				return false;
			foreach (ImmigrantReshuffleTarget request in requests)
			{
				if (request.OptionIndex >= _current.Screen.containers.Count)
					return false;
				ITelepadDeliverableContainer container =
					_current.Screen.containers[request.OptionIndex];
				if (!TryResolveReshuffleTarget(request, container, out var target))
					return false;
				targets.Add(target);
			}
			return true;
		}

		private static bool TryResolveReshuffleTarget(
			ImmigrantReshuffleTarget request,
			ITelepadDeliverableContainer container,
			out ResolvedReshuffleTarget target)
		{
			target = default;
			if (container is CarePackageContainer carePackage)
			{
				if (request.EntryType != ImmigrantReshuffleEntryType.CarePackage
				    || carePackage.controller == null
				    || carePackage.controller.IsStarterMinion != request.IsStarter)
					return false;
				target = new ResolvedReshuffleTarget(request, null, carePackage, null);
				return true;
			}
			if (container is not CharacterContainer character
			    || request.EntryType != ImmigrantReshuffleEntryType.Character
			    || character.controller == null
			    || character.controller.IsStarterMinion != request.IsStarter
			    || !TryResolveCharacterSelectors(
				    character, request, out List<Tag> models))
				return false;
			target = new ResolvedReshuffleTarget(request, character, null, models);
			return true;
		}

		private static bool TryResolveCharacterSelectors(
			CharacterContainer character,
			ImmigrantReshuffleTarget request,
			out List<Tag> models)
		{
			models = request.PermittedModelIds.Select(TagManager.Create).ToList();
			if (models.Count == 0
			    || character.allMinionModels == null
			    || models.Any(model => !character.allMinionModels.Contains(model)))
				return false;
			if (request.GuaranteedAptitudeId.Length == 0)
				return true;
			Database.SkillGroup group =
				Db.Get()?.SkillGroups.TryGet(request.GuaranteedAptitudeId);
			return group != null && group.allowAsAptitude;
		}

		private static ImmigrantOptionEntry ApplyReshuffle(
			ResolvedReshuffleTarget target)
		{
			if (target.Character != null)
			{
				CharacterContainer character = target.Character;
				character.guaranteedAptitudeID =
					target.Request.GuaranteedAptitudeId.Length == 0
						? null
						: target.Request.GuaranteedAptitudeId;
				character.permittedModels = target.Models;
				UpdateCharacterSelectorPresentation(character);
				KBatchedAnimController effect = character.fxAnim;
				if (!DeterministicCommandContext.IssuedBySelf)
					character.fxAnim = null;
				ApplyingReshuffle = true;
				try
				{
					character.Reshuffle(target.Request.IsStarter);
				}
				finally
				{
					ApplyingReshuffle = false;
					character.fxAnim = effect;
				}
				return ImmigrantOptionEntry.FromGameDeliverable(character.stats);
			}
			CarePackageContainer carePackage = target.CarePackage;
			ApplyingReshuffle = true;
			try
			{
				carePackage.Reshuffle(target.Request.IsStarter);
			}
			finally
			{
				ApplyingReshuffle = false;
			}
			return ImmigrantOptionEntry.FromGameDeliverable(
				carePackage.carePackageInstanceData);
		}

		private static void UpdateCharacterSelectorPresentation(
			CharacterContainer character)
		{
			if (character.selectedArchetypeIcon != null)
			{
				Database.SkillGroup group = string.IsNullOrEmpty(
						character.guaranteedAptitudeID)
					? null
					: Db.Get()?.SkillGroups.TryGet(character.guaranteedAptitudeID);
				character.selectedArchetypeIcon.sprite = group == null
					? character.dropdownArrowIcon
					: Assets.GetSprite(group.archetypeIcon);
			}
			if (character.selectedModelIcon == null)
				return;
			string sprite = character.permittedModels.Count == 1
			                && character.permittedModels[0]
			                == GameTags.Minions.Models.Bionic
				? "ui_duplicant_bionicminion_selection"
				: character.permittedModels.Count == 1
				  && character.permittedModels[0]
				  == GameTags.Minions.Models.Standard
					? "ui_duplicant_minion_selection"
					: character.allModelSprite;
			character.selectedModelIcon.sprite = Assets.GetSprite(sprite);
		}

		private readonly struct ResolvedReshuffleTarget
		{
			internal ImmigrantReshuffleTarget Request { get; }
			internal CharacterContainer Character { get; }
			internal CarePackageContainer CarePackage { get; }
			internal List<Tag> Models { get; }

			internal ResolvedReshuffleTarget(
				ImmigrantReshuffleTarget request,
				CharacterContainer character,
				CarePackageContainer carePackage,
				List<Tag> models)
			{
				Request = request;
				Character = character;
				CarePackage = carePackage;
				Models = models;
			}
		}
	}
}
