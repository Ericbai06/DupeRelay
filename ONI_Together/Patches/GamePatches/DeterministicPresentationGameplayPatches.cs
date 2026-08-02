using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Multiplayer.Integration.Bootstrap;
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
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			Type callbackType = __instance.GetType();
			if (!DeterministicGameplayEventPacket.IsApprovedFocusStart(
				    callbackType, out _))
				throw new InvalidOperationException(
					$"Unsupported FocusTarget start {callbackType.FullName}");
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("focus-target-started");
		}
	}

	[HarmonyPatch(typeof(FocusTargetSequence), nameof(FocusTargetSequence.Start))]
	internal static class DeterministicFocusTargetPatch
	{
		private static bool Prefix(
			MonoBehaviour coroutineRunner,
			ref FocusTargetSequence.Data sequenceData)
		{
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime))
				return true;
			if (!runtime.IsLive)
				return false;
			if (sequenceData.CompleteCB == null)
				return true;
			Type callbackType = sequenceData.CompleteCB.Target?.GetType();
			if (!DeterministicGameplayEventPacket.IsApprovedFocusCallback(
				    callbackType, out _))
				throw new InvalidOperationException(
					$"Unsupported FocusTarget callback {callbackType?.FullName}");
			if (coroutineRunner == null)
				throw new InvalidOperationException(
					"FocusTarget runner is unavailable");
			DeterministicPresentationContext.BeginFocusTarget();
			sequenceData.CompleteCB = () =>
			{
				if (runtime.Role == MultiplayerRuntimeRole.Host)
					TypedGameplayPresentationAdmission.Reject("focus-target-completed");
				DeterministicPresentationContext.CompleteFocusTarget();
			};
			return true;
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
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("large-impactor-reveal-completed");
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
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("gravitas-bathroom-popup-completed");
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
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("minnow-popup-completed");
		}
	}

	[HarmonyPatch(typeof(Unlocks), nameof(Unlocks.Unlock))]
	internal static class DeterministicUnlockPatch
	{
		private static bool Prefix(string unlockID)
		{
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("unlock");
		}
	}
}
