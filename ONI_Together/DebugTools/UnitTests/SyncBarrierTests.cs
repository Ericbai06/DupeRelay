using ONI_Together.Networking;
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

		[UnitTest(name: "Ready acknowledgement is bound to exact proof", category: "Sync")]
		public static UnitTestResult ReadyAcknowledgementRequiresExactProof()
		{
			const ulong token = 1234;
			const long generation = 77;
			if (!ReadyManager.IsExactReadyAcceptance(token, generation, token, generation)
			    || ReadyManager.IsExactReadyAcceptance(token, generation, 9999, generation)
			    || ReadyManager.IsExactReadyAcceptance(token, generation, token, generation - 1)
			    || ReadyManager.IsExactReadyAcceptance(0, generation, token, generation)
			    || ReadyManager.IsExactReadyAcceptance(token, 0, token, generation)
			    || ReadyManager.IsExactReadyAcceptance(0, 0, token, generation))
				return UnitTestResult.Fail("Ready acknowledgement accepted stale, mismatched, or duplicate proof");

			return UnitTestResult.Pass("Only the current token and snapshot generation are accepted");
		}

		[UnitTest(name: "Ready acknowledgement packet validates proof", category: "Sync")]
		public static UnitTestResult ReadyAcknowledgementPacketValidatesProof()
		{
			var source = new ReadyAcceptedPacket
			{
				ReconnectToken = 4321,
				SnapshotGeneration = 88
			};
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new ReadyAcceptedPacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				copy.Deserialize(reader);
			if (copy.ReconnectToken != source.ReconnectToken
			    || copy.SnapshotGeneration != source.SnapshotGeneration)
				return UnitTestResult.Fail("Ready acknowledgement proof changed during serialization");

			try
			{
				new ReadyAcceptedPacket { ReconnectToken = 0, SnapshotGeneration = 1 }
					.Serialize(new BinaryWriter(new MemoryStream()));
				return UnitTestResult.Fail("Empty Ready acknowledgement proof was serialized");
			}
			catch (InvalidDataException)
			{
				return UnitTestResult.Pass("Ready acknowledgement round-trips and rejects empty proof");
			}
		}

		[UnitTest(name: "Ready completion acknowledgement validates proof", category: "Sync")]
		public static UnitTestResult ReadyCompletionAcknowledgementValidatesProof()
		{
			var source = new ReadyAcceptedAckPacket
			{
				ReconnectToken = 8765,
				SnapshotGeneration = 91
			};
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new ReadyAcceptedAckPacket();
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				copy.Deserialize(reader);
			if (copy.ReconnectToken != source.ReconnectToken
			    || copy.SnapshotGeneration != source.SnapshotGeneration)
				return UnitTestResult.Fail("Ready completion proof changed during serialization");

			try
			{
				new ReadyAcceptedAckPacket { ReconnectToken = 0, SnapshotGeneration = 1 }
					.Serialize(new BinaryWriter(new MemoryStream()));
				return UnitTestResult.Fail("Empty Ready completion proof was serialized");
			}
			catch (InvalidDataException)
			{
				return UnitTestResult.Pass("Ready completion acknowledgement is exact and bounded");
			}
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
