#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReliableReadyReplayTests
	{
		private enum ReplayScenario
		{
			Success,
			MissingBatch,
			StaleGeneration,
			StaleReplay,
			ApplyFailure,
			AckSendFailure,
		}

		public sealed class ReplayProbePacket : IPacket, IHostOnlyPacket
		{
			internal static int Applied;
			internal int Value;
			internal byte[] Padding = Array.Empty<byte>();

			public void Serialize(BinaryWriter writer)
			{
				writer.Write(Value);
				writer.Write(Padding.Length);
				writer.Write(Padding);
			}

			public void Deserialize(BinaryReader reader)
			{
				Value = reader.ReadInt32();
				int length = reader.ReadInt32();
				if (length < 0 || length > 60 * 1024)
					throw new InvalidDataException("Invalid replay probe padding");
				Padding = reader.ReadBytes(length);
				if (Padding.Length != length)
					throw new EndOfStreamException();
			}

			public void OnDispatched()
			{
				Applied++;
				if (Value == 2)
					throw new InvalidDataException("Synthetic replay failure");
			}
		}

		private sealed class RecordingSender : TransportPacketSender
		{
			internal readonly List<IPacket> Packets = new();
			internal bool FailNextReadyReplayApplied;

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode = PacketSendMode.ReliableImmediate)
			{
				if (FailNextReadyReplayApplied
				    && packet.Packet is ReadyReplayAppliedPacket)
				{
					FailNextReadyReplayApplied = false;
					return false;
				}
				Packets.Add(packet.Packet);
				return true;
			}
		}

		[UnitTest(name: "Ready replay sends every batch before one application proof",
			category: "Networking")]
		public static UnitTestResult ReadyReplayUsesOneFinalApplicationProof()
			=> Run(ReplayScenario.Success);

		[UnitTest(name: "Ready replay id is unsigned 64-bit on the wire", category: "Networking")]
		public static UnitTestResult ReadyReplayIdUsesUnsignedWire()
		{
			const ulong expected = ulong.MaxValue;
			ReadyReplayProof proof = ReadyReplayProof.Create(
				reconnectToken: 1,
				snapshotGeneration: 2,
				replayId: expected,
				batchCount: 1,
				canonicalGenesisReceipt: default,
				canonicalStartReceipt: default,
				canonicalResultReceipt: default,
				orderedFramesCommitment:
				ReadyReplayProof.ComputeOrderedFramesCommitment(
					Array.Empty<byte[]>()));
			byte[] bytes = PacketSender.SerializePacketForSending(
				ReadyReplayCommitPacket.Create(proof));
			var decoded = new ReadyReplayCommitPacket();
			using var stream = new MemoryStream(bytes, writable: false);
			using var reader = new BinaryReader(stream);
			reader.ReadInt32();
			decoded.Deserialize(reader);
			bool zeroRejected = false;
			try
			{
				ReadyReplayProof.Create(
					reconnectToken: 1,
					snapshotGeneration: 2,
					replayId: 0,
					batchCount: 1,
					canonicalGenesisReceipt: default,
					canonicalStartReceipt: default,
					canonicalResultReceipt: default,
					orderedFramesCommitment:
					ReadyReplayProof.ComputeOrderedFramesCommitment(
						Array.Empty<byte[]>()));
			}
			catch (InvalidDataException)
			{
				zeroRejected = true;
			}
			return decoded.Proof.ReplayId == expected
			       && stream.Position == stream.Length
			       && bytes.Length
			       == sizeof(int)
			          + sizeof(ulong)
			          + sizeof(long)
			          + sizeof(ulong)
			          + sizeof(int)
			          + sizeof(bool)
			          + sizeof(int)
			          + CanonicalTailReceipt.CommitmentLength
			       && zeroRejected
				? UnitTestResult.Pass("UInt64 max round-tripped and zero was rejected")
				: UnitTestResult.Fail("Ready replay id is not a strict UInt64 wire value");
		}

		[UnitTest(name: "Ready replay batch id is unsigned 64-bit on the wire", category: "Networking")]
		public static UnitTestResult ReadyReplayBatchIdUsesUnsignedWire()
		{
			var header = new ReadyReplayBatchHeader
			{
				SnapshotGeneration = 2,
				ReplayId = ulong.MaxValue,
				BatchIndex = 0,
				BatchCount = 1,
			};
			byte[] frame = PacketSender.SerializePacketForSending(Probe(1, 0));
			byte[] bytes = PacketSender.SerializePacketForSending(
				DeferredReliableBatchPacket.Create(header, new[] { frame }));
			var decoded = new DeferredReliableBatchPacket();
			using var stream = new MemoryStream(bytes, writable: false);
			using var reader = new BinaryReader(stream);
			reader.ReadInt32();
			decoded.Deserialize(reader);
			bool zeroRejected = false;
			try
			{
				header.ReplayId = 0;
				DeferredReliableBatchPacket.Create(header, new[] { frame });
			}
			catch (InvalidDataException)
			{
				zeroRejected = true;
			}
			return decoded.Header.ReplayId == ulong.MaxValue && stream.Position == stream.Length
			       && zeroRejected
				? UnitTestResult.Pass("Batch UInt64 max round-tripped and zero was rejected")
				: UnitTestResult.Fail("Ready replay batch id is not a strict UInt64 wire value");
		}

		[UnitTest(name: "Ready replay holds an early commit until its missing batch arrives",
			category: "Networking")]
		public static UnitTestResult ReadyReplayCompletesAfterMissingBatchArrives()
			=> Run(ReplayScenario.MissingBatch);

		[UnitTest(name: "Ready replay rejects stale batches",
			category: "Networking")]
		public static UnitTestResult ReadyReplayRejectsStaleBatches()
		{
			UnitTestResult staleGeneration = Run(ReplayScenario.StaleGeneration);
			if (staleGeneration.State != TestState.Passed)
				return staleGeneration;
			return Run(ReplayScenario.StaleReplay);
		}

		[UnitTest(name: "Ready replay application exception withholds final proof",
			category: "Networking")]
		public static UnitTestResult ReadyReplayRejectsApplicationFailure()
			=> Run(ReplayScenario.ApplyFailure);

		[UnitTest(
			name: "Ready replay retries a lost apply proof without reapplying frames",
			category: "Networking")]
		public static UnitTestResult ReadyReplayRetriesLostApplicationProof()
			=> Run(ReplayScenario.AckSendFailure);

		[UnitTest(name: "Targeted reliable gameplay joins the active Ready replay backlog", category: "Networking")]
		public static UnitTestResult TargetedReliableGameplayUsesReadyBacklog()
		{
			TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				PacketRegistry.TryRegister(typeof(ReplayProbePacket));
				NetworkConfig.TransportPacketSender = sender;
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(true);
				var client = new MultiplayerPlayer(2);
				client.BeginConnection(new object());
				client.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(2, client);
				ReliableSyncBacklog.Begin(2);
				bool gameplayAccepted = PacketSender.SendToPlayer(
					2, Probe(1, 0), PacketSendMode.Reliable);
				bool controlAccepted = PacketSender.SendToPlayer(
					2, new LoadingAcceptedPacket
					{
						ReconnectToken = 7,
						SnapshotGeneration = 3
					}, PacketSendMode.ReliableImmediate);
				return gameplayAccepted && controlAccepted
				       && ReliableSyncBacklog.CountForTests(2) == 1
				       && sender.Packets.Count == 1
					? UnitTestResult.Pass("Gameplay was journalled while baseline control bypassed it")
					: UnitTestResult.Fail("Targeted gameplay bypassed the Ready replay fence");
			}
			finally
			{
				ReliableSyncBacklog.ClearAll();
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static UnitTestResult Run(ReplayScenario scenario)
		{
			TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			TransportServer originalServer = NetworkConfig.TransportServer;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				// This fixture exercises the transport-neutral Ready state machine.
				// A real RiptideServer adds a separate LAN loading-proof gate.
				NetworkConfig.TransportServer = null;
				if (!ArrangeHost(
					    sender, scenario, out MultiplayerPlayer client,
					    out long generation, out string arrangeFailure))
					return UnitTestResult.Fail(arrangeFailure);
				var host = new MultiplayerPlayer(1);
				host.BeginConnection(new object());
				MultiplayerSession.ConnectedPlayers.Add(1, host);
				MultiplayerSession.SetTransportHost(false);
				ReadyManager.TryBeginClientSnapshot(generation);
				GameClient.BeginReadyAcceptanceWaitForTests(
					99, generation, now: 0f, timeoutSeconds: 30);
				ReplayProbePacket.Applied = 0;
				PacketHandler.BypassReadyGateForTests = true;
				PacketHandler.BypassTrackingForTests = true;
				var context = new DispatchContext(1, true, host.ConnectionGeneration);
				sender.FailNextReadyReplayApplied =
					scenario == ReplayScenario.AckSendFailure;
				if (!Receive(sender.Packets[0], context))
					return UnitTestResult.Fail("First deferred batch was rejected");
				if (scenario is ReplayScenario.StaleGeneration or ReplayScenario.StaleReplay)
				{
					ReadyReplayBatchHeader current =
						((DeferredReliableBatchPacket)sender.Packets[1]).Header;
					var stale = DeferredReliableBatchPacket.Create(
						new ReadyReplayBatchHeader
						{
							SnapshotGeneration = scenario == ReplayScenario.StaleGeneration
								? generation + 1 : generation,
							ReplayId = scenario == ReplayScenario.StaleReplay
								? current.ReplayId + 1 : current.ReplayId,
							BatchIndex = 1,
							BatchCount = 2,
						}, new[] { PacketSender.SerializePacketForSending(Probe(3, 0)) });
					return ExpectRejected(Receive(stale, context), sender, client);
				}
				if (scenario != ReplayScenario.MissingBatch && !Receive(sender.Packets[1], context))
					return UnitTestResult.Fail("Second deferred batch was rejected");
				if (sender.Packets.Count != 3)
					return UnitTestResult.Fail("A per-batch ACK escaped before the header-only commit");
				bool committed = Receive(sender.Packets[2], context);
				if (scenario == ReplayScenario.AckSendFailure)
				{
					if (committed || sender.Packets.Count != 3
					    || ReplayProbePacket.Applied != 2)
					{
						return UnitTestResult.Fail(
							"Failed Ready replay proof did not retain one applied frame cut");
					}
					committed = Receive(sender.Packets[2], context);
					if (!committed || ReplayProbePacket.Applied != 2)
					{
						return UnitTestResult.Fail(
							"Exact Ready replay commit retry reapplied gameplay frames");
					}
				}
				if (scenario == ReplayScenario.MissingBatch)
				{
					if (!committed || sender.Packets.Count != 3
					    || ReplayProbePacket.Applied != 0
					    || client.readyState != ClientReadyState.Loading
					    || !ReadyManager.HasPendingReadyCommitForTests(2))
						return UnitTestResult.Fail("Early commit was not retained pending without proof or Ready");
					if (!Receive(sender.Packets[1], context))
						return UnitTestResult.Fail("Missing deferred batch was rejected after the pending commit");
				}
				else if (scenario is not (
					         ReplayScenario.Success
					         or ReplayScenario.AckSendFailure))
					return ExpectRejected(committed, sender, client);
				if (!committed || sender.Packets.Count != 4
				    || sender.Packets[3] is not ReadyReplayAppliedPacket
				    || ReplayProbePacket.Applied != 2)
					return UnitTestResult.Fail("Client did not return exactly one proof after all apply work");
				MultiplayerSession.SetTransportHost(true);
				bool replayApplied = PacketHandler.TryHandleIncoming(
					PacketSender.SerializePacketForSending(sender.Packets[3]),
					new DispatchContext(2, false, client.ConnectionGeneration));
				bool awaitingReadyAcceptedAck =
					replayApplied
					&& sender.Packets.Count == 5
					&& sender.Packets[4] is ReadyAcceptedPacket accepted
					&& accepted.ReconnectToken == 99
					&& accepted.SnapshotGeneration == generation
					&& client.readyState == ClientReadyState.Loading
					&& ReadyManager.HasActiveSyncBarrier
					&& ReadyManager.HasPendingReadyCommitForTests(2);
				bool staleUnreadyRejected =
					!ReadyManager.SetPlayerReadyState(
						client,
						ClientReadyState.Unready,
						reconnectToken: 99,
						snapshotGeneration: generation)
					&& client.readyState == ClientReadyState.Loading
					&& ReadyManager.HasActiveSyncBarrier
					&& ReadyManager.HasPendingReadyCommitForTests(2);
				bool mismatchedAckRejected =
					!ReadyManager.AcknowledgeReadyAccepted(
						2,
						reconnectToken: 99,
						snapshotGeneration: generation + 1)
					&& client.readyState == ClientReadyState.Loading
					&& ReadyManager.HasActiveSyncBarrier;
				bool exactAck =
					ReadyManager.AcknowledgeReadyAccepted(
						2,
						reconnectToken: 99,
						snapshotGeneration: generation);
				bool finalizedExactlyOnce =
					exactAck
					&& client.readyState == ClientReadyState.Ready
					&& !ReadyManager.HasActiveSyncBarrier
					&& !ReadyManager.HasPendingReadyCommitForTests(2)
					&& ReadyManager.AcknowledgeReadyAccepted(
						2,
						reconnectToken: 99,
						snapshotGeneration: generation)
					&& client.readyState == ClientReadyState.Ready
					&& !ReadyManager.HasActiveSyncBarrier;
				return awaitingReadyAcceptedAck
				       && staleUnreadyRejected
				       && mismatchedAckRejected
				       && finalizedExactlyOnce
					? UnitTestResult.Pass(
						"Replay proof retains Loading against stale Unready; only the exact client ACK promotes Ready and releases the barrier")
					: UnitTestResult.Fail(
						$"Ready commit was not atomic: replay={replayApplied},"
						+ $"awaitingAck={awaitingReadyAcceptedAck},"
						+ $"staleUnready={staleUnreadyRejected},"
						+ $"mismatchRejected={mismatchedAckRejected},"
						+ $"exactAck={exactAck},final={finalizedExactlyOnce},"
						+ $"state={client.readyState},barrier="
						+ $"{ReadyManager.HasActiveSyncBarrier},packets="
						+ $"{sender.Packets.Count}");
			}
			finally
			{
				MonotonicClock.ResetTestOverrides();
				DeterministicSimulation.ForgetClientTick(2);
				ReadyManager.ResetSessionState();
				PacketHandler.BypassReadyGateForTests = false;
				PacketHandler.BypassTrackingForTests = false;
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportServer = originalServer;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static bool ArrangeHost(
			RecordingSender sender,
			ReplayScenario scenario,
			out MultiplayerPlayer client,
			out long generation,
			out string failure)
		{
			PacketRegistry.TryRegister(typeof(ReplayProbePacket));
			NetworkConfig.TransportPacketSender = sender;
			ReadyManager.ResetSessionState();
			PacketSender.ResetSessionState();
			PacketHandler.ResetSessionState();
			MultiplayerSession.ConnectedPlayers.Clear();
			MultiplayerSession.SetTransportHost(true);
			MultiplayerSession.HostUserID = 1;
			client = new MultiplayerPlayer(2);
			client.BeginConnection(new object());
			client.ProtocolVerified = true;
			MultiplayerSession.ConnectedPlayers.Add(2, client);
			generation = 0;
			failure = string.Empty;
			if (!PacketRegistry.HasRegisteredPacket(typeof(ReplayProbePacket)))
			{
				failure = "Ready replay fixture packet was not registered";
				return false;
			}
			if (!ReadyManager.TryBeginSyncBarrier(
				    client, SpeedChangePacket.SpeedState.Paused, _ => false))
			{
				failure = "Could not arrange the pre-paused Ready sync barrier";
				return false;
			}
			if (!ReadyManager.BeginSnapshotEpoch(2, out generation))
			{
				failure = "Could not begin a snapshot epoch after the observed barrier pause";
				return false;
			}
			if (!ReadyManager.SetPlayerReadyState(
				    client, ClientReadyState.Loading, 99, generation))
			{
				failure = "Could not bind the Loading proof to the snapshot epoch";
				return false;
			}
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"synthetic:ready-replay|.|state-machine|Fixture");
			if (!ReadyManager.TryBeginWorldBaseline(2, generation))
			{
				failure = "Could not enter the Ready replay world-baseline phase";
				return false;
			}
			if (!ReadyManager.RecordExpectedRegistrationCommitment(
				    2, generation, commitment))
			{
				failure =
					"Could not bind the expected Ready registration commitment";
				return false;
			}
			if (!ReadyManager.MarkWorldDataComplete(2, generation))
			{
				failure = "Could not complete world data before Ready replay";
				return false;
			}
			if (!ReadyManager.RecordClientReadyCommitProof(
				    2,
				    generation,
				    new ClientReadyCommitProof(
					    generation, commitment)))
			{
				failure = "Could not bind the exact Ready registration proof";
				return false;
			}
			DeterministicSimulation.RegisterClientBaselineTick(
				2, DeterministicSimulation.CurrentTick);
			SyncBacklogResult first = ReliableSyncBacklog.TryBuffer(
				2, Probe(1, 40 * 1024), PacketSendMode.Reliable);
			if (first != SyncBacklogResult.Buffered)
			{
				failure = $"First Ready replay frame was not buffered: {first}";
				return false;
			}
			SyncBacklogResult second = ReliableSyncBacklog.TryBuffer(
				2,
				Probe(scenario == ReplayScenario.ApplyFailure ? 2 : 3, 40 * 1024),
				PacketSendMode.Reliable);
			if (second != SyncBacklogResult.Buffered)
			{
				failure = $"Second Ready replay frame was not buffered: {second}";
				return false;
			}
			if (!ReadyManager.SetPlayerReadyState(
				    client, ClientReadyState.Ready, 99, generation))
			{
				failure = "Exact Ready proof did not start reliable replay";
				return false;
			}
			if (sender.Packets.Count != 3
			    || sender.Packets[0] is not DeferredReliableBatchPacket
			    || sender.Packets[1] is not DeferredReliableBatchPacket
			    || sender.Packets[2] is not ReadyReplayCommitPacket commit)
			{
				failure =
					$"Ready replay emission shape changed: count={sender.Packets.Count}, "
					+ $"types={PacketTypeAt(sender, 0)},{PacketTypeAt(sender, 1)},"
					+ PacketTypeAt(sender, 2);
				return false;
			}
			int commitBytes = PacketSender.SerializePacketForSending(commit).Length;
			if (commitBytes != 32 || client.readyState == ClientReadyState.Ready)
			{
				failure =
					$"Ready replay committed before application proof: "
					+ $"commitBytes={commitBytes}, state={client.readyState}";
				return false;
			}
			return true;
		}

		private static string PacketTypeAt(RecordingSender sender, int index)
			=> index >= 0 && index < sender.Packets.Count
				? sender.Packets[index]?.GetType().Name ?? "null"
				: "missing";

		private static bool Receive(IPacket packet, DispatchContext context)
			=> PacketHandler.TryHandleIncoming(
				PacketSender.SerializePacketForSending(packet), context);

		private static UnitTestResult ExpectRejected(
			bool accepted, RecordingSender sender, MultiplayerPlayer client)
			=> !accepted && sender.Packets.Count == 3
			   && client.readyState == ClientReadyState.Loading
			   && ReadyManager.HasPendingReadyCommitForTests(2)
				? UnitTestResult.Pass("Invalid replay produced no final proof and did not commit Ready")
				: UnitTestResult.Fail("Invalid replay leaked a proof or Ready commit");

		private static ReplayProbePacket Probe(int value, int padding)
			=> new() { Value = value, Padding = new byte[padding] };
	}
}
#endif
