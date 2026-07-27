using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Common;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Common
{
	internal static class PoiTechSync
	{
		internal static bool TryApplyRequest(PoiTechRequestPacket request)
		{
			if (request == null || !request.IsWireValid() ||
			    !TryResolve(request.TargetNetId, out var smi))
				return false;
			if (request.Kind == PoiTechRequestKind.SetPendingChore)
			{
				bool current = GetPending(smi);
				if (GetUnlocked(smi) || current != request.ExpectedValue)
					return false;
				SetPending(smi, request.DesiredValue);
				return true;
			}

			bool seen = GetSeen(smi);
			if (!GetUnlocked(smi) || seen != request.ExpectedValue)
				return false;
			smi.sm.seenNotification.Set(request.DesiredValue, smi);
			return true;
		}

		private static void SetPending(POITechItemUnlocks.Instance smi, bool desired)
		{
			var traverse = Traverse.Create(smi);
			bool hasChore = traverse.Field("unlockChore").GetValue<Chore>() != null;
			smi.sm.pendingChore.Set(desired, smi);
			if (desired && !hasChore)
				traverse.Method("CreateChore").GetValue();
			else if (!desired && hasChore)
				traverse.Method("CancelChore").GetValue();
		}

		private static bool TryResolve(int netId, out POITechItemUnlocks.Instance smi)
		{
			smi = null;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity))
				return false;
			smi = identity.gameObject.GetSMI<POITechItemUnlocks.Instance>();
			return smi != null;
		}

		internal static bool GetPending(POITechItemUnlocks.Instance smi)
			=> smi.sm.pendingChore.Get(smi);

		private static bool GetUnlocked(POITechItemUnlocks.Instance smi)
			=> smi.sm.isUnlocked.Get(smi);

		private static bool GetSeen(POITechItemUnlocks.Instance smi)
			=> smi.sm.seenNotification.Get(smi);

		private static int GetNetId(GameObject target)
		{
			if (target == null)
				return 0;
			var identity = target.AddOrGet<NetworkIdentity>();
			identity.RegisterIdentity();
			return identity.NetId;
		}

		private static void Submit(PoiTechRequestPacket request)
		{
			if (!request.IsWireValid())
				return;
			if (MultiplayerSession.IsTransportHost)
				DeterministicSimulation.ScheduleHostCommand(request);
			else
				PacketSender.SendToAllOtherPeers(request);
		}

		[HarmonyPatch(typeof(POITechItemUnlocks.Instance),
			nameof(POITechItemUnlocks.Instance.OnSidescreenButtonPressed))]
		internal static class ButtonPatch
		{
			internal static bool Prefix(POITechItemUnlocks.Instance __instance)
			{
				if (!DeterministicSimulation.ControlsSimulation ||
				    DeterministicSimulation.IsSimulating)
					return true;
				bool pending = GetPending(__instance);
				Submit(new PoiTechRequestPacket
				{
					TargetNetId = GetNetId(__instance.gameObject),
					Kind = PoiTechRequestKind.SetPendingChore,
					ExpectedValue = pending,
					DesiredValue = !pending
				});
				return false;
			}
		}

		[HarmonyPatch(typeof(POITechItemUnlocks), "OnNotificationAknowledged", typeof(object))]
		internal static class NotificationPatch
		{
			internal static bool Prefix(object o)
			{
				if (o is not UnityEngine.GameObject target)
					return true;
				var smi = target.GetSMI<POITechItemUnlocks.Instance>();
				if (smi == null)
					return true;
				if (!DeterministicSimulation.ControlsSimulation ||
				    DeterministicSimulation.IsSimulating)
					return true;
				Submit(new PoiTechRequestPacket
				{
					TargetNetId = GetNetId(target),
					Kind = PoiTechRequestKind.AcknowledgeNotification,
					ExpectedValue = GetSeen(smi),
					DesiredValue = true
				});
				return false;
			}
		}
	}
}
