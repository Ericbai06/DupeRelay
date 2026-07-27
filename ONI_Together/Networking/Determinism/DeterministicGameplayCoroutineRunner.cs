using System;
using System.Collections;
using System.Collections.Generic;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicGameplayCoroutineRunner
	{
		private static readonly HashSet<string> GameplayOwners = new()
		{
			"ArtifactSequence",
			"AutoRocketUtility",
			"EnterTemporalTearSequence",
			"FindingMinnowCompleteSequence",
			"GeothermalFirstEmissionSequence",
			"GeothermalVictorySequence",
			"GravitasBathroomStall",
			"LargeImpactorDestroyedSequence",
			"LargeImpactorLandingSequence",
			"MinnowImperativePOIStates",
			"ReachedDistantPlanetSequence",
			"Telepad",
			"ThrivingSequence",
		};

		internal static bool TrySchedule(IEnumerator routine)
		{
			if (!DeterministicSimulation.ControlsSimulation || !IsGameplay(routine))
				return false;
			if (DeterministicSimulation.IsBaselineFlushing)
				return true;
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Gameplay coroutine started outside the deterministic tick");
			DeterministicGameplayCoroutineScheduler.Start(routine);
			return true;
		}

		private static bool IsGameplay(IEnumerator routine)
		{
			for (Type type = routine?.GetType(); type != null; type = type.DeclaringType)
			{
				string name = type.Name;
				int genericMarker = name.IndexOf('`');
				if (genericMarker >= 0)
					name = name.Substring(0, genericMarker);
				if (GameplayOwners.Contains(name))
					return true;
			}
			return false;
		}
	}
}
