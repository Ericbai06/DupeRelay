using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch(
		typeof(MonoBehaviour),
		nameof(MonoBehaviour.StartCoroutine),
		typeof(IEnumerator))]
	internal static class DeterministicGameplayCoroutinePatch
	{
		private static bool Prefix(IEnumerator routine, ref Coroutine __result)
		{
			if (!DeterministicGameplayCoroutineRunner.TrySchedule(routine))
				return true;
			__result = null;
			return false;
		}
	}

	[HarmonyPatch(typeof(Game), nameof(Game.StartDelayed))]
	internal static class DeterministicGameStartDelayedPatch
	{
		private static bool Prefix(int tick_delay, System.Action action)
		{
			if (!DeterministicSimulation.ControlsSimulation)
				return true;
			if (DeterministicSimulation.IsBaselineFlushing)
				return false;
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Game.StartDelayed scheduled outside deterministic tick");
			if (tick_delay < 0 || action == null)
				throw new ArgumentException("Invalid delayed deterministic action");
			DeterministicGameplayCoroutineScheduler.Start(
				Delay(tick_delay, action));
			return false;
		}

		private static IEnumerator Delay(int tickDelay, System.Action action)
		{
			for (int tick = 0; tick < tickDelay; tick++)
				yield return null;
			action();
		}
	}

	[HarmonyPatch(
		typeof(MonoBehaviour),
		nameof(MonoBehaviour.StartCoroutine),
		typeof(string))]
	internal static class DeterministicNamedGameplayCoroutinePatch
	{
		private static readonly MethodInfo PeriodicUnstableFallingRecheck =
			AccessTools.Method(
				typeof(Diggable), "PeriodicUnstableFallingRecheck");

		private static bool Prefix(
			MonoBehaviour __instance, string methodName,
			ref Coroutine __result)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || __instance is not Diggable
			    || methodName != "PeriodicUnstableFallingRecheck")
				return true;
			if (DeterministicSimulation.IsBaselineFlushing)
			{
				__result = null;
				return false;
			}
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Diggable gameplay coroutine started outside deterministic tick");
			if (PeriodicUnstableFallingRecheck == null)
				throw new MissingMethodException(
					typeof(Diggable).FullName,
					"PeriodicUnstableFallingRecheck");
			var routine = (IEnumerator)PeriodicUnstableFallingRecheck.Invoke(
				__instance, null);
			DeterministicGameplayCoroutineScheduler.Start(routine);
			__result = null;
			return false;
		}
	}
}
