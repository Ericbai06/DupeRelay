using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	[HarmonyPatch(typeof(CryoTank), nameof(CryoTank.OnSidescreenButtonPressed))]
	internal static class CryoTankButtonPatch
	{
		internal static bool Prefix(CryoTank __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			int netId = __instance.GetNetId();
			if (netId != 0)
			{
				var request = new CryoTankActivationRequestPacket { TargetNetId = netId };
				if (MultiplayerSession.IsTransportHost)
					DeterministicSimulation.ScheduleHostCommand(request);
				else
					PacketSender.SendToAllOtherPeers(request);
			}
			return false;
		}
	}
}
