using System;
using System.Collections.Generic;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicCommandIdentityTests
	{
		[UnitTest(
			name: "Identical deterministic command sequence is idempotent",
			category: "Determinism")]
		public static UnitTestResult IdenticalSequenceIsDuplicate()
		{
			var timeline = new DeterministicCommandTimeline();
			DeterministicCommand command = Create(
				tick: 2,
				sequence: 1,
				senderId: 11,
				packetId: 101,
				payload: new byte[] { 1, 2, 3 });
			CommandAdmissionResult accepted = timeline.TryEnqueue(command);
			CommandAdmissionResult duplicate = timeline.TryEnqueue(
				Create(
					tick: 2,
					sequence: 1,
					senderId: 11,
					packetId: 101,
					payload: new byte[] { 1, 2, 3 }));
			IReadOnlyList<DeterministicCommand> pending =
				timeline.CapturePending();
			return accepted == CommandAdmissionResult.Accepted
			       && duplicate == CommandAdmissionResult.Duplicate
			       && timeline.LastSequence == 1
			       && pending.Count == 1
				? UnitTestResult.Pass(
					"Only a byte-identical repeat is admitted idempotently")
				: UnitTestResult.Fail(
					$"Identical repeat drifted: accepted={accepted},"
					+ $"duplicate={duplicate},last={timeline.LastSequence},"
					+ $"pending={pending.Count}");
		}

		[UnitTest(
			name: "Same deterministic sequence with different identity is terminal conflict",
			category: "Determinism")]
		public static UnitTestResult IdentityFieldsConflict()
		{
			var timeline = new DeterministicCommandTimeline();
			CommandAdmissionResult accepted = timeline.TryEnqueue(
				Create(2, 1, 11, 101, new byte[] { 1, 2, 3 }));
			CommandAdmissionResult tick = timeline.TryEnqueue(
				Create(3, 1, 11, 101, new byte[] { 1, 2, 3 }));
			CommandAdmissionResult sender = timeline.TryEnqueue(
				Create(2, 1, 12, 101, new byte[] { 1, 2, 3 }));
			CommandAdmissionResult packet = timeline.TryEnqueue(
				Create(2, 1, 11, 102, new byte[] { 1, 2, 3 }));
			CommandAdmissionResult payload = timeline.TryEnqueue(
				Create(2, 1, 11, 101, new byte[] { 1, 2, 4 }));
			CommandAdmissionResult control = timeline.TryEnqueue(
				Create(
					2,
					1,
					11,
					101,
					new byte[] { 1, 2, 3 },
					controlOnly: true));
			bool allConflict =
				tick == CommandAdmissionResult.SequenceConflict
				&& sender == CommandAdmissionResult.SequenceConflict
				&& packet == CommandAdmissionResult.SequenceConflict
				&& payload == CommandAdmissionResult.SequenceConflict
				&& control == CommandAdmissionResult.SequenceConflict;
			CommandAdmissionResult next = timeline.TryEnqueue(
				Create(3, 2, 11, 101, Array.Empty<byte>()));
			return accepted == CommandAdmissionResult.Accepted
			       && allConflict
			       && next == CommandAdmissionResult.Accepted
			       && timeline.LastSequence == 2
				? UnitTestResult.Pass(
					"Tick, sender, packet, control, and payload drift are terminal conflicts without corrupting the next sequence")
				: UnitTestResult.Fail(
					$"Identity conflict drifted: accepted={accepted},"
					+ $"tick={tick},sender={sender},packet={packet},"
					+ $"payload={payload},control={control},next={next},"
					+ $"last={timeline.LastSequence}");
		}

		[UnitTest(
			name: "Executed deterministic command identity remains replay-safe",
			category: "Determinism")]
		public static UnitTestResult ExecutedIdentityIsRetained()
		{
			var timeline = new DeterministicCommandTimeline();
			DeterministicCommand command =
				Create(1, 1, 21, 201, new byte[] { 7 });
			CommandAdmissionResult accepted = timeline.TryEnqueue(command);
			bool confirmed = timeline.ConfirmThrough(1);
			IReadOnlyList<DeterministicCommand> executed =
				timeline.AdvanceOneTick();
			CommandAdmissionResult duplicate = timeline.TryEnqueue(command);
			CommandAdmissionResult conflict = timeline.TryEnqueue(
				Create(1, 1, 21, 201, new byte[] { 8 }));
			return accepted == CommandAdmissionResult.Accepted
			       && confirmed
			       && executed.Count == 1
			       && timeline.LastExecutedSequence == 1
			       && duplicate == CommandAdmissionResult.Duplicate
			       && conflict == CommandAdmissionResult.SequenceConflict
				? UnitTestResult.Pass(
					"Recent executed commands retain canonical identity beyond their scheduled tick")
				: UnitTestResult.Fail(
					$"Executed identity drifted: accepted={accepted},"
					+ $"confirmed={confirmed},executed={executed.Count},"
					+ $"lastExecuted={timeline.LastExecutedSequence},"
					+ $"duplicate={duplicate},conflict={conflict}");
		}

		[UnitTest(
			name: "Timeline restore rebuilds pending identities and fails closed on unknown history",
			category: "Determinism")]
		public static UnitTestResult RestoreRebuildsPendingIdentity()
		{
			var timeline = new DeterministicCommandTimeline();
			timeline.TryEnqueue(
				Create(2, 1, 31, 301, new byte[] { 1 }));
			DeterministicCommand pendingGameplay =
				Create(12, 5, 31, 301, new byte[] { 5 });
			DeterministicCommand pendingControl =
				Create(10, 6, 31, 302, new byte[] { 6 }, controlOnly: true);
			timeline.Restore(
				tick: 10,
				executedSequence: 4,
				pending: new[] { pendingGameplay, pendingControl });

			CommandAdmissionResult pendingDuplicate =
				timeline.TryEnqueue(pendingGameplay);
			CommandAdmissionResult pendingConflict = timeline.TryEnqueue(
				Create(10, 6, 31, 302, new byte[] { 7 }, controlOnly: true));
			CommandAdmissionResult unknownExecuted = timeline.TryEnqueue(
				Create(9, 4, 31, 300, Array.Empty<byte>()));
			IReadOnlyList<DeterministicCommand> pending =
				timeline.CapturePending();
			return timeline.CurrentTick == 10
			       && timeline.LastExecutedSequence == 4
			       && timeline.LastSequence == 6
			       && pending.Count == 2
			       && pendingDuplicate == CommandAdmissionResult.Duplicate
			       && pendingConflict == CommandAdmissionResult.SequenceConflict
			       && unknownExecuted == CommandAdmissionResult.SequenceConflict
				? UnitTestResult.Pass(
					"Restore rebuilds authoritative pending identities while unknown executed history remains fail-closed")
				: UnitTestResult.Fail(
					$"Restore identity drifted: tick={timeline.CurrentTick},"
					+ $"executed={timeline.LastExecutedSequence},"
					+ $"last={timeline.LastSequence},pending={pending.Count},"
					+ $"duplicate={pendingDuplicate},"
					+ $"conflict={pendingConflict},unknown={unknownExecuted}");
		}

		[UnitTest(
			name: "Command identity retention window evicts only fail-closed history",
			category: "Determinism")]
		public static UnitTestResult EvictionBoundaryFailsClosed()
		{
			var timeline = new DeterministicCommandTimeline(
				inputDelayTicks: 2,
				identityRetentionLimit: 2);
			CommandAdmissionResult first = timeline.TryEnqueue(
				Create(2, 1, 41, 401, new byte[] { 1 }));
			CommandAdmissionResult second = timeline.TryEnqueue(
				Create(2, 2, 41, 401, new byte[] { 2 }));
			CommandAdmissionResult third = timeline.TryEnqueue(
				Create(2, 3, 41, 401, new byte[] { 3 }));
			CommandAdmissionResult retainedDuplicate = timeline.TryEnqueue(
				Create(2, 2, 41, 401, new byte[] { 2 }));
			CommandAdmissionResult retainedConflict = timeline.TryEnqueue(
				Create(2, 2, 41, 401, new byte[] { 9 }));
			CommandAdmissionResult evictedSame = timeline.TryEnqueue(
				Create(2, 1, 41, 401, new byte[] { 1 }));
			CommandAdmissionResult evictedConflict = timeline.TryEnqueue(
				Create(2, 1, 41, 401, new byte[] { 9 }));
			CommandAdmissionResult next = timeline.TryEnqueue(
				Create(2, 4, 41, 401, new byte[] { 4 }));
			return first == CommandAdmissionResult.Accepted
			       && second == CommandAdmissionResult.Accepted
			       && third == CommandAdmissionResult.Accepted
			       && retainedDuplicate == CommandAdmissionResult.Duplicate
			       && retainedConflict
			       == CommandAdmissionResult.SequenceConflict
			       && evictedSame == CommandAdmissionResult.SequenceConflict
			       && evictedConflict == CommandAdmissionResult.SequenceConflict
			       && next == CommandAdmissionResult.Accepted
				? UnitTestResult.Pass(
					"Window entries remain exact and evicted identities can never degrade to Duplicate")
				: UnitTestResult.Fail(
					$"Identity eviction drifted: first={first},second={second},"
					+ $"third={third},retainedDuplicate={retainedDuplicate},"
					+ $"retainedConflict={retainedConflict},"
					+ $"evictedSame={evictedSame},"
					+ $"evictedConflict={evictedConflict},next={next}");
		}

		private static DeterministicCommand Create(
			long tick,
			ulong sequence,
			ulong senderId,
			int packetId,
			byte[] payload,
			bool controlOnly = false)
			=> new(
				tick,
				sequence,
				senderId,
				packetId,
				payload,
				controlOnly);
	}
}
