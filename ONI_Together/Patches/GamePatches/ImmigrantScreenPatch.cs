using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;
using System.Collections;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(
		typeof(ImmigrantScreen),
		nameof(ImmigrantScreen.InitializeImmigrantScreen))]
	internal static class ImmigrantScreenInitializePatch
	{
		private static bool Prefix(Telepad telepad)
		{
			if (!MultiplayerSession.InSession)
				return true;
			if (!DeterministicSimulation.Active
			    || telepad == null
			    || Immigration.Instance == null
			    || !Immigration.Instance.ImmigrantsAvailable)
				return false;
			NetworkIdentity identity = telepad.GetComponent<NetworkIdentity>();
			if (identity == null || identity.NetId <= 0)
				return false;
			ImmigrantScreenProceedPatch.Submit(
				ImmigrantOfferGenerationPacket.Create(
					identity.NetId, Immigration.Instance.spawnIdx));
			return false;
		}
	}

	[HarmonyPatch(typeof(ImmigrantScreen), nameof(ImmigrantScreen.OnProceed))]
	internal static class ImmigrantScreenProceedPatch
	{
		private static bool Prefix(ImmigrantScreen __instance)
		{
			if (!MultiplayerSession.InSession)
				return true;
			if (!DeterministicSimulation.Active
			    || __instance.selectedDeliverables?.Count != 1)
				return false;
			ImmigrantOptionEntry selected = ImmigrantOptionEntry.FromGameDeliverable(
				__instance.selectedDeliverables[0]);
			if (!selected.HasValidWireShape()
			    || !ImmigrantOfferState.TryCreateSelection(
				    __instance, selected, out ImmigrantSelectionPacket packet))
				return false;
			Submit(packet);
			return false;
		}

		internal static bool Submit(IPacket packet)
		{
			if (MultiplayerSession.IsTransportHost)
				return DeterministicSimulation.ScheduleHostCommand(packet);
			return PacketSender.SendToHost(
				packet, PacketSendMode.ReliableImmediate);
		}
	}

	[HarmonyPatch(
		typeof(ImmigrantScreen),
		nameof(ImmigrantScreen.OnRejectionConfirmed))]
	internal static class ImmigrantScreenRejectPatch
	{
		private static bool Prefix(ImmigrantScreen __instance)
		{
			if (!MultiplayerSession.InSession)
				return true;
			if (DeterministicSimulation.Active
			    && ImmigrantOfferState.TryCreateRejectAll(
				    __instance, out ImmigrantSelectionPacket packet))
				ImmigrantScreenProceedPatch.Submit(packet);
			return false;
		}
	}

	[HarmonyPatch(typeof(CharacterContainer), nameof(CharacterContainer.Initialize))]
	internal static class ImmigrantCharacterInitializePatch
	{
		private static bool Prefix(CharacterContainer __instance)
			=> !ImmigrantOfferState.ShouldSkipContainerInitialize(__instance);
	}

	[HarmonyPatch(typeof(CarePackageContainer), nameof(CarePackageContainer.Initialize))]
	internal static class ImmigrantCarePackageInitializePatch
	{
		private static bool Prefix(CarePackageContainer __instance)
			=> !ImmigrantOfferState.ShouldSkipContainerInitialize(__instance);
	}

	[HarmonyPatch(
		typeof(CharacterContainer),
		nameof(CharacterContainer.DelayedGeneration))]
	internal static class ImmigrantCharacterGenerationPatch
	{
		private static bool Prefix(
			CharacterContainer __instance,
			ref IEnumerator __result)
			=> AllowOrSuppress(__instance, ref __result);

		private static bool AllowOrSuppress(
			ITelepadDeliverableContainer container,
			ref IEnumerator result)
		{
			if (!ImmigrantOfferState.ShouldSkipDelayedGeneration(container))
				return true;
			result = ImmigrantOfferState.EmptyGeneration();
			return false;
		}
	}

	[HarmonyPatch(
		typeof(CarePackageContainer),
		nameof(CarePackageContainer.DelayedGeneration))]
	internal static class ImmigrantCarePackageGenerationPatch
	{
		private static bool Prefix(
			CarePackageContainer __instance,
			ref IEnumerator __result)
		{
			if (!ImmigrantOfferState.ShouldSkipDelayedGeneration(__instance))
				return true;
			__result = ImmigrantOfferState.EmptyGeneration();
			return false;
		}
	}

	[HarmonyPatch(typeof(Immigration), nameof(Immigration.EndImmigration))]
	internal static class ImmigrantOfferEndPatch
	{
		private static void Postfix()
			=> ImmigrantOfferState.OnImmigrationEnded();
	}
}
