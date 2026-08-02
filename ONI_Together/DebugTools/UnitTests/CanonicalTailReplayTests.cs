#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalTailReplayTests
	{
		private const long Generation = 41;
		private const long CutTick = 100;
		private const ulong CutSequence = 7;
		private const ulong MarkerOrdinal = 500;

		[UnitTest(
			name: "Canonical tail receipts survive rotations and resume exact suffix",
			category: "Determinism")]
		internal static UnitTestResult
			ReceiptsAreGenerationScopedRollingAndRotationStable()
		{
			try
			{
				PacketRegistry.RegisterDefaults();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointPlan plan = Plan();
				if (!TryEmptySnapshot(
					    plan, out CanonicalJoinPointSnapshot snapshot)
				    || !ReliableSyncBacklog.Begin(11, snapshot)
				    || !ReliableSyncBacklog.TryGetCanonicalTailHead(
					    11,
					    out ulong marker,
					    out CanonicalTailReceipt genesis))
					return UnitTestResult.Fail(
						"Could not create the canonical tail subscription");

				var wires = new List<byte[]>();
				bool appended = true;
				CanonicalTailReceipt rolling = genesis;
				for (int index = 1; index <= 3; index++)
				{
					byte[] wire = Wire(Opinion(
						plan.CutTick + index,
						plan.CutSequence,
						(ulong)(0x1200 + index)));
					wires.Add(wire);
					ulong ordinal =
						plan.MarkerFrameOrdinal + (ulong)index;
					appended &=
						ReliableSyncBacklog.TryBufferCanonical(
							11,
							new CanonicalBroadcastStamp(
								plan.Generation,
								plan.MarkerFrameOrdinal,
								ordinal,
								plan.CutSequence,
								CanonicalAuthoritativeFrameKind
									.TickOpinion),
							wire)
						== CanonicalBacklogResult.Buffered;
					rolling = CanonicalTailCommitment.Advance(
						rolling, ordinal, wire);
				}

				bool paged =
					ReliableSyncBacklog.TryBuildCanonicalTailReplay(
						11,
						genesis,
						maxFrames: 2,
						out List<CanonicalTailReplaySlice> firstPage,
						out CanonicalTailReceipt firstTarget)
					&& firstPage.Count == 2
					&& firstPage[0].PreviousReceipt == genesis
					&& firstPage[0].ResultReceipt
					== firstPage[1].PreviousReceipt
					&& firstPage[1].ResultReceipt == firstTarget
					&& firstTarget.AppliedThroughFrameOrdinal
					== marker + 2;
				CanonicalTailReceipt firstApplied =
					paged ? firstPage[0].ResultReceipt : default;

				bool rotated =
					ReliableSyncBacklog.RotateCanonicalSubscription(
						11, 12)
					&& ReliableSyncBacklog.RotateCanonicalSubscription(
						12, 13);
				bool resumed =
					rotated
					&& ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(13, firstApplied)
					&& !ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(11, firstApplied)
					&& ReliableSyncBacklog.TryBuildCanonicalTailReplay(
						13,
						firstApplied,
						DeferredReliableBatchPacket.MaxFrames,
						out List<CanonicalTailReplaySlice> suffix,
						out CanonicalTailReceipt suffixTarget)
					&& suffix.Count == 2
					&& suffix[0].PreviousReceipt == firstApplied
					&& suffix[0].ResultReceipt
					== suffix[1].PreviousReceipt
					&& suffix[1].ResultReceipt == suffixTarget
					&& suffixTarget == rolling
					&& RoundTripsTailFrame(suffix[0], rolling);

				byte[] wrongCommitment =
					firstApplied.CopyPrefixCommitment();
				if (wrongCommitment.Length > 0)
					wrongCommitment[^1] ^= 0x5a;
				var stale = new CanonicalTailReceipt(
					plan.Generation,
					plan.MarkerFrameOrdinal - 1,
					genesis.CopyPrefixCommitment());
				var future = new CanonicalTailReceipt(
					plan.Generation,
					rolling.AppliedThroughFrameOrdinal + 1,
					rolling.CopyPrefixCommitment());
				var wrongHash = new CanonicalTailReceipt(
					plan.Generation,
					firstApplied.AppliedThroughFrameOrdinal,
					wrongCommitment);
				var wrongGeneration = new CanonicalTailReceipt(
					plan.Generation + 1,
					firstApplied.AppliedThroughFrameOrdinal,
					firstApplied.CopyPrefixCommitment());
				bool rejected =
					!ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(13, stale)
					&& !ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(13, future)
					&& !ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(13, wrongHash)
					&& !ReliableSyncBacklog
						.ValidateCanonicalTailReceipt(
							13, wrongGeneration)
					&& !ReliableSyncBacklog.TryBuildCanonicalTailReplay(
						13,
						stale,
						maxFrames: 1,
						out _,
						out _)
					&& !ReliableSyncBacklog.TryBuildCanonicalTailReplay(
						13,
						future,
						maxFrames: 1,
						out _,
						out _)
					&& !ReliableSyncBacklog.TryBuildCanonicalTailReplay(
						13,
						wrongHash,
						maxFrames: 1,
						out _,
						out _);

				return appended
				       && marker == plan.MarkerFrameOrdinal
				       && genesis.IsValid
				       && rolling.IsValid
				       && rolling.AppliedThroughFrameOrdinal
				       == plan.MarkerFrameOrdinal + 3
				       && paged
				       && resumed
				       && rejected
					? UnitTestResult.Pass(
						"Rolling ordinal receipts retained their exact commitments across two subscription rotations, resumed at through+1, and rejected stale, future, wrong-hash, and wrong-generation claims")
					: UnitTestResult.Fail(
						$"Canonical tail receipt drifted: appended="
						+ $"{appended},paged={paged},rotated={rotated},"
						+ $"resumed={resumed},rejected={rejected},"
						+ $"head={rolling.AppliedThroughFrameOrdinal}");
			}
			catch (Exception exception)
			{
				return UnitTestResult.Fail(
					"Canonical tail receipt test threw "
					+ $"{exception.GetType().Name}: {exception.Message}");
			}
			finally
			{
				ReliableSyncBacklog.ClearAll();
			}
		}

		[UnitTest(
			name: "Canonical second reconnect keeps grace only until Loading",
			category: "Determinism")]
		internal static UnitTestResult
			SecondReconnectUsesOnlyTheUnacknowledgedPredecessorGrace()
		{
			const ulong frozenPeer = 21;
			const long frozenConnection = 5;
			const ulong reconnectToken = 7001;
			const ulong capabilityA = 1001;
			const ulong capabilityB = 1002;
			const ulong capabilityC = 1003;
			const ulong capabilityD = 1004;
			var key = new CanonicalPeerKey(
				frozenPeer, frozenConnection, Generation);
			CanonicalTailReceipt genesis =
				CreateGenesis(Plan());
			var barrier = new SyncBarrier();
			byte[] localSaveSha256 = Digest(0x31);

			bool prepared =
				genesis.IsValid
				&& barrier.Add(frozenPeer, isPaused: false)
				&& barrier.RegisterCanonicalPeerReload(
					frozenPeer, Generation, frozenConnection)
				&& barrier.BindCanonicalReloadLease(
					key, capabilityA, localOperationGeneration: 17)
				&& barrier.TryAcceptCanonicalLoading(
					frozenPeer,
					frozenConnection,
					Loading(
						capabilityA,
						key,
						reconnectToken,
						frozenPeer,
						frozenConnection,
						localSaveSha256),
					clientReceiveCapability: 2001,
					observedHostConnectionGeneration: 50);

			bool firstRotation =
				prepared
				&& barrier.TryRebindCanonicalReloadPeer(
					key,
					capabilityA,
					capabilityB,
					reconnectToken,
					newTransportPeerId: 22,
					newConnectionGeneration: 6,
					clientReceiveCapability: 2002,
					observedHostConnectionGeneration: 51,
					genesis)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityA)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityB);

			// B's ReloadRequired/Loading exchange is lost. A remains the
			// one grace capability until a replacement Loading is accepted.
			bool secondRotation =
				firstRotation
				&& barrier.TryRebindCanonicalReloadPeer(
					key,
					capabilityA,
					capabilityC,
					reconnectToken,
					newTransportPeerId: 23,
					newConnectionGeneration: 7,
					clientReceiveCapability: 2003,
					observedHostConnectionGeneration: 52,
					genesis)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityA)
				&& !barrier.CanUseCanonicalRebindCapability(
					key, capabilityB)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityC)
				&& !barrier.TryRebindCanonicalReloadPeer(
					key,
					capabilityB,
					capabilityD,
					reconnectToken,
					newTransportPeerId: 24,
					newConnectionGeneration: 8,
					clientReceiveCapability: 2004,
					observedHostConnectionGeneration: 53,
					genesis);

			bool loadingRevokesGrace =
				secondRotation
				&& barrier.TryAcceptCanonicalLoading(
					transportPeerId: 23,
					transportConnectionGeneration: 7,
					Loading(
						capabilityC,
						key,
						reconnectToken,
						currentPeerId: 23,
						connectionGeneration: 7,
						localSaveSha256),
					clientReceiveCapability: 2003,
					observedHostConnectionGeneration: 52)
				&& !barrier.CanUseCanonicalRebindCapability(
					key, capabilityA)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityC)
				&& !barrier.TryRebindCanonicalReloadPeer(
					key,
					capabilityA,
					capabilityD,
					reconnectToken,
					newTransportPeerId: 24,
					newConnectionGeneration: 8,
					clientReceiveCapability: 2004,
					observedHostConnectionGeneration: 53,
					genesis);

			bool currentCapabilityRotates =
				loadingRevokesGrace
				&& barrier.TryRebindCanonicalReloadPeer(
					key,
					capabilityC,
					capabilityD,
					reconnectToken,
					newTransportPeerId: 24,
					newConnectionGeneration: 8,
					clientReceiveCapability: 2004,
					observedHostConnectionGeneration: 53,
					genesis)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityC)
				&& barrier.CanUseCanonicalRebindCapability(
					key, capabilityD);

			return prepared
			       && firstRotation
			       && secondRotation
			       && loadingRevokesGrace
			       && currentCapabilityRotates
				? UnitTestResult.Pass(
					"A lost replacement Loading could rotate once more through the original predecessor; accepting current Loading revoked that grace and only the current capability could rotate again")
				: UnitTestResult.Fail(
					$"Reconnect capability grace drifted: prepared="
					+ $"{prepared},first={firstRotation},second="
					+ $"{secondRotation},revoked={loadingRevokesGrace},"
					+ $"current={currentCapabilityRotates}");
		}

		[UnitTest(
			name: "Canonical control sentinel is closed and catalog neutral",
			category: "Networking")]
		internal static UnitTestResult
			SentinelRequiresOneBoundedExactPayloadWithoutNewPackets()
		{
			try
			{
				PacketRegistry.RegisterDefaults();
				var key = new CanonicalPeerKey(
					frozenPeerId: 31,
					preCutConnectionGeneration: 9,
					canonicalGeneration: Generation);
				var ack = new ReadyAcceptedAckPacket
				{
					ReconnectToken = 8001,
					SnapshotGeneration = Generation,
					Revision = 1,
				};
				byte[] inner = Wire(ack);
				var envelope =
					CanonicalReloadControlEnvelopePacket.Create(
						key,
						new WorldLoadControlFrameProof(
							Generation,
							leaseCapability: 9001,
							reconnectToken: 8001,
							senderId: 31,
							connectionGeneration: 9),
						inner);
				BulkSenderPacket sentinel =
					BulkSenderPacket.CreateCanonicalReloadControl(
						envelope);
				byte[] exactWire = Wire(sentinel);
				byte[] payload =
					sentinel.SerializedInnerPackets.Single();

				var twoPayloads = new BulkSenderPacket(
					BulkSenderPacket.CanonicalReloadControlSentinel,
					new List<byte[]>
					{
						(byte[])payload.Clone(),
						(byte[])payload.Clone(),
					});
				byte[] twoPayloadWire = Wire(twoPayloads);
				byte[] trailingWire =
					exactWire.Concat(new byte[] { 0x7f }).ToArray();
				byte[] oversizedHeader = (byte[])exactWire.Clone();
				BitConverter.GetBytes(
						BulkSenderPacket.MaxInnerPacketBytes + 1)
					.CopyTo(oversizedHeader, sizeof(int) * 3);
				var oversized = new BulkSenderPacket(
					BulkSenderPacket.CanonicalReloadControlSentinel,
					new List<byte[]>
					{
						new byte[
							BulkSenderPacket.MaxInnerPacketBytes + 1],
					});
				var ordinary = new BulkSenderPacket(
					PacketRegistry.GetPacketId(ack),
					new List<byte[]> { new byte[] { 1 } });
				byte[] ordinaryWire = Wire(ordinary);

				bool catalogNeutral =
					!typeof(IPacket).IsAssignableFrom(
						typeof(CanonicalReloadControlEnvelopePacket))
					&& !typeof(IPacket).IsAssignableFrom(
						typeof(CanonicalTailReplayPacket))
					&& !PacketRegistry.HasRegisteredPacket(
						typeof(CanonicalReloadControlEnvelopePacket))
					&& !PacketRegistry.HasRegisteredPacket(
						typeof(CanonicalTailReplayPacket));
				bool exact =
					sentinel.IsCanonicalReloadControl
					&& BulkSenderPacket
						.IsCanonicalReloadControlWireFrame(exactWire);
				bool rejected =
					!twoPayloads.IsCanonicalReloadControl
					&& !BulkSenderPacket
						.IsCanonicalReloadControlWireFrame(
							twoPayloadWire)
					&& !BulkSenderPacket
						.IsCanonicalReloadControlWireFrame(
							trailingWire)
					&& !BulkSenderPacket
						.IsCanonicalReloadControlWireFrame(
							oversizedHeader)
					&& RejectsInvalidData(() => Wire(oversized))
					&& !BulkSenderPacket
						.IsCanonicalReloadControlWireFrame(
							ordinaryWire);

				return catalogNeutral && exact && rejected
					? UnitTestResult.Pass(
						"The existing BulkSender wire recognizes only one exact bounded sentinel payload, rejects count/trailing/oversize/ordinary variants, and adds no registered IPacket type")
					: UnitTestResult.Fail(
						$"Canonical sentinel drifted: catalog="
						+ $"{catalogNeutral},exact={exact},"
						+ $"rejected={rejected}");
			}
			catch (Exception exception)
			{
				return UnitTestResult.Fail(
					"Canonical sentinel test threw "
					+ $"{exception.GetType().Name}: {exception.Message}");
			}
		}

		[UnitTest(
			name: "Canonical old-peer prefix seeding is one atomic transaction",
			category: "Determinism")]
		internal static UnitTestResult
			BulkOldPeerSubscriptionsSharePrefixAndRollbackNthConflict()
		{
			try
			{
				PacketRegistry.RegisterDefaults();
				ReliableSyncBacklog.ClearAll();
				CanonicalJoinPointPlan plan = Plan();
				if (!TrySnapshotWithOpinionFrames(
					    plan,
					    frameCount: 2,
					    out CanonicalJoinPointSnapshot snapshot))
					return UnitTestResult.Fail(
						"Could not create the immutable old-peer prefix");

				ulong[] peers = { 61, 62, 63 };
				int providerCalls = 0;
				bool seeded =
					ReliableSyncBacklog
						.TryBeginCanonicalReloadPeerSubscriptions(
							peers,
							() =>
							{
								providerCalls++;
								return snapshot;
							},
							out CanonicalJoinPointIdentity identity);
				byte[][] expected = seeded
					? ReliableSyncBacklog
						.CopyTailFramesForTests(peers[0])
					: Array.Empty<byte[]>();
				bool identical =
					seeded
					&& providerCalls == 1
					&& ReferenceEquals(identity, snapshot.Identity)
					&& expected.Length == 2;
				CanonicalTailReceipt expectedHead = default;
				for (int index = 0;
				     identical && index < peers.Length;
				     index++)
				{
					ulong peer = peers[index];
					byte[][] actual =
						ReliableSyncBacklog
							.CopyTailFramesForTests(peer);
					CanonicalTailReceipt head = default;
					identical =
						actual.Length == expected.Length
						&& actual.Zip(
								expected,
								(left, right) =>
									left.SequenceEqual(right))
							.All(equal => equal)
						&& ReliableSyncBacklog
							.TryGetCanonicalTailHead(
								peer,
								out ulong marker,
								out head)
						&& marker == plan.MarkerFrameOrdinal;
					if (index == 0)
						expectedHead = head;
					else
						identical &= head == expectedHead;
				}

				ReliableSyncBacklog.ClearAll();
				ulong[] failingPeers = { 71, 72, 73 };
				int failingProviderCalls = 0;
				bool conflictInjected = false;
				bool failedAtomically =
					!ReliableSyncBacklog
						.TryBeginCanonicalReloadPeerSubscriptions(
							failingPeers,
							() =>
							{
								failingProviderCalls++;
								conflictInjected =
									InjectReplayingBacklog(
										failingPeers[1]);
								return snapshot;
							},
							out CanonicalJoinPointIdentity
								rejectedIdentity)
					&& conflictInjected
					&& failingProviderCalls == 1
					&& rejectedIdentity == null
					&& failingPeers.All(
						peer => !ReliableSyncBacklog.HasClient(peer));

				return identical && failedAtomically
					? UnitTestResult.Pass(
						"One snapshot provider seeded byte-identical rolling prefixes for every frozen peer, while an N+1 replay conflict removed N and every other newly staged subscription")
					: UnitTestResult.Fail(
						$"Bulk old-peer seed drifted: seeded={seeded},"
						+ $"providerCalls={providerCalls},identical="
						+ $"{identical},conflict={conflictInjected},"
						+ $"failedAtomically={failedAtomically}");
			}
			catch (Exception exception)
			{
				return UnitTestResult.Fail(
					"Bulk old-peer subscription test threw "
					+ $"{exception.GetType().Name}: {exception.Message}");
			}
			finally
			{
				ReliableSyncBacklog.ClearAll();
			}
		}

		[UnitTest(
			name: "Host reload handoff releases coordinator gate before seeding",
			category: "Determinism")]
		internal static UnitTestResult
			HostReloadHandoffUsesOrderGateThenCoordinatorGate()
		{
			MethodInfo handoff = typeof(CanonicalJoinPointCoordinator)
				.GetMethod(
					nameof(CanonicalJoinPointCoordinator
						.TryTakeHostReloadCapture),
					BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo seed = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager
					.TryBeginCanonicalReloadPeerBacklogs),
				BindingFlags.Static | BindingFlags.NonPublic);
			if (handoff == null || seed == null)
				return UnitTestResult.Fail(
					"Could not resolve the host handoff lock-order seam");

			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(handoff);
			int seedIndex = FindCall(instructions, seed);
			int enterBefore = FindMonitorCall(
				instructions, "Enter", seedIndex, searchBackward: true);
			int exitBefore = FindMonitorCall(
				instructions, "Exit", seedIndex, searchBackward: true);
			int enterAfter = FindMonitorCall(
				instructions, "Enter", seedIndex, searchBackward: false);
			int seedCallCount = instructions.Count(
				instruction =>
					instruction.Operand is MethodBase called
					&& ReflectionExecutionGraph.Same(called, seed));
			int seedOffset = seedIndex >= 0
				? instructions[seedIndex].Offset
				: -1;
			bool outsideProtectedRegion =
				seedOffset >= 0
				&& !handoff.GetMethodBody()
					.ExceptionHandlingClauses.Cast<
						ExceptionHandlingClause>()
					.Any(clause =>
						ContainsOffset(
							clause.TryOffset,
							clause.TryLength,
							seedOffset)
						|| ContainsOffset(
							clause.HandlerOffset,
							clause.HandlerLength,
							seedOffset));
			bool ordered =
				seedIndex >= 0
				&& seedCallCount == 1
				&& enterBefore >= 0
				&& exitBefore > enterBefore
				&& exitBefore < seedIndex
				&& enterAfter > seedIndex
				&& outsideProtectedRegion;

			return ordered
				? UnitTestResult.Pass(
					"TryTakeHostReloadCapture exits its first coordinator lock, seeds all old-peer backlogs once, then reacquires the coordinator gate to commit the unchanged handoff")
				: UnitTestResult.Fail(
					$"Host handoff lock order drifted: seed={seedIndex},"
					+ $"calls={seedCallCount},enterBefore={enterBefore},"
					+ $"exitBefore={exitBefore},enterAfter={enterAfter},"
					+ $"outsideProtected={outsideProtectedRegion}");
		}

		[UnitTest(
			name: "Canonical Restore opens only ordered tail before final Ready",
			category: "Determinism")]
		internal static UnitTestResult
			RestoreTransitionsQuorumToCanonicalTailBeforeCompletion()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			bool prepared =
				machine.TryBegin(
					WorldLoadRole.HostCanonicalReload,
					Generation,
					out WorldLoadLifecycleStatus loading,
					out _)
				&& machine.TryMarkWorldLoaded(
					loading.OperationGeneration,
					WorldLoadRole.HostCanonicalReload,
					Generation,
					generatedWorld: false,
					out _,
					out _)
				&& machine.TryBeginContinuation(
					loading.OperationGeneration,
					out _,
					out _)
				&& machine.TryAdvanceCanonicalContinuation(
					loading.OperationGeneration,
					WorldLoadRole.HostCanonicalReload,
					out WorldLoadLifecycleStatus quorum,
					out _)
				&& quorum.Phase
				== WorldLoadLifecyclePhase.AwaitingReloadQuorum
				&& !quorum.BlocksSimulationAdvance;
			bool exactBoundary =
				prepared
				&& !machine.TryCompleteTailReplay(
					loading.OperationGeneration,
					WorldLoadRole.HostCanonicalReload,
					out _,
					out _)
				&& !machine.TryAdvanceTailReplay(
					loading.OperationGeneration + 1,
					WorldLoadRole.HostCanonicalReload,
					out _,
					out _)
				&& !machine.TryAdvanceTailReplay(
					loading.OperationGeneration,
					WorldLoadRole.ClientCanonicalReload,
					out _,
					out _)
				&& machine.Status.Phase
				== WorldLoadLifecyclePhase.AwaitingReloadQuorum
				&& machine.TryAdvanceTailReplay(
					loading.OperationGeneration,
					WorldLoadRole.HostCanonicalReload,
					out WorldLoadLifecycleStatus tail,
					out _)
				&& tail.Phase
				== WorldLoadLifecyclePhase.AwaitingTailReplay
				&& !tail.BlocksSimulationAdvance
				&& machine.TryCompleteTailReplay(
					loading.OperationGeneration,
					WorldLoadRole.HostCanonicalReload,
					out WorldLoadLifecycleStatus completed,
					out _)
				&& completed.Phase
				== WorldLoadLifecyclePhase.Completed;

			MethodInfo restoreApplied = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager.RecordBarrierRestoreApplied),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo advance = typeof(WorldLoadLifecycleFence).GetMethod(
				nameof(WorldLoadLifecycleFence.TryAdvanceTailReplay),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo beginTail = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager.BeginCanonicalTailReplay),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo complete = typeof(WorldLoadLifecycleFence).GetMethod(
				nameof(WorldLoadLifecycleFence.TryCompleteTailReplay),
				BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo legacyReplay = typeof(ReliableSyncBacklog).GetMethod(
				nameof(ReliableSyncBacklog.Replay),
				BindingFlags.Static | BindingFlags.NonPublic);
			IReadOnlyList<ReflectedIlInstruction> restoreInstructions =
				restoreApplied == null
					? Array.Empty<ReflectedIlInstruction>()
					: ReflectionExecutionGraph.ReadInstructions(
						restoreApplied);
			int advanceIndex =
				FindCall(restoreInstructions, advance);
			int beginIndex =
				FindCall(restoreInstructions, beginTail);
			int completeIndex =
				FindCall(restoreInstructions, complete);
			int legacyIndex =
				FindCall(restoreInstructions, legacyReplay);
			bool canonicalPath =
				restoreApplied != null
				&& advance != null
				&& beginTail != null
				&& complete != null
				&& legacyReplay != null
				&& advanceIndex >= 0
				&& beginIndex > advanceIndex
				&& completeIndex > beginIndex
				&& legacyIndex < 0;

			return exactBoundary && canonicalPath
				? UnitTestResult.Pass(
					"Only the exact host Restore transitions quorum into an unblocked ordered-tail phase; production then starts canonical suffix replay and completes final Ready without the legacy replay path")
				: UnitTestResult.Fail(
					$"Canonical Restore boundary drifted: prepared="
					+ $"{prepared},exact={exactBoundary},advance="
					+ $"{advanceIndex},begin={beginIndex},complete="
					+ $"{completeIndex},legacy={legacyIndex}");
		}

		private static bool RoundTripsTailFrame(
			CanonicalTailReplaySlice slice,
			CanonicalTailReceipt head)
		{
			CanonicalTailReplayPacket source =
				CanonicalTailReplayPacket.CreateFrame(
					slice, head.AppliedThroughFrameOrdinal);
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				source.Serialize(writer);
			stream.Position = 0;
			var copy = new CanonicalTailReplayPacket();
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, leaveOpen: true))
				copy.Deserialize(reader);
			return stream.Position == stream.Length
			       && !copy.IsCommit
			       && copy.TailHeadFrameOrdinal
			       == head.AppliedThroughFrameOrdinal
			       && copy.PreviousReceipt == slice.PreviousReceipt
			       && copy.ResultReceipt == slice.ResultReceipt
			       && copy.CopyWireFrame().SequenceEqual(
				       slice.CopyWireFrame());
		}

		private static CanonicalReloadLoadingProof Loading(
			ulong capability,
			CanonicalPeerKey key,
			ulong reconnectToken,
			ulong currentPeerId,
			long connectionGeneration,
			byte[] localSaveSha256)
			=> new(
				capability,
				key,
				reconnectToken,
				currentPeerId,
				connectionGeneration,
				localSaveSha256);

		private static CanonicalTailReceipt CreateGenesis(
			CanonicalJoinPointPlan plan)
			=> CanonicalJoinPointIdentity.TryCreate(
				plan,
				Digest(0x11),
				Digest(0x51),
				out CanonicalJoinPointIdentity identity)
				? CanonicalTailCommitment.CreateGenesis(identity)
				: default;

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

		private static bool TrySnapshotWithOpinionFrames(
			CanonicalJoinPointPlan plan,
			int frameCount,
			out CanonicalJoinPointSnapshot snapshot)
		{
			snapshot = null;
			if (frameCount < 0
			    || !CanonicalJoinPointIdentity.TryCreate(
				    plan,
				    Digest(0x11),
				    Digest(0x51),
				    out CanonicalJoinPointIdentity identity))
				return false;
			var frames = new List<CanonicalAuthoritativeFrame>(
				frameCount);
			int byteCount = 0;
			int tailBytes = 0;
			for (int index = 1; index <= frameCount; index++)
			{
				long tick = plan.CutTick + index;
				byte[] wire = Wire(Opinion(
					tick,
					plan.CutSequence,
					(ulong)(0x2400 + index)));
				var frame = new CanonicalAuthoritativeFrame(
					plan.Generation,
					tick,
					tick,
					plan.MarkerFrameOrdinal + (ulong)index,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					wire);
				frames.Add(frame);
				byteCount = checked(
					byteCount + frame.JournalByteCount);
				tailBytes = checked(
					tailBytes + sizeof(int) + wire.Length);
			}
			snapshot = new CanonicalJoinPointSnapshot(
				identity,
				new CanonicalJournalPrefix(
					plan,
					plan.MarkerFrameOrdinal + (ulong)frameCount,
					frames,
					byteCount,
					frameCount,
					tailBytes));
			return true;
		}

		private static bool InjectReplayingBacklog(ulong peerId)
		{
			Type backlogType = typeof(ReliableSyncBacklog)
				.GetNestedType(
					"ClientBacklog",
					BindingFlags.NonPublic);
			FieldInfo clientsField = typeof(ReliableSyncBacklog)
				.GetField(
					"Clients",
					BindingFlags.Static | BindingFlags.NonPublic);
			FieldInfo replayingField = backlogType?.GetField(
				"Replaying",
				BindingFlags.Instance | BindingFlags.NonPublic
				| BindingFlags.Public);
			if (backlogType == null
			    || clientsField?.GetValue(null)
			    is not IDictionary clients
			    || replayingField == null
			    || Activator.CreateInstance(
				    backlogType, nonPublic: true)
			    is not object backlog)
				return false;
			replayingField.SetValue(backlog, true);
			clients.Add(peerId, backlog);
			return true;
		}

		private static int FindCall(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			MethodBase target)
		{
			if (instructions == null || target == null)
				return -1;
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodBase called
				    && ReflectionExecutionGraph.Same(called, target))
					return index;
			return -1;
		}

		private static int FindMonitorCall(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			string methodName,
			int pivot,
			bool searchBackward)
		{
			if (instructions == null
			    || string.IsNullOrEmpty(methodName)
			    || pivot < 0)
				return -1;
			int index = searchBackward
				? Math.Min(pivot - 1, instructions.Count - 1)
				: pivot + 1;
			while (index >= 0 && index < instructions.Count)
			{
				if (instructions[index].Operand is MethodBase called
				    && called.DeclaringType == typeof(Monitor)
				    && called.Name == methodName)
					return index;
				index += searchBackward ? -1 : 1;
			}
			return -1;
		}

		private static bool ContainsOffset(
			int start, int length, int offset)
			=> length > 0
			   && offset >= start
			   && offset < start + length;

		private static DeterministicTickPacket Opinion(
			long tick,
			ulong commandSequence,
			ulong randomStateHash)
			=> new()
			{
				Tick = tick,
				CommandSequence = commandSequence,
				RandomStateHash = randomStateHash,
				DeltaTime =
					DeterministicSimulation.ProtocolSimulationDeltaTime,
				StateHashes = null,
			};

		private static CanonicalJoinPointPlan Plan()
			=> new(
				Generation,
				CutTick,
				CutSequence,
				MarkerOrdinal,
				ProtocolCompatibility.CurrentProtocolVersion,
				ProtocolCompatibility.GameBuild);

		private static byte[] Wire(IPacket packet)
			=> PacketSender.SerializePacketForSending(packet);

		private static byte[] Digest(byte seed)
		{
			var digest =
				new byte[CanonicalJoinPointIdentity.Sha256Length];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = (byte)(seed + index);
			return digest;
		}

		private static bool RejectsInvalidData(System.Action action)
		{
			try
			{
				action();
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}
	}
}
#endif
