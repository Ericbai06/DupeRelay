using System;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.Prehistoric;

namespace ONI_Together.Patches.DLC.Prehistoric
{
	internal static class FossilMarkerSync
	{
		internal static bool IsApplying { get; private set; }

		public static void ResetSessionState() => IsApplying = false;

		internal static bool NeedsApply(bool current, bool target) => current != target;

		internal static bool TryCapture(FossilBits fossil, out FossilMarkerPacketData data)
		{
			data = null;
			int netId = fossil?.GetNetIdentity()?.NetId ?? 0;
			if (netId == 0)
				return false;

			data = new FossilMarkerPacketData
			{
				TargetKind = FossilMarkerTarget.FossilBits,
				TargetNetId = netId,
				MarkedForDig = fossil.MarkedForDig
			};
			return true;
		}

		internal static bool TryCapture(
			MinorFossilDigSite.Instance fossil,
			out FossilMarkerPacketData data)
		{
			data = null;
			int netId = fossil?.master?.gameObject?.GetNetIdentity()?.NetId ?? 0;
			if (netId == 0)
				return false;

			data = new FossilMarkerPacketData
			{
				TargetKind = FossilMarkerTarget.MinorFossilDigSite,
				TargetNetId = netId,
				MarkedForDig = fossil.sm.MarkedForDig.Get(fossil)
			};
			return true;
		}

		internal static bool TryCapture(
			MajorFossilDigSite.Instance fossil,
			out FossilMarkerPacketData data)
		{
			data = null;
			int netId = fossil?.master?.gameObject?.GetNetIdentity()?.NetId ?? 0;
			if (netId == 0)
				return false;

			data = new FossilMarkerPacketData
			{
				TargetKind = FossilMarkerTarget.MajorFossilDigSite,
				TargetNetId = netId,
				MarkedForDig = fossil.sm.MarkedForDig.Get(fossil)
			};
			return true;
		}

		internal static bool TryApply(FossilMarkerPacketData data)
		{
			if (data == null || !data.IsWireValid() ||
			    !NetworkIdentityRegistry.TryGet(data.TargetNetId, out var identity))
				return false;

			if (data.TargetKind == FossilMarkerTarget.FossilBits)
			{
				FossilBits fossil = identity.GetComponent<FossilBits>();
				if (fossil == null)
					return false;
				if (NeedsApply(fossil.MarkedForDig, data.MarkedForDig))
					RunApplying(() => fossil.OnSidescreenButtonPressed());
				return fossil.MarkedForDig == data.MarkedForDig;
			}

			if (data.TargetKind == FossilMarkerTarget.MinorFossilDigSite)
			{
				MinorFossilDigSite.Instance minor = identity.gameObject.GetSMI<MinorFossilDigSite.Instance>();
				if (minor == null)
					return false;
				if (NeedsApply(minor.sm.MarkedForDig.Get(minor), data.MarkedForDig))
					RunApplying(() => minor.OnExcavateButtonPressed());
				return minor.sm.MarkedForDig.Get(minor) == data.MarkedForDig;
			}

			MajorFossilDigSite.Instance major = identity.gameObject.GetSMI<MajorFossilDigSite.Instance>();
			if (major == null)
				return false;
			if (NeedsApply(major.sm.MarkedForDig.Get(major), data.MarkedForDig))
				RunApplying(() => major.OnExcavateButtonPressed());
			return major.sm.MarkedForDig.Get(major) == data.MarkedForDig;
		}

		internal static void SendRequest(FossilMarkerPacketData data)
		{
			data.MarkedForDig = !data.MarkedForDig;
			PacketSender.SendToAllOtherPeers(new FossilMarkerRequestPacket(data));
		}

		private static void RunApplying(System.Action action)
		{
			bool previous = IsApplying;
			IsApplying = true;
			try
			{
				action();
			}
			finally
			{
				IsApplying = previous;
			}
		}
	}

	[HarmonyPatch(typeof(FossilBits), nameof(FossilBits.OnSidescreenButtonPressed), new Type[0])]
	internal static class FossilBitsMarkerPatch
	{
		internal static bool Prefix(FossilBits __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			if (FossilMarkerSync.TryCapture(__instance, out FossilMarkerPacketData data))
				FossilMarkerSync.SendRequest(data);
			return false;
		}

	}

	[HarmonyPatch(typeof(MinorFossilDigSite.Instance), "OnExcavateButtonPressed", new Type[0])]
	internal static class MinorFossilMarkerPatch
	{
		internal static bool Prefix(MinorFossilDigSite.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			if (FossilMarkerSync.TryCapture(__instance, out FossilMarkerPacketData data))
				FossilMarkerSync.SendRequest(data);
			return false;
		}

	}

	[HarmonyPatch(typeof(MajorFossilDigSite.Instance), "OnExcavateButtonPressed", new Type[0])]
	internal static class MajorFossilMarkerPatch
	{
		internal static bool Prefix(MajorFossilDigSite.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			if (FossilMarkerSync.TryCapture(__instance, out FossilMarkerPacketData data))
				FossilMarkerSync.SendRequest(data);
			return false;
		}

	}

}
