using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicFocusTargetStartPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(
				typeof(MegaBrainTank.StatesInstance),
				"ShowEventCompleteUI");
			yield return AccessTools.Method(
				typeof(HijackedHeadquarters.Instance), "CompleteStory");
			yield return AccessTools.Method(
				typeof(GravitasCreatureManipulator.Instance),
				"UnlockMorphMode");
			yield return AccessTools.Method(
				typeof(LonelyMinionHouse.Instance), "PlayIntroSequence");
		}

		private static bool Prefix(StateMachine.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			Type callbackType = __instance.GetType();
			if (!DeterministicGameplayEventPacket.IsApprovedFocusStart(
				    callbackType, out _))
				throw new InvalidOperationException(
					$"Unsupported FocusTarget start {callbackType.FullName}");
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.FocusTargetStarted,
					__instance.gameObject, callbackType.FullName);
			return false;
		}
	}

	[HarmonyPatch(typeof(FocusTargetSequence), nameof(FocusTargetSequence.Start))]
	internal static class DeterministicFocusTargetPatch
	{
		private static void Prefix(
			MonoBehaviour coroutineRunner,
			ref FocusTargetSequence.Data sequenceData)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || sequenceData.CompleteCB == null)
				return;
			Type callbackType = sequenceData.CompleteCB.Target?.GetType();
			if (!DeterministicGameplayEventPacket.IsApprovedFocusCallback(
				    callbackType, out _))
				throw new InvalidOperationException(
					$"Unsupported FocusTarget callback {callbackType?.FullName}");
			GameObject target = coroutineRunner?.gameObject
			                    ?? throw new InvalidOperationException(
				                    "FocusTarget runner is unavailable");
			string callbackTypeName = callbackType.FullName;
			DeterministicPresentationContext.BeginFocusTarget();
			sequenceData.CompleteCB = () =>
			{
				if (!MultiplayerSession.IsTransportHost
				    || DeterministicGameplayEventPacket.Submit(
						DeterministicGameplayEventKind.FocusTargetCompleted,
						target, callbackTypeName))
					DeterministicPresentationContext.CompleteFocusTarget();
			};
		}
	}

	[HarmonyPatch]
	internal static class DeterministicPresentationTriggerPatch
	{
		private const int SequenceCompleted = -467702038;

		private static IEnumerable<MethodBase> TargetMethods()
		{
				MethodInfo method = AccessTools.DeclaredMethod(
					typeof(KMonoBehaviour), nameof(KMonoBehaviour.Trigger),
					new[] { typeof(int), typeof(object) });
				if (method == null || method.IsGenericMethodDefinition
				                   || method.ContainsGenericParameters)
					throw new MissingMethodException(
						typeof(KMonoBehaviour).FullName, "Trigger(Int32,Object)");
			yield return method;
		}

		private static bool Prefix(
			KMonoBehaviour __instance, object[] __args)
		{
			if (!DeterministicPresentationContext.Active
			    || __args.Length == 0
			    || __args[0] is not int hash
			    || hash != SequenceCompleted)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.LargeImpactorRevealCompleted,
					__instance.gameObject);
			return false;
		}
	}

	[HarmonyPatch]
	internal static class DeterministicGravitasBathroomPopupPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(GravitasBathroomStall.Instance)))
				if (method.Name.StartsWith("<ShowLoreUnlockedPopup>"))
					yield return method;
		}

		private static bool Prefix(GravitasBathroomStall.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.GravitasBathroomPopupCompleted,
					__instance.gameObject);
			return false;
		}
	}

	[HarmonyPatch(
		typeof(MinnowImperativePOIStates.Instance),
		"OnCompletionPopupAcknowledged")]
	internal static class DeterministicMinnowPopupPatch
	{
		private static bool Prefix(
			MinnowImperativePOIStates.Instance __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.MinnowPopupCompleted,
					__instance.gameObject);
			return false;
		}
	}

	[HarmonyPatch(typeof(Unlocks), nameof(Unlocks.Unlock))]
	internal static class DeterministicUnlockPatch
	{
		private static bool Prefix(string unlockID)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.Unlock,
					text: unlockID);
			return false;
		}
	}
}
