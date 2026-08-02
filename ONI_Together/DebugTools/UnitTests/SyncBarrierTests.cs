using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport.Lan;
using ONI_Together.Networking.Packets.World;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ONI_Together.DebugTools.UnitTests
{
	public static partial class SyncBarrierTests
	{
		private static readonly List<SpeedChangePacket.SpeedState> AppliedTransitionSpeeds = new();

		[UnitTest(name: "All-ready signal waits for active barriers", category: "Sync")]
		public static UnitTestResult AllReadySignalWaitsForBarrier()
		{
			if (ReadyManager.CanSignalAllReady(
				    barrierActive: true,
				    hasConnectedRemote: false,
				    everyoneReady: true)
			    || ReadyManager.CanSignalAllReady(true, true, true)
			    || ReadyManager.CanSignalAllReady(false, true, false)
			    || !ReadyManager.CanSignalAllReady(false, true, true)
			    || !ReadyManager.CanSignalAllReady(false, false, false))
				return UnitTestResult.Fail("All-ready signal ignored an active barrier or remote Ready state");

			return UnitTestResult.Pass("Active loading barriers suppress global Ready even after disconnect");
		}

		[UnitTest(name: "Ready refresh treats one connected remote as a client", category: "Sync")]
		public static UnitTestResult OneConnectedRemoteIsNotHostOnly()
		{
			if (!ReadyManager.IsConnectedRemoteClient(22, 11, hasConnection: true)
			    || ReadyManager.IsConnectedRemoteClient(11, 11, hasConnection: true)
			    || ReadyManager.IsConnectedRemoteClient(22, 11, hasConnection: false))
				return UnitTestResult.Fail("Ready refresh retained the roster-count shortcut");

			return UnitTestResult.Pass("A single connected remote still requires an acknowledgement");
		}

		[UnitTest(
			name: "Ready quorum ignores the host and disconnected remotes",
			category: "Sync")]
		public static UnitTestResult ReadyQuorumIncludesOnlyConnectedRemotes()
		{
			var host = new MultiplayerPlayer(1);
			host.BeginConnection(new object());
			host.readyState = ClientReadyState.Unready;
			var readyRemote = new MultiplayerPlayer(2);
			readyRemote.BeginConnection(new object());
			readyRemote.readyState = ClientReadyState.Ready;
			var disconnectedRemote = new MultiplayerPlayer(3);
			disconnectedRemote.readyState = ClientReadyState.Unready;
			var players = new[] { host, readyRemote, disconnectedRemote };
			bool ready = ReadyManager.AreRequiredPlayersReady(players, hostUserId: 1);
			readyRemote.readyState = ClientReadyState.Unready;
			bool unready = ReadyManager.AreRequiredPlayersReady(players, hostUserId: 1);

			return ready && !unready
				? UnitTestResult.Pass(
					"Only connected remote clients participate in the Ready quorum")
				: UnitTestResult.Fail(
					"Host or disconnected readiness polluted the remote Ready quorum");
		}

		[UnitTest(
			name: "Ready acceptance packet preserves the full proof envelope",
			category: "Sync")]
		public static UnitTestResult ReadyAcknowledgementPacketValidatesProof()
		{
			const ulong reconnectToken = 4321;
			const long snapshotGeneration = 88;
			var source = new ReadyAcceptedPacket
			{
				ReconnectToken = reconnectToken,
				SnapshotGeneration = snapshotGeneration,
				Phase = ReadyAcceptancePhase.Prepared,
				Revision = 7,
				HandoffProof = CreateReadyReplayHandoffProof(
					reconnectToken, snapshotGeneration),
			};
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new ReadyAcceptedPacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				copy.Deserialize(reader);
			if (copy.ReconnectToken != source.ReconnectToken
			    || copy.SnapshotGeneration != source.SnapshotGeneration
			    || copy.Phase != source.Phase
			    || copy.Revision != source.Revision
			    || !copy.HandoffProof.Matches(source.HandoffProof))
				return UnitTestResult.Fail(
					"Ready acceptance changed its token, generation, revision, phase, or proof during serialization");

			bool tokenRebindRejected;
			try
			{
				new ReadyAcceptedPacket
				{
					ReconnectToken = reconnectToken + 1,
					SnapshotGeneration = snapshotGeneration,
					Phase = ReadyAcceptancePhase.Prepared,
					Revision = 7,
					HandoffProof = source.HandoffProof,
				}.Serialize(new BinaryWriter(new MemoryStream()));
				tokenRebindRejected = false;
			}
			catch (InvalidDataException)
			{
				tokenRebindRejected = true;
			}

			return tokenRebindRejected
				? UnitTestResult.Pass(
					"Ready acceptance round-trips its full envelope and rejects token-rebound proof")
				: UnitTestResult.Fail(
					"Ready acceptance serialized a proof rebound to a different token");
		}

		[UnitTest(
			name: "Ready completion acknowledgement preserves the full proof envelope",
			category: "Sync")]
		public static UnitTestResult ReadyCompletionAcknowledgementValidatesProof()
		{
			const ulong reconnectToken = 8765;
			const long snapshotGeneration = 91;
			var source = new ReadyAcceptedAckPacket
			{
				ReconnectToken = reconnectToken,
				SnapshotGeneration = snapshotGeneration,
				Revision = 4,
				HandoffProof = CreateReadyReplayHandoffProof(
					reconnectToken, snapshotGeneration),
			};
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new ReadyAcceptedAckPacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				copy.Deserialize(reader);
			if (copy.ReconnectToken != source.ReconnectToken
			    || copy.SnapshotGeneration != source.SnapshotGeneration
			    || copy.Revision != source.Revision
			    || !copy.HandoffProof.Matches(source.HandoffProof))
				return UnitTestResult.Fail(
					"Ready completion changed its token, generation, revision, or proof during serialization");

			bool generationRebindRejected;
			try
			{
				new ReadyAcceptedAckPacket
				{
					ReconnectToken = reconnectToken,
					SnapshotGeneration = snapshotGeneration + 1,
					Revision = 4,
					HandoffProof = source.HandoffProof,
				}.Serialize(new BinaryWriter(new MemoryStream()));
				generationRebindRejected = false;
			}
			catch (InvalidDataException)
			{
				generationRebindRejected = true;
			}

			return generationRebindRejected
				? UnitTestResult.Pass(
					"Ready completion round-trips its full envelope and rejects generation-rebound proof")
				: UnitTestResult.Fail(
					"Ready completion serialized a proof rebound to a different generation");
		}

		private static ReadyHandoffProof CreateReadyReplayHandoffProof(
			ulong reconnectToken,
			long snapshotGeneration)
		{
			ReadyReplayProof replayProof = ReadyReplayProof.Create(
				reconnectToken,
				snapshotGeneration,
				replayId: 1,
				batchCount: 0,
				canonicalGenesisReceipt: default,
				canonicalStartReceipt: default,
				canonicalResultReceipt: default,
				orderedFramesCommitment:
					new byte[CanonicalTailReceipt.CommitmentLength]);
			return ReadyHandoffProof.ForReadyReplay(replayProof);
		}

		[UnitTest(name: "Sync barrier accepts only exact Ready", category: "Sync")]
		public static UnitTestResult ExactReadyOnly()
		{
			if (!SyncBarrier.IsExactReady(ClientReadyState.Ready)
				|| SyncBarrier.IsExactReady(ClientReadyState.Unready)
				|| SyncBarrier.IsExactReady(ClientReadyState.Loading)
				|| SyncBarrier.IsExactReady(ClientReadyState.Aborted)
				|| !SyncBarrier.IsValidReadyState(ClientReadyState.Aborted)
				|| SyncBarrier.IsValidReadyState((ClientReadyState)99))
				return UnitTestResult.Fail("Ready-state validation accepted a non-Ready or invalid value");

			return UnitTestResult.Pass("Only exact Ready passes and invalid enum values are rejected");
		}

		[UnitTest(name: "World-load abort requires exact proof", category: "Sync")]
			public static UnitTestResult WorldLoadAbortRequiresExactProof()
		{
			var barrier = new SyncBarrier();
			barrier.Add(10, false);
			barrier.MarkTransferStarted(10, 7);
			barrier.TryAcceptLoading(10, 1234, 7);

			if (barrier.CanAbort(11, 1234, 7)
			    || barrier.CanAbort(10, 9999, 7)
			    || barrier.CanAbort(10, 1234, 6)
			    || !barrier.CanAbort(10, 1234, 7))
			{
				return UnitTestResult.Fail("Forged client, token, or generation could abort a loading peer");
			}
			if (!barrier.Complete(10) || barrier.IsActive)
				return UnitTestResult.Fail("Exact abort proof did not release the barrier");

				return UnitTestResult.Pass("Only the exact loading proof releases the barrier");
			}

		[UnitTest(
			name: "Sync barrier Ready proof follows fixed world-seal completion",
			category: "Sync")]
		public static UnitTestResult GridObservationProgressIsPhaseBoundAndMonotonic()
		{
			var barrier = new SyncBarrier();
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:fixed-world-seal|.|state-machine|Fixture");
			var proof = new ClientReadyCommitProof(7, commitment);
			bool prepared =
				barrier.Add(10, false)
				&& barrier.MarkTransferStarted(10, 7)
				&& barrier.TryAcceptLoading(10, 1234, 7)
				&& barrier.TryBeginWorldBaseline(10, 7, 1)
				&& barrier.RecordExpectedRegistrationCommitment(
					10, 7, commitment);
			bool prematureRejected =
				!barrier.RecordClientReadyCommitProof(10, 7, proof)
				&& !barrier.CanComplete(10, 1234, 7, 1);
			System.DateTime completedAt = System.DateTime.UtcNow.AddSeconds(1);
			bool completed =
				barrier.MarkWorldDataComplete(10, 7, completedAt)
				&& !barrier.MarkWorldDataComplete(
					10, 7, completedAt.AddSeconds(1))
				&& barrier.TryGetWorldBaselineStatus(
					10, out HostWorldBaselineStatus status)
				&& status.WorldDataComplete
				&& status.LastProgressAtUtc == completedAt;
			bool exactAccepted =
				barrier.RecordClientReadyCommitProof(10, 7, proof)
				&& barrier.CanComplete(10, 1234, 7, 1);
			return prepared && prematureRejected && completed && exactAccepted
				? UnitTestResult.Pass(
					"Ready admission requires fixed world-seal completion and the exact commitment proof")
				: UnitTestResult.Fail(
					$"Fixed seal phase drifted: prepared={prepared},"
					+ $"premature={prematureRejected},completed={completed},"
					+ $"exact={exactAccepted}");
		}

		[UnitTest(
			name: "Sync barrier requires the exact client Ready commitment proof",
			category: "Sync")]
		public static UnitTestResult ReadyCommitProofIsExactAndRequired()
		{
			const ulong clientId = 10;
			const ulong reconnectToken = 1234;
			const long generation = 7;
			const long connectionGeneration = 3;
			var barrier = new SyncBarrier();
			DeterministicRegistrationCommitment expected =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:ready-proof|.|state-machine|Fixture");
			DeterministicRegistrationCommitment different =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:other-ready-proof|.|state-machine|Fixture");
			var exact = new ClientReadyCommitProof(generation, expected);
			var mismatched =
				new ClientReadyCommitProof(generation, different);
			var stale =
				new ClientReadyCommitProof(generation - 1, expected);

			bool prepared =
				barrier.Add(clientId, isPaused: false)
				&& barrier.MarkTransferStarted(clientId, generation)
				&& barrier.TryAcceptLoading(
					clientId, reconnectToken, generation)
				&& barrier.TryBeginWorldBaseline(
					clientId, generation, connectionGeneration)
				&& barrier.RecordExpectedRegistrationCommitment(
					clientId, generation, expected);
			bool prematureRejected =
				!barrier.RecordClientReadyCommitProof(
					clientId, generation, exact)
				&& !barrier.CanComplete(
					clientId,
					reconnectToken,
					generation,
					connectionGeneration);
			System.DateTime completedAt = System.DateTime.UtcNow.AddSeconds(1);
			bool observed =
				barrier.MarkWorldDataComplete(
					clientId, generation, completedAt);
			bool wrongProofsRejected =
				!barrier.RecordClientReadyCommitProof(
					clientId, generation, default)
				&& !barrier.RecordClientReadyCommitProof(
					clientId, generation, stale)
				&& !barrier.RecordClientReadyCommitProof(
					clientId, generation, mismatched)
				&& !barrier.RecordClientReadyCommitProof(
					clientId + 1, generation, exact)
				&& !barrier.RecordClientReadyCommitProof(
					clientId, generation + 1, exact)
				&& !barrier.CanComplete(
					clientId,
					reconnectToken,
					generation,
					connectionGeneration);
			bool exactAcceptedOnceAndAgain =
				barrier.RecordClientReadyCommitProof(
					clientId, generation, exact)
				&& barrier.CanComplete(
					clientId,
					reconnectToken,
					generation,
					connectionGeneration)
				&& !barrier.CanComplete(
					clientId,
					reconnectToken,
					generation,
					connectionGeneration + 1)
				&& barrier.RecordClientReadyCommitProof(
					clientId, generation, exact)
				&& barrier.CanComplete(
					clientId,
					reconnectToken,
					generation,
					connectionGeneration);

			return prepared
			       && prematureRejected
			       && observed
			       && wrongProofsRejected
			       && exactAcceptedOnceAndAgain
				? UnitTestResult.Pass(
					"Only the exact snapshot registration commitment unlocks Ready completion, repeatably")
				: UnitTestResult.Fail(
					$"Ready commitment admission drifted: prepared={prepared},"
					+ $"premature={prematureRejected},observed={observed},"
					+ $"wrong={wrongProofsRejected},exact="
					+ $"{exactAcceptedOnceAndAgain}");
		}

		[UnitTest(
			name: "Ready commitment proof does not leak across sequential barriers",
			category: "Sync")]
		public static UnitTestResult
			ReadyCommitProofIsIsolatedAcrossSequentialRuns()
		{
			const ulong clientId = 10;
			const ulong reconnectToken = 1234;
			const long generation = 7;
			DeterministicRegistrationCommitment firstCommitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:first-ready-run|.|state-machine|Fixture");
			DeterministicRegistrationCommitment secondCommitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:second-ready-run|.|state-machine|Fixture");
			var first = new SyncBarrier();
			var second = new SyncBarrier();
			bool firstCompleted = PrepareReadyProofBarrier(
					first,
					clientId,
					reconnectToken,
					generation,
					firstCommitment)
				&& first.RecordClientReadyCommitProof(
					clientId,
					generation,
					new ClientReadyCommitProof(
						generation, firstCommitment))
				&& first.CanComplete(
					clientId, reconnectToken, generation, 3);
			bool secondIsolated = PrepareReadyProofBarrier(
					second,
					clientId,
					reconnectToken,
					generation,
					secondCommitment)
				&& !second.CanComplete(
					clientId, reconnectToken, generation, 3)
				&& !second.RecordClientReadyCommitProof(
					clientId,
					generation,
					new ClientReadyCommitProof(
						generation, firstCommitment))
				&& !second.CanComplete(
					clientId, reconnectToken, generation, 3)
				&& second.RecordClientReadyCommitProof(
					clientId,
					generation,
					new ClientReadyCommitProof(
						generation, secondCommitment))
				&& second.CanComplete(
					clientId, reconnectToken, generation, 3);
			return firstCompleted && secondIsolated
				? UnitTestResult.Pass(
					"Each barrier requires its own exact commitment even when client, token, and generation are reused")
				: UnitTestResult.Fail(
					$"Ready commitment leaked across runs: first="
					+ $"{firstCompleted},second={secondIsolated}");
		}

		private static bool PrepareReadyProofBarrier(
			SyncBarrier barrier,
			ulong clientId,
			ulong reconnectToken,
			long generation,
			DeterministicRegistrationCommitment commitment)
		{
			System.DateTime completedAt = System.DateTime.UtcNow.AddSeconds(1);
			return barrier.Add(clientId, isPaused: false)
			       && barrier.MarkTransferStarted(clientId, generation)
			       && barrier.TryAcceptLoading(
				       clientId, reconnectToken, generation)
			       && barrier.TryBeginWorldBaseline(
				       clientId,
				       generation,
				       connectionGeneration: 3)
			       && barrier.RecordExpectedRegistrationCommitment(
				       clientId, generation, commitment)
			       && barrier.MarkWorldDataComplete(
				       clientId, generation, completedAt);
		}

		[UnitTest(name: "Sync barrier matches payload sender", category: "Sync")]
		public static UnitTestResult PayloadSenderMustMatch()
		{
			if (!SyncBarrier.SenderMatches(42, 42) || SyncBarrier.SenderMatches(42, 7))
				return UnitTestResult.Fail("Payload sender matching is incorrect");

			return UnitTestResult.Pass("Payload sender must match transport sender");
		}

		[UnitTest(name: "Sync barrier tracks pending clients and captured pre-barrier state", category: "Sync")]
		public static UnitTestResult PendingClientsAndCapturedState()
		{
			var barrier = new SyncBarrier();
			barrier.Add(1, false);
			barrier.Add(2, true);
			if (barrier.PendingCount != 2 || barrier.WasPausedBeforeStart)
				return UnitTestResult.Fail("Barrier lost pending clients or original pause state");

			barrier.Complete(1);
			if (!barrier.IsActive || barrier.ShouldUnpauseAfterCompletion)
				return UnitTestResult.Fail("Barrier completed before every client was ready");

			barrier.Complete(2);
			if (barrier.IsActive || !barrier.ShouldUnpauseAfterCompletion)
				return UnitTestResult.Fail("Barrier did not restore an originally running simulation");

			var alreadyPaused = new SyncBarrier();
			alreadyPaused.Add(3, true);
			alreadyPaused.Complete(3);
			if (alreadyPaused.ShouldUnpauseAfterCompletion)
				return UnitTestResult.Fail("Barrier would unpause a simulation that was already paused");

			var reconnectPause = new SyncBarrier();
			reconnectPause.Add(4, true, pauseOwnedBySession: true);
			reconnectPause.Complete(4);
			if (!reconnectPause.ShouldUnpauseAfterCompletion)
				return UnitTestResult.Fail("Barrier retained a pause owned by the multiplayer session");
			return UnitTestResult.Pass("Barrier waits for all clients and retains only pre-barrier state");
		}

		[UnitTest(name: "Already-paused host begins barrier without duplicate pause", category: "Sync")]
		public static UnitTestResult AlreadyPausedHostBeginsBarrierWithoutDuplicatePause()
		{
			ulong originalHostId = MultiplayerSession.HostUserID;
			bool originalIsHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			try
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.ConnectedPlayers.Clear();
				var player = new MultiplayerPlayer(2);
				player.BeginConnection(new object());
				player.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(player.PlayerId, player);
				bool scheduledDuplicatePause = false;

				bool started = ReadyManager.TryBeginSyncBarrier(
					player,
					SpeedChangePacket.SpeedState.Paused,
					_ =>
					{
						scheduledDuplicatePause = true;
						return false;
					});

				return started
				       && !scheduledDuplicatePause
				       && ReadyManager.HasObservedBarrierPause
				       && ReadyManager.CapturedPreBarrierSpeed
				       == SpeedChangePacket.SpeedState.Paused
					? UnitTestResult.Pass(
						"Pre-paused host immediately establishes the barrier without taking pause ownership")
					: UnitTestResult.Fail(
						"Pre-paused host scheduled a duplicate pause or failed to establish the barrier");
			}
			finally
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalIsHost);
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(
			name: "Pre-paused Ready barrier releases every peer without unpausing",
			category: "Sync")]
		public static UnitTestResult PrePausedBarrierReleasesEveryPeerWithoutUnpausing()
		{
			FieldInfo barrierLock = typeof(SpeedChangePacket).GetField(
				"_deterministicBarrierLocked",
				BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo speedState = typeof(DeterministicSimulation).GetField(
				"_speedState",
				BindingFlags.Static | BindingFlags.NonPublic);
			int originalBarrierLock = (int)barrierLock.GetValue(null);
			var originalSpeed =
				(SpeedChangePacket.SpeedState)speedState.GetValue(null);
			var release = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Paused,
				SpeedChangePacket.BarrierTransition.Restore);
			try
			{
				DeterministicSimulation.RestoreHostControlState(
					SpeedChangePacket.SpeedState.Paused,
					System.Array.Empty<DeterministicCommand>());
				if (!ReadyManager.ShouldScheduleBarrierRestore(
					    ownsAutomaticPause: false,
					    barrierPauseApplied: true)
				    || ReadyManager.ShouldScheduleBarrierRestore(false, false)
				    || !DeterministicSimulation.IsPausedResumeControl(release)
				    || DeterministicSimulation.SchedulesPause(release)
				    || !release.IsValidDeterministicAdmission(
					    controlOnly: true,
					    frozen: true,
					    barrierPaused: false)
				    || !release.IsValidDeterministicAdmission(
					    controlOnly: true,
					    frozen: true,
					    barrierPaused: true))
				{
					return UnitTestResult.Fail(
						"Pre-paused barrier release was not classified as a frozen control command");
				}

				barrierLock.SetValue(null, 0);
				bool hostApplied = release.TryExecuteDeterministicTransition(
					isDeterministicCommand: true,
					() => true);
				bool hostStayedUnlocked = !SpeedChangePacket.IsBarrierPauseLocked;
				barrierLock.SetValue(null, 1);
				bool clientApplied = release.TryExecuteDeterministicTransition(
					isDeterministicCommand: true,
					() => true);
				bool clientUnlocked = !SpeedChangePacket.IsBarrierPauseLocked;

				using var stream = new MemoryStream();
				using (var writer = new BinaryWriter(
					       stream, System.Text.Encoding.UTF8, leaveOpen: true))
					release.Serialize(writer);
				stream.Position = 0;
				var copy = new SpeedChangePacket();
				using (var reader = new BinaryReader(
					       stream, System.Text.Encoding.UTF8, leaveOpen: true))
					copy.Deserialize(reader);

				return hostApplied
				       && hostStayedUnlocked
				       && clientApplied
				       && clientUnlocked
				       && copy.Speed == SpeedChangePacket.SpeedState.Paused
				       && copy.Transition == SpeedChangePacket.BarrierTransition.Restore
					? UnitTestResult.Pass(
						"Paused Restore preserves the host pause and deterministically releases the client barrier lock")
					: UnitTestResult.Fail(
						"Paused Restore changed the saved pause state or left a peer barrier-locked");
			}
			finally
			{
				barrierLock.SetValue(null, originalBarrierLock);
				speedState.SetValue(null, originalSpeed);
			}
		}

		[UnitTest(name: "Pending barrier restore is inherited by the next loading barrier", category: "Sync")]
		public static UnitTestResult PendingBarrierRestoreIsInheritedByNextBarrier()
		{
			ulong originalHostId = MultiplayerSession.HostUserID;
			bool originalIsHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			FieldInfo pendingRestore = typeof(ReadyManager).GetField(
				"_automaticRestorePending",
				BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo preBarrierSpeed = typeof(ReadyManager).GetField(
				"_preBarrierSpeed",
				BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo ownsPause = typeof(ReadyManager).GetField(
				"_ownsAutomaticPause",
				BindingFlags.Static | BindingFlags.NonPublic);
			try
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.ConnectedPlayers.Clear();
				var player = new MultiplayerPlayer(2);
				player.BeginConnection(new object());
				player.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(player.PlayerId, player);
				preBarrierSpeed.SetValue(
					null, SpeedChangePacket.SpeedState.Double);
				pendingRestore.SetValue(null, true);
				SpeedChangePacket scheduled = null;

				bool started = ReadyManager.TryBeginSyncBarrier(
					player,
					SpeedChangePacket.SpeedState.Paused,
					packet =>
					{
						scheduled = packet;
						return true;
					});

				return started
				       && scheduled?.Speed == SpeedChangePacket.SpeedState.Paused
				       && scheduled.Transition
				       == SpeedChangePacket.BarrierTransition.Pause
				       && ReadyManager.CapturedPreBarrierSpeed
				       == SpeedChangePacket.SpeedState.Double
				       && !ReadyManager.HasObservedBarrierPause
					? UnitTestResult.Pass(
						"A new loading barrier inherits the pending restore target and schedules its own deterministic pause")
					: UnitTestResult.Fail(
						"A pending restore was mistaken for a user pause or reused without a fresh barrier pause");
			}
			finally
			{
				pendingRestore?.SetValue(null, false);
				ownsPause?.SetValue(null, false);
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalIsHost);
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(
			name: "Loading identity replacement gate is pre-baseline only",
			category: "Sync")]
		public static UnitTestResult
			LoadingIdentityReplacementGateIsPreBaselineOnly()
		{
			bool exactPreBaseline =
				ReadyManager.CanTransferPreBaselineIdentity(
					baselineStarted: false,
					sourceHasBacklog: false,
					targetHasBacklog: false,
					sourceHasPendingReady: false,
					targetHasPendingReady: false);
			bool everyOwnedStateRejected =
				!ReadyManager.CanTransferPreBaselineIdentity(
					true, false, false, false, false)
				&& !ReadyManager.CanTransferPreBaselineIdentity(
					false, true, false, false, false)
				&& !ReadyManager.CanTransferPreBaselineIdentity(
					false, false, true, false, false)
				&& !ReadyManager.CanTransferPreBaselineIdentity(
					false, false, false, true, false)
				&& !ReadyManager.CanTransferPreBaselineIdentity(
					false, false, false, false, true);
			return exactPreBaseline && everyOwnedStateRejected
				? UnitTestResult.Pass(
					"Only an identity-only loading proof can move; baseline, backlog, and pending Ready ownership are non-transferable")
				: UnitTestResult.Fail(
					"Loading identity replacement admitted owned baseline or Ready state");
		}

		[UnitTest(name: "LAN loading reconnect transfers proof before world baseline", category: "Sync")]
		public static UnitTestResult LoadingReconnectTransfersProofBeforeWorldBaseline()
		{
			ulong originalHostId = MultiplayerSession.HostUserID;
			bool originalIsHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			try
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.ConnectedPlayers.Clear();
				var previous = new MultiplayerPlayer(2);
				previous.BeginConnection(new object());
				previous.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(previous.PlayerId, previous);
				if (!ReadyManager.TryBeginSyncBarrier(
					    previous,
					    SpeedChangePacket.SpeedState.Paused,
					    _ => false)
				    || !ReadyManager.BeginSnapshotEpoch(
					    previous.PlayerId, out long generation)
				    || !ReadyManager.SetPlayerReadyState(
					    previous,
					    ClientReadyState.Loading,
					    reconnectToken: 99,
					    snapshotGeneration: generation))
				{
					return UnitTestResult.Fail(
						"Could not arrange a pre-baseline loading proof");
				}

				MultiplayerSession.ConnectedPlayers.Remove(previous.PlayerId);
				var reconnected = new MultiplayerPlayer(3);
				reconnected.BeginConnection(new object());
				reconnected.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					reconnected.PlayerId, reconnected);
				bool transferred = ReadyManager.TransferSyncBarrierClient(
					previous.PlayerId,
					reconnected.PlayerId,
					reconnectToken: 99);
				bool restartedOnNewConnection =
					transferred
					&& ReadyManager.TryBeginWorldBaseline(
						reconnected.PlayerId, generation)
					&& !ReliableSyncBacklog.HasClient(
						previous.PlayerId)
					&& ReliableSyncBacklog.HasClient(
						reconnected.PlayerId)
					&& ReadyManager.GetReconnectProofStatus(
						reconnected.PlayerId,
						reconnectToken: 99,
						requireSameCompletedClient: false)
					== ReconnectProofStatus.Active;
				reconnected.BeginConnection(new object());
				bool laterConnectionCannotReuseBaseline =
					ReadyManager.GetReconnectProofStatus(
						reconnected.PlayerId,
						reconnectToken: 99,
						requireSameCompletedClient: false)
					== ReconnectProofStatus.Missing;

				return transferred
				       && !ReadyManager.IsClientInSyncBarrier(previous.PlayerId)
				       && ReadyManager.IsClientInSyncBarrier(reconnected.PlayerId)
				       && restartedOnNewConnection
				       && laterConnectionCannotReuseBaseline
					? UnitTestResult.Pass(
						"Pre-baseline identity transfers once, then baseline binds to the replacement connection generation")
					: UnitTestResult.Fail(
						"Pre-baseline reconnect moved baseline state or failed to bind the replacement generation");
			}
			finally
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalIsHost);
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
			}
		}

		[UnitTest(
			name: "Started baseline replacement restarts fresh without state transfer",
			category: "Sync")]
		public static UnitTestResult
			StartedBaselineReplacementRestartsFreshWithoutStateTransfer()
		{
			ulong originalHostId = MultiplayerSession.HostUserID;
			bool originalIsHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			try
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.ConnectedPlayers.Clear();
				var previous = new MultiplayerPlayer(2);
				previous.BeginConnection(new object());
				previous.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					previous.PlayerId, previous);
				long oldGeneration = 0;
				bool arranged =
					ReadyManager.TryBeginSyncBarrier(
						previous,
						SpeedChangePacket.SpeedState.Paused,
						_ => false)
					&& ReadyManager.BeginSnapshotEpoch(
						previous.PlayerId, out oldGeneration)
					&& ReadyManager.SetPlayerReadyState(
						previous,
						ClientReadyState.Loading,
						reconnectToken: 99,
						snapshotGeneration: oldGeneration)
					&& ReadyManager.TryBeginWorldBaseline(
						previous.PlayerId, oldGeneration);
				MultiplayerSession.ConnectedPlayers.Remove(
					previous.PlayerId);
				var reconnected = new MultiplayerPlayer(3);
				reconnected.BeginConnection(new object());
				reconnected.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					reconnected.PlayerId, reconnected);

				bool rejectedWithoutMutation =
					arranged
					&& !ReadyManager.TransferSyncBarrierClient(
						previous.PlayerId,
						reconnected.PlayerId,
						reconnectToken: 99)
					&& ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId)
					&& !ReadyManager.IsClientInSyncBarrier(
						reconnected.PlayerId)
					&& ReliableSyncBacklog.HasClient(
						previous.PlayerId)
					&& !ReliableSyncBacklog.HasClient(
						reconnected.PlayerId);
				bool rotated =
					rejectedWithoutMutation
					&& ReadyManager
						.TryPrepareFreshSnapshotAfterDeniedTransfer(
							previous.PlayerId,
							reconnected.PlayerId,
							reconnectToken: 99)
					&& !ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId)
					&& !ReliableSyncBacklog.HasClient(
						previous.PlayerId);
				long newGeneration = 0;
				bool freshRestart =
					rotated
					&& ReadyManager.TryBeginSyncBarrier(
						reconnected,
						SpeedChangePacket.SpeedState.Paused,
						_ => false)
					&& ReadyManager.BeginSnapshotEpoch(
						reconnected.PlayerId, out newGeneration)
					&& newGeneration > oldGeneration
					&& ReadyManager.SetPlayerReadyState(
						reconnected,
						ClientReadyState.Loading,
						reconnectToken: 99,
						snapshotGeneration: newGeneration)
					&& !ReliableSyncBacklog.HasClient(
						reconnected.PlayerId);

				return rejectedWithoutMutation && rotated && freshRestart
					? UnitTestResult.Pass(
						"Started baseline stays on the old identity until exact cleanup, then the same token begins a new isolated snapshot")
					: UnitTestResult.Fail(
						$"Started baseline replacement drifted: rejected="
						+ $"{rejectedWithoutMutation},rotated={rotated},"
						+ $"fresh={freshRestart}");
			}
			finally
			{
				ReadyManager.ResetSessionState();
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalIsHost);
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
			}
		}

		[UnitTest(name: "Sync barrier rejects every non-paused speed", category: "Sync")]
		public static UnitTestResult BarrierRejectsEveryNonPausedSpeed()
		{
			foreach (SpeedChangePacket.SpeedState speed in new[]
			         {
				         SpeedChangePacket.SpeedState.Paused,
				         SpeedChangePacket.SpeedState.Normal,
				         SpeedChangePacket.SpeedState.Double,
				         SpeedChangePacket.SpeedState.Triple
			         })
			{
				bool expected = speed == SpeedChangePacket.SpeedState.Paused;
				if (SpeedChangePacket.CanApplyDuringSyncBarrier(true, speed) != expected
				    || !SpeedChangePacket.CanApplyDuringSyncBarrier(false, speed))
					return UnitTestResult.Fail($"Barrier speed gate accepted {speed}={expected}");
			}

			return UnitTestResult.Pass("Host-local and relayed commands share the paused-only barrier gate");
		}

		[UnitTest(name: "Sync barrier never treats a queued normal speed as paused", category: "Sync")]
		public static UnitTestResult BarrierKeepsPreBarrierSpeedDistinctFromPauseIntent()
		{
			return SpeedChangePacket.CanApplyDuringSyncBarrier(
					   barrierActive: false, SpeedChangePacket.SpeedState.Triple)
			       && !SpeedChangePacket.CanApplyDuringSyncBarrier(
					   barrierActive: true, SpeedChangePacket.SpeedState.Triple)
				? UnitTestResult.Pass("A queued pre-barrier speed remains distinct from the barrier pause intent")
				: UnitTestResult.Fail("Barrier state conflated pre-barrier speed with the required paused intent");
		}

		[UnitTest(name: "Sync barrier completion does not change captured pre-barrier state", category: "Sync")]
		public static UnitTestResult BarrierCompletionPreservesCapturedState()
		{
			var barrier = new SyncBarrier();
			barrier.Add(8, isPaused: false);
			bool initiallyRunning = !barrier.WasPausedBeforeStart;
			barrier.Complete(8);
			return initiallyRunning && barrier.ShouldUnpauseAfterCompletion
				? UnitTestResult.Pass("Completion retains the captured pre-barrier running state for deterministic restoration")
				: UnitTestResult.Fail("Completion lost the captured pre-barrier state");
		}

		[UnitTest(name: "Sync barrier blocks every local unpause path", category: "Sync")]
		public static UnitTestResult BarrierBlocksEveryLocalUnpausePath()
		{
			if (!SpeedChangePacket.ShouldBlockLocalSpeedControl(true, false, true)
			    || SpeedChangePacket.ShouldBlockLocalSpeedControl(false, false, true)
			    || SpeedChangePacket.ShouldBlockLocalSpeedControl(true, true, true)
			    || SpeedChangePacket.ShouldBlockLocalSpeedControl(true, false, false))
				return UnitTestResult.Fail("A direct speed, toggle, or Unpause call can bypass the barrier lock");

			return UnitTestResult.Pass("SetSpeed, TogglePause, and Unpause share one barrier lock");
		}

		[UnitTest(name: "Sync barrier rejects client normal speed before deterministic scheduling", category: "Sync")]
		public static UnitTestResult BarrierRejectsClientNormalSpeedBeforeScheduling()
		{
			return !SpeedChangePacket.CanApplyDuringSyncBarrier(
					   barrierActive: true, SpeedChangePacket.SpeedState.Normal)
			       && SpeedChangePacket.CanApplyDuringSyncBarrier(
					   barrierActive: true, SpeedChangePacket.SpeedState.Paused)
				? UnitTestResult.Pass("A client normal-speed request is rejected while the host barrier is active")
				: UnitTestResult.Fail("A client normal-speed request can enter an active host barrier");
		}

		[UnitTest(name: "Sync barrier locks every peer across queued speed and restore transitions", category: "Sync")]
		public static UnitTestResult BarrierTransitionsBlockQueuedSpeedOnEveryPeer()
		{
			FieldInfo gameClientState = typeof(GameClient).GetField(
				"_state", BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo barrierLock = typeof(SpeedChangePacket).GetField(
				"_deterministicBarrierLocked", BindingFlags.Static | BindingFlags.NonPublic);
			ClientState originalClientState = (ClientState)gameClientState.GetValue(null);
			int originalBarrierLock = (int)barrierLock.GetValue(null);
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				gameClientState.SetValue(null, ClientState.InGame);
				MultiplayerSession.InSession = true;
				bool clientSequence = BarrierTransitionSequenceHoldsForPeer(false);
				bool hostSequence = BarrierTransitionSequenceHoldsForPeer(true);
				return clientSequence && hostSequence
					? UnitTestResult.Pass("Queued normal speed is blocked after Pause and Restore applies captured speed while unlocking every peer")
					: UnitTestResult.Fail("Barrier speed transition ordering or per-peer lock release drifted");
			}
			finally
			{
				gameClientState.SetValue(null, originalClientState);
				barrierLock.SetValue(null, originalBarrierLock);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.SetTransportHost(originalHost);
			}
		}

		private static bool BarrierTransitionSequenceHoldsForPeer(bool isTransportHost)
		{
			MultiplayerSession.SetTransportHost(isTransportHost);
			SpeedChangePacket.ResetSessionState();
			AppliedTransitionSpeeds.Clear();
			var oldNormal = new SpeedChangePacket(SpeedChangePacket.SpeedState.Normal);
			var pause = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Paused,
				SpeedChangePacket.BarrierTransition.Pause);
			var restore = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Double,
				SpeedChangePacket.BarrierTransition.Restore);

			bool initialApplied = oldNormal.TryExecuteDeterministicTransition(
				isDeterministicCommand: true, () => RecordAppliedSpeed(oldNormal));
			bool pauseApplied = pause.TryExecuteDeterministicTransition(
				isDeterministicCommand: true, () => RecordAppliedSpeed(pause));
			bool lockedAfterPause = SpeedChangePacket.IsBarrierPauseLocked;
			bool oldNormalDispatched = oldNormal.TryExecuteDeterministicTransition(
				isDeterministicCommand: true, () => RecordAppliedSpeed(oldNormal));
			bool stillLocked = SpeedChangePacket.IsBarrierPauseLocked;
			bool restoreApplied = restore.TryExecuteDeterministicTransition(
				isDeterministicCommand: true, () => RecordAppliedSpeed(restore));
			bool unlockedAfterRestore = !SpeedChangePacket.IsBarrierPauseLocked;

			return initialApplied && pauseApplied && lockedAfterPause && !oldNormalDispatched
				&& stillLocked && restoreApplied && unlockedAfterRestore
				&& AppliedTransitionSpeeds.Count == 3
				&& AppliedTransitionSpeeds[0] == SpeedChangePacket.SpeedState.Normal
				&& AppliedTransitionSpeeds[1] == SpeedChangePacket.SpeedState.Paused
				&& AppliedTransitionSpeeds[2] == SpeedChangePacket.SpeedState.Double;
		}

		private static bool RecordAppliedSpeed(SpeedChangePacket packet)
		{
			AppliedTransitionSpeeds.Add(packet.Speed);
			return true;
		}

		[UnitTest(name: "Speed command wire carries deterministic intent without authority revision", category: "Sync")]
		public static UnitTestResult SpeedCommandWireCarriesOnlyIntent()
		{
			var source = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Double,
				SpeedChangePacket.BarrierTransition.Restore);
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			if (stream.Length != sizeof(int) + sizeof(byte))
				return UnitTestResult.Fail("Speed command wire omitted the deterministic barrier transition or retained authority metadata");
			stream.Position = 0;
			var packet = new SpeedChangePacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				packet.Deserialize(reader);

			return packet.Speed == source.Speed && packet.Transition == source.Transition && RejectsInvalidSpeed()
				? UnitTestResult.Pass("Speed wire carries bounded deterministic intent and its barrier transition")
				: UnitTestResult.Fail("Speed command wire did not preserve bounded deterministic intent");
		}

		private static bool RejectsInvalidSpeed()
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
			{
				writer.Write(99);
				writer.Write((byte)SpeedChangePacket.BarrierTransition.None);
			}
			stream.Position = 0;
			try
			{
				using var reader = new BinaryReader(stream);
				new SpeedChangePacket().Deserialize(reader);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

	}
}
