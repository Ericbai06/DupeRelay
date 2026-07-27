using System;
using System.Collections;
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
		private static bool Prefix(
			MonoBehaviour __instance, IEnumerator routine, ref Coroutine __result)
		{
			if (!DeterministicGameplayCoroutineRunner.TrySchedule(__instance, routine))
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
		private static bool Prefix(
			MonoBehaviour __instance, string methodName,
			ref Coroutine __result)
		{
			if (!DeterministicGameplayCoroutineRunner.TryScheduleNamed(
				    __instance, methodName, null, hasArgument: false))
				return true;
			__result = null;
			return false;
		}
	}

	[HarmonyPatch(
		typeof(MonoBehaviour),
		nameof(MonoBehaviour.StartCoroutine),
		typeof(string), typeof(object))]
	internal static class DeterministicNamedGameplayCoroutineWithArgumentPatch
	{
		private static bool Prefix(
			MonoBehaviour __instance, string methodName, object value,
			ref Coroutine __result)
		{
			if (!DeterministicGameplayCoroutineRunner.TryScheduleNamed(
				    __instance, methodName, value, hasArgument: true))
				return true;
			__result = null;
			return false;
		}
	}
}
