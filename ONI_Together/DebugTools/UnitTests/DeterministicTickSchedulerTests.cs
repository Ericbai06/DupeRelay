using System.IO;
using System.Linq;
using System.Reflection;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicTickSchedulerTests
	{
		[UnitTest(name: "Protocol 12 paused simulation freezes gameplay but processes restore control", category: "Determinism")]
		public static UnitTestResult PausedFrameFreezesGameplayButProcessesRestore()
		{
			DeterministicFramePlan plan = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(true, false, true),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Triple, 2d, 1f),
					DeterministicFrameInput.PeerState.Host(true)));

			return plan.GameplayTicks == 0 && plan.ProcessControlCommand
				? UnitTestResult.Pass("Paused frame admits its restore control command without simulation ticks")
				: UnitTestResult.Fail("Paused frame advanced gameplay or blocked its restore control command");
		}

		[UnitTest(name: "Protocol 12 sync-barrier pause freezes gameplay but keeps control lane live", category: "Determinism")]
		public static UnitTestResult BarrierPauseFreezesGameplayButKeepsControlLaneLive()
		{
			DeterministicFramePlan plan = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, true, true),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Double, 2d, 1f),
					DeterministicFrameInput.PeerState.Host(true)));

			return plan.GameplayTicks == 0 && plan.ProcessControlCommand
				? UnitTestResult.Pass("Barrier pause freezes gameplay while admitting barrier control")
				: UnitTestResult.Fail("Barrier pause advanced gameplay or blocked its control lane");
		}

		[UnitTest(name: "Protocol 12 normal double triple use deterministic tick cadence", category: "Determinism")]
		public static UnitTestResult SpeedStatesScaleFixedTickCadence()
		{
			DeterministicFramePlan normal = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Normal, 0d, 0.2f),
					DeterministicFrameInput.PeerState.Host(true)));
			DeterministicFramePlan doubled = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Double, 0d, 0.2f),
					DeterministicFrameInput.PeerState.Host(true)));
			DeterministicFramePlan triple = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Triple, 0d, 0.2f),
					DeterministicFrameInput.PeerState.Host(true)));

			return normal.GameplayTicks == 1
			       && doubled.GameplayTicks == 2
			       && triple.GameplayTicks == 3
				? UnitTestResult.Pass("Speed states scale fixed simulation ticks instead of render frames")
				: UnitTestResult.Fail("Speed states did not produce the 1:2:3 deterministic tick cadence");
		}

		[UnitTest(name: "Protocol 12 client catch-up remains capped at the scheduler boundary", category: "Determinism")]
		public static UnitTestResult ClientCatchUpIsCappedByScheduler()
		{
			int limit = DeterministicSimulation.MaxCatchUpTicksPerFrame;
			DeterministicFramePlan plan = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Triple, 0d, 2f),
					DeterministicFrameInput.PeerState.Client(17, 17 + limit + 9)));

			return plan.GameplayTicks == limit
				? UnitTestResult.Pass("Client scheduler consumes no more than the confirmed catch-up cap")
				: UnitTestResult.Fail("Client scheduler exceeded or ignored the confirmed catch-up cap");
		}

		[UnitTest(name: "Protocol 12 host backpressure blocks scheduler at its exact lead boundary", category: "Determinism")]
		public static UnitTestResult HostBackpressureBlocksScheduler()
		{
			DeterministicFramePlan blocked = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Normal, 0d, 0.2f),
					DeterministicFrameInput.PeerState.Host(false)));
			DeterministicFramePlan allowed = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(false, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Normal, 0d, 0.2f),
					DeterministicFrameInput.PeerState.Host(true)));

			return blocked.GameplayTicks == 0 && allowed.GameplayTicks == 1
				? UnitTestResult.Pass("Host scheduler stops at client backpressure and resumes inside the window")
				: UnitTestResult.Fail("Host scheduler ignored the client backpressure boundary");
		}

		[UnitTest(name: "Protocol 12 pause cancels every accumulated gameplay tick in the frame", category: "Determinism")]
		public static UnitTestResult PauseCancelsAccumulatedGameplayTicks()
		{
			DeterministicFramePlan plan = DeterministicTickScheduler.PlanFrame(
				new DeterministicFrameInput(
					new DeterministicFrameInput.FreezeState(true, false, false),
					new DeterministicFrameInput.TimingState(
						SpeedChangePacket.SpeedState.Triple, 5d, 5f),
					DeterministicFrameInput.PeerState.Host(true)));

			return plan.GameplayTicks == 0
				? UnitTestResult.Pass("Pause suppresses the entire accumulated gameplay backlog")
				: UnitTestResult.Fail("Pause allowed a later gameplay tick from the same accumulated frame");
		}

		[UnitTest(name: "Protocol 12 paused restore preserves future gameplay timeline state", category: "Determinism")]
		public static UnitTestResult PausedRestorePreservesFutureGameplayCommands()
		{
			var beforePause = new DeterministicCommandTimeline();
			beforePause.Restore(7, 41);
			CommandAdmissionResult futureAccepted = beforePause.TryEnqueue(
				new DeterministicCommand(9, 42, 1, 5, new byte[] { 1 }));
			CommandAdmissionResult restoreAccepted = beforePause.TryEnqueue(
				new DeterministicCommand(7, 43, 1, 6, new byte[] { 2 }, controlOnly: true));
			var resumed = new DeterministicCommandTimeline();
			resumed.Restore(7, 41, beforePause.CapturePending());

			var restoreCommands = resumed.TakeControlCommandsAtCurrentTick();
			resumed.ConfirmThrough(9);
			resumed.AdvanceOneTick();
			var futureCommands = resumed.AdvanceOneTick();

			return futureAccepted == CommandAdmissionResult.Accepted
			       && restoreAccepted == CommandAdmissionResult.Accepted
			       && restoreCommands.Select(command => command.Sequence).SequenceEqual(new ulong[] { 43 })
			       && futureCommands.Select(command => command.Sequence).SequenceEqual(new ulong[] { 42 })
			       && resumed.LastExecutedSequence == 43
				? UnitTestResult.Pass("Paused restore retains future gameplay and never regresses the executed command cursor")
				: UnitTestResult.Fail("Paused restore lost a future command, rejected it as duplicate, or regressed the execution cursor");
		}

		[UnitTest(name: "Protocol 12 control-only command survives deterministic wire round-trip", category: "Determinism")]
		public static UnitTestResult ControlOnlyCommandRoundTrips()
		{
			PacketRegistry.RegisterDefaults();
			int packetId = PacketRegistry.GetPacketId(new ChatMessagePacket());
			var source = new DeterministicCommandPacket(
				new DeterministicCommand(9, 43, 1, packetId, new byte[] { 3, 5 }, controlOnly: true));
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new DeterministicCommandPacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				copy.Deserialize(reader);
			DeterministicCommand command = copy.ToCommand();

			return command.ControlOnly && command.Tick == 9 && command.Sequence == 43
			       && command.PacketId == packetId
			       && command.Payload.SequenceEqual(new byte[] { 3, 5 })
				? UnitTestResult.Pass("Control-only status remains part of deterministic command persistence")
				: UnitTestResult.Fail("Control-only status was lost while serializing a pending command");
		}

		[UnitTest(name: "Protocol 12 pending pause freezes further host gameplay admission", category: "Determinism")]
		public static UnitTestResult PendingPauseFreezesHostGameplayAdmission()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			FieldInfo random = typeof(DeterministicSimulation).GetField(
				"_random", BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo pausePending = typeof(DeterministicSimulation).GetField(
				"_pauseCommandPending", BindingFlags.Static | BindingFlags.NonPublic);
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 1;
				random.SetValue(null, new DeterministicRandom(1));
				pausePending.SetValue(null, true);

				bool admitted = DeterministicSimulation.ScheduleHostCommand(
					new SpeedChangePacket(SpeedChangePacket.SpeedState.Normal));

				return !admitted
					? UnitTestResult.Pass("A pending pause blocks later host gameplay admission")
					: UnitTestResult.Fail("Host admitted gameplay after a pause was already pending");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(name: "Protocol 12 pause is stamped after pending gameplay before restore control", category: "Determinism")]
		public static UnitTestResult PauseFollowsPendingGameplayBeforeRestore()
		{
			var timeline = new DeterministicCommandTimeline();
			timeline.Restore(7, 41);
			DeterministicCommand gameplay = timeline.ScheduleHost(
				1, 5, new byte[] { 1 });
			DeterministicCommand pause = timeline.ScheduleHost(
				1, 6, new byte[] { 2 },
				delayTicks: timeline.DelayThroughPendingGameplay());
			timeline.ConfirmThrough(pause.Tick);
			timeline.AdvanceOneTick();
			DeterministicCommand[] pauseTick = timeline.AdvanceOneTick().ToArray();
			DeterministicCommand restore = timeline.ScheduleHost(
				1, 7, new byte[] { 3 }, controlOnly: true);
			DeterministicCommand[] pending = timeline.CapturePending().ToArray();
			DeterministicCommand[] controls = timeline.TakeControlCommandsAtCurrentTick().ToArray();

			return gameplay.Tick == pause.Tick
			       && gameplay.Sequence + 1 == pause.Sequence
			       && pauseTick.Select(command => command.Sequence).SequenceEqual(
				       new[] { gameplay.Sequence, pause.Sequence })
			       && pending.All(command => command.ControlOnly && command.Sequence >= restore.Sequence)
			       && controls.Select(command => command.Sequence).SequenceEqual(new[] { restore.Sequence })
			       && timeline.LastExecutedSequence == restore.Sequence
				? UnitTestResult.Pass("Pause follows already queued gameplay and restore has no lower-sequence future gameplay")
				: UnitTestResult.Fail("Pause timing left older gameplay ahead of its restore control command");
		}
	}
}
