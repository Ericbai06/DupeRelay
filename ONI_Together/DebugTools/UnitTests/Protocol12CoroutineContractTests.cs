using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12CoroutineContractTests
	{
		private static readonly FieldInfo ElapsedTime =
			AccessTools.Field(typeof(DeterministicSimulation), "_elapsedSimulationTime");
		private static readonly FieldInfo DeltaTime =
			AccessTools.Field(typeof(DeterministicSimulation), "_simulationDeltaTime");
		private static readonly FieldInfo Simulating =
			AccessTools.Field(typeof(DeterministicSimulation), "_simulating");

		[UnitTest(
			name: "Protocol 12 targets IEnumerator StartCoroutine through its deterministic scheduler",
			category: "Determinism")]
		public static UnitTestResult GameplayCoroutinePatchTargetsExactOverload()
		{
			// Given
			Type patch = typeof(DeterministicGameplayCoroutinePatch);
			MethodInfo prefix = AccessTools.Method(patch, "Prefix");
			MethodInfo trySchedule = AccessTools.Method(
				typeof(DeterministicGameplayCoroutineRunner), "TrySchedule",
				new[] { typeof(MonoBehaviour), typeof(IEnumerator) });

			// When
			bool exactTarget = patch.CustomAttributes
				.Where(attribute => attribute.AttributeType == typeof(HarmonyPatch))
				.Any(TargetsStartCoroutine);
			bool delegates = ReflectionExecutionGraph.Reaches(prefix, trySchedule);

			// Then
			return exactTarget && delegates
				? UnitTestResult.Pass("IEnumerator StartCoroutine delegates to the deterministic scheduler")
				: UnitTestResult.Fail("Coroutine prefix target or deterministic delegation drifted");
		}

		[UnitTest(
			name: "Protocol 12 applies one SaveLoadRoot owner rule to every StartCoroutine overload",
			category: "Determinism")]
		public static UnitTestResult EveryCoroutineOverloadUsesCommonGameplayOwnerRule()
		{
			Type[] patches =
			{
				typeof(DeterministicGameplayCoroutinePatch),
				typeof(DeterministicNamedGameplayCoroutinePatch),
				typeof(DeterministicNamedGameplayCoroutineWithArgumentPatch)
			};
			MethodInfo ownerRule = AccessTools.Method(
				typeof(DeterministicGameplayObjectFilter), "IsGameplayCoroutineOwner");
			bool allPatchesTargetDistinctOverloads = patches.Select(PatchSignature)
				.Distinct(StringComparer.Ordinal).Count() == 3;
			bool allPatchesReachOwnerRule = patches.All(patch =>
				ReflectionExecutionGraph.Reaches(AccessTools.Method(patch, "Prefix"), ownerRule));
			return allPatchesTargetDistinctOverloads && allPatchesReachOwnerRule
				? UnitTestResult.Pass("IEnumerator and named coroutine overloads share the SaveLoadRoot gameplay-owner admission rule")
				: UnitTestResult.Fail("A StartCoroutine overload bypassed common gameplay-owner admission");
		}

		[UnitTest(
			name: "Protocol 12 scheduler advances scaled waits on simulation ticks",
			category: "Determinism")]
		public static UnitTestResult SchedulerAdvancesScaledWaitBySimulationTime()
		{
			// Given
			int step = 0;

			// When
			bool advanced = RunsAfterDueTick(TimedWait(false, () => step++), () => step);

			// Then
			return advanced
				? UnitTestResult.Pass("Scaled wait advances only after its deterministic due tick")
				: UnitTestResult.Fail("Scaled wait scheduling drifted");
		}

		[UnitTest(
			name: "Protocol 12 scheduler advances realtime waits on simulation ticks",
			category: "Determinism")]
		public static UnitTestResult SchedulerAdvancesRealtimeWaitBySimulationTime()
		{
			// Given
			int step = 0;

			// When
			bool advanced = RunsAfterDueTick(TimedWait(true, () => step++), () => step);

			// Then
			return advanced
				? UnitTestResult.Pass("Realtime wait advances only after its deterministic due tick")
				: UnitTestResult.Fail("Realtime wait scheduling drifted");
		}

		[UnitTest(
			name: "Protocol 12 custom waits require synced continuation and hash captured state",
			category: "Determinism")]
		public static UnitTestResult SchedulerAdvancesCustomYieldBySimulationTicks()
		{
			// Given
			var wait = new TwoTickYield();
			int step = 0;
			bool originalHost = MultiplayerSession.IsTransportHost;
			DeterministicGameplayCoroutineScheduler.Reset();
			SetClock(0d, 0.1f);

			// When
			bool heldFirstTick;
			bool advancedByContinuation;
			bool ignoresCompilerPrimitiveState;
			try
			{
				MultiplayerSession.SetTransportHost(false);
				DeterministicGameplayCoroutineScheduler.Start(CustomWait(wait, () => step++));
				ulong waitingHash = DeterministicGameplayCoroutineScheduler.StateHash();
				wait.Touch();
				ignoresCompilerPrimitiveState =
					waitingHash == DeterministicGameplayCoroutineScheduler.StateHash();
				SetClock(0.1d, 0.1f);
				DeterministicGameplayCoroutineScheduler.RunReady();
				heldFirstTick = step == 1 && wait.Polls == 1
				                && DeterministicGameplayCoroutineScheduler.IsBusy;
				DeterministicGameplayCoroutineScheduler.Continue(1);
				DeterministicGameplayCoroutineScheduler.RunReady();
				advancedByContinuation = step == 2
				                         && !DeterministicGameplayCoroutineScheduler.IsBusy;
			}
			finally
			{
				MultiplayerSession.SetTransportHost(originalHost);
				DeterministicGameplayCoroutineScheduler.Reset();
			}

			// Then
			return heldFirstTick && advancedByContinuation && ignoresCompilerPrimitiveState
				? UnitTestResult.Pass("Custom wait is synced without hashing compiler primitive state")
				: UnitTestResult.Fail(
					$"Custom yield scheduling drifted: held={heldFirstTick}, " +
					$"continued={advancedByContinuation}, " +
					$"primitiveIgnored={ignoresCompilerPrimitiveState}");
		}

		[UnitTest(
			name: "Protocol 12 rejects gameplay coroutines started outside a deterministic tick",
			category: "Determinism")]
		public static UnitTestResult RunnerRejectsOffTickGameplayCoroutine()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalSimulating = DeterministicSimulation.IsSimulating;
			bool rejected = false;

			// When
			try
			{
				MultiplayerSession.InSession = true;
				Simulating.SetValue(null, false);
				DeterministicGameplayCoroutineRunner.TrySchedule(
					AutoRocketUtility.DeterministicRoutine());
			}
			catch (InvalidOperationException)
			{
				rejected = true;
			}
			finally
			{
				Simulating.SetValue(null, originalSimulating);
				MultiplayerSession.InSession = originalSession;
				DeterministicGameplayCoroutineScheduler.Reset();
			}

			// Then
			return rejected
				? UnitTestResult.Pass("Off-tick gameplay coroutine was rejected")
				: UnitTestResult.Fail("Off-tick gameplay coroutine bypassed deterministic admission");
		}

		private static bool RunsAfterDueTick(IEnumerator routine, Func<int> step)
		{
			DeterministicGameplayCoroutineScheduler.Reset();
			try
			{
				SetClock(0d, 0.1f);
				DeterministicGameplayCoroutineScheduler.Start(routine);
				SetClock(0.1d, 0.1f);
				DeterministicGameplayCoroutineScheduler.RunReady();
				bool held = step() == 1;
				SetClock(0.2d, 0.1f);
				DeterministicGameplayCoroutineScheduler.RunReady();
				return held && step() == 2;
			}
			finally
			{
				DeterministicGameplayCoroutineScheduler.Reset();
			}
		}

		private static void SetClock(double elapsed, float delta)
		{
			ElapsedTime.SetValue(null, elapsed);
			DeltaTime.SetValue(null, delta);
		}

		private static IEnumerator TimedWait(bool realtime, System.Action step)
		{
			step();
			yield return realtime
				? new WaitForSecondsRealtime(0.15f)
				: new WaitForSeconds(0.15f);
			step();
		}

		private static IEnumerator CustomWait(CustomYieldInstruction wait, System.Action step)
		{
			step();
			yield return wait;
			step();
		}

		private static bool TargetsStartCoroutine(CustomAttributeData attribute)
		{
			bool target = attribute.ConstructorArguments.Any(argument =>
				argument.ArgumentType == typeof(Type)
				&& Equals(argument.Value, typeof(MonoBehaviour)));
			bool method = attribute.ConstructorArguments.Any(argument =>
				argument.ArgumentType == typeof(string)
				&& Equals(argument.Value, nameof(MonoBehaviour.StartCoroutine)));
			bool signature = attribute.ConstructorArguments
				.Where(argument => argument.ArgumentType == typeof(Type[]))
				.SelectMany(argument =>
					(IReadOnlyCollection<CustomAttributeTypedArgument>)argument.Value)
				.Any(argument => Equals(argument.Value, typeof(IEnumerator)));
			return target && method && signature;
		}

		private static string PatchSignature(Type patch)
		{
			CustomAttributeData attribute = patch.CustomAttributes.Single(candidate =>
				candidate.AttributeType == typeof(HarmonyPatch));
			return string.Join(",", attribute.ConstructorArguments
				.Where(argument => argument.ArgumentType == typeof(Type)
				                   || argument.ArgumentType == typeof(Type[]))
				.Select(argument => argument.ArgumentType == typeof(Type)
					? ((Type)argument.Value).FullName
					: string.Join("/", ((IReadOnlyCollection<CustomAttributeTypedArgument>)argument.Value)
						.Select(value => ((Type)value.Value).FullName))));
		}

		private sealed class TwoTickYield : CustomYieldInstruction
		{
			private int _marker;
			internal int Polls { get; private set; }
			public override bool keepWaiting => ++Polls < 2;
			internal void Touch() => _marker++;
		}

		private static class AutoRocketUtility
		{
			internal static IEnumerator DeterministicRoutine()
			{
				yield return null;
			}
		}
	}
}
