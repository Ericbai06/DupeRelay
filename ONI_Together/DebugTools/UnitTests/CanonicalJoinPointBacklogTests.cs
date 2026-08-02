#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalJoinPointBacklogTests
	{
		private const long Generation = 41;
		private const long CutTick = 100;
		private const ulong CutSequence = 7;
		private const ulong MarkerOrdinal = 500;

		public sealed class ArbitraryReliablePacket : IPacket
		{
			public int Value;

			public void Serialize(BinaryWriter writer)
				=> writer.Write(Value);

			public void Deserialize(BinaryReader reader)
				=> Value = reader.ReadInt32();

			public void OnDispatched()
			{
			}
		}

		[UnitTest(
			name: "Canonical backlog excludes marker and permits restore first",
			category: "Determinism")]
		internal static UnitTestResult
			MarkerIsExcludedAndRestoreMayBeFirstTailFrame()
		{
			return WithCleanBacklog(() =>
			{
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				if (!Complete(core, plan)
				    || !core.TrySnapshotPrefix(
					    plan.Generation,
					    plan.MarkerFrameOrdinal,
					    out CanonicalJoinPointSnapshot empty)
				    || !ReliableSyncBacklog.Begin(11, empty))
					return UnitTestResult.Fail(
						"Could not subscribe at the empty marker prefix");

				DeterministicCommandPacket restore =
					Command(
						plan.CutTick,
						plan.CutSequence + 1,
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Normal,
							SpeedChangePacket.BarrierTransition.Restore));
				byte[] wire = Wire(restore);
				CanonicalJournalAppendResult appended =
					core.AppendAuthoritativeFrame(
						plan.Generation,
						plan.CutTick,
						plan.MarkerFrameOrdinal + 1,
						restore.Sequence,
						CanonicalAuthoritativeFrameKind.Command,
						wire);
				CanonicalBacklogResult buffered =
					ReliableSyncBacklog.TryBufferCanonical(
						11,
						Stamp(
							plan,
							plan.MarkerFrameOrdinal + 1,
							restore.Sequence,
							CanonicalAuthoritativeFrameKind.Command),
						wire);
				byte[][] frames =
					ReliableSyncBacklog.CopyTailFramesForTests(11);

				return empty.JournalPrefix.Frames.Count == 0
				       && empty.JournalPrefix.ThroughFrameOrdinal
				       == plan.MarkerFrameOrdinal
				       && appended
				       == CanonicalJournalAppendResult.Accepted
				       && buffered == CanonicalBacklogResult.Buffered
				       && frames.Length == 1
				       && frames[0].SequenceEqual(wire)
				       && ReliableSyncBacklog
					       .CanonicalThroughFrameOrdinalForTests(11)
				       == plan.MarkerFrameOrdinal + 1
					? UnitTestResult.Pass(
						"The marker owns the cut ordinal without entering replay, and restore is a valid first post-cut frame")
					: UnitTestResult.Fail(
						$"Marker/restore partition drifted: core={appended},"
						+ $"backlog={buffered},frames={frames.Length},"
						+ $"through="
						+ $"{ReliableSyncBacklog.CanonicalThroughFrameOrdinalForTests(11)}");
			});
		}

		[UnitTest(
			name: "Canonical prefix and live tail preserve actual authority order",
			category: "Determinism")]
		internal static UnitTestResult
			PrefixAndTailPreserveCommandOpinionBroadcastOrder()
		{
			return WithCleanBacklog(() =>
			{
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				DeterministicCommandPacket futureCommand =
					Command(
						plan.CutTick + 3,
						plan.CutSequence + 1,
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Paused));
				DeterministicTickPacket currentOpinion =
					Opinion(plan.CutTick + 1, plan.CutSequence);
				byte[] commandWire = Wire(futureCommand);
				byte[] opinionWire = Wire(currentOpinion);
				bool ordered =
					core.AppendAuthoritativeFrame(
						plan.Generation,
						observedAtTick: plan.CutTick,
						plan.MarkerFrameOrdinal + 1,
						futureCommand.Sequence,
						CanonicalAuthoritativeFrameKind.Command,
						commandWire)
					== CanonicalJournalAppendResult.Accepted
					&& core.AppendAuthoritativeFrame(
						plan.Generation,
						observedAtTick: currentOpinion.Tick,
						packetTick: currentOpinion.Tick,
						plan.MarkerFrameOrdinal + 2,
						currentOpinion.CommandSequence,
						CanonicalAuthoritativeFrameKind.TickOpinion,
						opinionWire)
					== CanonicalJournalAppendResult.Accepted
					&& Complete(core, plan);
				if (!ordered
				    || !core.TrySnapshotPrefix(
					    plan.Generation,
					    plan.MarkerFrameOrdinal + 1,
					    out CanonicalJoinPointSnapshot prefix)
				    || !ReliableSyncBacklog.Begin(12, prefix))
					return UnitTestResult.Fail(
						"Could not create the command prefix");

				CanonicalBacklogResult tail =
					ReliableSyncBacklog.TryBufferCanonical(
						12,
						Stamp(
							plan,
							plan.MarkerFrameOrdinal + 2,
							currentOpinion.CommandSequence,
							CanonicalAuthoritativeFrameKind.TickOpinion),
						opinionWire);
				byte[][] frames =
					ReliableSyncBacklog.CopyTailFramesForTests(12);
				bool classified =
					ReliableSyncBacklog
						.TryClassifyCanonicalAuthorityPacket(
							futureCommand,
							out CanonicalAuthoritativeFrameKind commandKind,
							out ulong scheduled)
					&& commandKind
					== CanonicalAuthoritativeFrameKind.Command
					&& scheduled == futureCommand.Sequence
					&& ReliableSyncBacklog
						.TryClassifyCanonicalAuthorityPacket(
							currentOpinion,
							out CanonicalAuthoritativeFrameKind opinionKind,
							out ulong executed)
					&& opinionKind
					== CanonicalAuthoritativeFrameKind.TickOpinion
					&& executed == currentOpinion.CommandSequence;

				return prefix.JournalPrefix.TailFrameCountAtCapture == 1
				       && tail == CanonicalBacklogResult.Buffered
				       && frames.Length == 2
				       && frames[0].SequenceEqual(commandWire)
				       && frames[1].SequenceEqual(opinionWire)
				       && classified
					? UnitTestResult.Pass(
						"A future-target command followed by a current-tick lagging opinion retained actual broadcast order across prefix and live tail")
					: UnitTestResult.Fail(
						$"Authority order drifted: prefixTail="
						+ $"{prefix.JournalPrefix.TailFrameCountAtCapture},"
						+ $"tail={tail},frames={frames.Length},"
						+ $"classified={classified}");
			});
		}

		[UnitTest(
			name: "Canonical backlog retries by exact wire identity and fails closed",
			category: "Determinism")]
		internal static UnitTestResult
			DuplicateConflictGapAndGenerationMismatchFailClosed()
		{
			return WithCleanBacklog(() =>
			{
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				if (!Complete(core, plan)
				    || !core.TrySnapshotPrefix(
					    plan.Generation,
					    plan.MarkerFrameOrdinal,
					    out CanonicalJoinPointSnapshot empty))
					return UnitTestResult.Fail(
						"Could not create empty canonical subscription");

				DeterministicCommandPacket command =
					Command(
						plan.CutTick + 1,
						plan.CutSequence + 1,
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Paused));
				byte[] wire = Wire(command);
				CanonicalBroadcastStamp firstStamp = Stamp(
					plan,
					plan.MarkerFrameOrdinal + 1,
					command.Sequence,
					CanonicalAuthoritativeFrameKind.Command);

				ReliableSyncBacklog.Begin(21, empty);
				CanonicalBacklogResult first =
					ReliableSyncBacklog.TryBufferCanonical(
						21, firstStamp, wire);
				CanonicalBacklogResult duplicate =
					ReliableSyncBacklog.TryBufferCanonical(
						21, firstStamp, wire);
				byte[] conflicting = (byte[])wire.Clone();
				conflicting[conflicting.Length - 1] ^= 0x01;
				CanonicalBacklogResult conflict =
					ReliableSyncBacklog.TryBufferCanonical(
						21, firstStamp, conflicting);
				CanonicalBacklogResult afterConflict =
					ReliableSyncBacklog.TryBufferCanonical(
						21, firstStamp, wire);

				ReliableSyncBacklog.Begin(22, empty);
				CanonicalBacklogResult gap =
					ReliableSyncBacklog.TryBufferCanonical(
						22,
						Stamp(
							plan,
							plan.MarkerFrameOrdinal + 2,
							command.Sequence,
							CanonicalAuthoritativeFrameKind.Command),
						wire);

				ReliableSyncBacklog.Begin(23, empty);
				var wrongGeneration = new CanonicalBroadcastStamp(
					plan.Generation + 1,
					plan.MarkerFrameOrdinal,
					plan.MarkerFrameOrdinal + 1,
					command.Sequence,
					CanonicalAuthoritativeFrameKind.Command);
				CanonicalBacklogResult generation =
					ReliableSyncBacklog.TryBufferCanonical(
						23, wrongGeneration, wire);

				PacketRegistry.TryRegister(
					typeof(ArbitraryReliablePacket));
				var oversized = new DeterministicCommandPacket(
					new DeterministicCommand(
						plan.CutTick + 1,
						plan.CutSequence + 1,
						senderId: 1,
						PacketRegistry.GetPacketId(
							new ArbitraryReliablePacket()),
						new byte[70 * 1024],
						controlOnly: false));
				byte[] oversizedWire = Wire(oversized);
				ReliableSyncBacklog.Begin(24, empty);
				CanonicalBacklogResult overflow =
					ReliableSyncBacklog.TryBufferCanonical(
						24, firstStamp, oversizedWire);

				return first == CanonicalBacklogResult.Buffered
				       && duplicate == CanonicalBacklogResult.Duplicate
				       && conflict
				       == CanonicalBacklogResult.FrameConflict
				       && afterConflict
				       == CanonicalBacklogResult.Terminated
				       && gap
				       == CanonicalBacklogResult.FrameOrdinalGap
				       && generation
				       == CanonicalBacklogResult.WrongGeneration
				       && overflow == CanonicalBacklogResult.Overflow
				       && ReliableSyncBacklog.IsOverflowedForTests(21)
				       && ReliableSyncBacklog.IsOverflowedForTests(22)
				       && ReliableSyncBacklog.IsOverflowedForTests(23)
				       && ReliableSyncBacklog.IsOverflowedForTests(24)
					? UnitTestResult.Pass(
						"Only byte-identical ordinal retry was idempotent; conflict, gap, rotation mismatch, and bounds overflow became terminal")
					: UnitTestResult.Fail(
						$"Fail-closed contract drifted: first={first},"
						+ $"duplicate={duplicate},conflict={conflict},"
						+ $"after={afterConflict},gap={gap},"
						+ $"generation={generation},overflow={overflow}");
			});
		}

		[UnitTest(
			name: "Oversized canonical frame classifies before tail commitment mutation",
			category: "Determinism")]
		internal static UnitTestResult
			OversizedCanonicalFramePreservesExistingTailBeforeOverflow()
		{
			return WithCleanBacklog(() =>
			{
				PacketRegistry.TryRegister(typeof(ArbitraryReliablePacket));
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				if (!Complete(core, plan)
				    || !core.TrySnapshotPrefix(
					    plan.Generation,
					    plan.MarkerFrameOrdinal,
					    out CanonicalJoinPointSnapshot empty)
				    || !ReliableSyncBacklog.Begin(25, empty))
					return UnitTestResult.Fail(
						"Could not create the canonical overflow subscription");

				DeterministicCommandPacket firstCommand = Command(
					plan.CutTick + 1,
					plan.CutSequence + 1,
					new ArbitraryReliablePacket { Value = 1 });
				byte[] firstWire = Wire(firstCommand);
				CanonicalBroadcastStamp firstStamp = Stamp(
					plan,
					plan.MarkerFrameOrdinal + 1,
					firstCommand.Sequence,
					CanonicalAuthoritativeFrameKind.Command);
				CanonicalBacklogResult first =
					ReliableSyncBacklog.TryBufferCanonical(25, firstStamp, firstWire);
				bool receiptCaptured = ReliableSyncBacklog.TryGetCanonicalTailHead(
					25, out _, out CanonicalTailReceipt beforeOverflow);

				var oversized = new DeterministicCommandPacket(
					new DeterministicCommand(
						plan.CutTick + 2,
						plan.CutSequence + 2,
						senderId: 1,
						PacketRegistry.GetPacketId(new ArbitraryReliablePacket()),
						new byte[70 * 1024],
						controlOnly: false));
				byte[] oversizedWire = Wire(oversized);
				CanonicalBroadcastStamp oversizedStamp = Stamp(
					plan,
					plan.MarkerFrameOrdinal + 2,
					oversized.Sequence,
					CanonicalAuthoritativeFrameKind.Command);
				CanonicalBacklogResult overflow =
					ReliableSyncBacklog.TryBufferCanonical(
						25, oversizedStamp, oversizedWire);
				byte[][] retained =
					ReliableSyncBacklog.CopyTailFramesForTests(25);

				return first == CanonicalBacklogResult.Buffered
				       && receiptCaptured
				       && beforeOverflow.AppliedThroughFrameOrdinal
				       == firstStamp.FrameOrdinal
				       && overflow == CanonicalBacklogResult.Overflow
				       && ReliableSyncBacklog.IsOverflowedForTests(25)
				       && ReliableSyncBacklog
					       .CanonicalThroughFrameOrdinalForTests(25)
				       == firstStamp.FrameOrdinal
				       && retained.Length == 1
				       && retained[0].SequenceEqual(firstWire)
					? UnitTestResult.Pass(
						"Capacity rejection reports Overflow before it can advance an existing canonical tail commitment")
					: UnitTestResult.Fail(
						$"Canonical capacity preflight drifted: first={first},"
						+ $"captured={receiptCaptured},overflow={overflow},"
						+ $"through="
						+ $"{ReliableSyncBacklog.CanonicalThroughFrameOrdinalForTests(25)},"
						+ $"frames={retained.Length}");
			});
		}

		[UnitTest(
			name: "Canonical snapshot subscription is atomic with live append",
			category: "Determinism")]
		internal static UnitTestResult
			SnapshotPrefixToLiveTailCannotLoseNextOrdinal()
		{
			return WithCleanBacklog(() =>
			{
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				DeterministicCommandPacket command =
					Command(
						plan.CutTick + 2,
						plan.CutSequence + 1,
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Paused));
				byte[] commandWire = Wire(command);
				if (core.AppendAuthoritativeFrame(
					    plan.Generation,
					    plan.CutTick,
					    plan.MarkerFrameOrdinal + 1,
					    command.Sequence,
					    CanonicalAuthoritativeFrameKind.Command,
					    commandWire)
				    != CanonicalJournalAppendResult.Accepted
				    || !Complete(core, plan))
					return UnitTestResult.Fail(
						"Could not prepare the first global frame");

				DeterministicTickPacket opinion =
					Opinion(plan.CutTick + 1, plan.CutSequence);
				byte[] opinionWire = Wire(opinion);
				using var snapshotEntered = new ManualResetEventSlim();
				using var releaseSnapshot = new ManualResetEventSlim();
				Task<bool> subscriber = Task.Run(() =>
					ReliableSyncBacklog.TryBeginCanonicalSubscription(
						31,
						() =>
						{
							snapshotEntered.Set();
							if (!releaseSnapshot.Wait(
								    TimeSpan.FromSeconds(2)))
								return null;
							ulong through = core.LastFrameOrdinal;
							return core.TrySnapshotPrefix(
								plan.Generation,
								through,
								out CanonicalJoinPointSnapshot snapshot)
								? snapshot
								: null;
						},
						out _));
				if (!snapshotEntered.Wait(TimeSpan.FromSeconds(2)))
				{
					releaseSnapshot.Set();
					return UnitTestResult.Fail(
						"Snapshot callback did not enter the global gate");
				}

				Task<CanonicalBacklogResult> broadcaster = Task.Run(() =>
					ReliableSyncBacklog.WithCanonicalOrderGate(() =>
					{
						if (core.AppendAuthoritativeFrame(
							    plan.Generation,
							    opinion.Tick,
							    opinion.Tick,
							    plan.MarkerFrameOrdinal + 2,
							    opinion.CommandSequence,
							    CanonicalAuthoritativeFrameKind.TickOpinion,
							    opinionWire)
						    != CanonicalJournalAppendResult.Accepted)
							return CanonicalBacklogResult.InvalidFrame;
						return ReliableSyncBacklog.TryBufferCanonical(
							31,
							Stamp(
								plan,
								plan.MarkerFrameOrdinal + 2,
								opinion.CommandSequence,
								CanonicalAuthoritativeFrameKind.TickOpinion),
							opinionWire);
					}));
				releaseSnapshot.Set();
				bool completed = Task.WaitAll(
					new Task[] { subscriber, broadcaster },
					TimeSpan.FromSeconds(4));
				byte[][] frames =
					ReliableSyncBacklog.CopyTailFramesForTests(31);

				return completed
				       && subscriber.Result
				       && broadcaster.Result
				       == CanonicalBacklogResult.Buffered
				       && frames.Length == 2
				       && frames[0].SequenceEqual(commandWire)
				       && frames[1].SequenceEqual(opinionWire)
				       && ReliableSyncBacklog
					       .CanonicalThroughFrameOrdinalForTests(31)
				       == plan.MarkerFrameOrdinal + 2
					? UnitTestResult.Pass(
						"Snapshot prefix N subscribed before the globally ordered N+1 append, leaving no loss or duplicate window")
					: UnitTestResult.Fail(
						$"Atomic subscription drifted: completed={completed},"
						+ $"subscriber="
						+ $"{(subscriber.IsCompleted && subscriber.Result)},"
						+ $"broadcast="
						+ $"{(broadcaster.IsCompleted ? broadcaster.Result : CanonicalBacklogResult.Terminated)},"
						+ $"frames={frames.Length},through="
						+ $"{ReliableSyncBacklog.CanonicalThroughFrameOrdinalForTests(31)}");
			});
		}

		[UnitTest(
			name: "Canonical broadcast scope separates authority from arbitrary reliable tail",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalScopeRoutesOnceAndExcludesArbitraryReliable()
		{
			return WithCleanBacklog(() =>
			{
				PacketRegistry.TryRegister(
					typeof(ArbitraryReliablePacket));
				CanonicalJoinPointPlan plan = Plan();
				CanonicalJoinPointCore core = CapturingCore(plan);
				if (!Complete(core, plan)
				    || !core.TrySnapshotPrefix(
					    plan.Generation,
					    plan.MarkerFrameOrdinal,
					    out CanonicalJoinPointSnapshot empty)
				    || !ReliableSyncBacklog.Begin(41, empty))
					return UnitTestResult.Fail(
						"Could not create scoped subscription");

				var arbitrary = new ArbitraryReliablePacket { Value = 9 };
				SyncBacklogResult arbitraryResult =
					ReliableSyncBacklog.TryBuffer(
						41, arbitrary, PacketSendMode.Reliable);
				ulong beforeCanonical =
					ReliableSyncBacklog
						.CanonicalThroughFrameOrdinalForTests(41);
				bool arbitraryClassified =
					ReliableSyncBacklog
						.TryClassifyCanonicalAuthorityPacket(
							arbitrary, out _, out _);

				DeterministicCommandPacket command =
					Command(
						plan.CutTick + 1,
						plan.CutSequence + 1,
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Paused));
				byte[] commandWire = Wire(command);
				CanonicalBroadcastStamp stamp = Stamp(
					plan,
					plan.MarkerFrameOrdinal + 1,
					command.Sequence,
					CanonicalAuthoritativeFrameKind.Command);
				SyncBacklogResult canonicalResult =
					ReliableSyncBacklog.WithCanonicalOrderGate(() =>
					{
						if (!ReliableSyncBacklog
							    .TryBeginCanonicalBroadcast(
								    command,
								    PacketSendMode.Reliable,
								    stamp,
								    commandWire,
								    out IDisposable scope))
							return SyncBacklogResult.Overflow;
						using (scope)
							return ReliableSyncBacklog.TryBuffer(
								41,
								command,
								PacketSendMode.Reliable);
					});
				SyncBacklogResult bypass =
					ReliableSyncBacklog.TryBuffer(
						41, command, PacketSendMode.Reliable);

				return arbitraryResult == SyncBacklogResult.Buffered
				       && !arbitraryClassified
				       && beforeCanonical == plan.MarkerFrameOrdinal
				       && canonicalResult == SyncBacklogResult.Buffered
				       && ReliableSyncBacklog.CountForTests(41) == 2
				       && ReliableSyncBacklog
					       .CanonicalThroughFrameOrdinalForTests(41)
				       == plan.MarkerFrameOrdinal + 1
				       && bypass == SyncBacklogResult.Overflow
				       && ReliableSyncBacklog.IsOverflowedForTests(41)
					? UnitTestResult.Pass(
						"Arbitrary reliable traffic stayed in the local tail, canonical scope routed authority once, and an unscoped canonical bypass failed closed")
					: UnitTestResult.Fail(
						$"Canonical classification drifted: arbitrary="
						+ $"{arbitraryResult}/{arbitraryClassified},"
						+ $"before={beforeCanonical},canonical="
						+ $"{canonicalResult},bypass={bypass},"
						+ $"count={ReliableSyncBacklog.CountForTests(41)}");
			});
		}

		private static UnitTestResult WithCleanBacklog(
			Func<UnitTestResult> body)
		{
			try
			{
				PacketRegistry.RegisterDefaults();
				ReliableSyncBacklog.ClearAll();
				return body();
			}
			finally
			{
				ReliableSyncBacklog.ClearAll();
			}
		}

		private static CanonicalJoinPointCore CapturingCore(
			CanonicalJoinPointPlan plan)
		{
			var core = new CanonicalJoinPointCore(
				new CanonicalPostCutJournalLimits(
					maxEntries: 64,
					maxBytes: 4 * 1024 * 1024));
			if (core.ScheduleOrAttach(11, plan)
			    != CanonicalJoinPointAdmissionDecision.ScheduledNew
			    || !core.TryArmAfterMarkerPublished(
				    new CanonicalJoinPointMarker(plan))
			    || !core.TryObserveMarker(
				    new CanonicalJoinPointMarker(plan)))
				throw new InvalidOperationException(
					"Could not prepare canonical core");
			if (!core.TryOpenPostCutJournal(
				    plan.Generation,
				    plan.CutTick,
				    plan.CutSequence))
				throw new InvalidOperationException(
					"Could not open canonical post-cut journal");
			return core;
		}

		private static bool Complete(
			CanonicalJoinPointCore core,
			CanonicalJoinPointPlan plan)
			=> core.TryCompleteCapture(
				plan.Generation,
				Digest(3),
				Digest(17),
				out _);

		private static CanonicalJoinPointPlan Plan()
			=> new(
				Generation,
				CutTick,
				CutSequence,
				MarkerOrdinal,
				ProtocolCompatibility.CurrentProtocolVersion,
				gameBuild: 744825);

		private static CanonicalBroadcastStamp Stamp(
			CanonicalJoinPointPlan plan,
			ulong ordinal,
			ulong commandSequence,
			CanonicalAuthoritativeFrameKind kind)
			=> new(
				plan.Generation,
				plan.MarkerFrameOrdinal,
				ordinal,
				commandSequence,
				kind);

		private static DeterministicCommandPacket Command(
			long targetTick,
			ulong sequence,
			IPacket inner)
			=> new(new DeterministicCommand(
				targetTick,
				sequence,
				senderId: 1,
				PacketRegistry.GetPacketId(inner),
				inner.SerializeToByteArray(),
				controlOnly: false));

		private static DeterministicTickPacket Opinion(
			long tick,
			ulong commandSequence)
			=> new()
			{
				Tick = tick,
				CommandSequence = commandSequence,
				RandomStateHash = 0x1234UL,
				DeltaTime =
					DeterministicSimulation.ProtocolSimulationDeltaTime,
				StateHashes = null,
			};

		private static byte[] Wire(IPacket packet)
			=> PacketSender.SerializePacketForSending(packet);

		private static byte[] Digest(byte seed)
		{
			var digest = new byte[CanonicalJoinPointIdentity.Sha256Length];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = (byte)(seed + index);
			return digest;
		}
	}
}
#endif
