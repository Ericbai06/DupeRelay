using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicPresentationCoroutinePatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return EnumeratorMoveNext(
				"LargeImpactorRevealSequence", "Sequence");
			yield return EnumeratorMoveNext(
				nameof(FocusTargetSequence), "RunSequence");
			yield return EnumeratorMoveNext(
				nameof(ThrivingSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(ArtifactSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(FindingMinnowCompleteSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(LargeImpactorDestroyedSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(EnterTemporalTearSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(ReachedDistantPlanetSequence), "Sequence");
			yield return EnumeratorMoveNext(
				nameof(GeothermalVictorySequence), "Sequence");
		}

		private static MethodBase EnumeratorMoveNext(
			string typeName, string methodName)
		{
			Type owner = AccessTools.TypeByName(typeName)
			             ?? throw new TypeLoadException(typeName);
			MethodInfo sequence = AccessTools.Method(owner, methodName)
			                      ?? throw new MissingMethodException(
				                      owner.FullName, methodName);
			return AccessTools.EnumeratorMoveNext(sequence)
			       ?? throw new MissingMethodException(
				       sequence.ReturnType.FullName, "MoveNext");
		}

		private static void Prefix(out bool __state)
		{
			__state = DeterministicSimulation.ControlsSimulation;
			if (__state)
				DeterministicPresentationContext.Enter();
		}

		private static Exception Finalizer(Exception __exception, bool __state)
		{
			DeterministicVideoSequenceAdapter.ClearPendingScreen();
			if (__state)
				DeterministicPresentationContext.Exit();
			return __exception;
		}
	}

	[HarmonyPatch(typeof(FocusTargetSequence), nameof(FocusTargetSequence.Cancel))]
	internal static class DeterministicFocusTargetCancelPatch
	{
		private static void Prefix(out bool __state)
		{
			__state = DeterministicSimulation.ControlsSimulation;
			if (__state)
				DeterministicPresentationContext.Enter();
		}

		private static Exception Finalizer(
			Exception __exception, bool __state)
		{
			if (__state)
			{
				DeterministicPresentationContext.Exit();
				DeterministicPresentationContext.CompleteFocusTarget();
			}
			return __exception;
		}
	}
}
