using System;
using System.Collections.Generic;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicEntityManifestIdentity
	{
		internal string StableRootKey { get; }
		internal int NetId { get; }
		internal int PrefabHash { get; }

		internal DeterministicEntityManifestIdentity(
			string stableRootKey,
			int netId,
			int prefabHash)
		{
			StableRootKey = stableRootKey ?? string.Empty;
			NetId = netId;
			PrefabHash = prefabHash;
		}
	}

	internal readonly struct DeterministicEntityManifestLocation
	{
		internal int WorldId { get; }
		internal int Cell { get; }

		internal DeterministicEntityManifestLocation(int worldId, int cell)
		{
			WorldId = worldId;
			Cell = cell;
		}
	}

	internal readonly struct DeterministicEntityManifestEntry
	{
		internal string StableRootKey { get; }
		internal int NetId { get; }
		internal int PrefabHash { get; }
		internal int WorldId { get; }
		internal int Cell { get; }

		internal DeterministicEntityManifestEntry(
			DeterministicEntityManifestIdentity identity,
			DeterministicEntityManifestLocation location)
		{
			StableRootKey = identity.StableRootKey;
			NetId = identity.NetId;
			PrefabHash = identity.PrefabHash;
			WorldId = location.WorldId;
			Cell = location.Cell;
		}

		internal bool IsValid => StableRootKey.Length > 0
		                         && NetId != 0 && PrefabHash != 0
		                         && WorldId >= -1 && Cell >= Grid.InvalidCell;
	}

	internal readonly struct DeterministicBaseline
	{
		internal readonly struct ClockState
		{
			internal long Tick { get; }
			internal double ElapsedSimulationTime { get; }
			internal ulong CommandSequence { get; }

			internal ClockState(
				long tick,
				double elapsedSimulationTime,
				ulong commandSequence)
			{
				Tick = tick;
				ElapsedSimulationTime = elapsedSimulationTime;
				CommandSequence = commandSequence;
			}
		}

		internal readonly struct RandomStates
		{
			internal DeterministicRandomState Random { get; }
			internal DeterministicKRandomState KRandom { get; }
			internal DeterministicImmigrantDeckState ImmigrantDecks { get; }

			internal RandomStates(
				DeterministicRandomState random,
				DeterministicKRandomState kRandom,
				DeterministicImmigrantDeckState immigrantDecks)
			{
				Random = random;
				KRandom = kRandom;
				ImmigrantDecks = immigrantDecks;
			}
		}

		internal readonly struct AllocatorState
		{
			internal int NextNetId { get; }
			internal ulong NextLifecycleRevision { get; }
			internal IReadOnlyList<DeterministicEntityManifestEntry> EntityManifest { get; }

			internal AllocatorState(
				int nextNetId,
				ulong nextLifecycleRevision,
				IReadOnlyList<DeterministicEntityManifestEntry> entityManifest)
			{
				NextNetId = nextNetId;
				NextLifecycleRevision = nextLifecycleRevision;
				EntityManifest = entityManifest
				                 ?? Array.Empty<DeterministicEntityManifestEntry>();
			}
		}

		internal readonly struct PendingState
		{
			internal IReadOnlyList<DeterministicCommand> Commands { get; }
			internal DeterministicGamePhase GamePhase { get; }
			internal DeterministicImmigrantOfferState ImmigrantOffer { get; }

			internal PendingState(
				IReadOnlyList<DeterministicCommand> commands,
				DeterministicGamePhase gamePhase,
				DeterministicImmigrantOfferState immigrantOffer)
			{
				Commands = commands ?? Array.Empty<DeterministicCommand>();
				GamePhase = gamePhase;
				ImmigrantOffer = immigrantOffer;
			}
		}

		internal readonly struct WorldDamageState
		{
			internal IReadOnlyList<DeterministicWorldDamageTask> Tasks { get; }
			internal IReadOnlyList<DeterministicWorldDamageSuppression> Suppression { get; }

			internal WorldDamageState(
				IReadOnlyList<DeterministicWorldDamageTask> tasks,
				IReadOnlyList<DeterministicWorldDamageSuppression> suppression)
			{
				Tasks = tasks ?? Array.Empty<DeterministicWorldDamageTask>();
				Suppression = suppression
				              ?? Array.Empty<DeterministicWorldDamageSuppression>();
			}
		}

		internal readonly struct WorldState
		{
			internal AllocatorState Allocator { get; }
			internal PendingState Pending { get; }
			internal WorldDamageState WorldDamage { get; }

			internal WorldState(
				AllocatorState allocator,
				PendingState pending,
				WorldDamageState worldDamage)
			{
				Allocator = allocator;
				Pending = pending;
				WorldDamage = worldDamage;
			}
		}

		internal long Tick { get; }
		internal double ElapsedSimulationTime { get; }
		internal ulong CommandSequence { get; }
		internal DeterministicRandomState RandomState { get; }
		internal DeterministicKRandomState KRandomState { get; }
		internal DeterministicImmigrantDeckState ImmigrantDecks { get; }
		internal int NextNetId { get; }
		internal ulong NextLifecycleRevision { get; }
		internal IReadOnlyList<DeterministicEntityManifestEntry> EntityManifest { get; }
		internal IReadOnlyList<DeterministicCommand> PendingCommands { get; }
		internal DeterministicGamePhase GamePhase { get; }
		internal IReadOnlyList<DeterministicWorldDamageTask> WorldDamageTasks { get; }
		internal IReadOnlyList<DeterministicWorldDamageSuppression>
			WorldDamageSuppression { get; }
		internal DeterministicImmigrantOfferState ImmigrantOffer { get; }

		internal DeterministicBaseline(
			ClockState clock,
			RandomStates random,
			WorldState world)
		{
			Tick = clock.Tick;
			ElapsedSimulationTime = clock.ElapsedSimulationTime;
			CommandSequence = clock.CommandSequence;
			RandomState = random.Random;
			KRandomState = random.KRandom;
			ImmigrantDecks = random.ImmigrantDecks;
			NextNetId = world.Allocator.NextNetId;
			NextLifecycleRevision = world.Allocator.NextLifecycleRevision;
			EntityManifest = world.Allocator.EntityManifest;
			PendingCommands = world.Pending.Commands;
			GamePhase = world.Pending.GamePhase;
			ImmigrantOffer = world.Pending.ImmigrantOffer;
			WorldDamageTasks = world.WorldDamage.Tasks;
			WorldDamageSuppression = world.WorldDamage.Suppression;
		}

		internal bool IsValid => Tick >= 0 && ElapsedSimulationTime >= 0d
		                         && !double.IsNaN(ElapsedSimulationTime)
		                         && !double.IsInfinity(ElapsedSimulationTime)
		                         && RandomState.IsValid
		                         && KRandomState.IsValid
		                         && ImmigrantDecks.IsValid && NextNetId > 0
		                         && EntityManifest != null
			                         && PendingCommands != null && GamePhase.IsValid
			                         && ImmigrantOffer.IsValid
			                         && WorldDamageTasks != null
		                         && WorldDamageSuppression != null;
	}
}
