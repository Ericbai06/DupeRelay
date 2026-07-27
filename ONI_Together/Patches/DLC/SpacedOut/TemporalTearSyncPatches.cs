using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	internal static class TemporalTearSync
	{
		internal static bool TryFire(int openerNetId)
		{
			if (!NetworkIdentityRegistry.TryGet(openerNetId, out var identity))
				return false;
			TemporalTearOpener.Instance opener = identity.gameObject.GetSMI<TemporalTearOpener.Instance>();
			ClusterPOIManager manager = ClusterManager.Instance?.GetClusterPOIManager();
			if (opener == null || manager == null || manager.IsTemporalTearOpen() ||
			    !opener.SidescreenButtonInteractable())
				return false;
			Traverse.Create(opener).Method("FireTemporalTearOpener", opener).GetValue();
			return true;
		}

	}

	[HarmonyPatch(typeof(TemporalTearOpener.Instance), "FireTemporalTearOpener", typeof(TemporalTearOpener.Instance))]
	internal static class TemporalTearFirePatch
	{
		internal static bool Prefix(TemporalTearOpener.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			int netId = __instance.gameObject.GetNetIdentity()?.NetId ?? 0;
			if (netId != 0)
			{
				var request = new TemporalTearRequestPacket { OpenerNetId = netId };
				if (MultiplayerSession.IsTransportHost)
					DeterministicSimulation.ScheduleHostCommand(request);
				else
					PacketSender.SendToAllOtherPeers(request);
			}
			return false;
		}
	}
}
