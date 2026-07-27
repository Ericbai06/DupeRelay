using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Patches.DLC.Aquatic
{
	[HarmonyPatch(
		typeof(MinnowImperativePOIStates.Instance),
		nameof(MinnowImperativePOIStates.Instance.OnSidescreenButtonPressed))]
	internal static class MinnowPoiButtonPatch
	{
		internal static bool Prefix(
			MinnowImperativePOIStates.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation)
				return true;
			DeterministicGameplayEventPacket.Submit(
				DeterministicGameplayEventKind.MinnowToggleDelivery,
				__instance.gameObject);
			return false;
		}
	}

	[HarmonyPatch]
	internal static class DeterministicMinnowQuestPopupCallbackPatch
	{
		private static System.Collections.Generic.IEnumerable<MethodBase>
			TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(MinnowImperativePOIStates.Instance)))
				if (method.Name.StartsWith("<ShowQuestPopup>"))
					yield return method;
		}

		private static bool Prefix(
			MinnowImperativePOIStates.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.MinnowDiscover,
					__instance.gameObject);
			KSelectable selectable =
				__instance.gameObject.GetComponent<KSelectable>();
			SelectTool.Instance.Select(null);
			SelectTool.Instance.Select(selectable);
			return false;
		}
	}
}
