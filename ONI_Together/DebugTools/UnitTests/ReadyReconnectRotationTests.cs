#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using ONI_Together.Misc.World;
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
	public static class ReadyReconnectRotationTests
	{
		private static readonly TimeSpan ConcurrentWait =
			TimeSpan.FromSeconds(5);

		private interface IReloadOfferTestSender
		{
			void ClearPackets();
		}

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

		private sealed class ReloadOfferObserverSender :
			TransportPacketSender, IReloadOfferTestSender
		{
			internal readonly List<IPacket> Packets = new();
			internal Func<object, IPacket, bool> Observe;
			internal bool FailReloadOfferEnqueue;

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode =
					PacketSendMode.ReliableImmediate)
			{
				Packets.Add(packet.Packet);
				bool observed = Observe?.Invoke(
					connection, packet.Packet) ?? true;
				return observed && !FailReloadOfferEnqueue;
			}

			public void ClearPackets() => Packets.Clear();
		}

		private sealed class BlockingReloadOfferSender :
			TransportPacketSender, IDisposable, IReloadOfferTestSender
		{
			internal readonly ManualResetEventSlim TransportEntered = new(false);
			internal readonly ManualResetEventSlim ReleaseTransport = new(false);
			internal bool BlockReloadOffer;
			private int _reloadOfferSendCount;

			internal int ReloadOfferSendCount => Volatile.Read(
				ref _reloadOfferSendCount);

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode =
					PacketSendMode.ReliableImmediate)
			{
				if (packet.Packet is not ClientReadyStatusPacket offer
				    || offer.Status != ClientReadyState.ReloadRequired)
					return true;
				Interlocked.Increment(ref _reloadOfferSendCount);
				TransportEntered.Set();
				return !BlockReloadOffer
					|| ReleaseTransport.Wait(ConcurrentWait);
			}

			public void Dispose()
			{
				ReleaseTransport.Set();
				TransportEntered.Dispose();
				ReleaseTransport.Dispose();
			}

			public void ClearPackets()
			{
				Interlocked.Exchange(ref _reloadOfferSendCount, 0);
				TransportEntered.Reset();
				ReleaseTransport.Reset();
			}
		}

		[UnitTest(
			name: "Canonical reconnect publishes ReloadRequired intent before O-release",
			category: "Sync")]
		public static UnitTestResult
			ReloadRequiredIntentMustBePublishedBeforeOrderGateRelease()
		{
			MethodInfo rebind = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager.TryRebindCanonicalReloadPeer),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo orderGate = typeof(ReliableSyncBacklog).GetMethod(
				nameof(ReliableSyncBacklog.WithCanonicalOrderGate),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo sendOffer = typeof(PacketSender).GetMethod(
				nameof(PacketSender.SendCanonicalReloadLeaseOffer),
				BindingFlags.Static | BindingFlags.NonPublic);
			if (rebind == null || orderGate == null || sendOffer == null)
				return UnitTestResult.Fail(
					"Could not resolve the canonical reconnect publication seam");

			IReadOnlyList<ReflectedIlInstruction> outer =
				ReflectionExecutionGraph.ReadInstructions(rebind);
			bool gateOwnsIntent =
				Calls(outer, orderGate)
				&& !Calls(outer, sendOffer)
				&& typeof(ReadyManager).GetNestedTypes(
					BindingFlags.NonPublic)
					.SelectMany(type => type.GetMethods(
						BindingFlags.Instance | BindingFlags.Static
						| BindingFlags.NonPublic))
					.Any(candidate => candidate.Name.Contains(
						nameof(ReadyManager.TryRebindCanonicalReloadPeer))
						&& Calls(
							ReflectionExecutionGraph.ReadInstructions(candidate),
							sendOffer));

			return gateOwnsIntent
				? UnitTestResult.Pass(
					"The canonical order gate owns ReloadRequired intent publication, so an O-release observer can see either the old tuple or the full new binding, backlog, proof, and offer intent")
				: UnitTestResult.Fail(
					"Canonical reconnect rotates binding/backlog before its ReloadRequired intent is registered at O-release");
		}

		[UnitTest(
			name: "Canonical same-peer reconnect observes a complete rotated tuple",
			category: "Sync")]
		public static UnitTestResult
			SameLogicalPeerRotationPublishesCompleteTuple()
			=> RunCanonicalRotation(
				sameLogicalPeer: true,
				failReloadOfferEnqueue: false,
				out string detail)
				? UnitTestResult.Pass(
					"A same-id reconnect exposed the exact new connection, canonical backlog receipt, and ReloadRequired intent together")
				: UnitTestResult.Fail(detail);

		[UnitTest(
			name: "Canonical new-peer reconnect observes a complete rotated tuple",
			category: "Sync")]
		public static UnitTestResult
			NewPeerIdentityRotationPublishesCompleteTuple()
			=> RunCanonicalRotation(
				sameLogicalPeer: false,
				failReloadOfferEnqueue: false,
				out string detail)
				? UnitTestResult.Pass(
					"A new-id reconnect exposed the exact new binding, backlog owner, receipt proof, and ReloadRequired intent together")
				: UnitTestResult.Fail(detail);

		[UnitTest(
			name: "Canonical ReloadRequired enqueue failure fences its exact generation",
			category: "Sync")]
		public static UnitTestResult
			ReloadOfferEnqueueFailureCannotPromoteReadyTailOrHandoff()
			=> RunCanonicalRotation(
				sameLogicalPeer: false,
				failReloadOfferEnqueue: true,
				out string detail)
				? UnitTestResult.Pass(
					"A rejected offer enqueue still recorded its intent, then terminally fenced the exact generation without Ready, tail, or handoff promotion")
				: UnitTestResult.Fail(detail);

		[UnitTest(
			name: "Committed ReloadRequired offer is sent at most once across reentrant delivery",
			category: "Sync")]
		public static UnitTestResult
			CommittedReloadOfferReentrantDeliverySendsAtMostOnce()
		{
			return WithStagedCanonicalReloadOffer((sender, peer, plan) =>
			{
				bool reentered = false;
				bool nestedDelivered = false;
				sender.Observe = (_, packet) =>
				{
					if (!reentered
					    && packet is ClientReadyStatusPacket offer
					    && offer.Status == ClientReadyState.ReloadRequired)
					{
						reentered = true;
						nestedDelivered = ReadyManager
							.TryDeliverStagedCanonicalPeerReloadOffer(
								peer.PlayerId,
								plan,
								peer.ConnectionGeneration);
					}
					return true;
				};

				bool outerDelivered = ReadyManager
					.TryDeliverStagedCanonicalPeerReloadOffer(
						peer.PlayerId, plan, peer.ConnectionGeneration);
				int offerSends = sender.Packets.Count(packet =>
					packet is ClientReadyStatusPacket offer
					&& offer.Status == ClientReadyState.ReloadRequired);
				return outerDelivered && reentered
				       && offerSends == 1
					? UnitTestResult.Pass(
						"One committed ReloadRequired intent allowed only one transport send even when SendPacket reentered delivery")
					: UnitTestResult.Fail(
						"Committed ReloadRequired offer was sent more than once "
						+ $"during reentrant delivery: outer={outerDelivered},"
						+ $"reentered={reentered},nested={nestedDelivered},"
						+ $"transportSends={offerSends}");
			});
		}

		[UnitTest(
			name: "Stale committed ReloadRequired claimant cannot send",
			category: "Sync")]
		public static UnitTestResult
			StaleCommittedReloadOfferClaimantCannotSend()
		{
			return WithStagedCanonicalReloadOffer((sender, peer, plan) =>
			{
				long claimedGeneration = peer.ConnectionGeneration;
				peer.BeginConnection(new object());
				bool delivered = ReadyManager
					.TryDeliverStagedCanonicalPeerReloadOffer(
						peer.PlayerId, plan, claimedGeneration);
				int offerSends = sender.Packets.Count(packet =>
					packet is ClientReadyStatusPacket offer
					&& offer.Status == ClientReadyState.ReloadRequired);
				return !delivered && offerSends == 0
					? UnitTestResult.Pass(
						"A connection-generation stale claimant was rejected before the ReloadRequired transport call")
					: UnitTestResult.Fail(
						"A stale ReloadRequired claimant reached transport: "
						+ $"delivered={delivered},claimed={claimedGeneration},"
						+ $"current={peer.ConnectionGeneration},"
						+ $"transportSends={offerSends}");
			});
		}

		[UnitTest(
			name: "Failed committed ReloadRequired offer cannot retry old claimant",
			category: "Sync")]
		public static UnitTestResult
			FailedCommittedReloadOfferCannotRetryOldClaimant()
		{
			return WithStagedCanonicalReloadOffer((sender, peer, plan) =>
			{
				sender.FailReloadOfferEnqueue = true;
				bool firstDelivery = ReadyManager
					.TryDeliverStagedCanonicalPeerReloadOffer(
						peer.PlayerId, plan, peer.ConnectionGeneration);
				WorldLoadLifecycleStatus afterFailure =
					WorldLoadLifecycleFence.Current;
				sender.FailReloadOfferEnqueue = false;
				bool retryDelivery = ReadyManager
					.TryDeliverStagedCanonicalPeerReloadOffer(
						peer.PlayerId, plan, peer.ConnectionGeneration);
				int offerSends = sender.Packets.Count(packet =>
					packet is ClientReadyStatusPacket offer
					&& offer.Status == ClientReadyState.ReloadRequired);
				bool fenced = afterFailure.Phase == WorldLoadLifecyclePhase.Failed
					&& afterFailure.SnapshotGeneration == plan.Generation
					&& afterFailure.RequiresTeardown;
				return !firstDelivery && fenced && !retryDelivery
				       && offerSends == 1
					? UnitTestResult.Pass(
						"A failed committed ReloadRequired send fenced its generation and rejected the old claimant retry")
					: UnitTestResult.Fail(
						"Failed ReloadRequired send left an old claimant retryable: "
						+ $"first={firstDelivery},fenced={fenced},"
						+ $"retry={retryDelivery},transportSends={offerSends}");
			});
		}

		[UnitTest(
			name: "Send-gate rollback cancels a committed ReloadRequired claimant before transport",
			category: "Sync")]
		public static UnitTestResult
			SendGateRollbackLinearizesBeforeReloadOfferTransport()
		{
			using var sender = new BlockingReloadOfferSender();
			return WithStagedCanonicalReloadOffer(sender,
				(activeSender, peer, plan) =>
				{
					using var claimantStarted = new ManualResetEventSlim(false);
					using var claimantCompleted = new ManualResetEventSlim(false);
					bool delivered = true;
					var claimant = new Thread(() =>
					{
						claimantStarted.Set();
						delivered = ReadyManager
							.TryDeliverStagedCanonicalPeerReloadOffer(
								peer.PlayerId,
								plan,
								peer.ConnectionGeneration);
						claimantCompleted.Set();
					});
					bool started = false;
					bool invalidated = false;
					try
					{
						PacketSender.WithCanonicalReloadOfferSendGateForTests(
							() =>
							{
								claimant.Start();
								started = claimantStarted.Wait(ConcurrentWait);
								invalidated = started
									&& ReadyManager.RollbackCanonicalReloadGeneration(
										plan.Generation);
							});
						bool completed = claimantCompleted.Wait(ConcurrentWait)
							&& claimant.Join(ConcurrentWait);
						return started && invalidated && completed
						       && !delivered
						       && activeSender.ReloadOfferSendCount == 0
							? UnitTestResult.Pass(
								"Rollback completed under the delivery SendGate before the old claimant could enter transport")
							: UnitTestResult.Fail(
								"Rollback did not linearize before old ReloadRequired transport: "
								+ $"started={started},invalidated={invalidated},"
								+ $"completed={completed},delivered={delivered},"
								+ $"transportSends={activeSender.ReloadOfferSendCount}");
					}
					finally
					{
						activeSender.ReleaseTransport.Set();
						if (claimant.IsAlive)
							claimant.Join(ConcurrentWait);
					}
				});
		}

		[UnitTest(
			name: "ReloadRequired transport holds SendGate through rollback linearization",
			category: "Sync")]
		public static UnitTestResult
			ReloadOfferTransportLinearizesBeforeRollback()
		{
			using var sender = new BlockingReloadOfferSender
			{
				BlockReloadOffer = true,
			};
			return WithStagedCanonicalReloadOffer(sender,
				(activeSender, peer, plan) =>
				{
					using var claimantCompleted = new ManualResetEventSlim(false);
					using var invalidatorStarted = new ManualResetEventSlim(false);
					using var invalidatorCompleted = new ManualResetEventSlim(false);
					bool delivered = false;
					bool invalidated = false;
					var claimant = new Thread(() =>
					{
						delivered = ReadyManager
							.TryDeliverStagedCanonicalPeerReloadOffer(
								peer.PlayerId,
								plan,
								peer.ConnectionGeneration);
						claimantCompleted.Set();
					});
					Thread invalidator = null;
					try
					{
						claimant.Start();
						if (!activeSender.TransportEntered.Wait(ConcurrentWait))
							return UnitTestResult.Fail(
								"Old ReloadRequired claimant never reached blocking transport");
						invalidator = new Thread(() =>
						{
							invalidatorStarted.Set();
							invalidated = ReadyManager
								.RollbackCanonicalReloadGeneration(plan.Generation);
							invalidatorCompleted.Set();
						});
						invalidator.Start();
						bool invalidatorEntered = invalidatorStarted.Wait(
							ConcurrentWait);
						bool blockedBeforeRelease = invalidatorEntered
							&& !invalidatorCompleted.IsSet;
						activeSender.ReleaseTransport.Set();
						bool claimantFinished = claimantCompleted.Wait(ConcurrentWait)
							&& claimant.Join(ConcurrentWait);
						bool invalidatorFinished = invalidatorCompleted.Wait(
							ConcurrentWait)
							&& invalidator.Join(ConcurrentWait);
						return blockedBeforeRelease && claimantFinished
						       && invalidatorFinished && delivered && invalidated
						       && activeSender.ReloadOfferSendCount == 1
							? UnitTestResult.Pass(
								"The actual ReloadRequired transport completed before rollback acquired the same SendGate")
							: UnitTestResult.Fail(
								"Rollback interleaved with ReloadRequired authorization-to-transport: "
								+ $"blocked={blockedBeforeRelease},"
								+ $"claimantFinished={claimantFinished},"
								+ $"invalidatorFinished={invalidatorFinished},"
								+ $"delivered={delivered},invalidated={invalidated},"
								+ $"transportSends={activeSender.ReloadOfferSendCount}");
					}
					finally
					{
						activeSender.ReleaseTransport.Set();
						if (claimant.IsAlive)
							claimant.Join(ConcurrentWait);
						if (invalidator?.IsAlive == true)
							invalidator.Join(ConcurrentWait);
					}
				});
		}

		[UnitTest(
			name: "LAN AwaitingAck reconnect rotates exact proof before token reuse",
			category: "Sync")]
		public static UnitTestResult
			LanAwaitingAckReconnectRotatesProofBeforeTokenReuse()
		{
			return WithHost(sender =>
			{
				if (!StageAwaitingReadyAck(
					    sender,
					    clientId: 2,
					    reconnectToken: 99,
					    out MultiplayerPlayer previous,
					    out long oldSnapshot,
					    out string failure))
					return UnitTestResult.Fail(failure);
				long oldConnection = previous.ConnectionGeneration;
				MultiplayerSession.ConnectedPlayers.Remove(
					previous.PlayerId);
				var reconnected = new MultiplayerPlayer(3);
				reconnected.BeginConnection(new object());
				reconnected.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					reconnected.PlayerId, reconnected);

				bool wrongPolicyRejectedWithoutMutation =
					ReadyManager.GetReconnectProofStatus(
						reconnected.PlayerId,
						reconnectToken: 99,
						requireSameCompletedClient: false)
					== ReconnectProofStatus.Completed
					&& !ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							reconnected.PlayerId,
							reconnectToken: 99,
							requireSameCompletedClient: true)
					&& ReadyManager.HasPendingReadyCommitForTests(
						previous.PlayerId)
					&& ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId)
					&& !ReliableSyncBacklog.HasClient(
						previous.PlayerId);
				bool rotated =
					wrongPolicyRejectedWithoutMutation
					&& ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							reconnected.PlayerId,
							reconnectToken: 99,
							requireSameCompletedClient: false)
					&& !ReadyManager.HasPendingReadyCommitForTests(
						previous.PlayerId)
					&& !ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId)
					&& !ReliableSyncBacklog.HasClient(
						previous.PlayerId)
					&& ReadyManager.GetReconnectProofStatus(
						reconnected.PlayerId,
						reconnectToken: 99,
						requireSameCompletedClient: false)
					== ReconnectProofStatus.Missing;
				bool oldAckRejected =
					!ReadyManager.AcknowledgeReadyAccepted(
						previous.PlayerId,
						oldConnection,
						reconnectToken: 99,
						snapshotGeneration: oldSnapshot);
				bool tokenReused =
					rotated
					&& StageAwaitingReadyAck(
						sender,
						reconnected.PlayerId,
						reconnectToken: 99,
						out _,
						out long newSnapshot,
						out failure)
					&& newSnapshot > oldSnapshot
					&& ReadyManager.HasPendingReadyCommitForTests(
						reconnected.PlayerId);

				return wrongPolicyRejectedWithoutMutation
				       && rotated
				       && oldAckRejected
				       && tokenReused
					? UnitTestResult.Pass(
						"LAN id change retires the exact AwaitingAck tuple before the same token starts an isolated snapshot")
					: UnitTestResult.Fail(
						$"LAN Ready proof rotation drifted: policy="
						+ $"{wrongPolicyRejectedWithoutMutation},"
						+ $"rotated={rotated},oldAck={oldAckRejected},"
						+ $"reuse={tokenReused},detail={failure}");
			});
		}

		[UnitTest(
			name: "Steam AwaitingAck reconnect rotates the old connection generation",
			category: "Sync")]
		public static UnitTestResult
			SteamAwaitingAckReconnectRotatesOldConnectionGeneration()
		{
			return WithHost(sender =>
			{
				if (!StageAwaitingReadyAck(
					    sender,
					    clientId: 2,
					    reconnectToken: 101,
					    out MultiplayerPlayer player,
					    out long snapshot,
					    out string failure))
					return UnitTestResult.Fail(failure);
				long oldConnection = player.ConnectionGeneration;
				player.BeginConnection(new object());
				long newConnection = player.ConnectionGeneration;

				bool classifiedCompleted =
					newConnection > oldConnection
					&& ReadyManager.GetReconnectProofStatus(
						player.PlayerId,
						reconnectToken: 101,
						requireSameCompletedClient: true)
					== ReconnectProofStatus.Completed;
				bool rotated =
					classifiedCompleted
					&& ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							player.PlayerId,
							reconnectToken: 101,
							requireSameCompletedClient: true)
					&& !ReadyManager.HasPendingReadyCommitForTests(
						player.PlayerId)
					&& !ReadyManager.HasActiveSyncBarrier;
				bool oldAckRejected =
					!ReadyManager.AcknowledgeReadyAccepted(
						player.PlayerId,
						oldConnection,
						reconnectToken: 101,
						snapshotGeneration: snapshot);

				return classifiedCompleted && rotated && oldAckRejected
					? UnitTestResult.Pass(
						"Steam same-id reconnect authenticates with the old tuple, clears it, and rejects its late ACK")
					: UnitTestResult.Fail(
						$"Steam Ready proof rotation drifted: classified="
						+ $"{classifiedCompleted},rotated={rotated},"
						+ $"oldAck={oldAckRejected}");
			});
		}

		[UnitTest(
			name: "Replay-in-progress reconnect cancels ownership before fresh restart",
			category: "Sync")]
		public static UnitTestResult
			ReplayInProgressReconnectCancelsOwnershipBeforeFreshRestart()
		{
			return WithHost(sender =>
			{
				if (!StageReadyReplayPending(
					    sender,
					    clientId: 2,
					    reconnectToken: 151,
					    out MultiplayerPlayer previous,
					    out long oldSnapshot,
					    out string failure))
					return UnitTestResult.Fail(failure);
				MultiplayerSession.ConnectedPlayers.Remove(
					previous.PlayerId);
				var reconnected = new MultiplayerPlayer(3);
				reconnected.BeginConnection(new object());
				reconnected.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					reconnected.PlayerId, reconnected);

				bool rejectedWithoutTransfer =
					!ReadyManager.TransferSyncBarrierClient(
						previous.PlayerId,
						reconnected.PlayerId,
						reconnectToken: 151)
					&& ReadyManager.HasPendingReadyCommitForTests(
						previous.PlayerId)
					&& ReliableSyncBacklog.IsReplaying(
						previous.PlayerId)
					&& ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId);
				bool rotated =
					rejectedWithoutTransfer
					&& ReadyManager
						.TryPrepareFreshSnapshotAfterDeniedTransfer(
							previous.PlayerId,
							reconnected.PlayerId,
							reconnectToken: 151)
					&& !ReadyManager.HasPendingReadyCommitForTests(
						previous.PlayerId)
					&& !ReliableSyncBacklog.HasClient(
						previous.PlayerId)
					&& !ReadyManager.IsClientInSyncBarrier(
						previous.PlayerId);
				long newSnapshot = 0;
				bool freshRestart =
					rotated
					&& ReadyManager.TryBeginSyncBarrier(
						reconnected,
						SpeedChangePacket.SpeedState.Paused,
						_ => false)
					&& ReadyManager.BeginSnapshotEpoch(
						reconnected.PlayerId, out newSnapshot)
					&& newSnapshot > oldSnapshot
					&& ReadyManager.SetPlayerReadyState(
						reconnected,
						ClientReadyState.Loading,
						reconnectToken: 151,
						snapshotGeneration: newSnapshot);

				return rejectedWithoutTransfer && rotated && freshRestart
					? UnitTestResult.Pass(
						"In-progress replay ownership never moves identities; exact token cleanup precedes an isolated new snapshot")
					: UnitTestResult.Fail(
						$"Replay-in-progress reconnect drifted: rejected="
						+ $"{rejectedWithoutTransfer},rotated={rotated},"
						+ $"fresh={freshRestart}");
			});
		}

		[UnitTest(
			name: "Finalized reconnect tombstone rotates by LAN and Steam identity policy",
			category: "Sync")]
		public static UnitTestResult
			FinalizedReconnectTombstoneRotatesByIdentityPolicy()
		{
			return WithHost(_ =>
			{
				CompletedReadyProofLedger ledger = Ledger();
				System.DateTime now = System.DateTime.UtcNow;
				var lanClient = new MultiplayerPlayer(20);
				lanClient.BeginConnection(new object());
				lanClient.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					lanClient.PlayerId, lanClient);
				bool lanArranged =
					ledger.Record(10, 202, 7, 3, now)
					&& ledger.Finalize(10, 202, 7, 3);
				bool lanPolicyRejectedWithoutMutation =
					lanArranged
					&& !ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							lanClient.PlayerId,
							reconnectToken: 202,
							requireSameCompletedClient: true)
					&& ledger.IsFinalized(10, 202, 7, 3);
				bool lanRotated =
					lanPolicyRejectedWithoutMutation
					&& ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							lanClient.PlayerId,
							reconnectToken: 202,
							requireSameCompletedClient: false)
					&& ledger.Record(
						lanClient.PlayerId,
						reconnectToken: 202,
						snapshotGeneration: 8,
						connectionGeneration:
							lanClient.ConnectionGeneration,
						completedAtUtc: now.AddSeconds(1));

				ReadyManager.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				var steamClient = new MultiplayerPlayer(30);
				steamClient.BeginConnection(new object());
				steamClient.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					steamClient.PlayerId, steamClient);
				ledger = Ledger();
				bool steamRotated =
					ledger.Record(30, 303, 9, 4, now)
					&& ledger.Finalize(30, 303, 9, 4)
					&& ReadyManager
						.TryPrepareFreshSnapshotFromCompletedProof(
							steamClient.PlayerId,
							reconnectToken: 303,
							requireSameCompletedClient: true)
					&& !ledger.AuthorizesReconnect(
						steamClient.PlayerId,
						reconnectToken: 303,
						requireSameClient: true);

				return lanPolicyRejectedWithoutMutation
				       && lanRotated
				       && steamRotated
					? UnitTestResult.Pass(
						"Finalized tombstones rotate once under bearer LAN and same-id Steam policy, then permit exact token reuse")
					: UnitTestResult.Fail(
						$"Finalized proof rotation drifted: policy="
						+ $"{lanPolicyRejectedWithoutMutation},"
						+ $"lan={lanRotated},steam={steamRotated}");
			});
		}

		private static UnitTestResult WithStagedCanonicalReloadOffer(
			Func<ReloadOfferObserverSender, MultiplayerPlayer,
				CanonicalJoinPointPlan, UnitTestResult> run)
			=> WithStagedCanonicalReloadOffer(
				new ReloadOfferObserverSender(), run);

		private static UnitTestResult WithStagedCanonicalReloadOffer<TSender>(
			TSender sender,
			Func<TSender, MultiplayerPlayer,
				CanonicalJoinPointPlan, UnitTestResult> run)
			where TSender : TransportPacketSender, IReloadOfferTestSender
		{
			const ulong peerId = 241;
			const ulong joiningPeerId = 242;
			const long canonicalGeneration = 81;
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			TransportServer originalServer = NetworkConfig.TransportServer;
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			WorldLoadReloadDependency originalDependencies =
				WorldLoadSymmetricReloadDependencies.Installed;
			try
			{
				NetworkConfig.TransportPacketSender = sender;
				NetworkConfig.TransportServer = null;
				PacketSender.ResetSessionState();
				ReadyManager.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ClearWorldLoadLifecycle();
				WorldLoadSymmetricReloadDependencies.ResetForTests();
				WorldLoadSymmetricReloadDependencies.MarkInstalled(
					WorldLoadReloadDependency.All);
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				PacketRegistry.TryRegister(typeof(DeterministicTickPacket));
				PacketRegistry.TryRegister(typeof(ClientReadyStatusPacket));

				CanonicalJoinPointPlan plan = new(
					canonicalGeneration,
					830,
					81,
					2000,
					ProtocolCompatibility.CurrentProtocolVersion,
					ProtocolCompatibility.GameBuild);
				var peer = new MultiplayerPlayer(peerId);
				peer.BeginConnection(new object());
				peer.ProtocolVerified = true;
				var joiningPeer = new MultiplayerPlayer(joiningPeerId);
				joiningPeer.BeginConnection(new object());
				joiningPeer.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(peerId, peer);
				MultiplayerSession.ConnectedPlayers.Add(
					joiningPeerId, joiningPeer);

				bool prepared = ArrangePublishedReady(plan, peerId)
					&& ArrangeHostReloadLifecycle(plan.Generation)
					&& ReadyManager.TryBeginSyncBarrier(
						joiningPeer,
						SpeedChangePacket.SpeedState.Paused,
						plan.Generation,
						requiresNewCut: true);
				if (prepared)
					ReliableSyncBacklog.Begin(joiningPeerId);
				bool committed = prepared
					&& ReadyManager.TryStageCanonicalPeerReloadOffer(
						peerId, plan, peer.ConnectionGeneration)
					&& ReadyManager.TryCommitCanonicalPeerReloadIntent(
						peerId, plan, peer.ConnectionGeneration);
				if (!committed)
					return UnitTestResult.Fail(
						"Could not prepare one committed ReloadRequired intent "
						+ $"for delivery race coverage: prepared={prepared},"
						+ $"peerGeneration={peer.ConnectionGeneration}");
				sender.ClearPackets();
				return run(sender, peer, plan);
			}
			finally
			{
				ReadyManager.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ClearWorldLoadLifecycle();
				WorldLoadSymmetricReloadDependencies.ResetForTests();
				if (originalDependencies != WorldLoadReloadDependency.None)
					WorldLoadSymmetricReloadDependencies.MarkInstalled(
						originalDependencies);
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair
				         in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportServer = originalServer;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static bool RunCanonicalRotation(
			bool sameLogicalPeer,
			bool failReloadOfferEnqueue,
			out string detail)
		{
			const ulong oldPeerId = 211;
			const ulong replacementPeerId = 212;
			const ulong joiningPeerId = 213;
			const ulong reconnectToken = 0xC101;
			const ulong receiveCapability = 0xC201;
			const long observedHostGeneration = 501;
			const long canonicalGeneration = 61;
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			TransportServer originalServer =
				NetworkConfig.TransportServer;
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers = new Dictionary<ulong, MultiplayerPlayer>(
				MultiplayerSession.ConnectedPlayers);
			WorldLoadReloadDependency originalDependencies =
				WorldLoadSymmetricReloadDependencies.Installed;
			var sender = new ReloadOfferObserverSender
			{
				FailReloadOfferEnqueue = failReloadOfferEnqueue,
			};
			detail = string.Empty;
			try
			{
				NetworkConfig.TransportPacketSender = sender;
				NetworkConfig.TransportServer = null;
				PacketSender.ResetSessionState();
				ReadyManager.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ClearWorldLoadLifecycle();
				WorldLoadSymmetricReloadDependencies.ResetForTests();
				WorldLoadSymmetricReloadDependencies.MarkInstalled(
					WorldLoadReloadDependency.All);
				MultiplayerSession.ConnectedPlayers.Clear();
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.InSession = true;
				MultiplayerSession.HostUserID = 1;
				PacketRegistry.TryRegister(typeof(DeterministicTickPacket));
				PacketRegistry.TryRegister(typeof(ClientReadyStatusPacket));

				CanonicalJoinPointPlan plan = new(
					canonicalGeneration,
					730,
					71,
					1800,
					ProtocolCompatibility.CurrentProtocolVersion,
					ProtocolCompatibility.GameBuild);
				var oldPeer = new MultiplayerPlayer(oldPeerId);
				oldPeer.BeginConnection(new object());
				oldPeer.ProtocolVerified = true;
				oldPeer.readyState = ClientReadyState.Ready;
				var joiningPeer = new MultiplayerPlayer(joiningPeerId);
				joiningPeer.BeginConnection(new object());
				joiningPeer.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					oldPeerId, oldPeer);
				MultiplayerSession.ConnectedPlayers.Add(
					joiningPeerId, joiningPeer);

				bool prepared =
					ArrangePublishedReady(plan, oldPeerId)
					&& ArrangeHostReloadLifecycle(plan.Generation)
					&& ReadyManager.TryBeginSyncBarrier(
						joiningPeer,
						SpeedChangePacket.SpeedState.Paused,
						plan.Generation,
						requiresNewCut: true);
				if (prepared)
					ReliableSyncBacklog.Begin(joiningPeerId);
				bool oldAdmission =
					prepared
					&& ReadyManager.TryStageCanonicalPeerReloadOffer(
						oldPeerId,
						plan,
						oldPeer.ConnectionGeneration)
					&& ReadyManager.TryDeliverStagedCanonicalPeerReloadOffer(
						oldPeerId,
						plan,
						oldPeer.ConnectionGeneration)
					&& ReadyManager.RegisterCanonicalPeerReload(
						oldPeerId,
						plan.Generation,
						oldPeer.ConnectionGeneration);
				var key = new CanonicalPeerKey(
					oldPeerId,
					oldPeer.ConnectionGeneration,
					plan.Generation);
				ulong originalCapability = 0;
				ulong activePeer = 0;
				long activeConnection = 0;
				bool leaseReady = oldAdmission
					&& ReadyManager.TryGetCanonicalReloadLease(
						key,
						out originalCapability,
						out activePeer,
						out activeConnection)
					&& originalCapability != 0
					&& activePeer == oldPeerId
					&& activeConnection == oldPeer.ConnectionGeneration
					&& ReadyManager.AcceptCanonicalReloadLoading(
						oldPeer,
						new CanonicalReloadLoadingProof(
							originalCapability,
							key,
							reconnectToken,
							oldPeerId,
							oldPeer.ConnectionGeneration,
							Digest(0x41)),
						receiveCapability,
						observedHostGeneration);
				CanonicalTailReceipt receipt = default;
				ulong marker = 0;
				bool snapshotReady =
					TryEmptySnapshot(plan, out CanonicalJoinPointSnapshot snapshot)
					&& ReliableSyncBacklog.Begin(oldPeerId, snapshot)
					&& ReliableSyncBacklog.TryGetCanonicalTailHead(
						oldPeerId,
						out marker,
						out receipt)
					&& marker == plan.MarkerFrameOrdinal;
				if (!leaseReady || !snapshotReady)
				{
					detail = "Could not arrange canonical reconnect fixture: "
						+ $"prepared={prepared},admission={oldAdmission},"
						+ $"lease={leaseReady},snapshot={snapshotReady}";
					return false;
				}

				MultiplayerPlayer replacement = oldPeer;
				ulong replacementId = oldPeerId;
				if (sameLogicalPeer)
					replacement.BeginConnection(new object());
				else
				{
					MultiplayerSession.ConnectedPlayers.Remove(oldPeerId);
					replacementId = replacementPeerId;
					replacement = new MultiplayerPlayer(replacementId);
					replacement.BeginConnection(new object());
					replacement.ProtocolVerified = true;
					MultiplayerSession.ConnectedPlayers.Add(
						replacementId, replacement);
				}
				sender.Packets.Clear();
				bool fullTupleObserved = false;
				sender.Observe = (connection, packet) =>
				{
					if (packet is not ClientReadyStatusPacket offer
					    || offer.Status != ClientReadyState.ReloadRequired
					    || !offer.TryGetReloadLeaseOffer(
						    out CanonicalPeerKey offeredKey,
						    out CanonicalJoinPointPlan offeredPlan,
						    out ulong offeredCapability))
						return false;
					fullTupleObserved =
						ReferenceEquals(connection, replacement.Connection)
						&& offeredKey == key
						&& offeredPlan == plan
						&& ReadyManager.TryGetCanonicalReloadLease(
							key,
							out ulong activeCapability,
							out ulong currentPeer,
							out long currentConnection)
						&& activeCapability == offeredCapability
						&& currentPeer == replacementId
						&& currentConnection
						== replacement.ConnectionGeneration
						&& ReliableSyncBacklog.HasClient(replacementId)
						&& ReliableSyncBacklog.TryGetCanonicalTailHead(
							replacementId,
							out ulong observedMarker,
							out CanonicalTailReceipt observedReceipt)
						&& observedMarker == plan.MarkerFrameOrdinal
						&& observedReceipt == receipt;
					return true;
				};
				bool rotated = ReadyManager.TryRebindCanonicalReloadPeer(
					key,
					originalCapability,
					reconnectToken,
					replacementId,
					replacement.ConnectionGeneration,
					receiveCapability + 1,
					observedHostGeneration + 1,
					receipt,
					out ulong replacementCapability);

				bool exactOfferIntent = sender.Packets.Count == 1
					&& sender.Packets[0] is ClientReadyStatusPacket offer
					&& offer.Status == ClientReadyState.ReloadRequired;
				if (!failReloadOfferEnqueue)
				{
					bool exactOwnership =
						(!sameLogicalPeer
							? !ReliableSyncBacklog.HasClient(oldPeerId)
							: ReliableSyncBacklog.HasClient(oldPeerId))
						&& replacement.readyState == ClientReadyState.Loading;
					detail = "Canonical reconnect tuple drifted: "
						+ $"rotated={rotated},capability={replacementCapability},"
						+ $"observed={fullTupleObserved},offer={exactOfferIntent},"
						+ $"ownership={exactOwnership}";
					return rotated && replacementCapability != 0
					       && fullTupleObserved && exactOfferIntent
					       && exactOwnership;
				}

				WorldLoadLifecycleStatus lifecycle =
					WorldLoadLifecycleFence.Current;
				bool fencedWithoutPromotion =
					!rotated
					&& replacementCapability == 0
					&& lifecycle.Phase == WorldLoadLifecyclePhase.Failed
					&& lifecycle.SnapshotGeneration == plan.Generation
					&& lifecycle.RequiresTeardown
					&& replacement.readyState != ClientReadyState.Ready
					&& !ReadyManager.HasPendingReadyCommitForTests(
						replacementId)
					&& !ReadyManager.BeginCanonicalTailReplay(
						replacement, reconnectToken, plan.Generation)
					&& !ReadyManager.RecordBarrierRestoreApplied();
				detail = "ReloadRequired enqueue failure did not fence "
					+ $"the exact generation: intent={exactOfferIntent},"
					+ $"observed={fullTupleObserved},fenced="
					+ $"{fencedWithoutPromotion},phase={lifecycle.Phase}";
				return exactOfferIntent && fullTupleObserved
				       && fencedWithoutPromotion;
			}
			finally
			{
				ReadyManager.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ClearWorldLoadLifecycle();
				WorldLoadSymmetricReloadDependencies.ResetForTests();
				if (originalDependencies != WorldLoadReloadDependency.None)
					WorldLoadSymmetricReloadDependencies.MarkInstalled(
						originalDependencies);
				PacketSender.ResetSessionState();
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair
				         in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				MultiplayerSession.HostUserID = originalHostId;
				NetworkConfig.TransportServer = originalServer;
				NetworkConfig.TransportPacketSender = originalSender;
			}
		}

		private static bool ArrangePublishedReady(
			CanonicalJoinPointPlan plan, ulong joinerId)
		{
			CanonicalJoinPointAdmission admission =
				CanonicalJoinPointCoordinator.PlanOrAttachForTests(
					joinerId, symmetricReloadSupported: true, plan);
			if (!admission.Accepted
			    || !CanonicalJoinPointCoordinator.TryArmPublishedCutForTests(
				    plan.Generation,
				    new Dictionary<ulong, long>())
			    || !CanonicalJoinPointCoordinator.TryObserveMarkerExecution(
				    plan.Generation, plan.CutTick, plan.CutSequence, out _)
			    || !CanonicalJoinPointCoordinator
				    .TryCompleteBoundaryOpinionBroadcast(
					    plan.Generation,
					    plan.CutTick,
					    plan.CutSequence,
					    allSent: true,
					    out _)
			    || !CanonicalJoinPointCoordinator
				    .TryCaptureObservedBoundaryAfterTickForTests(
					    plan.CutTick,
					    plan.CutSequence,
					    () => Protocol12DeterministicFixture.CreateBaseline(
						    tick: plan.CutTick,
						    elapsedSimulationTime: 1.25,
						    commandSequence: plan.CutSequence),
					    (_, _) => ("ready-reconnect.sav", new byte[] { 1, 3, 5 }),
					    out _))
				return false;

			byte[] gridDigest = Enumerable.Repeat((byte)0x36, 32).ToArray();
			byte[] lifecycleDigest = Enumerable.Repeat((byte)0x63, 32).ToArray();
			return SnapshotGridSeal.TryCreate(
				       SnapshotGridSeal.CurrentSchemaVersion,
				       width: 2,
				       height: 2,
				       cellCount: 4,
				       validCellCount: 4,
				       gridDigest,
				       out SnapshotGridSeal grid)
			       && NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				       NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
				       entryCount: 1,
				       liveCount: 1,
				       tombstoneCount: 0,
				       revisionCursor: 1,
				       lifecycleDigest,
				       out NetworkIdentityRegistry.LifecycleSeal lifecycle)
			       && CanonicalJoinPointCoordinator
				       .TryPublishPostReloadSealForTests(
					       plan.Generation,
					       new CanonicalPostReloadSeal(grid, lifecycle),
					       hostReloadCompleted: true,
					       out _);
		}

		private static bool ArrangeHostReloadLifecycle(long generation)
			=> WorldLoadLifecycleFence.TryBeginHostCanonicalReload(
				   generation, out WorldLoadLifecycleStatus loading, out _)
			   && WorldLoadLifecycleFence.TryRecordSuccessfulLoad(
				   WorldLoadRole.HostCanonicalReload,
				   generation,
				   generatedWorld: false,
				   out _,
				   out _)
			   && WorldLoadLifecycleFence.TryBeginWorldSpawnContinuation(
				   out _, out _)
			   && WorldLoadLifecycleFence.TryAdvanceCanonicalContinuation(
				   loading.OperationGeneration,
				   WorldLoadRole.HostCanonicalReload,
				   out _)
			   && WorldLoadLifecycleFence.Current.Phase
			   == WorldLoadLifecyclePhase.AwaitingReloadQuorum;

		private static bool TryEmptySnapshot(
			CanonicalJoinPointPlan plan,
			out CanonicalJoinPointSnapshot snapshot)
		{
			snapshot = null;
			if (!CanonicalJoinPointIdentity.TryCreate(
				    plan, Digest(0x11), Digest(0x51),
				    out CanonicalJoinPointIdentity identity))
				return false;
			snapshot = new CanonicalJoinPointSnapshot(
				identity,
				new CanonicalJournalPrefix(
					plan,
					plan.MarkerFrameOrdinal,
					Array.Empty<CanonicalAuthoritativeFrame>(),
					byteCount: 0,
					tailFrameCountAtCapture: 0,
					tailByteCountAtCapture: 0));
			return true;
		}

		private static void ClearWorldLoadLifecycle()
		{
			WorldLoadLifecycleStatus status = WorldLoadLifecycleFence.Current;
			if (status.IsActive)
				WorldLoadLifecycleFence.TryFailCurrent(
					"unit-test cleanup", out _);
			WorldLoadLifecycleFence.TryClearAfterNetworkTeardown(out _);
		}

		private static bool Calls(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			MethodBase target)
			=> instructions.Any(instruction =>
				instruction.Operand is MethodBase called
				&& ReflectionExecutionGraph.Same(called, target));

		private static byte[] Digest(byte seed)
			=> Enumerable.Range(
					0, CanonicalJoinPointIdentity.Sha256Length)
				.Select(index => unchecked((byte)(seed + index)))
				.ToArray();

		private static UnitTestResult WithHost(
			Func<RecordingSender, UnitTestResult> run)
		{
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers =
				new Dictionary<ulong, MultiplayerPlayer>(
					MultiplayerSession.ConnectedPlayers);
			var sender = new RecordingSender();
			try
			{
				ReadyManager.ResetSessionState();
				PacketSender.ResetSessionState();
				PacketRegistry.TryRegister(
					typeof(ReadyReplayCommitPacket));
				PacketRegistry.TryRegister(
					typeof(ReadyAcceptedPacket));
				NetworkConfig.TransportPacketSender = sender;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 1;
				MultiplayerSession.ConnectedPlayers.Clear();
				return run(sender);
			}
			finally
			{
				ReadyManager.ResetSessionState();
				PacketSender.ResetSessionState();
				NetworkConfig.TransportPacketSender = originalSender;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.ConnectedPlayers.Clear();
				foreach (KeyValuePair<ulong, MultiplayerPlayer> pair
				         in originalPlayers)
					MultiplayerSession.ConnectedPlayers.Add(
						pair.Key, pair.Value);
			}
		}

		private static bool StageAwaitingReadyAck(
			RecordingSender sender,
			ulong clientId,
			ulong reconnectToken,
			out MultiplayerPlayer player,
			out long snapshotGeneration,
			out string failure)
			=> StageReadyReplay(
				sender,
				clientId,
				reconnectToken,
				acceptApplied: true,
				out player,
				out snapshotGeneration,
				out failure);

		private static bool StageReadyReplayPending(
			RecordingSender sender,
			ulong clientId,
			ulong reconnectToken,
			out MultiplayerPlayer player,
			out long snapshotGeneration,
			out string failure)
			=> StageReadyReplay(
				sender,
				clientId,
				reconnectToken,
				acceptApplied: false,
				out player,
				out snapshotGeneration,
				out failure);

		private static bool StageReadyReplay(
			RecordingSender sender,
			ulong clientId,
			ulong reconnectToken,
			bool acceptApplied,
			out MultiplayerPlayer player,
			out long snapshotGeneration,
			out string failure)
		{
			sender.Packets.Clear();
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(
				    clientId, out player))
			{
				player = new MultiplayerPlayer(clientId);
				player.BeginConnection(new object());
				player.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					clientId, player);
			}
			snapshotGeneration = 0;
			failure = string.Empty;
			if (!ReadyManager.TryBeginSyncBarrier(
				    player,
				    SpeedChangePacket.SpeedState.Paused,
				    _ => false)
			    || !ReadyManager.BeginSnapshotEpoch(
				    clientId, out snapshotGeneration)
			    || !ReadyManager.SetPlayerReadyState(
				    player,
				    ClientReadyState.Loading,
				    reconnectToken,
				    snapshotGeneration))
			{
				failure = "Could not arrange the loading barrier";
				return false;
			}
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture
					.CreateRegistrationCommitment(
						"synthetic:ready-reconnect-rotation|.|"
						+ "state-machine|Fixture");
			if (!ReadyManager.TryBeginWorldBaseline(
				    clientId, snapshotGeneration)
			    || !ReadyManager.RecordExpectedRegistrationCommitment(
				    clientId, snapshotGeneration, commitment)
			    || !ReadyManager.MarkWorldDataComplete(
				    clientId, snapshotGeneration)
			    || !ReadyManager.RecordClientReadyCommitProof(
				    clientId,
				    snapshotGeneration,
				    new ClientReadyCommitProof(
					    snapshotGeneration, commitment))
			    || !ReadyManager.SetPlayerReadyState(
				    player,
				    ClientReadyState.Ready,
				    reconnectToken,
				    snapshotGeneration))
			{
				failure =
					"Could not arrange the exact Ready replay proof";
				return false;
			}

			ReadyReplayCommitPacket commit = null;
			foreach (IPacket packet in sender.Packets)
			{
				if (packet is ReadyReplayCommitPacket candidate)
				{
					commit = candidate;
					break;
				}
			}
			if (commit == null
			    || acceptApplied
			    && !ReadyManager.AcceptReadyReplayApplied(
				    clientId,
				    player.ConnectionGeneration,
				    commit.Proof)
			    || !ReadyManager.HasPendingReadyCommitForTests(
				    clientId)
			    || !acceptApplied
			    && !ReliableSyncBacklog.IsReplaying(clientId))
			{
				failure =
					acceptApplied
						? "Ready replay did not reach AwaitingAck"
						: "Ready replay did not retain its in-progress pending state";
				return false;
			}
			return true;
		}

		private static CompletedReadyProofLedger Ledger()
		{
			FieldInfo field = typeof(ReadyManager).GetField(
				"_completedReadyProofs",
				BindingFlags.Static | BindingFlags.NonPublic);
			return (CompletedReadyProofLedger)field.GetValue(null);
		}
	}
}
#endif
