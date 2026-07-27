using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	internal static class SetLockerSync
	{
		internal static bool TrySetPending(int netId, bool expected, bool desired)
		{
			if (!TryResolve(netId, out SetLocker locker) || GetUsed(locker) ||
			    GetPending(locker) != expected || expected == desired)
				return false;
			SetPending(locker, desired);
			return true;
		}

		private static void SetPending(SetLocker locker, bool desired)
		{
			Chore chore = Traverse.Create(locker).Field("chore").GetValue<Chore>();
			if (desired && chore == null)
				locker.ActivateChore();
			else if (!desired && chore != null)
				locker.CancelChore();
			Traverse.Create(locker).Field("pendingRummage").SetValue(desired);
		}

		private static bool TryResolve(int netId, out SetLocker locker)
			=> NetworkIdentityRegistry.TryGetComponent(netId, out locker);

		private static bool GetPending(SetLocker locker)
			=> Traverse.Create(locker).Field("pendingRummage").GetValue<bool>();

		private static bool GetUsed(SetLocker locker)
			=> Traverse.Create(locker).Field("used").GetValue<bool>();

		[HarmonyPatch(typeof(SetLocker), nameof(SetLocker.OnSidescreenButtonPressed))]
		internal static class ButtonPatch
		{
			internal static bool Prefix(SetLocker __instance)
			{
				if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
					return true;
				int netId = __instance.GetNetIdentity()?.NetId ?? 0;
				bool pending = GetPending(__instance);
				if (netId != 0)
				{
					var request = new SetLockerRequestPacket
					{
						TargetNetId = netId,
						ExpectedPending = pending,
						DesiredPending = !pending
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
}
