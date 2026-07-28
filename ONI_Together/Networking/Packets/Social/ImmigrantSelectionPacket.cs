using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Patches.GamePatches;
using Shared.Profiling;
using Shared.Interfaces.Networking;
using System.IO;

namespace ONI_Together.Networking.Packets.Social
{
	public class ImmigrantSelectionPacket : IPacket, IDeterministicGameCommand
	{
		public int PrintingPodNetId;
		public bool RejectAll;
		public ImmigrantOptionEntry SelectedOption = ImmigrantOptionEntry.INVALID;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			writer.Write(PrintingPodNetId);
			writer.Write(RejectAll);
			if (!RejectAll)
				SelectedOption.Serialize(writer);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			PrintingPodNetId = reader.ReadInt32();
			RejectAll = reader.ReadBoolean();
			SelectedOption = RejectAll
				? ImmigrantOptionEntry.INVALID
				: ImmigrantOptionEntry.Deserialize(reader);
		}

		public static bool IsSelectionRequestValid(
			DispatchContext context,
			bool protocolVerified,
			int printingPodNetId,
			bool rejectAll,
			ImmigrantOptionEntry selectedOption)
		{
			if (!context.IsDeterministicCommand || !protocolVerified)
				return false;
			if (rejectAll)
				return printingPodNetId == 0 && !selectedOption.IsValid;
			return printingPodNetId > 0 && selectedOption.HasValidWireShape();
		}

		public static ImmigrantSelectionPacket CreateRejectAll() => new()
		{
			PrintingPodNetId = 0,
			RejectAll = true,
		};

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.InSession)
				return;

			DispatchContext context = PacketHandler.CurrentContext;
			if (!IsSelectionRequestValid(
				    context, PacketHandler.IsVerifiedCommandSender(context),
					PrintingPodNetId, RejectAll, SelectedOption))
			{
				DebugConsole.LogWarning($"[ImmigrantSelectionPacket] Rejected selection from {context.SenderId}");
				return;
			}

			if (RejectAll)
			{
				ApplyRejectAll();
				return;
			}

			DeliverSelectedOption();
		}

		private static void ApplyRejectAll()
		{
			Immigration.Instance?.EndImmigration();
			CloseScreen();
		}

		private void DeliverSelectedOption()
		{
			if (!NetworkIdentityRegistry.TryGetComponent(
				    PrintingPodNetId, out Telepad telepad))
			{
				DebugConsole.LogWarning(
					$"[ImmigrantSelectionPacket] No Telepad for NetId {PrintingPodNetId}");
				return;
			}

			ITelepadDeliverable deliverable = SelectedOption.ToGameDeliverable();
			if (deliverable == null)
			{
				DebugConsole.LogWarning("[ImmigrantSelectionPacket] Selected option could not be materialized");
				return;
			}

			CloseScreen();
			telepad.OnAcceptDelivery(deliverable);
		}

		private static void CloseScreen()
		{
			if (ImmigrantScreen.instance != null && ImmigrantScreen.instance.gameObject.activeInHierarchy)
				ImmigrantScreen.instance.Deactivate();
		}
	}
}
