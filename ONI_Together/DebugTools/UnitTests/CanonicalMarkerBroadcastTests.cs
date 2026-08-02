#if DEBUG
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using ONI_Together.Networking.Transport;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalMarkerBroadcastTests
	{
		private sealed class RecordingSender : TransportPacketSender
		{
			internal readonly List<object> AttemptedConnections = new();
			internal System.Action<object, SerializedPacket> OnSend;
			internal object ThrowConnection;
			internal object FailConnection;
			internal object DisconnectOnSendConnection;
			internal MultiplayerPlayer DisconnectPlayer;
			internal long DisconnectGeneration;

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode =
					PacketSendMode.ReliableImmediate)
			{
				AttemptedConnections.Add(connection);
				OnSend?.Invoke(connection, packet);
				if (ReferenceEquals(connection, ThrowConnection))
					throw new System.InvalidOperationException(
						"Synthetic marker transport exception");
				if (ReferenceEquals(connection, FailConnection))
					return false;
				if (ReferenceEquals(
					    connection, DisconnectOnSendConnection))
				{
					DisconnectPlayer?.EndConnection(
						connection, DisconnectGeneration);
				}
				return true;
			}
		}

		private sealed class LockRecordingServer : TransportServer
		{
			internal readonly List<ulong> KickedClients = new();
			internal bool AllCallbacksLockFree = true;

			public override void Prepare() { }
			public override void Start() { }
			public override void Stop() { }
			public override void CloseConnections() { }
			public override void Update() { }
			public override void OnMessageRecieved() { }

			public override void KickClient(ulong clientId)
			{
				KickedClients.Add(clientId);
				AllCallbacksLockFree &=
					!ReliableSyncBacklog.IsCanonicalOrderGateHeldForTests
					&& !DeterministicSimulation
						.IsCanonicalScheduleGateHeldForTests
					&& !CanonicalJoinPointCoordinator.IsGateHeldForTests;
			}
		}

		[UnitTest(
			name: "Canonical marker targets only exact playing peers",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalMarkerExcludesHostAndJoiningPeers()
		{
			return WithHost((sender, connections) =>
			{
				AddPeer(2, ClientReadyState.Ready, verified: true, connections);
				AddPeer(3, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer joining = AddPeer(
					4, ClientReadyState.Ready, verified: true, connections);
				AddPeer(5, ClientReadyState.Ready, verified: false, connections);
				AddPeer(6, ClientReadyState.Loading, verified: true, connections);
				AddDisconnectedPeer(
					7, ClientReadyState.Ready, verified: true);

				bool barrierStarted = ReadyManager.TryBeginSyncBarrier(
					joining,
					SpeedChangePacket.SpeedState.Normal,
					_ => true);
				// Prove membership in the barrier wins over a stale Ready value.
				joining.readyState = ClientReadyState.Ready;
				ReliableSyncBacklog.Begin(joining.PlayerId);

				bool sent = PacketSender.TrySendCanonicalMarkerToReadyPeers(
					CreateMarker(),
					out CanonicalBoundaryPeerTarget[] targets);
				ulong[] peerIds =
					targets.Select(target => target.PeerId).ToArray();
				bool exact =
					barrierStarted
					&& sent
					&& peerIds.SequenceEqual(new ulong[] { 2, 3 })
					&& sender.AttemptedConnections.SequenceEqual(
						new[] { connections[2], connections[3] })
					&& ReferenceEquals(
						targets[0].Connection, connections[2])
					&& ReferenceEquals(
						targets[1].Connection, connections[3])
					&& ReliableSyncBacklog.CountForTests(joining.PlayerId)
					== 0;
				return exact
					? UnitTestResult.Pass(
						"The marker bypassed replay backlog and reached only the stable Ready playing-peer cut")
					: UnitTestResult.Fail(
						$"Marker peer cut drifted: barrier={barrierStarted},"
						+ $"sent={sent},peers=[{string.Join(",", peerIds)}],"
						+ $"attempts={sender.AttemptedConnections.Count},"
						+ $"joinerBacklog="
						+ $"{ReliableSyncBacklog.CountForTests(joining.PlayerId)}");
			});
		}

		[UnitTest(
			name: "Partial canonical reload-offer staging rolls back the exact generation",
			category: "Determinism")]
		internal static UnitTestResult
			SecondPeerStageFailureRollsBackFirstPeerAndJoiner()
		{
			return WithHost((sender, connections) =>
			{
				if (!TryArrangeCanonicalTransaction(
					    connections,
					    markerFrameOrdinal: 702,
					    out CanonicalJoinPointPlan plan,
					    out CanonicalBoundaryPeerTarget[] targets,
					    out MultiplayerPlayer joiner))
					return UnitTestResult.Fail(
						"Could not arrange the staged-offer transaction");
				ReliableSyncBacklog.Begin(joiner.PlayerId);
				sender.FailConnection = connections[3];

				bool committed =
					CanonicalJoinPointCoordinator
						.TryCommitPublishedTargetsForTests(
							plan.Generation,
							targets,
							out string failure);
				bool exact =
					!committed
					&& CanonicalJoinPointCoordinator.Current.State
					== CanonicalJoinPointState.Failed
					&& ReadyManager.CanonicalCutGeneration == 0
					&& !ReadyManager.CanonicalCutPauseActive
					&& !ReadyManager.HasActiveSyncBarrier
					&& ReadyManager
						.StagedCanonicalReloadOfferCountForTests(
							plan.Generation) == 0
					&& ReadyManager.CanonicalBarrierClientCountForTests(
						plan.Generation) == 0
					&& ReliableSyncBacklog.CountForTests(
						joiner.PlayerId) == 0
					&& DeterministicSimulation
						.IsCanonicalTerminalFenceHeldForTests(plan)
					&& sender.AttemptedConnections.SequenceEqual(
						new[] { connections[2], connections[3] })
					&& failure?.Contains(
						"reload offer staging failed") == true;
				return exact
					? UnitTestResult.Pass(
						"Peer N staged successfully, peer N+1 failed, and the exact generation removed every offer, barrier, joiner backlog, and cut-pause owner while retaining its terminal fence")
					: UnitTestResult.Fail(
						$"Partial stage rollback drifted: committed="
						+ $"{committed},state="
						+ $"{CanonicalJoinPointCoordinator.Current.State},"
						+ $"generation={ReadyManager.CanonicalCutGeneration},"
						+ $"pause={ReadyManager.CanonicalCutPauseActive},"
						+ $"barrier={ReadyManager.HasActiveSyncBarrier},"
						+ $"offers={ReadyManager
							.StagedCanonicalReloadOfferCountForTests(
								plan.Generation)},clients="
						+ $"{ReadyManager
							.CanonicalBarrierClientCountForTests(
								plan.Generation)},backlog="
						+ $"{ReliableSyncBacklog.CountForTests(
							joiner.PlayerId)},terminal="
						+ $"{DeterministicSimulation
							.IsCanonicalTerminalFenceHeldForTests(plan)},"
						+ $"attempts={sender.AttemptedConnections.Count},"
						+ $"failure={failure}");
			});
		}

		[UnitTest(
			name: "Partial canonical reload activation rolls back the exact generation",
			category: "Determinism")]
		internal static UnitTestResult
			SecondPeerActivationFailureRollsBackFirstPeerAndJoiner()
		{
			return WithHost((sender, connections) =>
			{
				string commitFailure = null;
				string observeFailure = null;
				if (!TryArrangeCanonicalTransaction(
					    connections,
					    markerFrameOrdinal: 703,
					    out CanonicalJoinPointPlan plan,
					    out CanonicalBoundaryPeerTarget[] targets,
					    out MultiplayerPlayer joiner)
				    || !CanonicalJoinPointCoordinator
					    .TryCommitPublishedTargetsForTests(
						    plan.Generation,
						    targets,
						    out commitFailure)
				    || !CanonicalJoinPointCoordinator
					    .TryObserveMarkerExecution(
						    plan.Generation,
						    plan.CutTick,
						    plan.CutSequence,
						    out observeFailure))
					return UnitTestResult.Fail(
						"Could not arrange the activation transaction: "
						+ $"commit={commitFailure},observe={observeFailure}");
				ReliableSyncBacklog.Begin(joiner.PlayerId);
				MultiplayerPlayer rotating =
					MultiplayerSession.GetPlayer(3);
				object replacement = new();
				rotating.BeginConnection(replacement);
				rotating.ProtocolVerified = true;
				rotating.readyState = ClientReadyState.Ready;

				bool completed =
					CanonicalJoinPointCoordinator
						.TryCompleteBoundaryOpinionBroadcast(
							plan.Generation,
							plan.CutTick,
							plan.CutSequence,
							allSent: true,
							out string failure);
				bool exact =
					!completed
					&& CanonicalJoinPointCoordinator.Current.State
					== CanonicalJoinPointState.Failed
					&& ReadyManager.CanonicalCutGeneration == 0
					&& !ReadyManager.CanonicalCutPauseActive
					&& !ReadyManager.HasActiveSyncBarrier
					&& ReadyManager
						.StagedCanonicalReloadOfferCountForTests(
							plan.Generation) == 0
					&& ReadyManager.CanonicalBarrierClientCountForTests(
						plan.Generation) == 0
					&& ReliableSyncBacklog.CountForTests(
						joiner.PlayerId) == 0
					&& DeterministicSimulation
						.IsCanonicalTerminalFenceHeldForTests(plan)
					&& sender.AttemptedConnections.SequenceEqual(
						new[] { connections[2], connections[3] })
					&& failure?.Contains(
						"reload activation failed") == true;
				return exact
					? UnitTestResult.Pass(
						"Peer N activated successfully, peer N+1 rotated, and the exact terminal generation removed every staged capability, activated barrier, joiner backlog, and cut-pause owner")
					: UnitTestResult.Fail(
						$"Partial activation rollback drifted: completed="
						+ $"{completed},state="
						+ $"{CanonicalJoinPointCoordinator.Current.State},"
						+ $"generation={ReadyManager.CanonicalCutGeneration},"
						+ $"pause={ReadyManager.CanonicalCutPauseActive},"
						+ $"barrier={ReadyManager.HasActiveSyncBarrier},"
						+ $"offers={ReadyManager
							.StagedCanonicalReloadOfferCountForTests(
								plan.Generation)},clients="
						+ $"{ReadyManager
							.CanonicalBarrierClientCountForTests(
								plan.Generation)},backlog="
						+ $"{ReliableSyncBacklog.CountForTests(
							joiner.PlayerId)},terminal="
						+ $"{DeterministicSimulation
							.IsCanonicalTerminalFenceHeldForTests(plan)},"
						+ $"attempts={sender.AttemptedConnections.Count},"
						+ $"failure={failure}");
			});
		}

		[UnitTest(
			name: "Canonical marker publication continues after peer transport throws",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalMarkerRequiresEveryPlayingPeerSend()
		{
			return WithHost((sender, connections) =>
			{
				AddPeer(2, ClientReadyState.Ready, verified: true, connections);
				AddPeer(3, ClientReadyState.Ready, verified: true, connections);
				AddPeer(4, ClientReadyState.Ready, verified: true, connections);
				sender.ThrowConnection = connections[3];

				bool sent = PacketSender.TrySendCanonicalMarkerToReadyPeers(
					CreateMarker(),
					out CanonicalBoundaryPeerTarget[] targets);
				ulong[] peerIds =
					targets.Select(target => target.PeerId).ToArray();
				bool exact =
					!sent
					&& peerIds.SequenceEqual(new ulong[] { 2, 3, 4 })
					&& sender.AttemptedConnections.SequenceEqual(
						new[]
						{
							connections[2],
							connections[3],
							connections[4],
						});
				return exact
					? UnitTestResult.Pass(
						"A throwing peer rejected publication without preventing the later peer attempt")
					: UnitTestResult.Fail(
						$"Marker failure was not aggregated: sent={sent},"
						+ $"peers=[{string.Join(",", peerIds)}],"
						+ $"attempts={sender.AttemptedConnections.Count}");
			});
		}

		[UnitTest(
			name: "Canonical marker publication rejects connection rotation during send",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalMarkerRejectsMidPublicationDisconnect()
		{
			return WithHost((sender, connections) =>
			{
				AddPeer(2, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer rotating = AddPeer(
					3, ClientReadyState.Ready, verified: true, connections);
				AddPeer(4, ClientReadyState.Ready, verified: true, connections);
				sender.DisconnectOnSendConnection = connections[3];
				sender.DisconnectPlayer = rotating;
				sender.DisconnectGeneration =
					rotating.ConnectionGeneration;

				bool sent = PacketSender.TrySendCanonicalMarkerToReadyPeers(
					CreateMarker(),
					out CanonicalBoundaryPeerTarget[] targets);
				ulong[] peerIds =
					targets.Select(target => target.PeerId).ToArray();
				bool exact =
					!sent
					&& peerIds.SequenceEqual(new ulong[] { 2, 3, 4 })
					&& sender.AttemptedConnections.SequenceEqual(
						new[]
						{
							connections[2],
							connections[3],
							connections[4],
						})
					&& rotating.Connection == null;
				return exact
					? UnitTestResult.Pass(
						"A socket disappearing inside the frozen peer cut rejected the generation while later peers were still attempted")
					: UnitTestResult.Fail(
						$"Mid-publication disconnect escaped quorum: "
						+ $"sent={sent},peers=[{string.Join(",", peerIds)}],"
						+ $"attempts={sender.AttemptedConnections.Count},"
						+ $"connected={rotating.Connection != null}");
			});
		}

		[UnitTest(
			name: "Canonical marker commit rejects socket rotation after send",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalMarkerTargetsRemainFrozenThroughCommit()
		{
			return WithHost((sender, connections) =>
			{
				AddPeer(2, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer rotating = AddPeer(
					3, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer joiner = AddPeer(
					4, ClientReadyState.Loading, verified: true, connections);
				var plan = new CanonicalJoinPointPlan(
					generation: 95,
					cutTick: 11,
					cutSequence: 7,
					markerFrameOrdinal: 701,
					protocolVersion:
						ProtocolCompatibility.CurrentProtocolVersion,
					gameBuild: 744825);
				CanonicalJoinPointAdmission admission =
					CanonicalJoinPointCoordinator.PlanOrAttachForTests(
						joiner.PlayerId,
						symmetricReloadSupported: true,
						plan);
				CanonicalBoundaryPeerTarget[] targets =
					System.Array.Empty<CanonicalBoundaryPeerTarget>();
				bool sent =
					admission.Accepted
					&& PacketSender.TrySendCanonicalMarkerToReadyPeers(
						CreateMarker(plan),
						out targets);
				object oldConnection = connections[3];
				CanonicalBoundaryPeerTarget frozen =
					targets.FirstOrDefault(target => target.PeerId == 3);
				object replacementConnection = new();
				long replacementGeneration =
					rotating.BeginConnection(replacementConnection);
				rotating.ProtocolVerified = true;
				rotating.readyState = ClientReadyState.Ready;
				connections[3] = replacementConnection;

				bool committed =
					CanonicalJoinPointCoordinator
						.TryCommitPublishedTargetsForTests(
							plan.Generation,
							targets,
							out string failure);
				bool exact =
					sent
					&& !committed
					&& CanonicalJoinPointCoordinator.Current.State
					== CanonicalJoinPointState.Failed
					&& failure != null
					&& failure.Contains("changed")
					&& frozen.PeerId == 3
					&& ReferenceEquals(frozen.Connection, oldConnection)
					&& frozen.ConnectionGeneration
					< replacementGeneration
					&& ReferenceEquals(
						rotating.Connection, replacementConnection)
					&& sender.AttemptedConnections.SequenceEqual(
						new[] { connections[2], oldConnection })
					&& !sender.AttemptedConnections.Contains(
						replacementConnection);
				return exact
					? UnitTestResult.Pass(
						"A socket rotation after successful marker sends could not substitute the new connection at commit; the generation failed closed")
					: UnitTestResult.Fail(
						$"Marker target identity was not frozen: sent={sent},"
						+ $"committed={committed},state="
						+ $"{CanonicalJoinPointCoordinator.Current.State},"
						+ $"failure={failure},attempts="
						+ $"{sender.AttemptedConnections.Count},oldGeneration="
						+ $"{frozen.ConnectionGeneration},newGeneration="
						+ $"{replacementGeneration}");
			});
		}

		[UnitTest(
			name: "Canonical marker commit rejects ticket revision drift",
			category: "Determinism")]
		internal static UnitTestResult
			PublicationTicketRevisionCannotChangeDuringExternalDelivery()
		{
			return WithHost((sender, connections) =>
			{
				if (!TryArrangeCanonicalTransaction(
					    connections,
					    markerFrameOrdinal: 704,
					    out CanonicalJoinPointPlan plan,
					    out CanonicalBoundaryPeerTarget[] targets,
					    out _))
					return UnitTestResult.Fail(
						"Could not arrange immutable publication ticket");

				int callbackCount = 0;
				bool callbackLeafFree = false;
				CanonicalJoinPointAdmission driftAdmission = default;
				long revisionBefore = -1;
				long revisionAfter = -1;
				sender.OnSend = (_, _) =>
				{
					if (callbackCount++ != 0)
						return;
					callbackLeafFree =
						!DeterministicSimulation
							.IsCanonicalScheduleGateHeldForTests
						&& !CanonicalJoinPointCoordinator.IsGateHeldForTests;
					revisionBefore = CanonicalJoinPointCoordinator
						.Current.ProgressRevision;
					driftAdmission = CanonicalJoinPointCoordinator
						.PlanOrAttachForTests(
							joinerId: 99,
							symmetricReloadSupported: true,
							plan);
					revisionAfter = CanonicalJoinPointCoordinator
						.Current.ProgressRevision;
				};

				bool committed = CanonicalJoinPointCoordinator
					.TryCommitPublishedTargetsForTests(
						plan.Generation, targets, out string failure);
				CanonicalJoinPointCoordinatorStatus status =
					CanonicalJoinPointCoordinator.Current;
				bool exact =
					!committed
					&& callbackCount == 1
					&& callbackLeafFree
					&& driftAdmission.Accepted
					&& revisionAfter > revisionBefore
					&& status.State == CanonicalJoinPointState.Failed
					&& !status.JournalArmed
					&& sender.AttemptedConnections.SequenceEqual(
						new[] { connections[2] })
					&& failure?.Contains("ticket changed") == true;
				return exact
					? UnitTestResult.Pass(
						"External delivery ran outside both leaf locks; its revision drift invalidated the same immutable ticket before journal publication")
					: UnitTestResult.Fail(
						$"Publication ticket drift escaped commit: committed="
						+ $"{committed},callbacks={callbackCount},leafFree="
						+ $"{callbackLeafFree},admission="
						+ $"{driftAdmission.Result},revision={revisionBefore}->"
						+ $"{revisionAfter},state={status.State},armed="
						+ $"{status.JournalArmed},attempts="
						+ $"{sender.AttemptedConnections.Count},failure={failure}");
			});
		}

		[UnitTest(
			name: "Canonical terminal teardown invokes transport lock-free",
			category: "Determinism")]
		internal static UnitTestResult
			TerminalTeardownKicksFrozenPeersOutsideCanonicalLocks()
		{
			TransportServer originalServer = NetworkConfig.TransportServer;
			var server = new LockRecordingServer();
			try
			{
				NetworkConfig.TransportServer = server;
				return WithHost((sender, connections) =>
				{
					if (!TryArrangeCanonicalTransaction(
						    connections,
						    markerFrameOrdinal: 705,
						    out CanonicalJoinPointPlan plan,
						    out CanonicalBoundaryPeerTarget[] targets,
						    out _))
						return UnitTestResult.Fail(
							"Could not arrange terminal teardown contract");
					sender.FailConnection = connections[2];

					bool committed = CanonicalJoinPointCoordinator
						.TryCommitPublishedTargetsForTests(
							plan.Generation, targets, out string failure);
					bool exact =
						!committed
						&& server.AllCallbacksLockFree
						&& server.KickedClients.OrderBy(id => id).SequenceEqual(
							new ulong[] { 2, 3 })
						&& CanonicalJoinPointCoordinator.Current.State
						== CanonicalJoinPointState.Failed
						&& failure?.Contains(
							"reload offer staging failed") == true;
					return exact
						? UnitTestResult.Pass(
							"Terminal cleanup kicked every conservatively exposed frozen peer only after O/S/C ownership unwound")
						: UnitTestResult.Fail(
							$"Terminal teardown lock ownership drifted: "
							+ $"committed={committed},lockFree="
							+ $"{server.AllCallbacksLockFree},kicks="
							+ $"[{string.Join(",", server.KickedClients)}],"
							+ $"state={CanonicalJoinPointCoordinator.Current.State},"
							+ $"failure={failure}");
				});
			}
			finally
			{
				NetworkConfig.TransportServer = originalServer;
			}
		}

		[UnitTest(
			name: "Pre-cut opinions reach frozen peers without entering canonical tail",
			category: "Determinism")]
		internal static UnitTestResult
			PreCutAndBoundaryOpinionsBypassJoiningBacklog()
		{
			return WithHost((sender, connections) =>
			{
				MultiplayerPlayer first = AddPeer(
					2, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer second = AddPeer(
					3, ClientReadyState.Ready, verified: true, connections);
				MultiplayerPlayer joiner = AddPeer(
					4, ClientReadyState.Loading, verified: true, connections);
				ReliableSyncBacklog.Begin(joiner.PlayerId);

				var plan = new CanonicalJoinPointPlan(
					generation: 91,
					cutTick: 20,
					cutSequence: 12,
					markerFrameOrdinal: 700,
					protocolVersion:
						ProtocolCompatibility.CurrentProtocolVersion,
					gameBuild: 744825);
				CanonicalJoinPointAdmission admission =
					CanonicalJoinPointCoordinator.PlanOrAttachForTests(
						joiner.PlayerId,
						symmetricReloadSupported: true,
						plan);
				bool armed =
					admission.Accepted
					&& CanonicalJoinPointCoordinator
						.TryArmPublishedCutForTests(
							plan.Generation,
							new Dictionary<ulong, long>
							{
								[first.PlayerId] =
									first.ConnectionGeneration,
								[second.PlayerId] =
									second.ConnectionGeneration,
							});

				PacketSender.SendToAllClients(
					Opinion(tick: 18, commandSequence: 10),
					PacketSendMode.ReliableImmediate);
				PacketSender.SendToAllClients(
					Opinion(tick: 19, commandSequence: 11),
					PacketSendMode.ReliableImmediate);
				bool preCutExact =
					armed
					&& sender.AttemptedConnections.SequenceEqual(
						new[]
						{
							connections[2],
							connections[3],
							connections[2],
							connections[3],
						})
					&& CanonicalJoinPointCoordinator.Current.JournalCount == 0
					&& CanonicalJoinPointCoordinator.Current.LastFrameOrdinal
					== plan.MarkerFrameOrdinal
					&& ReliableSyncBacklog.CountForTests(joiner.PlayerId)
					== 0;

				bool observed =
					CanonicalJoinPointCoordinator.TryObserveMarkerExecution(
						plan.Generation,
						plan.CutTick,
						plan.CutSequence,
						out string observeFailure);
				PacketSender.SendToAllClients(
					Opinion(plan.CutTick, plan.CutSequence),
					PacketSendMode.ReliableImmediate);
				bool boundaryExact =
					observed
					&& sender.AttemptedConnections.SequenceEqual(
						new[]
						{
							connections[2],
							connections[3],
							connections[2],
							connections[3],
							connections[2],
							connections[3],
						})
					&& CanonicalJoinPointCoordinator.Current.JournalCount == 0
					&& CanonicalJoinPointCoordinator.Current.LastFrameOrdinal
					== plan.MarkerFrameOrdinal
					&& ReliableSyncBacklog.CountForTests(joiner.PlayerId)
					== 0
					&& !CanonicalJoinPointCoordinator
						.TryGetBoundaryOpinionTargets(
							Opinion(plan.CutTick, plan.CutSequence),
							out _,
							out _);

				return preCutExact && boundaryExact
					? UnitTestResult.Pass(
						"Multiple opinions before the future cut and the exact cut-tick boundary reached only frozen playing peers; none consumed a tail ordinal or joining-client backlog slot")
					: UnitTestResult.Fail(
						$"Pre-cut route drifted: armed={armed},"
						+ $"preCut={preCutExact},observed={observed},"
						+ $"observeFailure={observeFailure},"
						+ $"boundary={boundaryExact},attempts="
						+ $"{sender.AttemptedConnections.Count},journal="
						+ $"{CanonicalJoinPointCoordinator.Current.JournalCount},"
						+ $"through="
						+ $"{CanonicalJoinPointCoordinator.Current.LastFrameOrdinal},"
						+ $"joinerBacklog="
						+ $"{ReliableSyncBacklog.CountForTests(joiner.PlayerId)}");
			});
		}

		private static UnitTestResult WithHost(
			System.Func<
				RecordingSender,
				Dictionary<ulong, object>,
				UnitTestResult> body)
		{
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			var connections = new Dictionary<ulong, object>();
			try
			{
				PacketRegistry.RegisterDefaults();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ReadyManager.ResetSessionState();
				PacketSender.ResetSessionState();
				NetworkConfig.TransportPacketSender = sender;
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.SetTransportHost(true);
				return body(sender, connections);
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
				ReadyManager.ResetSessionState();
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (var pair in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalHost);
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static MultiplayerPlayer AddPeer(
			ulong clientId,
			ClientReadyState readyState,
			bool verified,
			IDictionary<ulong, object> connections)
		{
			object connection = new();
			connections.Add(clientId, connection);
			var player = new MultiplayerPlayer(clientId);
			player.BeginConnection(connection);
			player.ProtocolVerified = verified;
			player.readyState = readyState;
			MultiplayerSession.ConnectedPlayers.Add(clientId, player);
			return player;
		}

		private static bool TryArrangeCanonicalTransaction(
			IDictionary<ulong, object> connections,
			ulong markerFrameOrdinal,
			out CanonicalJoinPointPlan plan,
			out CanonicalBoundaryPeerTarget[] targets,
			out MultiplayerPlayer joiner)
		{
			MultiplayerPlayer first = AddPeer(
				2, ClientReadyState.Ready, verified: true, connections);
			MultiplayerPlayer second = AddPeer(
				3, ClientReadyState.Ready, verified: true, connections);
			joiner = AddPeer(
				4, ClientReadyState.Loading, verified: true, connections);
			bool barrierStarted = ReadyManager.TryBeginSyncBarrier(
				joiner,
				SpeedChangePacket.SpeedState.Normal,
				_ => true);
			long generation = ReadyManager.CanonicalCutGeneration;
			plan = new CanonicalJoinPointPlan(
				generation,
				cutTick: 20,
				cutSequence: 12,
				markerFrameOrdinal,
				ProtocolCompatibility.CurrentProtocolVersion,
				ProtocolCompatibility.GameBuild);
			CanonicalJoinPointAdmission admission =
				CanonicalJoinPointCoordinator.PlanOrAttachForTests(
					joiner.PlayerId,
					symmetricReloadSupported: true,
					plan);
			targets =
			[
				new CanonicalBoundaryPeerTarget(
					first.PlayerId,
					first.Connection,
					first.ConnectionGeneration),
				new CanonicalBoundaryPeerTarget(
					second.PlayerId,
					second.Connection,
					second.ConnectionGeneration),
			];
			return barrierStarted
			       && generation > 0
			       && plan.IsValid
			       && admission.Accepted;
		}

		private static MultiplayerPlayer AddDisconnectedPeer(
			ulong clientId,
			ClientReadyState readyState,
			bool verified)
		{
			var player = new MultiplayerPlayer(clientId)
			{
				ProtocolVerified = verified,
				readyState = readyState,
			};
			MultiplayerSession.ConnectedPlayers.Add(clientId, player);
			return player;
		}

		private static DeterministicCommandPacket CreateMarker()
		{
			var pause = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Paused,
				SpeedChangePacket.BarrierTransition.Pause);
			var command = new DeterministicCommand(
				tick: 11,
				sequence: 7,
				senderId: MultiplayerSession.HostUserID,
				packetId: PacketRegistry.GetPacketId(pause),
				payload: pause.SerializeToByteArray(),
				controlOnly: false);
			return new DeterministicCommandPacket(command);
		}

		private static DeterministicCommandPacket CreateMarker(
			CanonicalJoinPointPlan plan)
		{
			var pause = new SpeedChangePacket(
				SpeedChangePacket.SpeedState.Paused,
				SpeedChangePacket.BarrierTransition.CanonicalCut,
				plan);
			var command = new DeterministicCommand(
				tick: plan.CutTick,
				sequence: plan.CutSequence,
				senderId: MultiplayerSession.HostUserID,
				packetId: PacketRegistry.GetPacketId(pause),
				payload: pause.SerializeToByteArray(),
				controlOnly: false);
			return new DeterministicCommandPacket(command);
		}

		private static DeterministicTickPacket Opinion(
			long tick, ulong commandSequence)
			=> new()
			{
				Tick = tick,
				CommandSequence = commandSequence,
				RandomStateHash = 0x45UL,
				DeltaTime =
					DeterministicSimulation.ProtocolSimulationDeltaTime,
				StateHashes = null,
			};
	}
}
#endif
