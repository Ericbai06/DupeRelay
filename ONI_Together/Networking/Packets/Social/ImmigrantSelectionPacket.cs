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
			OfferCommitment = reader.ReadString();
			RejectAll = reader.ReadBoolean();
			SelectedOption = RejectAll
				? ImmigrantOptionEntry.INVALID
				: ImmigrantOptionEntry.Deserialize(reader);
			ValidateWire();
		}

		public static bool IsSelectionRequestValid(
			DispatchContext context,
			bool protocolVerified,
			int printingPodNetId,
			bool rejectAll,
			ImmigrantOptionEntry selectedOption)
			=> context.IsDeterministicCommand
			   && protocolVerified
			   && printingPodNetId > 0
			   && (rejectAll
				   ? !selectedOption.IsValid
				   : selectedOption.HasValidWireShape());

		internal static bool IsCurrentOfferAdmissionValid(
			int currentTelepadNetId,
			int currentOfferGeneration,
			IReadOnlyList<ImmigrantOptionEntry> currentOffers,
			int printingPodNetId,
			int offerGeneration,
			bool rejectAll,
			ImmigrantOptionEntry selectedOption)
		{
			if (currentTelepadNetId <= 0
			    || currentTelepadNetId != printingPodNetId
			    || currentOfferGeneration < 0
			    || currentOfferGeneration != offerGeneration
			    || currentOffers == null
			    || currentOffers.Count == 0)
				return false;
			return rejectAll
				? !selectedOption.IsValid
				: selectedOption.HasValidWireShape()
				  && currentOffers.Any(option => option.ContentEquals(selectedOption));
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
			if (!MultiplayerSession.InSession
			    || !IsSelectionRequestValid(
				    context, PacketHandler.IsVerifiedCommandSender(context),
				    PrintingPodNetId, RejectAll, SelectedOption)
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
