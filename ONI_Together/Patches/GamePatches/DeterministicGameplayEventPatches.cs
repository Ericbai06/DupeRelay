using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Patches.GamePatches
{
	internal static class TypedGameplayPresentationAdmission
	{
		internal static bool Reject(string eventId)
			=> throw new InvalidOperationException(
				$"Gameplay ingress '{eventId}' has no registered typed command.");

		internal static bool TryRead(out RuntimeSessionStatus runtime)
			=> MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(out runtime);

		internal static bool IsAuthorityExecution(
			RuntimeSessionStatus runtime)
			=> runtime.IsLive
			   && runtime.NativeMutationContext ==
			   NativeMutationContextKind.CommandExecution;
	}

	[HarmonyPatch(typeof(AutoRocketUtility), nameof(AutoRocketUtility.StartAutoRocket))]
	internal static class DeterministicAutoRocketPatch
	{
		private static bool Prefix(LaunchPad selectedPad)
		{
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("auto-rocket");
		}
	}

	[HarmonyPatch]
	internal static class DeterministicVictorySequencePatch
	{
		private static readonly HashSet<string> TargetTypeNames = new()
		{
			"ArtifactSequence",
			"EnterTemporalTearSequence",
			"FindingMinnowCompleteSequence",
			"GeothermalFirstEmissionSequence",
			"GeothermalVictorySequence",
			"LargeImpactorDestroyedSequence",
			"ReachedDistantPlanetSequence",
			"ThrivingSequence",
		};

		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (string typeName in TargetTypeNames)
			{
				Type type = AccessTools.TypeByName(typeName);
				MethodInfo method = type == null ? null : AccessTools.Method(type, "Start");
				if (method != null) yield return method;
			}
		}

		private static bool Prefix(MethodBase __originalMethod)
		{
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime)
			    || TypedGameplayPresentationAdmission.IsAuthorityExecution(runtime))
				return true;
			if (runtime.Role == MultiplayerRuntimeRole.Client) return false;
			return TypedGameplayPresentationAdmission.Reject(
				__originalMethod.DeclaringType.Name);
		}
	}

	[HarmonyPatch]
	internal static class DeterministicWarpPortalPatch
	{
		private static MethodBase TargetMethod()
			=> AccessTools.Method(typeof(WarpPortal), "Warp");

		private static bool Prefix(WarpPortal __instance)
		{
			if (!TypedGameplayPresentationAdmission.TryRead(
				    out RuntimeSessionStatus runtime))
				return true;
			return runtime.Role == MultiplayerRuntimeRole.Client
				? false
				: TypedGameplayPresentationAdmission.Reject("warp-duplicant");
		}
	}
}
