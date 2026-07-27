using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(typeof(AutoRocketUtility), nameof(AutoRocketUtility.StartAutoRocket))]
	internal static class DeterministicAutoRocketPatch
	{
		private static bool Prefix(LaunchPad selectedPad)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			DeterministicGameplayEventPacket.Submit(
				DeterministicGameplayEventKind.AutoRocket,
				selectedPad?.gameObject);
			return false;
		}
	}

	[HarmonyPatch]
	internal static class DeterministicVictorySequencePatch
	{
		private static readonly Dictionary<string, DeterministicGameplayEventKind> Kinds =
			new()
			{
				["ArtifactSequence"] = DeterministicGameplayEventKind.ArtifactVictory,
				["EnterTemporalTearSequence"] = DeterministicGameplayEventKind.EnterTemporalTear,
				["FindingMinnowCompleteSequence"] =
					DeterministicGameplayEventKind.FindingMinnowVictory,
				["GeothermalFirstEmissionSequence"] =
					DeterministicGameplayEventKind.GeothermalFirstEmission,
				["GeothermalVictorySequence"] =
					DeterministicGameplayEventKind.GeothermalVictory,
				["LargeImpactorDestroyedSequence"] =
					DeterministicGameplayEventKind.LargeImpactorDestroyed,
				["ReachedDistantPlanetSequence"] =
					DeterministicGameplayEventKind.ReachedDistantPlanet,
				["ThrivingSequence"] = DeterministicGameplayEventKind.ThrivingVictory,
			};

		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (string typeName in Kinds.Keys)
			{
				Type type = AccessTools.TypeByName(typeName);
				MethodInfo method = type == null ? null : AccessTools.Method(type, "Start");
				if (method != null) yield return method;
			}
		}

		private static bool Prefix(MethodBase __originalMethod, object[] __args)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSimulation.IsSimulating)
				return true;
			if (MultiplayerSession.IsTransportHost)
			{
				DeterministicGameplayEventKind kind =
					Kinds[__originalMethod.DeclaringType.Name];
				UnityEngine.GameObject target = kind ==
					DeterministicGameplayEventKind.GeothermalFirstEmission
					? GameObjectTarget(__args)
					: null;
				DeterministicGameplayEventPacket.Submit(
					kind, target);
			}
			return false;
		}

		private static UnityEngine.GameObject GameObjectTarget(
			IReadOnlyList<object> arguments)
		{
			if (arguments.Count == 0 || arguments[0] is not UnityEngine.Component component)
				return null;
			return component.gameObject;
		}
	}

	[HarmonyPatch]
	internal static class DeterministicWarpPortalPatch
	{
		private static MethodBase TargetMethod()
			=> AccessTools.Method(typeof(WarpPortal), "Warp");

		private static bool Prefix(WarpPortal __instance)
		{
			if (!DeterministicSimulation.ControlsSimulation)
				return true;
			if (MultiplayerSession.IsTransportHost)
				DeterministicGameplayEventPacket.Submit(
					DeterministicGameplayEventKind.WarpDuplicant,
					__instance.gameObject);
			return false;
		}
	}
}
