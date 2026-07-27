using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicEntityManifestEntry
	{
		internal string StableRootKey { get; }
		internal int NetId { get; }
		internal int PrefabHash { get; }
		internal int WorldId { get; }
		internal int Cell { get; }

		internal DeterministicEntityManifestEntry(
			string stableRootKey, int netId, int prefabHash, int worldId, int cell)
		{
			StableRootKey = stableRootKey ?? string.Empty;
			NetId = netId;
			PrefabHash = prefabHash;
			WorldId = worldId;
			Cell = cell;
		}

		internal bool IsValid => StableRootKey.Length > 0
		                         && NetId != 0 && PrefabHash != 0
		                         && WorldId >= -1 && Cell >= Grid.InvalidCell;
	}

	internal readonly struct DeterministicBaseline
	{
		internal long Tick { get; }
		internal double ElapsedSimulationTime { get; }
		internal ulong CommandSequence { get; }
		internal DeterministicRandomState RandomState { get; }
		internal DeterministicKRandomState KRandomState { get; }
		internal int NextNetId { get; }
		internal ulong NextLifecycleRevision { get; }
		internal IReadOnlyList<DeterministicEntityManifestEntry> EntityManifest { get; }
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
			ulong nextLifecycleRevision,
			IReadOnlyList<DeterministicCommand> pendingCommands = null,
			DeterministicGamePhase gamePhase = default,
			IReadOnlyList<DeterministicWorldDamageTask> worldDamageTasks = null,
			IReadOnlyList<DeterministicWorldDamageSuppression>
				worldDamageSuppression = null,
			IReadOnlyList<DeterministicEntityManifestEntry> entityManifest = null)
		{
			Tick = tick;
			ElapsedSimulationTime = elapsedSimulationTime;
			CommandSequence = commandSequence;
			RandomState = randomState;
			KRandomState = kRandomState;
			NextNetId = nextNetId;
			NextLifecycleRevision = nextLifecycleRevision;
			EntityManifest = entityManifest ?? Array.Empty<DeterministicEntityManifestEntry>();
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
		                         && EntityManifest != null
		                         && PendingCommands != null && GamePhase.IsValid
		                         && WorldDamageTasks != null
		                         && WorldDamageSuppression != null;
	}
}
