using System.Collections.Generic;
using System.Linq;

namespace ONI_Together.Networking.Packets.Social
{
	internal readonly struct ImmigrantOfferReplacement
	{
		internal int OptionIndex { get; }
		internal ImmigrantOptionEntry Offer { get; }

		internal ImmigrantOfferReplacement(
			int optionIndex,
			ImmigrantOptionEntry offer)
		{
			OptionIndex = optionIndex;
			Offer = offer;
		}
	}

	internal readonly struct ImmigrantOfferTransactionInput
	{
		internal ImmigrantOfferIdentity Identity { get; }
		internal IReadOnlyList<ImmigrantOptionEntry> CurrentOffers { get; }
		internal IReadOnlyList<ImmigrantOfferReplacement> Replacements { get; }

		internal ImmigrantOfferTransactionInput(
			ImmigrantOfferIdentity identity,
			IReadOnlyList<ImmigrantOptionEntry> currentOffers,
			IReadOnlyList<ImmigrantOfferReplacement> replacements)
		{
			Identity = identity;
			CurrentOffers = currentOffers;
			Replacements = replacements;
		}
	}

	internal readonly struct ImmigrantOfferTransactionResult
	{
		internal List<ImmigrantOptionEntry> Offers { get; }
		internal string Commitment { get; }

		internal ImmigrantOfferTransactionResult(
			List<ImmigrantOptionEntry> offers,
			string commitment)
		{
			Offers = offers;
			Commitment = commitment;
		}
	}

	internal static partial class ImmigrantOfferState
	{
		internal static bool TryApplyReshuffleTransaction(
			ImmigrantOfferTransactionInput input,
			out ImmigrantOfferTransactionResult result)
		{
			result = default;
			if (!IsValidTransactionInput(input))
				return false;
			List<ImmigrantOptionEntry> offers = CloneOffers(input.CurrentOffers);
			foreach (ImmigrantOfferReplacement replacement in input.Replacements)
				offers[replacement.OptionIndex] = CloneOffer(replacement.Offer);
			result = new ImmigrantOfferTransactionResult(
				offers,
				ComputeCommitment(
					input.Identity.PrintingPodNetId,
					input.Identity.Generation,
					offers));
			return true;
		}

		private static bool IsValidTransactionInput(
			ImmigrantOfferTransactionInput input)
		{
			if (input.Identity.PrintingPodNetId <= 0
			    || input.Identity.Generation < 0
			    || input.CurrentOffers == null
			    || input.CurrentOffers.Count == 0
			    || input.CurrentOffers.Count > DeterministicImmigrantOfferState.MaxOfferCount
			    || input.CurrentOffers.Any(offer => !offer.HasValidWireShape())
			    || input.Replacements == null
			    || input.Replacements.Count == 0
			    || input.Replacements.Count > input.CurrentOffers.Count)
				return false;
			int previousIndex = -1;
			foreach (ImmigrantOfferReplacement replacement in input.Replacements)
			{
				if (replacement.OptionIndex <= previousIndex
				    || replacement.OptionIndex >= input.CurrentOffers.Count
				    || !replacement.Offer.HasValidWireShape()
				    || replacement.Offer.EntryType
				    != input.CurrentOffers[replacement.OptionIndex].EntryType)
					return false;
				previousIndex = replacement.OptionIndex;
			}
			return true;
		}
	}
}
