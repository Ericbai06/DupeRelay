#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
	internal static class CanonicalJoinPointRotationTests
	{
		private sealed class RotationRecordingSender :
			TransportPacketSender
		{
			internal readonly List<(object Connection, IPacket Packet)>
				Records = new();

			public override bool SendPacket(
				object connection,
				SerializedPacket packet,
				PacketSendMode sendMode =
					PacketSendMode.ReliableImmediate)
			{
				Records.Add((connection, packet.Packet));
				return true;
			}
		}

		[UnitTest(
			name: "Canonical peer rotation is atomic with authority broadcast",
			category: "Determinism")]
		internal static UnitTestResult
			ReconnectRotationMovesBarrierBacklogAndTypedOfferAtomically()
		{
			const ulong oldPeerId = 81;
			const ulong newPeerId = 82;
			const ulong joiningPeerId = 83;
			const ulong reconnectToken = 0xA701;
			const ulong clientReceiveCapability = 0xB701;
			const long observedHostConnectionGeneration = 700;
			TransportPacketSender originalSender =
				NetworkConfig.TransportPacketSender;
			TransportServer originalServer =
				NetworkConfig.TransportServer;
			bool originalHost =
				MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			ulong originalHostId = MultiplayerSession.HostUserID;
			var originalPlayers =
				new Dictionary<ulong, MultiplayerPlayer>(
					MultiplayerSession.ConnectedPlayers);
			WorldLoadReloadDependency originalDependencies =
				WorldLoadSymmetricReloadDependencies.Installed;
			var sender = new RotationRecordingSender();
			Task<(bool Rotated, ulong Capability)> rotationTask = null;
			Task broadcastTask = null;
			var rotationEntered = new ManualResetEventSlim(false);
			var broadcastEntered = new ManualResetEventSlim(false);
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
				PacketRegistry.TryRegister(
					typeof(DeterministicTickPacket));

				CanonicalJoinPointPlan plan = Plan(
					generation: 47,
					cutTick: 320,
					cutSequence: 73,
					markerFrameOrdinal: 1700);
				var oldPeer = new MultiplayerPlayer(oldPeerId);
				oldPeer.BeginConnection(new object());
				oldPeer.ProtocolVerified = true;
				oldPeer.readyState = ClientReadyState.Ready;
				var joiningPeer =
					new MultiplayerPlayer(joiningPeerId);
				joiningPeer.BeginConnection(new object());
				joiningPeer.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					oldPeerId, oldPeer);
				MultiplayerSession.ConnectedPlayers.Add(
					joiningPeerId, joiningPeer);

				bool coordinatorReady =
					ArrangePublishedReady(plan, oldPeerId);
				bool lifecycleReady =
					ArrangeHostReloadLifecycle(plan.Generation);
				bool cutBarrierReady =
					ReadyManager.TryBeginSyncBarrier(
						joiningPeer,
						SpeedChangePacket.SpeedState.Paused,
						plan.Generation,
						requiresNewCut: true);
				if (cutBarrierReady)
					ReliableSyncBacklog.Begin(joiningPeerId);
				bool oldLeaseReady =
					cutBarrierReady
					&& ReadyManager
						.TryStageCanonicalPeerReloadOffer(
							oldPeerId,
							plan,
							oldPeer.ConnectionGeneration)
					&& ReadyManager
						.TryDeliverStagedCanonicalPeerReloadOffer(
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
				bool leaseBound =
					oldLeaseReady
					&& ReadyManager.TryGetCanonicalReloadLease(
						key,
						out originalCapability,
						out ulong activeOldPeer,
						out long activeOldConnection)
					&& originalCapability != 0
					&& activeOldPeer == oldPeerId
					&& activeOldConnection
					== oldPeer.ConnectionGeneration;
				bool loadingAccepted =
					leaseBound
					&& ReadyManager.AcceptCanonicalReloadLoading(
						oldPeer,
						new CanonicalReloadLoadingProof(
							originalCapability,
							key,
							reconnectToken,
							oldPeerId,
							oldPeer.ConnectionGeneration,
							Digest(0x41)),
						clientReceiveCapability,
						observedHostConnectionGeneration);
				CanonicalTailReceipt receipt = default;
				bool snapshotReady =
					TryEmptySnapshot(
						plan,
						out CanonicalJoinPointSnapshot snapshot)
					&& ReliableSyncBacklog.Begin(
						oldPeerId, snapshot)
					&& ReliableSyncBacklog.TryGetCanonicalTailHead(
						oldPeerId,
						out ulong marker,
						out receipt)
					&& marker == plan.MarkerFrameOrdinal
					&& receipt
					== CanonicalTailCommitment.CreateGenesis(
						snapshot.Identity);
				if (!coordinatorReady
				    || !lifecycleReady
				    || !loadingAccepted
				    || !snapshotReady)
					return UnitTestResult.Fail(
						"Could not arrange the exact host lifecycle, "
						+ "canonical lease, and backlog before rotation: "
						+ $"coordinator={coordinatorReady},lifecycle="
						+ $"{lifecycleReady},cut={cutBarrierReady},"
						+ $"lease={leaseBound},loading={loadingAccepted},"
						+ $"snapshot={snapshotReady}");

				sender.Records.Clear();
				MultiplayerSession.ConnectedPlayers.Remove(
					oldPeerId);
				var newPeer = new MultiplayerPlayer(newPeerId);
				newPeer.BeginConnection(new object());
				newPeer.ProtocolVerified = true;
				MultiplayerSession.ConnectedPlayers.Add(
					newPeerId, newPeer);
				var opinion = new DeterministicTickPacket
				{
					Tick = plan.CutTick + 1,
					CommandSequence = plan.CutSequence,
					RandomStateHash = 0xC701,
					DeltaTime = DeterministicSimulation
						.ProtocolSimulationDeltaTime,
				};

				bool noMixedState =
					ReliableSyncBacklog.WithCanonicalOrderGate(
						() =>
						{
							rotationTask = Task.Run(() =>
							{
								rotationEntered.Set();
								bool rotated = ReadyManager
									.TryRebindCanonicalReloadPeer(
										key,
										originalCapability,
										reconnectToken,
										newPeerId,
										newPeer
											.ConnectionGeneration,
										clientReceiveCapability + 1,
										observedHostConnectionGeneration
										+ 1,
										receipt,
										out ulong replacement);
								return (rotated, replacement);
							});
							if (!rotationEntered.Wait(1000))
								return false;
							bool mixedObserved =
								SpinWait.SpinUntil(
									() => ReadyManager
										.TryGetCanonicalReloadLease(
											key,
											out _,
											out ulong activePeer,
											out _)
									      && activePeer
									      == newPeerId,
									250);
							bool stillOld =
								ReadyManager
									.TryGetCanonicalReloadLease(
										key,
										out ulong capability,
										out ulong activePeer,
										out long activeConnection)
								&& capability
								== originalCapability
								&& activePeer == oldPeerId
								&& activeConnection
								== oldPeer.ConnectionGeneration
								&& ReliableSyncBacklog
									.HasClient(oldPeerId)
								&& !ReliableSyncBacklog
									.HasClient(newPeerId);
							broadcastTask = Task.Run(() =>
							{
								broadcastEntered.Set();
								PacketSender.SendToAllClients(
									opinion,
									PacketSendMode.Reliable);
							});
							return broadcastEntered.Wait(1000)
							       && !mixedObserved
							       && stillOld
							       && !rotationTask.IsCompleted;
						});
				bool tasksCompleted =
					rotationTask != null
					&& broadcastTask != null
					&& Task.WaitAll(
						new Task[]
						{
							rotationTask,
							broadcastTask,
						},
						3000);
				(bool rotated, ulong replacementCapability) =
					tasksCompleted
						? rotationTask.Result
						: (false, 0UL);
				bool exactBinding =
					rotated
					&& replacementCapability != 0
					&& replacementCapability
					!= originalCapability
					&& ReadyManager.TryGetCanonicalReloadLease(
						key,
						out ulong currentCapability,
						out ulong currentPeer,
						out long currentConnection)
					&& currentCapability
					== replacementCapability
					&& currentPeer == newPeerId
					&& currentConnection
					== newPeer.ConnectionGeneration;
				bool exactBacklog =
					!ReliableSyncBacklog.HasClient(oldPeerId)
					&& ReliableSyncBacklog.HasClient(newPeerId)
					&& ReliableSyncBacklog
						.CanonicalGenerationForTests(newPeerId)
					== plan.Generation
					&& ReliableSyncBacklog
						.CanonicalThroughFrameOrdinalForTests(
							newPeerId)
					== plan.MarkerFrameOrdinal + 1
					&& ReliableSyncBacklog
						.CountForTests(newPeerId) == 1
					&& !ReliableSyncBacklog
						.IsOverflowedForTests(newPeerId);
				bool exactTypedOffer =
					sender.Records.Count == 1
					&& ReferenceEquals(
						sender.Records[0].Connection,
						newPeer.Connection)
					&& sender.Records[0].Packet
					is ClientReadyStatusPacket offer
					&& offer.Status
					== ClientReadyState.ReloadRequired
					&& offer.TryGetReloadLeaseOffer(
						out CanonicalPeerKey offeredKey,
						out CanonicalJoinPointPlan offeredPlan,
						out ulong offeredCapability)
					&& offeredKey == key
					&& offeredPlan == plan
					&& offeredCapability
					== replacementCapability;
				bool noResyncOrDrop =
					newPeer.Connection != null
					&& newPeer.readyState
					== ClientReadyState.Loading
					&& CanonicalJoinPointCoordinator.Current.State
					== CanonicalJoinPointState.Ready
					&& WorldLoadLifecycleFence.Current.Phase
					== WorldLoadLifecyclePhase
						.AwaitingReloadQuorum;

				return noMixedState
				       && tasksCompleted
				       && exactBinding
				       && exactBacklog
				       && exactTypedOffer
				       && noResyncOrDrop
					? UnitTestResult.Pass(
						"Reconnect rotation exposed no split barrier/backlog state under the authority order gate; the concurrent opinion followed ownership and the exact typed ReloadRequired reached only the replacement connection")
					: UnitTestResult.Fail(
						$"Canonical rotation was not atomic: noMixed="
						+ $"{noMixedState},tasks={tasksCompleted},"
						+ $"rotated={rotated},binding={exactBinding},"
						+ $"backlog={exactBacklog},offer="
						+ $"{exactTypedOffer},safe={noResyncOrDrop},"
						+ $"sent={sender.Records.Count}");
			}
			finally
			{
				if (rotationTask != null
				    || broadcastTask != null)
					Task.WaitAll(
						new Task[]
						{
							rotationTask ?? Task.CompletedTask,
							broadcastTask ?? Task.CompletedTask,
						},
						3000);
				ReadyManager.ResetSessionState();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointCoordinator.ResetSessionState();
				ClearWorldLoadLifecycle();
				WorldLoadSymmetricReloadDependencies.ResetForTests();
				if (originalDependencies
				    != WorldLoadReloadDependency.None)
					WorldLoadSymmetricReloadDependencies
						.MarkInstalled(originalDependencies);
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
				rotationEntered.Dispose();
				broadcastEntered.Dispose();
			}
		}

		[UnitTest(
			name: "Production canonical reuse expiry rotates transactionally",
			category: "Determinism")]
		internal static UnitTestResult
			ExpiredReadyGenerationCannotAuthorizeAfterRotation()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				const ulong oldJoiner = 71;
				const ulong nextJoiner = 72;
				CanonicalJoinPointPlan plan = Plan(
					generation: 31,
					cutTick: 20,
					cutSequence: 7,
					markerFrameOrdinal: 1000);
				bool arranged =
					ArrangePublishedReady(plan, oldJoiner)
					&& CanonicalJoinPointCoordinator
						.TryStageCommittedBindingForTests(oldJoiner)
					&& CanonicalJoinPointCoordinator
						.TryGetReadyArtifact(
							oldJoiner,
							out CanonicalJoinPointArtifact oldArtifact)
					&& oldArtifact.Identity.Generation == plan.Generation;
				CanonicalJoinPointCoordinatorStatus before =
					CanonicalJoinPointCoordinator.Current;
				long reuseSpan =
					CanonicalJoinPointCoordinator
						.MaxReusableJournalTickSpanForTests;
				bool exactExpiryBoundary =
					reuseSpan > 0
					&& reuseSpan < long.MaxValue
					&& !CanonicalJoinPointCoordinator
						.NeedsRotationForTests(
							plan.CutTick + reuseSpan - 1)
					&& CanonicalJoinPointCoordinator
						.NeedsRotationForTests(
							plan.CutTick + reuseSpan);
				var nextPlan = new CanonicalJoinPointPlan(
					plan.Generation + 1,
					plan.CutTick + reuseSpan + 5,
					plan.CutSequence + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.ProtocolVersion,
					plan.GameBuild);

				bool reserveFailure =
					!CanonicalJoinPointCoordinator.TryRotateReadyForTests(
						nextJoiner,
						nextPlan,
						plan.CutTick + reuseSpan,
						reserveCut: false,
						commitReadyRotation: true,
						out int reserveReleaseCount,
						out _)
					&& reserveReleaseCount == 0
					&& SameReadyGeneration(
						before, oldJoiner, plan.Generation);
				bool readyFailure =
					!CanonicalJoinPointCoordinator.TryRotateReadyForTests(
						nextJoiner,
						nextPlan,
						plan.CutTick + reuseSpan,
						reserveCut: true,
						commitReadyRotation: false,
						out int readyReleaseCount,
						out _)
					&& readyReleaseCount == 1
					&& SameReadyGeneration(
						before, oldJoiner, plan.Generation);
				bool rotated =
					CanonicalJoinPointCoordinator.TryRotateReadyForTests(
						nextJoiner,
						nextPlan,
						plan.CutTick + reuseSpan,
						reserveCut: true,
						commitReadyRotation: true,
						out int successReleaseCount,
						out string rotationFailure);
				CanonicalJoinPointCoordinatorStatus after =
					CanonicalJoinPointCoordinator.Current;
				bool oldGenerationRevoked =
					rotated
					&& successReleaseCount == 0
					&& after.State
					== CanonicalJoinPointState.CutScheduled
					&& after.Generation == plan.Generation + 1
					&& after.MarkerFrameOrdinal
					== plan.MarkerFrameOrdinal + 1
					&& after.Generation > before.Generation
					&& after.MarkerFrameOrdinal
					> before.MarkerFrameOrdinal
					&& after.JournalCount == 0
					&& !after.SnapshotReady
					&& !after.ArtifactPublished
					&& !CanonicalJoinPointCoordinator
						.HasPublishedArtifactForTests
					&& !CanonicalJoinPointCoordinator
						.IsAttachedJoinerForTests(oldJoiner)
					&& !CanonicalJoinPointCoordinator
						.HasCommittedBindingForTests(oldJoiner)
					&& CanonicalJoinPointCoordinator
						.IsAttachedJoinerForTests(nextJoiner)
					&& CanonicalJoinPointCoordinator
						.HasCommittedBindingForTests(nextJoiner)
					&& !CanonicalJoinPointCoordinator
						.TryGetReadyArtifact(oldJoiner, out _)
					&& !CanonicalJoinPointCoordinator
						.TryGetReadyArtifact(nextJoiner, out _);

				return arranged
				       && before.State == CanonicalJoinPointState.Ready
				       && before.SnapshotReady
				       && before.ArtifactPublished
				       && exactExpiryBoundary
				       && reserveFailure
				       && readyFailure
				       && oldGenerationRevoked
					? UnitTestResult.Pass(
						"The finite production expiry boundary is exact; reserve/Ready failures preserve the old reusable generation, while commit revokes its journal artifact, attachment, and binding before installing monotonic generation/marker coordinates")
					: UnitTestResult.Fail(
						$"Production rotation drifted: arranged={arranged},"
						+ $"before={before.State}/{before.Generation}/"
						+ $"{before.MarkerFrameOrdinal},expiry="
						+ $"{exactExpiryBoundary},reserve={reserveFailure},"
						+ $"ready={readyFailure},rotated={rotated},after="
						+ $"{after.State}/{after.Generation}/"
						+ $"{after.MarkerFrameOrdinal},oldRevoked="
						+ $"{oldGenerationRevoked},failure="
						+ $"{rotationFailure}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		private static bool SameReadyGeneration(
			CanonicalJoinPointCoordinatorStatus before,
			ulong oldJoiner,
			long generation)
		{
			CanonicalJoinPointCoordinatorStatus current =
				CanonicalJoinPointCoordinator.Current;
			return current.State == CanonicalJoinPointState.Ready
			       && current.Generation == generation
			       && current.MarkerFrameOrdinal
			       == before.MarkerFrameOrdinal
			       && current.ProgressRevision == before.ProgressRevision
			       && current.SnapshotReady
			       && current.ArtifactPublished
			       && CanonicalJoinPointCoordinator
				       .HasPublishedArtifactForTests
			       && CanonicalJoinPointCoordinator
				       .IsAttachedJoinerForTests(oldJoiner)
			       && CanonicalJoinPointCoordinator
				       .HasCommittedBindingForTests(oldJoiner)
			       && CanonicalJoinPointCoordinator
				       .TryGetReadyArtifact(oldJoiner, out _);
		}

		private static bool ArrangePublishedReady(
			CanonicalJoinPointPlan plan, ulong joinerId)
		{
			CanonicalJoinPointAdmission admission =
				CanonicalJoinPointCoordinator.PlanOrAttachForTests(
					joinerId,
					symmetricReloadSupported: true,
					plan);
			if (!admission.Accepted
			    || !CanonicalJoinPointCoordinator
				    .TryArmPublishedCutForTests(
					    plan.Generation,
					    new Dictionary<ulong, long>())
			    || !CanonicalJoinPointCoordinator
				    .TryObserveMarkerExecution(
					    plan.Generation,
					    plan.CutTick,
					    plan.CutSequence,
					    out _)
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
					    () => Protocol12DeterministicFixture
						    .CreateBaseline(
							    tick: plan.CutTick,
							    elapsedSimulationTime: 1.25,
							    commandSequence: plan.CutSequence),
					    (_, _) => (
						    "rotation.sav",
						    new byte[] { 1, 3, 5, 7 }),
					    out _))
				return false;

			byte[] gridDigest =
				Enumerable.Repeat((byte)0x36, 32).ToArray();
			byte[] lifecycleDigest =
				Enumerable.Repeat((byte)0x63, 32).ToArray();
			return SnapshotGridSeal.TryCreate(
				       SnapshotGridSeal.CurrentSchemaVersion,
				       width: 2,
				       height: 2,
				       cellCount: 4,
				       validCellCount: 4,
				       gridDigest,
				       out SnapshotGridSeal grid)
			       && NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				       NetworkIdentityRegistry.LifecycleSeal
					       .CurrentSchemaVersion,
				       entryCount: 1,
				       liveCount: 1,
				       tombstoneCount: 0,
				       revisionCursor: 1,
				       lifecycleDigest,
				       out NetworkIdentityRegistry.LifecycleSeal lifecycle)
			       && CanonicalJoinPointCoordinator
				       .TryPublishPostReloadSealForTests(
					       plan.Generation,
					       new CanonicalPostReloadSeal(
						       grid, lifecycle),
					       hostReloadCompleted: true,
					       out _);
		}

		private static CanonicalJoinPointPlan Plan(
			long generation,
			long cutTick,
			ulong cutSequence,
			ulong markerFrameOrdinal)
			=> new(
				generation,
				cutTick,
				cutSequence,
				markerFrameOrdinal,
				ProtocolCompatibility.CurrentProtocolVersion,
				ProtocolCompatibility.GameBuild);

		private static bool ArrangeHostReloadLifecycle(long generation)
			=> WorldLoadLifecycleFence.TryBeginHostCanonicalReload(
				   generation,
				   out WorldLoadLifecycleStatus loading,
				   out _)
			   && WorldLoadLifecycleFence.TryRecordSuccessfulLoad(
				   WorldLoadRole.HostCanonicalReload,
				   generation,
				   generatedWorld: false,
				   out _,
				   out _)
			   && WorldLoadLifecycleFence
				   .TryBeginWorldSpawnContinuation(
					   out _,
					   out _)
			   && WorldLoadLifecycleFence
				   .TryAdvanceCanonicalContinuation(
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
				    plan,
				    Digest(0x11),
				    Digest(0x51),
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
			WorldLoadLifecycleStatus status =
				WorldLoadLifecycleFence.Current;
			if (status.IsActive)
				WorldLoadLifecycleFence.TryFailCurrent(
					"unit-test cleanup",
					out _);
			WorldLoadLifecycleFence.TryClearAfterNetworkTeardown(
				out _);
		}

		private static byte[] Digest(byte seed)
			=> Enumerable.Range(
					0, CanonicalJoinPointIdentity.Sha256Length)
				.Select(index =>
					unchecked((byte)(seed + index)))
				.ToArray();
	}
}
#endif
