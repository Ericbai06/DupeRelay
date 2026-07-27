using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	internal static class StudyableSync
	{
		internal static bool TrySetMarked(int netId, bool expected, bool desired)
		{
			if (!NetworkIdentityRegistry.TryGetComponent(netId, out Studyable studyable) ||
			    studyable.Studied || GetMarked(studyable) != expected || expected == desired)
				return false;
			Traverse.Create(studyable).Field("markedForStudy").SetValue(desired);
			studyable.Refresh();
			return true;
		}

		internal static bool GetMarked(Studyable target)
			=> Traverse.Create(target).Field("markedForStudy").GetValue<bool>();
	}

	[HarmonyPatch(typeof(Studyable), nameof(Studyable.OnSidescreenButtonPressed))]
	internal static class StudyableButtonPatch
	{
		internal static bool Prefix(Studyable __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			bool marked = StudyableSync.GetMarked(__instance);
			int netId = __instance.GetNetId();
			if (netId != 0)
			{
				var request = new StudyableRequestPacket
				{
					TargetNetId = netId,
					ExpectedMarked = marked,
					DesiredMarked = !marked
				};
				if (MultiplayerSession.IsTransportHost)
					DeterministicSimulation.ScheduleHostCommand(request);
				else
					PacketSender.SendToAllOtherPeers(request);
			}
			return false;
		}
	}
}
