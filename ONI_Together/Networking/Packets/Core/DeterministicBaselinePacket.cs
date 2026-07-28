using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Social;
using Shared.Interfaces.Networking;

namespace ONI_Together.Networking.Packets.Core
{
	public sealed class DeterministicBaselinePacket : IPacket, IHostOnlyPacket
	{
		private const int MaxPendingCommands = 65536;
		private const int MaxEntityManifestEntries = 1_000_000;
		private const int MaxStableRootKeyChars = 4096;
		private const int MaxPendingWorldDamageTasks = 4096;
		private const int MaxWorldDamageSuppressionEntries = 65536;
		private static long _deferredGeneration;
		private static DeterministicBaseline _deferredBaseline;

		public long SnapshotGeneration;
		public long Tick;
		public double ElapsedSimulationTime;
		public ulong CommandSequence;
		public ulong S0;
		public ulong S1;
		public ulong S2;
		public ulong S3;
		public int KInext;
		public int KInextp;
		public int[] KSeedArray = Array.Empty<int>();
		public List<int> ImmigrantRarityDeck = new();
		internal List<PodTraitConfigurationState>
			ImmigrantPodTraitConfigurations = new();
		public int NextNetId;
		public ulong NextLifecycleRevision;
		internal List<DeterministicEntityManifestEntry> EntityManifest = new();
		public float SimulationAccumulator;
		public int SimulationSubTick;
		public bool HasFirstSimulationTickRun;
		public List<DeterministicCommandPacket> PendingCommands = new();
		internal List<DeterministicWorldDamageTask> WorldDamageTasks = new();
		internal List<DeterministicWorldDamageSuppression>
			WorldDamageSuppression = new();
		internal DeterministicImmigrantOfferState ImmigrantOffer;

		public void Serialize(BinaryWriter writer)
		{
			Validate();
			writer.Write(SnapshotGeneration);
			writer.Write(Tick);
			writer.Write(ElapsedSimulationTime);
			writer.Write(CommandSequence);
			writer.Write(S0);
			writer.Write(S1);
			writer.Write(S2);
			writer.Write(S3);
			writer.Write(KInext);
			writer.Write(KInextp);
			writer.Write(KSeedArray.Length);
			foreach (int value in KSeedArray)
				writer.Write(value);
			SerializeImmigrantDecks(writer);
			writer.Write(NextNetId);
			writer.Write(NextLifecycleRevision);
			writer.Write(EntityManifest.Count);
			foreach (DeterministicEntityManifestEntry entry in EntityManifest)
			{
				writer.Write(entry.StableRootKey);
				writer.Write(entry.NetId);
				writer.Write(entry.PrefabHash);
				writer.Write(entry.WorldId);
				writer.Write(entry.Cell);
			}
			writer.Write(SimulationAccumulator);
			writer.Write(SimulationSubTick);
			writer.Write(HasFirstSimulationTickRun);
			writer.Write(PendingCommands.Count);
			foreach (DeterministicCommandPacket command in PendingCommands)
				command.Serialize(writer);
			writer.Write(WorldDamageTasks.Count);
			foreach (DeterministicWorldDamageTask task in WorldDamageTasks)
				SerializeWorldDamageTask(writer, task);
			writer.Write(WorldDamageSuppression.Count);
			foreach (DeterministicWorldDamageSuppression entry in WorldDamageSuppression)
			{
				writer.Write(entry.Cell);
				writer.Write(entry.SpawnTime);
			}
			SerializeImmigrantOffer(writer, ImmigrantOffer);
		}

		public void Deserialize(BinaryReader reader)
		{
			SnapshotGeneration = reader.ReadInt64();
			Tick = reader.ReadInt64();
			ElapsedSimulationTime = reader.ReadDouble();
			CommandSequence = reader.ReadUInt64();
			S0 = reader.ReadUInt64();
			S1 = reader.ReadUInt64();
			S2 = reader.ReadUInt64();
			S3 = reader.ReadUInt64();
			DeserializeKRandom(reader);
			DeserializeImmigrantDecks(reader);
			DeserializeEntityManifest(reader);
			SimulationAccumulator = reader.ReadSingle();
			SimulationSubTick = reader.ReadInt32();
			HasFirstSimulationTickRun = reader.ReadBoolean();
			DeserializePendingCommands(reader);
			DeserializeWorldDamageState(reader);
			ImmigrantOffer = DeserializeImmigrantOffer(reader);
			Validate();
		}

