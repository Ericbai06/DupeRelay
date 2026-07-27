using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Bionic;

namespace ONI_Together.Patches.DLC.Bionic
{
	[HarmonyPatch(typeof(RemoteWorkTerminal), nameof(RemoteWorkTerminal.FutureDock), MethodType.Setter)]
	internal static class RemoteWorkerDockSelectionPatch
	{
		internal static bool Prefix(RemoteWorkTerminal __instance, RemoteWorkerDock value)
		{
			if (!DeterministicSimulation.ControlsSimulation ||
			    DeterministicSimulation.IsSimulating ||
			    RemoteWorkerDockSelectionSync.IsApplying)
				return true;
			RemoteWorkerDockSelectionSync.SendRequest(__instance, value);
			return false;
		}
	}

}
