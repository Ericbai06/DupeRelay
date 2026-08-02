using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12AdmissionContractTests
	{
		[UnitTest(
			name: "Protocol 12 defers saves until deterministic coroutines are quiescent",
			category: "Determinism")]
		public static UnitTestResult SaveCoordinatorRequiresCoroutineQuiescence()
		{
			// Given
			MethodInfo prefix = AccessTools.Method(
				typeof(DeterministicSaveDeferralPatch), "Prefix");
			MethodInfo enqueue = AccessTools.Method(
				typeof(DeterministicSaveCoordinator), "Enqueue");
			MethodInfo runReady = AccessTools.Method(
				typeof(DeterministicSaveCoordinator), "RunReady");
			MethodInfo isBusy = AccessTools.PropertyGetter(
				typeof(DeterministicGameplayCoroutineScheduler),
				nameof(DeterministicGameplayCoroutineScheduler.IsBusy));
			MethodInfo save = AccessTools.Method(
				typeof(SaveLoader), nameof(SaveLoader.Save),
				new[] { typeof(string), typeof(bool), typeof(bool) });

			// When
			bool defers = ReflectionExecutionGraph.Reaches(prefix, enqueue)
			              && ReflectionExecutionGraph.Reaches(prefix, isBusy);
			bool waitsThenExecutes = ReflectionExecutionGraph.Reaches(runReady, isBusy)
			                        && ReflectionExecutionGraph.Reaches(runReady, save);
			bool frameDriven = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(DeterministicSimulation), "AfterSimulationTick"),
				runReady);

			// Then
			return defers && waitsThenExecutes && frameDriven
				? UnitTestResult.Pass("Save execution waits for coroutine quiescence")
				: UnitTestResult.Fail(
					$"Save coordinator drifted: defer={defers}, " +
					$"execute={waitsThenExecutes}, frame={frameDriven}");
		}

		[UnitTest(
			name: "Protocol 12 uses scene ownership instead of named coroutine owners",
			category: "Determinism")]
		public static UnitTestResult LaunchPadIsNotSchedulerOwned()
		{
			MethodInfo schedule = AccessTools.Method(
				typeof(DeterministicGameplayCoroutineRunner), "TrySchedule",
				new[] { typeof(UnityEngine.MonoBehaviour), typeof(System.Collections.IEnumerator) });
			MethodInfo ownerRule = AccessTools.Method(
				typeof(DeterministicGameplayObjectFilter), "IsGameplayCoroutineOwner");
			bool noNamedOwnerList = AccessTools.Field(
				typeof(DeterministicGameplayCoroutineRunner), "GameplayOwners") == null;
			bool delegatesToSceneRule = ReflectionExecutionGraph.Reaches(
				schedule, ownerRule);
			return noNamedOwnerList && delegatesToSceneRule
				? UnitTestResult.Pass(
					"Coroutine ownership is derived from the saved scene hierarchy")
				: UnitTestResult.Fail(
					"Coroutine ownership retained a named allowlist or bypassed the scene rule");
		}

		[UnitTest(
			name: "Protocol 12 admits Game.StartDelayed only through deterministic ticks",
			category: "Determinism")]
		public static UnitTestResult GameStartDelayedUsesDeterministicAdmission()
		{
			// Given
			Type patch = typeof(DeterministicGameStartDelayedPatch);
			MethodInfo prefix = AccessTools.Method(patch, "Prefix");

			// When
			bool exactTarget = patch.CustomAttributes
				.Where(attribute => attribute.AttributeType == typeof(HarmonyPatch))
				.Any(attribute => attribute.ConstructorArguments.Any(argument =>
						argument.ArgumentType == typeof(Type)
						&& Equals(argument.Value, typeof(Game)))
					&& attribute.ConstructorArguments.Any(argument =>
						argument.ArgumentType == typeof(string)
						&& Equals(argument.Value, nameof(Game.StartDelayed))));
			bool checksControl = ReflectionExecutionGraph.Reaches(
				prefix, AccessTools.PropertyGetter(
					typeof(DeterministicSimulation),
					nameof(DeterministicSimulation.ControlsSimulation)));
			bool schedules = ReflectionExecutionGraph.Reaches(
				prefix, AccessTools.Method(
					typeof(DeterministicGameplayCoroutineScheduler), "Start"));

			// Then
			return exactTarget && checksControl && schedules
				? UnitTestResult.Pass("Game.StartDelayed is admitted into deterministic scheduling")
				: UnitTestResult.Fail(
					$"StartDelayed admission drifted: target={exactTarget}, " +
					$"control={checksControl}, scheduler={schedules}");
		}
	}
}
