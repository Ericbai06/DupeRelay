using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicSyncTests
	{
		[UnitTest(name: "Deterministic host schedules strict future command order", category: "Determinism")]
		public static UnitTestResult HostSchedulesStrictFutureCommandOrder()
		{
			// Given
			var timeline = new DeterministicCommandTimeline(inputDelayTicks: 3);

			// When
			DeterministicCommand first = timeline.ScheduleHost(11, 101, new byte[] { 1 });
			DeterministicCommand second = timeline.ScheduleHost(12, 102, new byte[] { 2 });

			// Then
			if (3L != first.Tick || 3L != second.Tick
			    || 1UL != first.Sequence || 2UL != second.Sequence
			    || first.Tick <= timeline.CurrentTick || second.Tick <= timeline.CurrentTick
			    || 2UL != timeline.LastSequence)
				return UnitTestResult.Fail(
					"Host did not assign exact future ticks and strictly increasing sequences");
			return UnitTestResult.Pass(
				"Host assigns every client command an exact future tick and monotonic sequence");
		}

		[UnitTest(name: "Authoritative commands echo and converge in total order", category: "Determinism")]
		public static UnitTestResult AuthoritativeCommandsEchoAndConvergeInTotalOrder()
		{
			// Given
			var host = new DeterministicCommandTimeline();
			var firstPeer = new DeterministicCommandTimeline();
			var secondPeer = new DeterministicCommandTimeline();

			// When
			DeterministicCommand first = host.ScheduleHost(41, 201, new byte[] { 9 });
			DeterministicCommand second = host.ScheduleHost(42, 202, new byte[] { 8 });
			CommandAdmissionResult firstAdmission = firstPeer.TryEnqueue(first);
			CommandAdmissionResult secondAdmission = firstPeer.TryEnqueue(second);
			secondPeer.TryEnqueue(first);
			secondPeer.TryEnqueue(second);
			IReadOnlyList<DeterministicCommand> hostCommands = ExecuteThrough(host, first.Tick);
			IReadOnlyList<DeterministicCommand> firstPeerCommands = ExecuteThrough(firstPeer, first.Tick);
			IReadOnlyList<DeterministicCommand> secondPeerCommands = ExecuteThrough(secondPeer, first.Tick);

			// Then
			if (CommandAdmissionResult.Accepted != firstAdmission
			    || CommandAdmissionResult.Accepted != secondAdmission
			    || 41UL != first.SenderId || 42UL != second.SenderId
			    || !SameOrder(hostCommands, firstPeerCommands)
			    || !SameOrder(hostCommands, secondPeerCommands))
				return UnitTestResult.Fail(
					"Authoritative echo lost sender identity or peers disagreed on (tick, sequence) order");
			return UnitTestResult.Pass(
				"The sender receives the authoritative echo and every peer executes the same total order");
		}

		[UnitTest(name: "Future deterministic command executes once at scheduled tick", category: "Determinism")]
		public static UnitTestResult FutureCommandExecutesOnceAtScheduledTick()
		{
			// Given
			var timeline = new DeterministicCommandTimeline();
			var command = new DeterministicCommand(2, 1, 51, 301, new byte[] { 7 });

			// When
			CommandAdmissionResult admission = timeline.TryEnqueue(command);
			bool confirmed = timeline.ConfirmThrough(2);
			IReadOnlyList<DeterministicCommand> before = timeline.AdvanceOneTick();
			IReadOnlyList<DeterministicCommand> due = timeline.AdvanceOneTick();
			IReadOnlyList<DeterministicCommand> after = timeline.AdvanceOneTick();

			// Then
			if (CommandAdmissionResult.Accepted != admission || true != confirmed
			    || 0 != before.Count || 1 != due.Count || 1UL != due[0].Sequence
			    || 0 != after.Count || 2L != timeline.CurrentTick)
				return UnitTestResult.Fail(
					"A future command ran early, ran more than once, or missed its exact tick");
			return UnitTestResult.Pass(
				"A future command remains queued until its tick and is consumed exactly once");
		}

		[UnitTest(name: "Deterministic timeline rejects late commands and sequence gaps", category: "Determinism")]
		public static UnitTestResult RejectsLateCommandsAndSequenceGaps()
		{
			// Given
			var timeline = new DeterministicCommandTimeline();
			var gap = new DeterministicCommand(1, 2, 61, 401, Array.Empty<byte>());
			var first = new DeterministicCommand(1, 1, 61, 401, Array.Empty<byte>());

			// When
			CommandAdmissionResult initialGap = timeline.TryEnqueue(gap);
			CommandAdmissionResult accepted = timeline.TryEnqueue(first);
			timeline.ConfirmThrough(1);
			timeline.AdvanceOneTick();
			CommandAdmissionResult late = timeline.TryEnqueue(
				new DeterministicCommand(1, 2, 61, 401, Array.Empty<byte>()));
			CommandAdmissionResult laterGap = timeline.TryEnqueue(
				new DeterministicCommand(2, 3, 61, 401, Array.Empty<byte>()));

			// Then
			if (CommandAdmissionResult.SequenceGap != initialGap
			    || CommandAdmissionResult.Accepted != accepted
			    || CommandAdmissionResult.LateTick != late
			    || CommandAdmissionResult.SequenceGap != laterGap
			    || 1UL != timeline.LastSequence)
				return UnitTestResult.Fail(
					"Timeline admitted a past tick or silently advanced across a missing sequence");
			return UnitTestResult.Pass(
				"Late commands and sequence gaps fail closed without advancing admission state");
		}

		[UnitTest(name: "Deterministic RNG reproduces state and ignores interface RNG", category: "Determinism")]
		public static UnitTestResult RandomStreamReproducesAndIgnoresInterfaceRng()
		{
			// Given
			var expected = new DeterministicRandom(0x12345678UL);
			var actual = new DeterministicRandom(0x12345678UL);
			var interfaceRandom = new Random(987654321);

			// When
			int expectedFirstSeed = expected.BeginSimulationTick(1);
			int actualFirstSeed = actual.BeginSimulationTick(1);
			_ = interfaceRandom.Next();
			_ = interfaceRandom.Next(0, 100);
			int expectedSecondSeed = expected.BeginSimulationTick(2);
			int actualSecondSeed = actual.BeginSimulationTick(2);
			var expectedOpinion = new DeterministicSyncOpinion(2, 0, expected.StateHash, 0.05f);
			var actualOpinion = new DeterministicSyncOpinion(2, 0, actual.StateHash, 0.05f);

			// Then
			if (expectedFirstSeed != actualFirstSeed || expectedSecondSeed != actualSecondSeed
			    || expected.StateHash != actual.StateHash
			    || !expectedOpinion.Matches(actualOpinion))
				return UnitTestResult.Fail(
					"Equal simulation inputs diverged or interface RNG polluted the simulation stream");
			return UnitTestResult.Pass(
				"Equal seeds and tick calls reproduce RNG/opinion state independently of interface RNG");
		}

		[UnitTest(
			name: "Deterministic opinion hashes only baseline-owned RNG state",
			category: "Determinism")]
		public static UnitTestResult OpinionHashOwnsOnlyPersistedRandomStreams()
		{
			const ulong randomCore = 11;
			const ulong kRandom = 12;
			const ulong worldDamage = 13;
			const ulong coroutine = 14;
			const ulong gamePhase = 15;
			const ulong simBucketLayout = 16;
			const int nextNetId = 17;
			const ulong nextLifecycleRevision = 18;
			ulong baseline = DeterministicSimulation.CombineOwnedSyncHash(
				randomCore,
				kRandom,
				worldDamage,
				coroutine,
				gamePhase,
				simBucketLayout,
				nextNetId,
				nextLifecycleRevision);
			ulong[] changed =
			{
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore + 1, kRandom, worldDamage, coroutine,
					gamePhase, simBucketLayout,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom + 1, worldDamage, coroutine,
					gamePhase, simBucketLayout,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage + 1, coroutine,
					gamePhase, simBucketLayout,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage, coroutine + 1,
					gamePhase, simBucketLayout,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage, coroutine,
					gamePhase + 1, simBucketLayout,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage, coroutine,
					gamePhase, simBucketLayout + 1,
					nextNetId, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage, coroutine,
					gamePhase, simBucketLayout,
					nextNetId + 1, nextLifecycleRevision),
				DeterministicSimulation.CombineOwnedSyncHash(
					randomCore, kRandom, worldDamage, coroutine,
					gamePhase, simBucketLayout,
					nextNetId, nextLifecycleRevision + 1),
			};
			MethodInfo combiner = typeof(DeterministicSimulation).GetMethod(
				nameof(DeterministicSimulation.CombineOwnedSyncHash),
				BindingFlags.Static | BindingFlags.Public |
				BindingFlags.NonPublic);
			bool noProcessLocalUnityState =
				combiner != null
				&& combiner.GetParameters().All(parameter =>
					parameter.ParameterType != typeof(UnityEngine.Random.State))
				&& typeof(DeterministicBaseline.RandomStates)
					.GetProperties(
						BindingFlags.Instance | BindingFlags.Public |
						BindingFlags.NonPublic)
					.All(property =>
						property.PropertyType != typeof(UnityEngine.Random.State));
			bool stable = baseline != 0
			              && baseline == DeterministicSimulation.CombineOwnedSyncHash(
				              randomCore, kRandom, worldDamage, coroutine,
				              gamePhase, simBucketLayout,
				              nextNetId, nextLifecycleRevision);
			bool everyOwnedStateMatters =
				changed.All(candidate => candidate != baseline);
			return stable && everyOwnedStateMatters && noProcessLocalUnityState
				? UnitTestResult.Pass(
					"Opinion RNG ownership matches baseline persistence; tick-local Unity RNG remains diagnostic only")
				: UnitTestResult.Fail(
					$"Opinion RNG ownership drifted: stable={stable}, "
					+ $"owned={everyOwnedStateMatters}, "
					+ $"processLocalExcluded={noProcessLocalUnityState}");
		}

		[UnitTest(name: "Deterministic opinion detects RNG state mismatch", category: "Determinism")]
		public static UnitTestResult OpinionDetectsRandomStateMismatch()
		{
			// Given
			var expected = new DeterministicSyncOpinion(9, 4, 100, 0.05f);
			var actual = new DeterministicSyncOpinion(9, 4, 101, 0.05f);

			// When
			bool matches = expected.Matches(actual);

			// Then
			if (false != matches)
				return UnitTestResult.Fail(
					"Same-tick opinions with different deterministic RNG states were treated as equal");
			return UnitTestResult.Pass(
				"RNG state participates in deterministic same-tick opinion matching");
		}

		[UnitTest(name: "Deterministic session reset clears timeline RNG and opinion baseline", category: "Determinism")]
		public static UnitTestResult SessionResetClearsDeterministicState()
		{
			// Given
			const ulong seed = 0xCAFEBABEUL;
			var timeline = new DeterministicCommandTimeline();
			var random = new DeterministicRandom(seed);
			timeline.ScheduleHost(71, 501, new byte[] { 5 });
			timeline.ConfirmThrough(2);
			ExecuteThrough(timeline, 2);
			random.BeginSimulationTick(1);
			var dirtyOpinion = new DeterministicSyncOpinion(
				timeline.CurrentTick, timeline.LastSequence, random.StateHash, 0.05f);

			// When
			timeline.Reset();
			random.Reset(seed);
			long resetTick = timeline.CurrentTick;
			long resetConfirmedTick = timeline.ConfirmedTick;
			ulong resetSequence = timeline.LastSequence;
			var resetOpinion = new DeterministicSyncOpinion(
				timeline.CurrentTick, timeline.LastSequence, random.StateHash, 0.05f);
			var cleanRandom = new DeterministicRandom(seed);
			ulong expectedResetHash = cleanRandom.StateHash;
			int expectedFirstSeed = cleanRandom.BeginSimulationTick(1);
			int actualFirstSeed = random.BeginSimulationTick(1);
			IReadOnlyList<DeterministicCommand> leakedCommands = ExecuteThrough(timeline, 2);

			// Then
			if (0L != resetTick || 0L != resetConfirmedTick || 0UL != resetSequence
			    || expectedResetHash != resetOpinion.RandomStateHash
			    || expectedFirstSeed != actualFirstSeed
			    || cleanRandom.StateHash != random.StateHash
			    || 0 != leakedCommands.Count || dirtyOpinion.Matches(resetOpinion))
				return UnitTestResult.Fail(
					"Session reset leaked timeline, tick, RNG, or derived opinion state");
			return UnitTestResult.Pass(
				"Session reset restores an empty timeline and the seed-derived RNG/opinion baseline");
		}

		private static IReadOnlyList<DeterministicCommand> ExecuteThrough(
			DeterministicCommandTimeline timeline, long tick)
		{
			if (!timeline.ConfirmThrough(tick))
				return Array.Empty<DeterministicCommand>();
			IReadOnlyList<DeterministicCommand> commands = Array.Empty<DeterministicCommand>();
			while (timeline.CurrentTick < tick)
			{
				long previousTick = timeline.CurrentTick;
				IReadOnlyList<DeterministicCommand> current = timeline.AdvanceOneTick();
				if (previousTick == timeline.CurrentTick)
					return Array.Empty<DeterministicCommand>();
				if (current.Count != 0)
					commands = current;
			}
			return commands;
		}

		private static bool SameOrder(
			IReadOnlyList<DeterministicCommand> expected,
			IReadOnlyList<DeterministicCommand> actual)
		{
			if (expected.Count != actual.Count)
				return false;
			for (int index = 0; index < expected.Count; index++)
				if (expected[index].Tick != actual[index].Tick
				    || expected[index].Sequence != actual[index].Sequence
				    || expected[index].SenderId != actual[index].SenderId)
					return false;
			return true;
		}

	}
}
