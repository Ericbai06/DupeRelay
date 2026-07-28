using System.Collections.Generic;
using System.Linq;

namespace ONI_Together.Networking.Packets.Social
{
	internal static partial class ImmigrantOfferState
	{
		private static bool IsRestoredCurrentOffer(
			ImmigrantOfferGenerationRequest request)
			=> _current != null
			   && _current.Screen == null
			   && _current.Telepad == null
			   && _current.TelepadNetId == request.Identity.PrintingPodNetId
			   && _current.Generation == request.Identity.Generation;

		internal static bool TryRehydrateRestoredOffer(
			ImmigrantOfferGenerationRequest request)
		{
			if (!IsRestoredCurrentOffer(request))
				return false;
			ImmigrantScreen screen = ImmigrantScreen.instance;
			if (screen == null
			    || request.Telepad == null
			    || !IsCurrentImmigration(request.Identity.Generation))
				return false;
			if (!TryCreateRestoredContainers(screen, _current.Offers))
			{
				CleanupScreen(screen);
				return false;
			}
			screen.telepad = request.Telepad;
			_current.Immigration = Immigration.Instance;
			_current.Screen = screen;
			_current.Telepad = request.Telepad;
			if (request.Present)
				Present(screen);
			return true;
		}

		private static bool TryCreateRestoredContainers(
			ImmigrantScreen screen,
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			if (screen.containers != null && screen.containers.Count != 0)
				return false;
			screen.DisableProceedButton();
			screen.OnReplacedEvent = null;
			screen.numberOfDuplicantOptions = offers.Count(offer => offer.IsDuplicant);
			screen.numberOfCarePackageOptions =
				offers.Count - screen.numberOfDuplicantOptions;
			screen.containers = new List<ITelepadDeliverableContainer>(offers.Count);
			screen.selectedDeliverables = new List<ITelepadDeliverable>();
			for (int index = 0; index < offers.Count; index++)
			{
				if (!TryCreateRestoredContainer(
					    screen, offers[index], out ITelepadDeliverableContainer container))
					return false;
				screen.containers.Add(container);
				Preinitialized.Add(container);
			}
			return true;
		}

		private static bool TryCreateRestoredContainer(
			ImmigrantScreen screen,
			ImmigrantOptionEntry offer,
			out ITelepadDeliverableContainer container)
		{
			container = null;
			if (offer.IsDuplicant
			    && TryCreateRestoredDuplicant(screen, offer, out CharacterContainer character))
			{
				container = character;
				return true;
			}
			if (!offer.IsDuplicant
			    && TryCreateRestoredCarePackage(
				    screen, offer, out CarePackageContainer carePackage))
			{
				container = carePackage;
				return true;
			}
			return false;
		}

		private static bool TryCreateRestoredDuplicant(
			ImmigrantScreen screen,
			ImmigrantOptionEntry offer,
			out CharacterContainer character)
		{
			character = null;
			if (!TryCreateRestoredDuplicantStats(offer, out MinionStartingStats stats))
				return false;
			if (screen.containerPrefab == null || screen.containerParent == null)
				return false;
			character = Util.KInstantiateUI<CharacterContainer>(
				screen.containerPrefab.gameObject, screen.containerParent, false);
			if (character == null)
				return false;
			character.SetReshufflingState(false);
			InitializeRestoredDuplicantContainer(character);
			BindRestoredController(screen, character);
			if (BindRestoredDuplicantPreview(character, stats))
				return true;
			Util.KDestroyGameObject(character.gameObject);
			character = null;
			return false;
		}

		private static bool TryCreateRestoredCarePackage(
			ImmigrantScreen screen,
			ImmigrantOptionEntry offer,
			out CarePackageContainer carePackage)
		{
			carePackage = null;
			if (!TryResolveRestoredCarePackage(offer, out CarePackageInfo info))
				return false;
			if (screen.carePackageContainerPrefab == null
			    || screen.containerParent == null)
				return false;
			carePackage = Util.KInstantiateUI<CarePackageContainer>(
				screen.carePackageContainerPrefab.gameObject,
				screen.containerParent, false);
			if (carePackage == null)
				return false;
			if (!InitializeRestoredCarePackageContainer(carePackage))
			{
				Util.KDestroyGameObject(carePackage.gameObject);
				carePackage = null;
				return false;
			}
			BindRestoredController(screen, carePackage);
			if (BindRestoredCarePackagePreview(
				    carePackage, info, offer.CarePackageFacadeId))
				return true;
			Util.KDestroyGameObject(carePackage.gameObject);
			carePackage = null;
			return false;
		}

		private static void InitializeRestoredDuplicantContainer(
			CharacterContainer character)
		{
			character.iconGroups = new List<UnityEngine.GameObject>();
			character.traitEntries = new List<UnityEngine.GameObject>();
			character.expectationLabels = new List<LocText>();
			character.aptitudeEntries = new List<UnityEngine.GameObject>();
			if (!CharacterContainer.containers.Contains(character))
				CharacterContainer.containers.Add(character);
		}

		private static bool InitializeRestoredCarePackageContainer(
			CarePackageContainer carePackage)
		{
			if (carePackage.professionIcons == null)
				return false;
			carePackage.professionIconMap =
				new Dictionary<string, UnityEngine.Sprite>();
			foreach (CarePackageContainer.ProfessionIcon icon in
			         carePackage.professionIcons)
				carePackage.professionIconMap.Add(icon.professionName, icon.iconImg);
			if (!CarePackageContainer.containers.Contains(carePackage))
				CarePackageContainer.containers.Add(carePackage);
			return true;
		}

		private static void BindRestoredController(
			ImmigrantScreen screen,
			CharacterContainer character)
			=> character.SetController(screen);

		private static void BindRestoredController(
			ImmigrantScreen screen,
			CarePackageContainer carePackage)
			=> carePackage.SetController(screen);
	}
}
