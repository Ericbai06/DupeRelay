using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Bionic;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.Patches.Bionics
{
    internal class BionicPatches
    {
        // Crude bionic patches, TODO ensure this gets synced properly

        [HarmonyPatch(typeof(BionicOilMonitor.Instance), nameof(BionicOilMonitor.Instance.ReportOilTankFilled))]
        public static class BionicOilMonitor_ReportOilTankFilled_Patch
        {
            static bool Prefix(BionicOilMonitor.Instance __instance)
            {
                if (__instance == null)
                    return false;

                if (__instance.sm == null || __instance.sm.OilFilledSignal == null)
                    return false;

                if (__instance.gameObject == null)
                    return false;

                return true;
            }
        }

        [HarmonyPatch(typeof(BionicOilMonitor.Instance), nameof(BionicOilMonitor.Instance.ReportOilRanOut))]
        public static class BionicOilMonitor_ReportOilRanOut_Patch
        {
            static bool Prefix(BionicOilMonitor.Instance __instance)
            {
                if (__instance == null)
                    return false;

                if (__instance.sm == null || __instance.sm.OilRanOutSignal == null)
                    return false;

                if (__instance.gameObject == null)
                    return false;

                return true;
            }
        }

        [HarmonyPatch(typeof(BionicOilMonitor.Instance), nameof(BionicOilMonitor.Instance.ReportOilValueChanged))]
        public static class BionicOilMonitor_ReportOilValueChanged_Patch
        {
            static bool Prefix(BionicOilMonitor.Instance __instance, float delta)
            {
                if (__instance == null)
                    return false;

                if (__instance.sm == null || __instance.sm.OilValueChanged == null)
                    return false;

                if (__instance.gameObject == null)
                    return false;

                if (__instance.OnOilValueChanged == null) return false;

                return true;
            }
        }

        [HarmonyPatch(typeof(BionicOilMonitor.Instance), nameof(BionicOilMonitor.Instance.StartSM))]
        public static class BionicOilMonitor_Instance_StartSM_Patch
        {
            internal static bool Prefix(BionicOilMonitor.Instance __instance)
            {
                if (__instance == null)
                    return false;

                // This is what crashes in noOil.Enter
                if (__instance.effects == null)
                    return false;

                if (__instance.resume == null)
                    return false;

                if (__instance.gameObject == null)
                    return false;

                return true; // allow SM start
            }
        }

        [HarmonyPatch(typeof(BionicOilMonitor.Instance), nameof(BionicOilMonitor.Instance.GetEffect))]
        public static class BionicOilMonitor_Instance_GetEffect_Patch
        {
            static bool Prefix(BionicOilMonitor.Instance __instance, ref string __result)
            {
                if (__instance?.resume == null)
                {
                    __result = "NoLubricationMajor";
                    return false;
                }
                return true;
            }
        }
    }

	internal static class BionicSyncGuard
	{
		private static int _applyDepth;
		internal static bool IsApplying => _applyDepth > 0;

		public static void ResetSessionState() => _applyDepth = 0;

		internal static void Run(System.Action action)
		{
			_applyDepth++;
			try
			{
				action();
			}
			finally
			{
				_applyDepth--;
			}
		}
	}

	internal static class BionicUpgradeAssignmentSync
	{
		internal static bool TryApply(BionicAssignmentData data)
		{
			if (data == null || !data.IsWireValid() ||
			    !NetworkIdentityRegistry.TryGetComponent(data.UpgradeNetId, out BionicUpgradeComponent upgrade) ||
			    upgrade == null)
				return false;

			if (!data.HasAssignee)
			{
				if (!upgrade.IsAssigned())
					return true;
				BionicSyncGuard.Run(upgrade.Unassign);
				return true;
			}

			if (!TryResolveAssignee(data.AssigneeNetId, out IAssignableIdentity assignee) ||
			    !upgrade.CanAssignTo(assignee))
				return false;
			if (upgrade.IsAssignedTo(assignee))
				return true;
			BionicSyncGuard.Run(() => upgrade.Assign(assignee));
			return true;
		}

		internal static void SendRequest(BionicUpgradeComponent upgrade, IAssignableIdentity assignee)
		{
			if (!TryBuildData(upgrade, assignee, out BionicAssignmentData data))
				return;
			var request = new BionicAssignmentRequestPacket(data);
			if (MultiplayerSession.IsTransportHost)
				DeterministicSimulation.ScheduleHostCommand(request);
			else
				PacketSender.SendToAllOtherPeers(request);
		}

		private static bool TryBuildData(
			BionicUpgradeComponent upgrade,
			IAssignableIdentity assignee,
			out BionicAssignmentData data)
		{
			data = null;
			int upgradeNetId = upgrade?.GetNetIdentity()?.NetId ?? 0;
			bool hasAssignee = assignee != null && !assignee.IsNull();
			int assigneeNetId = 0;
			if (upgradeNetId == 0 || (hasAssignee && !TryGetAssigneeNetId(assignee, out assigneeNetId)))
				return false;
			data = new BionicAssignmentData
			{
				UpgradeNetId = upgradeNetId,
				HasAssignee = hasAssignee,
				AssigneeNetId = assigneeNetId
			};
			return data.IsWireValid();
		}

		private static bool TryGetAssigneeNetId(IAssignableIdentity assignee, out int netId)
		{
			netId = 0;
			UnityEngine.GameObject target = assignee is MinionAssignablesProxy proxy
				? proxy.GetTargetGameObject()
				: (assignee as KMonoBehaviour)?.gameObject;
			netId = target?.GetNetIdentity()?.NetId ?? 0;
			return netId != 0;
		}

		private static bool TryResolveAssignee(int netId, out IAssignableIdentity assignee)
		{
			assignee = null;
			if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity?.gameObject == null)
				return false;

			MinionIdentity minion = identity.GetComponent<MinionIdentity>();
			if (minion != null)
			{
				MinionAssignablesProxy proxy = minion.GetSoleOwner()?.GetComponent<MinionAssignablesProxy>();
				assignee = proxy ?? (IAssignableIdentity)minion;
				return true;
			}

			StoredMinionIdentity stored = identity.GetComponent<StoredMinionIdentity>();
			if (stored != null)
			{
				assignee = stored;
				return true;
			}
			return false;
		}
	}

	[HarmonyPatch(typeof(BionicUpgradeComponent), nameof(BionicUpgradeComponent.Assign), typeof(IAssignableIdentity))]
	internal static class BionicUpgradeAssignPatch
	{
		internal static bool Prefix(
			BionicUpgradeComponent __instance,
			IAssignableIdentity new_assignee)
		{
			if (BionicSyncGuard.IsApplying || !DeterministicSimulation.ControlsSimulation ||
			    DeterministicSimulation.IsSimulating)
				return true;
			BionicUpgradeAssignmentSync.SendRequest(__instance, new_assignee);
			return false;
		}
	}

	[HarmonyPatch(typeof(BionicUpgradeComponent), nameof(BionicUpgradeComponent.Unassign))]
	internal static class BionicUpgradeUnassignPatch
	{
		internal static bool Prefix(BionicUpgradeComponent __instance)
		{
			if (BionicSyncGuard.IsApplying || !DeterministicSimulation.ControlsSimulation ||
			    DeterministicSimulation.IsSimulating)
				return true;
			BionicUpgradeAssignmentSync.SendRequest(__instance, null);
			return false;
		}
	}
}
