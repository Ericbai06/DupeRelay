using System.Collections.Generic;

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
			screen.Initialize(request.Telepad);
			if (!TryMaterializeContainers(screen, _current.Offers))
			{
				CleanupScreen(screen);
				return false;
			}
			_current.Immigration = Immigration.Instance;
			_current.Screen = screen;
			_current.Telepad = request.Telepad;
			if (request.Present)
				Present(screen);
			return true;
		}

		private static bool TryMaterializeContainers(
			ImmigrantScreen screen,
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			if (screen.containers == null
			    || screen.containers.Count != offers.Count)
				return false;
			for (int index = 0; index < offers.Count; index++)
			{
				if (!TryMaterializeContainer(
					    screen.containers[index], offers[index]))
					return false;
				Preinitialized.Add(screen.containers[index]);
			}
			return true;
		}

		private static bool TryMaterializeContainer(
			ITelepadDeliverableContainer container,
			ImmigrantOptionEntry offer)
		{
			if (container is CharacterContainer character
			    && offer.ToGameDeliverable() is MinionStartingStats stats)
			{
				character.Initialize();
				character.stats = stats;
				character.SetMinion(stats);
				return true;
			}
			if (container is CarePackageContainer carePackage
			    && offer.ToGameDeliverable() is CarePackageInfo info)
			{
				carePackage.Initialize();
				carePackage.carePackageInstanceData =
					new CarePackageContainer.CarePackageInstanceData
					{
						info = info,
						facadeID = offer.CarePackageFacadeId,
					};
				return true;
			}
			return false;
		}
	}
}
