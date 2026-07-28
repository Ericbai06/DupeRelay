using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Interfaces.Networking;
using Shared.Profiling;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ONI_Together.Networking.Packets.Social
{
	internal readonly struct ImmigrantOfferIdentity
	{
		internal int PrintingPodNetId { get; }
		internal int Generation { get; }

		internal ImmigrantOfferIdentity(int printingPodNetId, int generation)
		{
			PrintingPodNetId = printingPodNetId;
			Generation = generation;
		}
	}

	internal readonly struct CurrentImmigrantOfferAdmission
	{
		internal ImmigrantOfferIdentity Identity { get; }
		internal IReadOnlyList<ImmigrantOptionEntry> Offers { get; }

		internal CurrentImmigrantOfferAdmission(
			ImmigrantOfferIdentity identity,
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			Identity = identity;
			Offers = offers;
		}
	}

	internal readonly struct ImmigrantSelectionAdmission
	{
		internal ImmigrantOfferIdentity Identity { get; }
		internal bool RejectAll { get; }
		internal ImmigrantOptionEntry SelectedOption { get; }

		internal ImmigrantSelectionAdmission(
			ImmigrantOfferIdentity identity,
			bool rejectAll,
			ImmigrantOptionEntry selectedOption)
		{
			Identity = identity;
			RejectAll = rejectAll;
			SelectedOption = selectedOption;
		}
	}

	public class ImmigrantSelectionPacket : IPacket, IDeterministicGameCommand
	{
		public int PrintingPodNetId;
		public int OfferGeneration;
		public string OfferCommitment = string.Empty;
		public bool RejectAll;
		public ImmigrantOptionEntry SelectedOption = ImmigrantOptionEntry.INVALID;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			ValidateWire();
			writer.Write(PrintingPodNetId);
			writer.Write(OfferGeneration);
			writer.Write(OfferCommitment);
			writer.Write(RejectAll);
			if (!RejectAll)
				SelectedOption.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			PrintingPodNetId = reader.ReadInt32();
			OfferGeneration = reader.ReadInt32();
			OfferCommitment = BoundedUtf8StringReader.Read(
				reader, 64, "immigrant offer commitment");
			RejectAll = reader.ReadBoolean();
			SelectedOption = RejectAll
				? ImmigrantOptionEntry.INVALID
				: ImmigrantOptionEntry.Deserialize(reader);
			ValidateWire();
		}

		internal static bool IsSelectionRequestValid(
			DispatchContext context,
			bool protocolVerified,
			ImmigrantSelectionAdmission requested)
			=> context.IsDeterministicCommand
			   && protocolVerified
			   && requested.Identity.PrintingPodNetId > 0
			   && (requested.RejectAll
				   ? !requested.SelectedOption.IsValid
				   : requested.SelectedOption.HasValidWireShape());

		internal static bool IsCurrentOfferAdmissionValid(
			CurrentImmigrantOfferAdmission current,
			ImmigrantSelectionAdmission requested)
		{
			if (current.Identity.PrintingPodNetId <= 0
			    || current.Identity.PrintingPodNetId
			    != requested.Identity.PrintingPodNetId
			    || current.Identity.Generation < 0
			    || current.Identity.Generation != requested.Identity.Generation
			    || current.Offers == null
			    || current.Offers.Count == 0)
				return false;
			return requested.RejectAll
				? !requested.SelectedOption.IsValid
				: requested.SelectedOption.HasValidWireShape()
					  && current.Offers.Any(option =>
						  option.MatchesOfferIdentity(requested.SelectedOption));
		}

		public static ImmigrantSelectionPacket CreateRejectAll(
			int printingPodNetId,
			int offerGeneration)
			=> new()
			{
				PrintingPodNetId = printingPodNetId,
				OfferGeneration = offerGeneration,
				RejectAll = true,
			};

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			DispatchContext context = PacketHandler.CurrentContext;
			var identity = new ImmigrantOfferIdentity(
				PrintingPodNetId,
				OfferGeneration);
			var requested = new ImmigrantSelectionAdmission(
				identity,
				RejectAll,
				SelectedOption);
			if (!MultiplayerSession.InSession
			    || !IsSelectionRequestValid(
				    context, PacketHandler.IsVerifiedCommandSender(context),
				    requested)
			    || !ImmigrantOfferState.IsCurrentAdmissionValid(this))
			{
				DebugConsole.LogWarning(
					$"[ImmigrantSelectionPacket] Rejected selection from {context.SenderId}");
				return;
			}

			if (RejectAll)
				ApplyRejectAll();
			else
				DeliverSelectedOption();
		}

		private void ApplyRejectAll()
		{
			if (ImmigrantOfferState.TryConsume(this, out Telepad telepad))
				telepad.RejectAll();
		}

		private void DeliverSelectedOption()
		{
			ITelepadDeliverable deliverable = SelectedOption.ToGameDeliverable();
			if (deliverable == null)
			{
				DebugConsole.LogWarning(
					"[ImmigrantSelectionPacket] Selected option could not be materialized");
				return;
			}
			if (ImmigrantOfferState.TryConsume(this, out Telepad telepad))
				telepad.OnAcceptDelivery(deliverable);
		}

		private void ValidateWire()
		{
			if (PrintingPodNetId <= 0
			    || OfferGeneration < 0
			    || !ImmigrantOfferState.IsCanonicalCommitment(OfferCommitment)
			    || RejectAll && SelectedOption.IsValid
			    || !RejectAll && !SelectedOption.HasValidWireShape())
				throw new InvalidDataException("Invalid immigrant selection request");
		}
	}
}
