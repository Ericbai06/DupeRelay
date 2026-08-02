#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Transport;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class ReliableReplayTailTests
	{
		private const ulong ClientId = 42;
		private const ulong Token = 7001;
		private const long SnapshotGeneration = 91;

		public sealed class ReplayTailProbePacket : IPacket, IHostOnlyPacket
		{
			public int Value;

			public void Serialize(BinaryWriter writer) => writer.Write(Value);

			public void Deserialize(BinaryReader reader) => Value = reader.ReadInt32();

			public void OnDispatched() { }
		}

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
			name: "Ready replay proof matches only valid exact canonical identity",
			category: "Networking")]
		public static UnitTestResult ProofMatchRequiresValidityAndExactReceipts()
		{
			ReadyReplayProof nonCanonical = Proof(replayId: 19);
			ReadyReplayProof matchingNonCanonical = Proof(replayId: 19);
			ReadyReplayProof invalidDefault = default;
			CanonicalTailReceipt genesis =
				CanonicalTailCommitment.CreateGenesis(
					SnapshotGeneration, 14, 9, 80, 12, 744825, Digest(7));
			CanonicalTailReceipt differentGenesis =
				CanonicalTailCommitment.CreateGenesis(
					SnapshotGeneration, 14, 9, 80, 12, 744825, Digest(8));
			CanonicalTailReceipt advanced =
				CanonicalTailCommitment.Advance(
					genesis, 81, new byte[] { 1, 2, 3, 4 });
			byte[] commitment =
				ReadyReplayProof.ComputeOrderedFramesCommitment(
					Array.Empty<byte[]>());
			ReadyReplayProof exact = ReadyReplayProof.Create(
				Token, SnapshotGeneration, 20, 0,
				genesis, genesis, genesis, commitment);
			ReadyReplayProof genesisMismatch = ReadyReplayProof.Create(
				Token, SnapshotGeneration, 20, 0,
				differentGenesis, genesis, genesis, commitment);
			ReadyReplayProof startMismatch = ReadyReplayProof.Create(
				Token, SnapshotGeneration, 20, 0,
				genesis, advanced, advanced, commitment);
			ReadyReplayProof resultMismatch = ReadyReplayProof.Create(
				Token, SnapshotGeneration, 20, 0,
				genesis, genesis, advanced, commitment);

			return nonCanonical.IsValid()
			       && matchingNonCanonical.IsValid()
			       && nonCanonical.Matches(matchingNonCanonical)
			       && !invalidDefault.IsValid()
			       && !invalidDefault.Matches(invalidDefault)
			       && exact.Matches(exact)
			       && !exact.Matches(genesisMismatch)
			       && !exact.Matches(startMismatch)
			       && !exact.Matches(resultMismatch)
				? UnitTestResult.Pass(
					"Matching valid non-canonical proofs match, invalid defaults do not, and every canonical receipt is exact")
				: UnitTestResult.Fail(
					"Ready replay proof validity or canonical receipt exactness drifted");
		}

		[UnitTest(
			name: "Ready replay drains frames appended during replay in a second round",
			category: "Networking")]
		public static UnitTestResult AppendedTailRequiresSecondAppliedProof()
		{
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				PacketRegistry.TryRegister(typeof(ReplayTailProbePacket));
				NetworkConfig.TransportPacketSender = sender;
				PacketSender.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 1;
				var client = new MultiplayerPlayer(ClientId);
				client.BeginConnection(new object());
				client.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(ClientId, client);

				ReliableSyncBacklog.Begin(ClientId);
				if (ReliableSyncBacklog.TryBuffer(
					    ClientId,
					    new ReplayTailProbePacket { Value = 1 },
					    PacketSendMode.Reliable) != SyncBacklogResult.Buffered)
					return UnitTestResult.Fail("Could not buffer the first replay prefix");

				int completionCount = 0;
				bool completionSucceeded = false;
				if (!ReliableSyncBacklog.Replay(
					    client,
					    Token,
					    SnapshotGeneration,
					    succeeded =>
					    {
						    completionCount++;
						    completionSucceeded = succeeded;
					    })
				    || !TryGetCommit(sender, 0, out ReadyReplayProof first))
					return UnitTestResult.Fail("Could not start the first replay round");

				if (ReliableSyncBacklog.TryBuffer(
					    ClientId,
					    new ReplayTailProbePacket { Value = 2 },
					    PacketSendMode.Reliable) != SyncBacklogResult.Buffered
				    || ReliableSyncBacklog.ActiveCountForTests(ClientId) != 1
				    || ReliableSyncBacklog.TailCountForTests(ClientId) != 1
				    || ReliableSyncBacklog.CountForTests(ClientId) != 2)
					return UnitTestResult.Fail(
						"A frame appended during replay did not enter a distinct bounded tail");

				if (!ReliableSyncBacklog.AcceptApplied(
					    ClientId, client.ConnectionGeneration, first)
				    || completionCount != 0
				    || !TryGetCommit(sender, 1, out ReadyReplayProof second)
				    || second.ReplayId <= first.ReplayId
				    || second.ReconnectToken != first.ReconnectToken
				    || second.SnapshotGeneration != first.SnapshotGeneration
				    || ReliableSyncBacklog.ActiveCountForTests(ClientId) != 1
				    || ReliableSyncBacklog.TailCountForTests(ClientId) != 0)
					return UnitTestResult.Fail(
						"First Applied proof completed Ready or failed to start the tail round");

					ReadyReplayProof wrongToken = Proof(
						second.ReplayId,
						reconnectToken: second.ReconnectToken + 1);
					ReadyReplayProof wrongSnapshotGeneration = Proof(
						second.ReplayId,
						snapshotGeneration:
							second.SnapshotGeneration + 1);
					bool staleRejected =
						!ReliableSyncBacklog.AcceptApplied(
							ClientId, client.ConnectionGeneration + 1, second)
						&& !ReliableSyncBacklog.AcceptApplied(
							ClientId, client.ConnectionGeneration, wrongToken)
						&& !ReliableSyncBacklog.AcceptApplied(
							ClientId,
							client.ConnectionGeneration,
							wrongSnapshotGeneration);
				bool oldExactIdempotent =
					ReliableSyncBacklog.AcceptApplied(
						ClientId, client.ConnectionGeneration, first)
					&& completionCount == 0;
				bool completed =
					ReliableSyncBacklog.AcceptApplied(
						ClientId, client.ConnectionGeneration, second);

				return staleRejected && oldExactIdempotent && completed
				       && completionCount == 1 && completionSucceeded
				       && !ReliableSyncBacklog.HasClient(ClientId)
					? UnitTestResult.Pass(
						"Replay atomically drained prefix then tail, rejected stale identity, and completed once")
					: UnitTestResult.Fail(
						$"Replay tail convergence failed: stale={staleRejected},"
						+ $"old={oldExactIdempotent},complete={completed},"
						+ $"callbacks={completionCount},success={completionSucceeded},"
						+ $"retained={ReliableSyncBacklog.HasClient(ClientId)}");
			}
			finally
			{
				ReliableSyncBacklog.ClearAll();
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair in
				         originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		[UnitTest(
			name: "Ready replay assembly advances rounds and classifies applied duplicates",
			category: "Networking")]
		public static UnitTestResult AssemblyRequiresIncreasingRounds()
		{
			var context = new DispatchContext(
				senderId: 1,
				senderIsHost: true,
				connectionGeneration: 5,
				sessionEpoch: 9);
				ReadyReplayAssembly assembly = NewAssembly();
				ReadyReplayProof first = Proof(replayId: 100);
				if (assembly.AcceptCommit(first, context, 1f)
				    != ReadyReplayAssemblyResult.Ready
				    || !Apply(assembly, first)
				    || !assembly.TryGetLastAppliedProof(
					    out ReadyReplayProof retainedFirst)
				    || !retainedFirst.Matches(first)
				    || assembly.AcceptCommit(first, context, 2f)
				    != ReadyReplayAssemblyResult.AppliedDuplicate)
					return UnitTestResult.Fail(
						"The first applied round was not retained as an exact duplicate");

			var oldConnection = new DispatchContext(
				context.SenderId,
				true,
				context.ConnectionGeneration - 1,
				context.SessionEpoch);
			ReadyReplayProof second = Proof(replayId: 105);
			if (assembly.AcceptCommit(first, oldConnection, 3f)
			    != ReadyReplayAssemblyResult.Rejected
			    || assembly.AcceptCommit(second, context, 4f)
				    != ReadyReplayAssemblyResult.Ready
				    || assembly.AcceptCommit(first, context, 5f)
				    != ReadyReplayAssemblyResult.AppliedDuplicate
				    || !assembly.TryGetLastAppliedProof(
					    out ReadyReplayProof retainedDuringSecond)
				    || !retainedDuringSecond.Matches(first)
				    || !Apply(assembly, second)
				    || assembly.LastAppliedReplayIdForTests != second.ReplayId
				    || !assembly.TryGetLastAppliedProof(
					    out ReadyReplayProof retainedSecond)
				    || !retainedSecond.Matches(second))
					return UnitTestResult.Fail(
						"Round advance accepted an old connection or lost applied duplicate identity");

			ReadyReplayProof conflictingRollback = Proof(
				first.ReplayId,
				batchCount: 1);
			ReadyReplayAssemblyResult rollback = assembly.AcceptCommit(
				conflictingRollback, context, 6f);
				return rollback == ReadyReplayAssemblyResult.Terminal
				       && assembly.FailedForTests
				       && !assembly.TryGetLastAppliedProof(out _)
				       && !assembly.TryBeginApply(out _)
					? UnitTestResult.Pass(
					"Rounds increase under one context, exact old commits are classified, and rollback conflicts terminate")
				: UnitTestResult.Fail(
					$"Replay rollback was not fail-closed: result={rollback},"
					+ $"failed={assembly.FailedForTests}");
		}

		private static ReadyReplayProof Proof(
			ulong replayId,
			ulong reconnectToken = Token,
			long snapshotGeneration = SnapshotGeneration,
			int batchCount = 0)
			=> ReadyReplayProof.Create(
				reconnectToken,
				snapshotGeneration,
				replayId,
				batchCount,
				default,
				default,
				default,
				ReadyReplayProof.ComputeOrderedFramesCommitment(
					Array.Empty<byte[]>()));

		private static byte[] Digest(byte seed)
		{
			var digest = new byte[CanonicalTailReceipt.CommitmentLength];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = (byte)(seed + index);
			return digest;
		}

		private static ReadyReplayAssembly NewAssembly()
			=> ReadyReplayAssembly.CreateForTests(
				Token,
				SnapshotGeneration,
				new ReadyReplayAssemblyLimits
				{
					StartedAt = 0f,
					IdleSeconds = 30f,
					AbsoluteSeconds = 120f,
					MaxBufferedBytes = 4096,
				});

		private static bool Apply(
			ReadyReplayAssembly assembly, ReadyReplayProof proof)
			=> assembly.TryBeginApply(out ReadyReplayApply apply)
			   && apply != null
			   && apply.Proof.Matches(proof)
			   && assembly.CompleteApply(succeeded: true);

		private static bool TryGetCommit(
			RecordingSender sender,
			int ordinal,
			out ReadyReplayProof proof)
		{
			proof = default;
			int found = 0;
			foreach (IPacket packet in sender.Packets)
			{
				if (packet is not ReadyReplayCommitPacket commit)
					continue;
				if (found++ != ordinal)
					continue;
				proof = commit.Proof;
				return true;
			}
			return false;
		}
	}
}
#endif