		private void DeserializeKRandom(BinaryReader reader)
		{
			KInext = reader.ReadInt32();
			KInextp = reader.ReadInt32();
			int seedCount = reader.ReadInt32();
			if (seedCount != 56)
				throw new InvalidDataException("Invalid KRandom state length");
			KSeedArray = new int[seedCount];
			for (int index = 0; index < seedCount; index++)
				KSeedArray[index] = reader.ReadInt32();
		}

		private void SerializeImmigrantDecks(BinaryWriter writer)
		{
			writer.Write(ImmigrantRarityDeck.Count);
			foreach (int rarity in ImmigrantRarityDeck)
				writer.Write(rarity);
			writer.Write(ImmigrantPodTraitConfigurations.Count);
			foreach (PodTraitConfigurationState item in
			         ImmigrantPodTraitConfigurations)
			{
				writer.Write(item.First);
				writer.Write(item.Second);
			}
		}

		private void DeserializeImmigrantDecks(BinaryReader reader)
		{
			int rarityCount = ReadDeckCount(
				reader, DeterministicImmigrantDeckState.MaxRarityEntries,
				"rarity");
			ImmigrantRarityDeck = new List<int>(rarityCount);
			for (int index = 0; index < rarityCount; index++)
				ImmigrantRarityDeck.Add(reader.ReadInt32());
			int configurationCount = ReadDeckCount(
				reader,
				DeterministicImmigrantDeckState.MaxPodTraitConfigurations,
				"pod trait configuration");
			ImmigrantPodTraitConfigurations =
				new List<PodTraitConfigurationState>(configurationCount);
			for (int index = 0; index < configurationCount; index++)
				ImmigrantPodTraitConfigurations.Add(
					new PodTraitConfigurationState(
						reader.ReadInt32(), reader.ReadInt32()));
		}

