using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(typeof(ImmigrantScreen), nameof(ImmigrantScreen.OnProceed))]
	internal static class ImmigrantScreenProceedPatch
	{
		private static bool Prefix(ImmigrantScreen __instance)
		{
			if (!MultiplayerSession.InSession)
				return true;
			if (!DeterministicSimulation.Active
			    || __instance.selectedDeliverables.Count != 1)
				return false;

			NetworkIdentity telepadIdentity =
				__instance.Telepad?.GetComponent<NetworkIdentity>();
			if (telepadIdentity == null || telepadIdentity.NetId <= 0)
				return false;
			ITelepadDeliverable deliverable =
				__instance.selectedDeliverables[0];
			if (deliverable == null)
				return false;
			ImmigrantOptionEntry selected =
				ImmigrantOptionEntry.FromGameDeliverable(deliverable);
			if (!selected.IsValid)
				return false;

			Submit(new ImmigrantSelectionPacket
			{
				PrintingPodNetId = telepadIdentity.NetId,
				SelectedOption = selected,
			});
			return false;
		}

		internal static bool Submit(ImmigrantSelectionPacket packet)
		{
			if (MultiplayerSession.IsTransportHost)
				return DeterministicSimulation.ScheduleHostCommand(packet);
			return PacketSender.SendToHost(
				packet, PacketSendMode.ReliableImmediate);
		}
	}

	[HarmonyPatch(typeof(ImmigrantScreen), "OnRejectAll")]
	internal static class ImmigrantScreenRejectPatch
	{
		private static bool Prefix()
		{
			if (!MultiplayerSession.InSession)
				return true;
			if (!DeterministicSimulation.Active)
				return false;

			ImmigrantScreenProceedPatch.Submit(
				ImmigrantSelectionPacket.CreateRejectAll());
			return false;
		}
	}
}
