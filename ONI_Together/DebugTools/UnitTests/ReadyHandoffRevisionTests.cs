#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Transport;
using Shared.Interfaces.Networking;
using States = ONI_Together.Networking.States;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class ReadyHandoffRevisionTests
	{
		private const ulong Token = 0x71UL;
		private const long Generation = 0x42L;
		private const ulong MarkerOrdinal = 900UL;
		private static readonly DispatchContext HostContext =
			new(senderId: 1, senderIsHost: true,
				connectionGeneration: 5, sessionEpoch: 7);

		private sealed class RecordingSender : TransportPacketSender
		{
			internal readonly List<IPacket> Packets = new();

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode =
					PacketSendMode.ReliableImmediate)
			{
				Packets.Add(packet.Packet);
				return true;
			}
		}

		private sealed class DisconnectRecordingClient :
			TransportClient
		{
			internal int DisconnectCount;

			public override void Prepare() { }
			public override void ConnectToHost(string ip, int port) { }
			public override void Disconnect() => DisconnectCount++;
			public override bool TryReconnectToSession() => false;
			public override void Update() { }
			public override void OnMessageRecieved() { }
			public override int GetPing() => 0;
			public override Menus.NetworkIndicatorsScreen.NetworkState
				GetJitterState() => default;
			public override Menus.NetworkIndicatorsScreen.NetworkState
				GetLatencyState() => default;
			public override Menus.NetworkIndicatorsScreen.NetworkState
				GetPacketlossState() => default;
			public override Menus.NetworkIndicatorsScreen.NetworkState
				GetServerPerformanceState() => default;
		}

		[UnitTest(
			name: "Prepared Ready revisions are monotonic and exact-proof bound",
			category: "Networking")]
		internal static UnitTestResult
			PreparedRevisionTransitionsRequireAnAppliedSuccessor()
		{
			CanonicalTailReceipt genesis = Genesis();
			byte[][][] firstBatches =
			{
				new[] { Frame(1), Frame(2) },
			};
			ReadyReplayProof first = Proof(
				replayId: 101, firstBatches, genesis, genesis);
			var assembly = Assembly();
			bool firstApplied =
				AcceptRound(assembly, first, firstBatches)
				&& assembly.TryGetLastAppliedProof(
					out ReadyReplayProof appliedFirst)
				&& appliedFirst.Matches(first);
			ReadyHandoffProof firstHandoff =
				ReadyHandoffProof.ForReadyReplay(first);

			byte[][][] secondBatches =
			{
				new[] { Frame(3) },
				new[] { Frame(4), Frame(5) },
			};
			ReadyReplayProof second = Proof(
				replayId: 102,
				secondBatches,
				genesis,
				first.CanonicalResultReceipt);
			ReadyHandoffProof secondHandoff =
				ReadyHandoffProof.ForReadyReplay(second);
			bool successorClassified =
				GameClient.EvaluatePreparedReadyTransition(
					currentRevision: 10,
					firstHandoff,
					incomingRevision: 11,
					secondHandoff)
				== PreparedReadyTransition.Replace;
			bool notAppliedBeforeCompletion =
				AcceptRoundUntilApply(
					assembly, second, secondBatches,
					out ReadyReplayApply secondApply)
				&& assembly.TryGetLastAppliedProof(
					out ReadyReplayProof stillFirst)
				&& stillFirst.Matches(first)
				&& !stillFirst.Matches(second);
			bool appliedBeforeReplacement =
				secondApply != null
				&& secondApply.Proof.Matches(second)
				&& assembly.CompleteApply(succeeded: true)
				&& assembly.TryGetLastAppliedProof(
					out ReadyReplayProof appliedSecond)
				&& appliedSecond.Matches(second);

			ReadyReplayProof distinctAtSameRevision = Proof(
				replayId: 103,
				new[] { new[] { Frame(6) } },
				genesis,
				second.CanonicalResultReceipt);
			ReadyHandoffProof distinctHandoff =
				ReadyHandoffProof.ForReadyReplay(
					distinctAtSameRevision);
			ReadyReplayProof wrongStart = Proof(
				replayId: 104,
				new[] { new[] { Frame(7) } },
				genesis,
				genesis);
			ReadyHandoffProof wrongStartHandoff =
				ReadyHandoffProof.ForReadyReplay(wrongStart);
			bool classifications =
				GameClient.EvaluatePreparedReadyTransition(
					0, default, 10, firstHandoff)
				== PreparedReadyTransition.Install
				&& GameClient.EvaluatePreparedReadyTransition(
					11, secondHandoff, 11, secondHandoff)
				== PreparedReadyTransition.Duplicate
				&& GameClient.EvaluatePreparedReadyTransition(
					11, secondHandoff, 10, firstHandoff)
				== PreparedReadyTransition.Stale
				&& GameClient.EvaluatePreparedReadyTransition(
					11, secondHandoff, 11, distinctHandoff)
				== PreparedReadyTransition.Terminal
				&& GameClient.EvaluatePreparedReadyTransition(
					11, secondHandoff, 12, wrongStartHandoff)
				== PreparedReadyTransition.Terminal;

			return firstApplied
			       && successorClassified
			       && notAppliedBeforeCompletion
			       && appliedBeforeReplacement
			       && classifications
				? UnitTestResult.Pass(
					"Only an exact applied successor can back a higher Prepared revision; lower, exact duplicate, same-revision conflict, and wrong-start successor transitions remain stale/idempotent/terminal")
				: UnitTestResult.Fail(
					$"Prepared revision classification drifted: first="
					+ $"{firstApplied},successor={successorClassified},"
					+ $"beforeApply={notAppliedBeforeCompletion},"
					+ $"afterApply={appliedBeforeReplacement},"
					+ $"classes={classifications}");
		}

		[UnitTest(
			name: "Canonical Ready replay binds ordered bytes and receipt chain",
			category: "Networking")]
		internal static UnitTestResult
			CanonicalReplayProofRejectsPayloadRebindGapAndForgedResult()
		{
			CanonicalTailReceipt genesis = Genesis();
			byte[][][] batches =
			{
				new[] { Frame(10), Frame(11) },
				new[] { Frame(12) },
			};
			ReadyReplayProof correct = Proof(
				replayId: 201, batches, genesis, genesis);
			var assembly = Assembly();
			bool orderedApplied =
				correct.IsValid()
				&& correct.ValidateOrderedFrames(batches)
				&& AcceptRound(assembly, correct, batches)
				&& assembly.TryGetLastAppliedProof(
					out ReadyReplayProof applied)
				&& applied.Matches(correct)
				&& correct.CanonicalResultReceipt
					.AppliedThroughFrameOrdinal
				== genesis.AppliedThroughFrameOrdinal + 3;

			byte[][][] rebound =
			{
				new[] { Frame(10), Frame(99) },
				new[] { Frame(12) },
			};
			bool payloadRebindTerminal =
				!correct.ValidateOrderedFrames(rebound)
				&& RejectsTerminal(correct, rebound);

			var forgedResult = new CanonicalTailReceipt(
				Generation,
				correct.CanonicalResultReceipt
					.AppliedThroughFrameOrdinal,
				Digest(0xE1));
			ReadyReplayProof forged = ReadyReplayProof.Create(
				correct.ReconnectToken,
				correct.SnapshotGeneration,
				correct.ReplayId + 1,
				correct.BatchCount,
				correct.CanonicalGenesisReceipt,
				correct.CanonicalStartReceipt,
				forgedResult,
				correct.CopyOrderedFramesCommitment());
			bool forgedResultTerminal =
				forged.IsValid()
				&& !forged.ValidateOrderedFrames(batches)
				&& RejectsTerminal(forged, batches);

			var gapResult = new CanonicalTailReceipt(
				Generation,
				correct.CanonicalResultReceipt
					.AppliedThroughFrameOrdinal + 1,
				Digest(0xE2));
			ReadyReplayProof gap = ReadyReplayProof.Create(
				correct.ReconnectToken,
				correct.SnapshotGeneration,
				correct.ReplayId + 2,
				correct.BatchCount,
				correct.CanonicalGenesisReceipt,
				correct.CanonicalStartReceipt,
				gapResult,
				correct.CopyOrderedFramesCommitment());
			bool ordinalGapTerminal =
				gap.IsValid()
				&& !gap.ValidateOrderedFrames(batches)
				&& RejectsTerminal(gap, batches);

			byte[][][] successorBatches =
			{
				new[] { Frame(13) },
				new[] { Frame(14) },
			};
			ReadyReplayProof successor = Proof(
				replayId: 202,
				successorBatches,
				genesis,
				correct.CanonicalResultReceipt);
			ReadyHandoffProof currentHandoff =
				ReadyHandoffProof.ForReadyReplay(correct);
			ReadyHandoffProof successorHandoff =
				ReadyHandoffProof.ForReadyReplay(successor);
			ReadyReplayProof wrongStart = Proof(
				replayId: 203,
				successorBatches,
				genesis,
				genesis);
			bool successorChain =
				successor.ValidateOrderedFrames(successorBatches)
				&& successorHandoff.IsStrictSuccessorOf(
					currentHandoff)
				&& !ReadyHandoffProof.ForReadyReplay(wrongStart)
					.IsStrictSuccessorOf(currentHandoff)
				&& RejectsNextRoundTerminal(
					correct, batches, wrongStart,
					successorBatches);

			return orderedApplied
			       && payloadRebindTerminal
			       && forgedResultTerminal
			       && ordinalGapTerminal
			       && successorChain
				? UnitTestResult.Pass(
					"Canonical Ready replay recomputed the rolling receipt over exact ordered frame bytes and terminally rejected payload rebinding, forged/gapped results, and a successor whose start was not the prior result")
				: UnitTestResult.Fail(
					$"Canonical replay receipt validation drifted: ordered="
					+ $"{orderedApplied},payload={payloadRebindTerminal},"
					+ $"forged={forgedResultTerminal},gap="
					+ $"{ordinalGapTerminal},chain={successorChain}");
		}

		[UnitTest(
			name: "Same canonical ordinal retries are exact or terminal",
			category: "Networking")]
		internal static UnitTestResult
			SameOrdinalExactRetryIsIdempotentButDifferentWireIsTerminal()
		{
			CanonicalTailReceipt genesis = Genesis();
			byte[] originalWire = Frame(21);
			CanonicalTailReceipt original =
				CanonicalTailCommitment.Advance(
					genesis,
					genesis.AppliedThroughFrameOrdinal + 1,
					originalWire);
			CanonicalTailReceipt exactRetry =
				CanonicalTailCommitment.Advance(
					genesis,
					genesis.AppliedThroughFrameOrdinal + 1,
					(byte[])originalWire.Clone());
			CanonicalTailReceipt rebound =
				CanonicalTailCommitment.Advance(
					genesis,
					genesis.AppliedThroughFrameOrdinal + 1,
					Frame(22));
			ReadyHandoffProof current =
				ReadyHandoffProof.ForCanonicalTail(original);
			bool exact =
				original == exactRetry
				&& GameClient.EvaluatePreparedReadyTransition(
					7,
					current,
					7,
					ReadyHandoffProof.ForCanonicalTail(exactRetry))
				== PreparedReadyTransition.Duplicate;
			bool conflict =
				original.AppliedThroughFrameOrdinal
				== rebound.AppliedThroughFrameOrdinal
				&& original != rebound
				&& GameClient.EvaluatePreparedReadyTransition(
					7,
					current,
					7,
					ReadyHandoffProof.ForCanonicalTail(rebound))
				== PreparedReadyTransition.Terminal;

			return exact && conflict
				? UnitTestResult.Pass(
					"An exact same-ordinal wire retry is idempotent, while different bytes at that ordinal change the rolling commitment and terminate the Ready revision")
				: UnitTestResult.Fail(
					$"Same-ordinal retry drifted: exact={exact},"
					+ $"conflict={conflict}");
		}

		[UnitTest(
			name: "Duplicate Committed Ready frames never emit an ACK",
			category: "Networking")]
		internal static UnitTestResult DuplicateCommittedDoesNotEcho()
		{
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			bool originalHost =
				MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers =
				new Dictionary<ulong, MultiplayerPlayer>(
					MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				PacketRegistry.TryRegister(
					typeof(ReadyAcceptedPacket));
				NetworkConfig.TransportPacketSender = sender;
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(false);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				var host = new MultiplayerPlayer(1);
				host.BeginConnection(new object());
				host.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(1, host);
				PacketHandler.BypassReadyGateForTests = true;
				PacketHandler.BypassTrackingForTests = true;
				var committed = new ReadyAcceptedPacket
				{
					ReconnectToken = Token,
					SnapshotGeneration = Generation,
					Phase = ReadyAcceptancePhase.Committed,
					Revision = 1,
					HandoffProof =
						ReadyHandoffProof.ForCanonicalTail(
							Genesis()),
				};
				byte[] wire =
					PacketSender.SerializePacketForSending(
						committed);
				var context = new DispatchContext(
					1, true, host.ConnectionGeneration);
				bool dispatchedTwice =
					PacketHandler.TryHandleIncoming(
						wire, context)
					&& PacketHandler.TryHandleIncoming(
						wire, context);
				bool noAck =
					sender.Packets.Count == 0
					&& !sender.Packets.Any(
						packet =>
							packet is ReadyAcceptedPacket);

				return dispatchedTwice && noAck
					? UnitTestResult.Pass(
						"Reliable duplicate Committed frames remained local and emitted no acknowledgement loop")
					: UnitTestResult.Fail(
						$"Committed duplicate echoed on the wire: "
						+ $"dispatch={dispatchedTwice},sent="
						+ $"{sender.Packets.Count}");
			}
			finally
			{
				PacketHandler.BypassReadyGateForTests = false;
				PacketHandler.BypassTrackingForTests = false;
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair
				         in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		[UnitTest(
			name: "Current Ready replay semantic rejection terminates only its exact lifecycle",
			category: "Networking")]
		internal static UnitTestResult
			ReadyReplaySemanticFailureIsTerminalButStaleOuterInputIsNot()
		{
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			TransportClient originalClient =
				NetworkConfig.TransportClient;
			bool originalHost =
				MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers =
				new Dictionary<ulong, MultiplayerPlayer>(
					MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			var client = new DisconnectRecordingClient();
			try
			{
				ReadyManager.ResetSessionState();
				DeterministicSimulation.Reset();
				GameClient.ResetTerminalWorldFault();
				GameClient.CancelReadyAcceptanceState();
				ClearWorldLoadLifecycle();
				NetworkConfig.TransportPacketSender = sender;
				NetworkConfig.TransportClient = client;
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(false);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				var host = new MultiplayerPlayer(1);
				host.BeginConnection(new object());
				host.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(1, host);
				PacketRegistry.TryRegister(
					typeof(DeterministicTickPacket));

				bool arranged =
					ReadyManager.TryBeginClientSnapshot(
						Generation)
					&& ArrangeClientSnapshotLifecycle(
						Generation)
					&& ReadyManager.SendReadyStatusPacket(
						States.ClientReadyState.Loading);
				ulong token = ReadyManager.ReconnectToken;
				if (!arranged || token == 0)
					return UnitTestResult.Fail(
						"Could not arrange an exact client snapshot "
						+ "Ready replay lifecycle");
				sender.Packets.Clear();
				GameClient.BeginReadyAcceptanceWaitForTests(
					token,
					Generation,
					MonotonicClock.RealtimeSinceStartup,
					timeoutSeconds: 30);

				byte[] admissible = PacketSender
					.SerializePacketForSending(
						new DeterministicTickPacket
						{
							Tick = 1,
							CommandSequence = 1,
							RandomStateHash = 0x801,
							DeltaTime = DeterministicSimulation
								.ProtocolSimulationDeltaTime,
						});
				byte[] semanticConflict = PacketSender
					.SerializePacketForSending(
						new DeterministicTickPacket
						{
							Tick = long.MaxValue / 4,
							CommandSequence = 1,
							RandomStateHash = 0x802,
							DeltaTime = DeterministicSimulation
								.ProtocolSimulationDeltaTime,
						});
				byte[][][] batches =
				{
					new[] { admissible },
					new[] { semanticConflict },
				};
				ReadyReplayProof proof = ReadyReplayProof.Create(
					token,
					Generation,
					replayId: 301,
					batches.Length,
					default,
					default,
					default,
					ReadyReplayProof
						.ComputeOrderedFramesCommitment(
							batches));
				ReadyReplayBatchHeader staleGeneration =
					Header(proof.ReplayId, 0, batches.Length);
				staleGeneration.SnapshotGeneration =
					Generation - 1;
				bool staleGenerationRejected =
					!GameClient.TryAcceptReadyReplayBatch(
						staleGeneration,
						batches[0],
						new DispatchContext(
							1,
							true,
							host.ConnectionGeneration))
					&& string.IsNullOrEmpty(
						GameClient.TerminalWorldFault)
					&& client.DisconnectCount == 0;
				var currentContext = new DispatchContext(
					1, true, host.ConnectionGeneration);
				var staleContext = new DispatchContext(
					1, true, host.ConnectionGeneration - 1);
				bool firstBuffered =
					GameClient.TryAcceptReadyReplayBatch(
						Header(
							proof.ReplayId,
							0,
							batches.Length),
						batches[0],
						currentContext);
				bool staleContextRejected =
					!GameClient.TryAcceptReadyReplayBatch(
						Header(
							proof.ReplayId,
							1,
							batches.Length),
						batches[1],
						staleContext)
					&& string.IsNullOrEmpty(
						GameClient.TerminalWorldFault)
					&& client.DisconnectCount == 0
					&& WorldLoadLifecycleFence.Current.Phase
					== WorldLoadLifecyclePhase
						.AwaitingTailReplay;
				bool currentCompleted =
					GameClient.TryAcceptReadyReplayBatch(
						Header(
							proof.ReplayId,
							1,
							batches.Length),
						batches[1],
						currentContext);
				bool semanticRejected =
					!GameClient.TryAcceptReadyReplayCommit(
						proof, currentContext);
				WorldLoadLifecycleStatus terminal =
					WorldLoadLifecycleFence.Current;
				bool terminalized =
					semanticRejected
					&& DeterministicSimulation.IsDesynced
					&& !string.IsNullOrEmpty(
						GameClient.TerminalWorldFault)
					&& client.DisconnectCount == 1
					&& terminal.Phase
					== WorldLoadLifecyclePhase.Failed
					&& terminal.RequiresTeardown;

				return staleGenerationRejected
				       && firstBuffered
				       && staleContextRejected
				       && currentCompleted
				       && terminalized
					? UnitTestResult.Pass(
						"Stale generation/context replay input left the current lifecycle untouched; the exact current semantic conflict latched desync, failed the lifecycle, and disconnected once")
					: UnitTestResult.Fail(
						$"Ready replay semantic rejection drifted: "
						+ $"staleGeneration={staleGenerationRejected},"
						+ $"first={firstBuffered},staleContext="
						+ $"{staleContextRejected},current="
						+ $"{currentCompleted},terminal="
						+ $"{terminalized},phase={terminal.Phase},"
						+ $"disconnects={client.DisconnectCount}");
			}
			finally
			{
				GameClient.CancelReadyAcceptanceState();
				GameClient.ResetTerminalWorldFault();
				DeterministicSimulation.Reset();
				ReadyManager.ResetSessionState();
				ClearWorldLoadLifecycle();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair
				         in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportPacketSender = originalSender;
				NetworkConfig.TransportClient = originalClient;
			}
		}

		private static ReadyReplayAssembly Assembly()
			=> ReadyReplayAssembly.CreateForTests(
				Token,
				Generation,
				new ReadyReplayAssemblyLimits
				{
					StartedAt = 0f,
					IdleSeconds = 30f,
					AbsoluteSeconds = 120f,
					MaxBufferedBytes = 64 * 1024,
				});

		private static bool ArrangeClientSnapshotLifecycle(
			long generation)
			=> WorldLoadLifecycleFence.TryBeginClientSnapshot(
				   generation,
				   out WorldLoadLifecycleStatus loading,
				   out _)
			   && WorldLoadLifecycleFence.TryRecordSuccessfulLoad(
				   WorldLoadRole.ClientSnapshot,
				   generation,
				   generatedWorld: false,
				   out _,
				   out _)
			   && WorldLoadLifecycleFence
				   .TryBeginWorldSpawnContinuation(
					   out _,
					   out _)
			   && WorldLoadLifecycleFence.TryAdvanceTailReplay(
				   loading.OperationGeneration,
				   WorldLoadRole.ClientSnapshot,
				   out _)
			   && WorldLoadLifecycleFence.Current.Phase
			   == WorldLoadLifecyclePhase.AwaitingTailReplay;

		private static void ClearWorldLoadLifecycle()
		{
			WorldLoadLifecycleStatus status =
				WorldLoadLifecycleFence.Current;
			if (status.IsActive)
				WorldLoadLifecycleFence.TryFailCurrent(
					"unit-test cleanup",
					out _);
			WorldLoadLifecycleFence.TryClearAfterNetworkTeardown(
				out _);
		}

		private static bool AcceptRound(
			ReadyReplayAssembly assembly,
			ReadyReplayProof proof,
			IReadOnlyList<byte[][]> batches)
			=> AcceptRoundUntilApply(
				   assembly, proof, batches,
				   out ReadyReplayApply apply)
			   && apply != null
			   && assembly.CompleteApply(succeeded: true);

		private static bool AcceptRoundUntilApply(
			ReadyReplayAssembly assembly,
			ReadyReplayProof proof,
			IReadOnlyList<byte[][]> batches,
			out ReadyReplayApply apply)
		{
			apply = null;
			for (int index = 0; index < batches.Count; index++)
			{
				ReadyReplayAssemblyResult result =
					assembly.AcceptBatch(
						Header(
							proof.ReplayId,
							index,
							batches.Count),
						batches[index],
						(HostContext, 1f + index));
				if (result is ReadyReplayAssemblyResult.Rejected
				    or ReadyReplayAssemblyResult.Terminal)
					return false;
			}
			return assembly.AcceptCommit(
				       proof,
				       HostContext,
				       1f + batches.Count)
			       == ReadyReplayAssemblyResult.Ready
			       && assembly.TryBeginApply(out apply);
		}

		private static bool RejectsTerminal(
			ReadyReplayProof proof,
			IReadOnlyList<byte[][]> batches)
		{
			ReadyReplayAssembly assembly = Assembly();
			for (int index = 0; index < batches.Count; index++)
				if (assembly.AcceptBatch(
					    Header(
						    proof.ReplayId,
						    index,
						    batches.Count),
					    batches[index],
					    (HostContext, 1f + index))
				    is ReadyReplayAssemblyResult.Rejected
					    or ReadyReplayAssemblyResult.Terminal)
					return false;
			return assembly.AcceptCommit(
				       proof,
				       HostContext,
				       1f + batches.Count)
			       == ReadyReplayAssemblyResult.Terminal
			       && assembly.FailedForTests
			       && !assembly.TryGetLastAppliedProof(out _)
			       && !assembly.TryBeginApply(out _);
		}

		private static bool RejectsNextRoundTerminal(
			ReadyReplayProof first,
			IReadOnlyList<byte[][]> firstBatches,
			ReadyReplayProof next,
			IReadOnlyList<byte[][]> nextBatches)
		{
			ReadyReplayAssembly assembly = Assembly();
			if (!AcceptRound(assembly, first, firstBatches))
				return false;
			for (int index = 0; index < nextBatches.Count; index++)
				if (assembly.AcceptBatch(
					    Header(
						    next.ReplayId,
						    index,
						    nextBatches.Count),
					    nextBatches[index],
					    (HostContext, 10f + index))
				    is ReadyReplayAssemblyResult.Rejected
					    or ReadyReplayAssemblyResult.Terminal)
					return false;
			return assembly.AcceptCommit(
				       next,
				       HostContext,
				       10f + nextBatches.Count)
			       == ReadyReplayAssemblyResult.Terminal
			       && assembly.FailedForTests
			       && !assembly.TryGetLastAppliedProof(out _);
		}

		private static ReadyReplayBatchHeader Header(
			ulong replayId, int index, int count)
			=> new()
			{
				SnapshotGeneration = Generation,
				ReplayId = replayId,
				BatchIndex = index,
				BatchCount = count,
			};

		private static ReadyReplayProof Proof(
			ulong replayId,
			IReadOnlyList<byte[][]> batches,
			CanonicalTailReceipt genesis,
			CanonicalTailReceipt start)
		{
			CanonicalTailReceipt result = start;
			foreach (byte[][] batch in batches)
				foreach (byte[] frame in batch)
					result = CanonicalTailCommitment.Advance(
						result,
						result.AppliedThroughFrameOrdinal + 1,
						frame);
			return ReadyReplayProof.Create(
				Token,
				Generation,
				replayId,
				batches.Count,
				genesis,
				start,
				result,
				ReadyReplayProof.ComputeOrderedFramesCommitment(
					batches));
		}

		private static CanonicalTailReceipt Genesis()
			=> CanonicalTailCommitment.CreateGenesis(
				Generation,
				cutTick: 120,
				cutSequence: 44,
				markerFrameOrdinal: MarkerOrdinal,
				protocolVersion: 12,
				gameBuild: 744825,
				Digest(0x31));

		private static byte[] Frame(byte marker)
			=> new byte[]
			{
				9, 8, 7, 6, marker,
			};

		private static byte[] Digest(byte seed)
			=> Enumerable.Range(
					0, CanonicalTailReceipt.CommitmentLength)
				.Select(index =>
					unchecked((byte)(seed + index)))
				.ToArray();
	}
}
#endif