		private static int ReadDeckCount(
			BinaryReader reader,
			int maximum,
			string name)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > maximum)
				throw new InvalidDataException(
					$"Invalid deterministic immigrant {name} deck count");
			return count;
		}

		private void DeserializeEntityManifest(BinaryReader reader)
		{
			NextNetId = reader.ReadInt32();
			NextLifecycleRevision = reader.ReadUInt64();
			int manifestCount = reader.ReadInt32();
			if (manifestCount < 0 || manifestCount > MaxEntityManifestEntries)
				throw new InvalidDataException("Invalid deterministic entity manifest count");
			EntityManifest = new List<DeterministicEntityManifestEntry>(manifestCount);
			for (int index = 0; index < manifestCount; index++)
			{
				string stableRootKey = BoundedUtf8StringReader.Read(
					reader,
					MaxStableRootKeyChars * 4,
					"deterministic entity key");
				if (stableRootKey.Length > MaxStableRootKeyChars)
					throw new InvalidDataException("Deterministic entity key is too long");
				EntityManifest.Add(new DeterministicEntityManifestEntry(
					new DeterministicEntityManifestIdentity(
						stableRootKey,
						reader.ReadInt32(),
						reader.ReadInt32()),
					new DeterministicEntityManifestLocation(
						reader.ReadInt32(),
						reader.ReadInt32())));
			}
		}

		private void DeserializePendingCommands(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > MaxPendingCommands)
				throw new InvalidDataException("Invalid pending deterministic command count");
			PendingCommands = new List<DeterministicCommandPacket>(count);
			for (int index = 0; index < count; index++)
			{
				var command = new DeterministicCommandPacket();
				command.Deserialize(reader);
				PendingCommands.Add(command);
			}
		}

		private void DeserializeWorldDamageState(BinaryReader reader)
		{
			int taskCount = reader.ReadInt32();
			if (taskCount < 0 || taskCount > MaxPendingWorldDamageTasks)
				throw new InvalidDataException("Invalid deterministic WorldDamage task count");
			WorldDamageTasks = new List<DeterministicWorldDamageTask>(taskCount);
			for (int index = 0; index < taskCount; index++)
				WorldDamageTasks.Add(DeserializeWorldDamageTask(reader));
			int suppressionCount = reader.ReadInt32();
			if (suppressionCount < 0
			    || suppressionCount > MaxWorldDamageSuppressionEntries)
				throw new InvalidDataException(
					"Invalid deterministic WorldDamage suppression count");
			WorldDamageSuppression =
				new List<DeterministicWorldDamageSuppression>(suppressionCount);
			for (int index = 0; index < suppressionCount; index++)
				WorldDamageSuppression.Add(new DeterministicWorldDamageSuppression(
					reader.ReadInt32(), reader.ReadSingle()));
		}

		public void OnDispatched()
		{
			if (!PacketHandler.CurrentContext.SenderIsHost)
				return;
			DeterministicBaseline baseline = ToBaseline();
			if (DeterministicBaselineReadiness.IsBusy)
			{
				if (SnapshotGeneration > _deferredGeneration)
				{
					_deferredGeneration = SnapshotGeneration;
					_deferredBaseline = baseline;
				}
				return;
			}
			if (!DeterministicSimulation.ApplyBaseline(SnapshotGeneration, baseline))
				throw new InvalidDataException(
					"Deterministic baseline entity manifest was rejected");
		}

		internal static void ApplyDeferredReady()
		{
			if (_deferredGeneration == 0 || DeterministicBaselineReadiness.IsBusy)
				return;
			long generation = _deferredGeneration;
			DeterministicBaseline baseline = _deferredBaseline;
			_deferredGeneration = 0;
			_deferredBaseline = default;
			if (!DeterministicSimulation.ApplyBaseline(generation, baseline))
				throw new InvalidDataException(
					"Deferred deterministic baseline entity manifest was rejected");
		}

		internal static void ResetDeferred()
		{
			_deferredGeneration = 0;
			_deferredBaseline = default;
		}

		internal static DeterministicBaselinePacket Create(
			long generation,
			DeterministicBaseline baseline)
		{
			var packet = new DeterministicBaselinePacket
			{
				SnapshotGeneration = generation,
				Tick = baseline.Tick,
				ElapsedSimulationTime = baseline.ElapsedSimulationTime,
				CommandSequence = baseline.CommandSequence,
				S0 = baseline.RandomState.S0,
				S1 = baseline.RandomState.S1,
				S2 = baseline.RandomState.S2,
				S3 = baseline.RandomState.S3,
				KInext = baseline.KRandomState.Inext,
				KInextp = baseline.KRandomState.Inextp,
				KSeedArray = (int[])baseline.KRandomState.SeedArray.Clone(),
				ImmigrantRarityDeck =
					new List<int>(baseline.ImmigrantDecks.RarityDeck),
				ImmigrantPodTraitConfigurations =
					new List<PodTraitConfigurationState>(
						baseline.ImmigrantDecks.PodTraitConfigurations),
				NextNetId = baseline.NextNetId,
				NextLifecycleRevision = baseline.NextLifecycleRevision,
				SimulationAccumulator = baseline.GamePhase.Accumulator,
				SimulationSubTick = baseline.GamePhase.SubTick,
				HasFirstSimulationTickRun = baseline.GamePhase.HasFirstTickRun,
				ImmigrantOffer = baseline.ImmigrantOffer,
			};
			packet.EntityManifest.AddRange(baseline.EntityManifest);
			foreach (DeterministicCommand command in baseline.PendingCommands)
				packet.PendingCommands.Add(new DeterministicCommandPacket(command));
			packet.WorldDamageTasks.AddRange(baseline.WorldDamageTasks);
			packet.WorldDamageSuppression.AddRange(baseline.WorldDamageSuppression);
			return packet;
		}

		internal DeterministicBaseline ToBaseline()
		{
			Validate();
			return new DeterministicBaseline(
				new DeterministicBaseline.ClockState(
					Tick, ElapsedSimulationTime, CommandSequence),
				new DeterministicBaseline.RandomStates(
					new DeterministicRandomState(S0, S1, S2, S3),
					new DeterministicKRandomState(KInext, KInextp, KSeedArray),
					new DeterministicImmigrantDeckState(
						ImmigrantRarityDeck,
						ImmigrantPodTraitConfigurations)),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(
						NextNetId, NextLifecycleRevision, EntityManifest),
					new DeterministicBaseline.PendingState(
						PendingCommands.ConvertAll(static command => command.ToCommand()),
						new DeterministicGamePhase(
							SimulationAccumulator,
							SimulationSubTick,
							HasFirstSimulationTickRun),
						ImmigrantOffer),
					new DeterministicBaseline.WorldDamageState(
						WorldDamageTasks, WorldDamageSuppression)));
		}

		private void Validate()
		{
			if (SnapshotGeneration <= 0 || Tick < 0 || ElapsedSimulationTime < 0d
			    || double.IsNaN(ElapsedSimulationTime)
			    || double.IsInfinity(ElapsedSimulationTime) || NextNetId <= 0
			    || !new DeterministicGamePhase(
				    SimulationAccumulator,
				    SimulationSubTick,
				    HasFirstSimulationTickRun).IsValid
			    || (S0 | S1 | S2 | S3) == 0
			    || EntityManifest == null
			    || EntityManifest.Count > MaxEntityManifestEntries
			    || PendingCommands == null || PendingCommands.Count > MaxPendingCommands
			    || WorldDamageTasks == null
			    || WorldDamageTasks.Count > MaxPendingWorldDamageTasks
			    || WorldDamageSuppression == null
			    || WorldDamageSuppression.Count > MaxWorldDamageSuppressionEntries
			    || !new DeterministicImmigrantDeckState(
				    ImmigrantRarityDeck,
				    ImmigrantPodTraitConfigurations).IsValid
			    || !ImmigrantOffer.IsValid)
				throw new InvalidDataException("Invalid deterministic baseline");
			if (!new DeterministicKRandomState(
				    KInext, KInextp, KSeedArray).IsValid)
				throw new InvalidDataException("Invalid deterministic KRandom baseline");
			var manifestKeys = new HashSet<string>(StringComparer.Ordinal);
			var manifestNetIds = new HashSet<int>();
			foreach (DeterministicEntityManifestEntry entry in EntityManifest)
			{
				if (!entry.IsValid || entry.StableRootKey.Length > MaxStableRootKeyChars
				    || !manifestKeys.Add(entry.StableRootKey)
				    || !manifestNetIds.Add(entry.NetId))
					throw new InvalidDataException(
						"Invalid deterministic entity manifest");
			}
			foreach (DeterministicWorldDamageTask task in WorldDamageTasks)
			{
				if (!task.IsValid)
					throw new InvalidDataException("Invalid deterministic WorldDamage task");
			}
			var suppressionCells = new HashSet<int>();
			foreach (DeterministicWorldDamageSuppression entry in WorldDamageSuppression)
			{
				if (!entry.IsValid || !suppressionCells.Add(entry.Cell))
					throw new InvalidDataException(
						"Invalid deterministic WorldDamage suppression state");
			}
		}

		private static void SerializeWorldDamageTask(
			BinaryWriter writer,
			DeterministicWorldDamageTask task)
		{
			writer.Write(task.DueTime);
			writer.Write(task.Sequence);
			writer.Write(task.SourceCell);
			writer.Write(task.DestinationCell);
			writer.Write(task.Offset);
			writer.Write((int)task.ElementHash);
			writer.Write(task.ElementIndex);
			writer.Write(task.Temperature);
		}

		private static DeterministicWorldDamageTask DeserializeWorldDamageTask(
			BinaryReader reader)
			=> new(
				reader.ReadDouble(),
				reader.ReadUInt64(),
				reader.ReadInt32(),
				reader.ReadInt32(),
				reader.ReadInt32(),
				(SimHashes)reader.ReadInt32(),
				reader.ReadUInt16(),
				reader.ReadSingle());

		private static void SerializeImmigrantOffer(
			BinaryWriter writer,
			DeterministicImmigrantOfferState state)
		{
			writer.Write(state.HasActiveOffer);
			if (!state.HasActiveOffer)
				return;
			writer.Write(state.Identity.PrintingPodNetId);
			writer.Write(state.Identity.Generation);
			writer.Write(state.Commitment);
			writer.Write(state.Offers.Count);
			foreach (ImmigrantOptionEntry offer in state.Offers)
				offer.Serialize(writer);
		}

		private static DeterministicImmigrantOfferState DeserializeImmigrantOffer(
			BinaryReader reader)
		{
			if (!reader.ReadBoolean())
				return default;
			var identity = new ImmigrantOfferIdentity(
				reader.ReadInt32(),
				reader.ReadInt32());
			string commitment = BoundedUtf8StringReader.Read(
				reader, 64, "deterministic immigrant commitment");
			int count = reader.ReadInt32();
			if (count <= 0 || count > DeterministicImmigrantOfferState.MaxOfferCount)
				throw new InvalidDataException(
					"Invalid deterministic immigrant offer count");
			var offers = new List<ImmigrantOptionEntry>(count);
			for (int index = 0; index < count; index++)
				offers.Add(ImmigrantOptionEntry.Deserialize(reader));
			return new DeterministicImmigrantOfferState(
				identity, commitment, offers);
		}
	}
}
