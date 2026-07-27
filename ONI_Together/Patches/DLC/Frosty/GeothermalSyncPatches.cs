using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Frosty;

namespace ONI_Together.Patches.DLC.Frosty
{
	internal static class GeothermalControllerSync
	{
		internal static void SendButtonRequest(GeothermalController.StatesInstance smi)
		{
			GeothermalController controller = smi?.master;
			int targetNetId = controller?.GetNetIdentity()?.NetId ?? 0;
			if (targetNetId == 0 || !TryGetDesiredProgress(controller.State, out var desired))
				return;
			PacketSender.SendToAllOtherPeers(new GeothermalControllerRequestPacket(
				targetNetId, controller.State, desired));
		}

		private static bool TryGetDesiredProgress(
			GeothermalController.ProgressState current,
			out GeothermalController.ProgressState desired)
		{
			desired = current switch
			{
				GeothermalController.ProgressState.NOT_STARTED => GeothermalController.ProgressState.FETCHING_STEEL,
				GeothermalController.ProgressState.FETCHING_STEEL => GeothermalController.ProgressState.NOT_STARTED,
				GeothermalController.ProgressState.RECONNECTING_PIPES => GeothermalController.ProgressState.NOT_STARTED,
				GeothermalController.ProgressState.AT_CAPACITY => GeothermalController.ProgressState.COMPLETE,
				_ => current
			};
			return desired != current;
		}
	}

	[HarmonyPatch]
	internal static class GeothermalControllerButtonPatch
	{
		internal static System.Reflection.MethodBase TargetMethod()
			=> AccessTools.Method(typeof(GeothermalController.StatesInstance),
				"ISidescreenButtonControl.OnSidescreenButtonPressed");

		internal static bool Prefix(GeothermalController.StatesInstance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			GeothermalControllerSync.SendButtonRequest(__instance);
			return false;
		}
	}
}
