using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicBaseline
	{
		internal long Tick { get; }
		internal double ElapsedSimulationTime { get; }
		internal ulong CommandSequence { get; }
		internal DeterministicRandomState RandomState { get; }
		internal DeterministicKRandomState KRandomState { get; }
		internal int NextNetId { get; }
		internal ulong NextAuthorityRevision { get; }
		internal IReadOnlyList<DeterministicCommand> PendingCommands { get; }
		internal DeterministicGamePhase GamePhase { get; }
		internal IReadOnlyList<DeterministicWorldDamageTask> WorldDamageTasks { get; }
		internal IReadOnlyList<DeterministicWorldDamageSuppression>
			WorldDamageSuppression { get; }

		internal DeterministicBaseline(
			long tick,
			double elapsedSimulationTime,
			ulong commandSequence,
			DeterministicRandomState randomState,
			DeterministicKRandomState kRandomState,
			int nextNetId,
			ulong nextAuthorityRevision,
			IReadOnlyList<DeterministicCommand> pendingCommands = null,
			DeterministicGamePhase gamePhase = default,
			IReadOnlyList<DeterministicWorldDamageTask> worldDamageTasks = null,
			IReadOnlyList<DeterministicWorldDamageSuppression>
				worldDamageSuppression = null)
		{
			Tick = tick;
			ElapsedSimulationTime = elapsedSimulationTime;
			CommandSequence = commandSequence;
			RandomState = randomState;
			KRandomState = kRandomState;
			NextNetId = nextNetId;
			NextAuthorityRevision = nextAuthorityRevision;
			PendingCommands = pendingCommands ?? Array.Empty<DeterministicCommand>();
			GamePhase = gamePhase;
			WorldDamageTasks = worldDamageTasks ?? Array.Empty<DeterministicWorldDamageTask>();
			WorldDamageSuppression = worldDamageSuppression
			                         ?? Array.Empty<DeterministicWorldDamageSuppression>();
		}

		internal bool IsValid => Tick >= 0 && ElapsedSimulationTime >= 0d
		                         && !double.IsNaN(ElapsedSimulationTime)
		                         && !double.IsInfinity(ElapsedSimulationTime)
		                         && RandomState.IsValid
		                         && KRandomState.IsValid && NextNetId > 0
		                         && PendingCommands != null && GamePhase.IsValid
		                         && WorldDamageTasks != null
		                         && WorldDamageSuppression != null;
	}
}
