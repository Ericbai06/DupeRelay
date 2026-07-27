using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.DLC.Bionic;
using UnityEngine;

namespace ONI_Together.Patches.DLC.Bionic
{
	internal static class BionicMicrochipSync
	{
		internal static bool ShouldCreateMicrochip(bool inSession, bool isHost)
			=> true;

		internal static bool TryCapture(
			BionicMicrochipMonitor.Instance smi,
			out BionicMicrochipProgressStatePacket state)
		{
			state = null;
			int netId = smi?.gameObject.GetNetIdentity()?.NetId ?? 0;
			if (netId == 0)
				return false;
			state = new BionicMicrochipProgressStatePacket
			{
				NetId = netId,
				Progress = Mathf.Clamp01(smi.Progress)
			};
			return state.IsWireValid();
		}

		internal static bool TryApply(BionicMicrochipProgressStatePacket state)
		{
			if (state == null || !state.IsWireValid() ||
			    !NetworkIdentityRegistry.TryGet(state.NetId, out var identity) || identity?.gameObject == null)
				return false;
			BionicMicrochipMonitor.Instance smi =
				identity.gameObject.GetSMI<BionicMicrochipMonitor.Instance>();
			if (smi == null)
				return false;
			smi.sm.Progress.Set(state.Progress, smi);
			return true;
		}

		internal static void SendState(BionicMicrochipMonitor.Instance smi)
		{
			_ = smi;
		}
	}

}
