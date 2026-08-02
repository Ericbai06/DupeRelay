#if DEBUG
using System.Collections.Generic;
using ONI_Together.Networking;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class BroadcastSyncBarrierTests
	{
		private sealed class RecordingSender : TransportPacketSender
		{
			internal readonly List<IPacket> Packets = new();

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode = PacketSendMode.ReliableImmediate)
			{
				Packets.Add(packet.Packet);
				return true;
			}
		}

		[UnitTest(
			name: "Ready handoff control bypasses an active sync barrier",
			category: "Networking")]
		public static UnitTestResult BroadcastsReadyHandoffControlAcrossActiveBarrier()
		{
			TransportPacketSender originalSender = NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				Arrange(sender, out MultiplayerPlayer barrierClient);
				PacketSender.SendToAllClients(
					new ReliableReadyReplayTests.ReplayProbePacket { Value = 1 },
					PacketSendMode.Reliable);
				if (ReliableSyncBacklog.CountForTests(2) != 1 || sender.Packets.Count != 1)
					return UnitTestResult.Fail("Stale Ready bypassed the active barrier or Ready client was not sent");

				barrierClient.readyState = ClientReadyState.Unready;
				PacketSender.SendToAllClients(new ReadyAcceptedPacket
				{
					ReconnectToken = 7,
					SnapshotGeneration = 3,
					Phase = ReadyAcceptancePhase.Prepared,
					Revision = 1,
					HandoffProof = CreateReadyReplayHandoffProof(
						reconnectToken: 7,
						snapshotGeneration: 3),
				}, PacketSendMode.ReliableImmediate);
				return ReliableSyncBacklog.CountForTests(2) == 1 && sender.Packets.Count == 3
					? UnitTestResult.Pass(
						"Barrier gameplay stayed buffered while the full Ready handoff control envelope bypassed it")
					: UnitTestResult.Fail(
						"Ready handoff control did not bypass the active barrier backlog");
			}
			finally
			{
				ReadyManager.ResetSessionState();
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static void Arrange(
			TransportPacketSender sender,
			out MultiplayerPlayer barrierClient)
		{
			PacketRegistry.TryRegister(typeof(ReliableReadyReplayTests.ReplayProbePacket));
			PacketRegistry.TryRegister(typeof(ReadyAcceptedPacket));
			NetworkConfig.TransportPacketSender = sender;
			ReadyManager.ResetSessionState();
			PacketSender.ResetSessionState();
			MultiplayerSession.ConnectedPlayers.Clear();
			MultiplayerSession.SetTransportHost(true);
			MultiplayerSession.HostUserID = 1;

			barrierClient = AddReadyClient(2);
			AddReadyClient(3);
			ReadyManager.TryBeginSyncBarrier(
				barrierClient,
				SpeedChangePacket.SpeedState.Normal,
				packet => packet.TryExecuteDeterministicTransition(true, () => true));
			ReliableSyncBacklog.Begin(2);
			barrierClient.readyState = ClientReadyState.Ready;
		}

		private static MultiplayerPlayer AddReadyClient(ulong clientId)
		{
			var client = new MultiplayerPlayer(clientId);
			client.BeginConnection(new object());
			client.ProtocolVerified = true;
			client.readyState = ClientReadyState.Ready;
			MultiplayerSession.ConnectedPlayers.Add(clientId, client);
			return client;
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
	}
}
#endif
