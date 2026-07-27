using System;
using System.Collections.Generic;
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
