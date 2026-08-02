using System;
using System.IO;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalJoinPointCoreTests
	{
		[UnitTest(
			name: "Zero canonical coordinates fail closed without admission mutation",
			category: "Determinism")]
		internal static UnitTestResult
			ZeroCoordinatesAreInvalidAcrossWireCoreReservationAndLease()
		{
			CanonicalJoinPointPlan valid = Plan();
			var zeroSequence = new CanonicalJoinPointPlan(
				valid.Generation,
				valid.CutTick,
				cutSequence: 0,
				valid.MarkerFrameOrdinal,
				valid.ProtocolVersion,
				valid.GameBuild);
			var zeroMarker = new CanonicalJoinPointPlan(
				valid.Generation,
				valid.CutTick,
				valid.CutSequence,
				markerFrameOrdinal: 0,
				valid.ProtocolVersion,
				valid.GameBuild);
			CanonicalJoinPointCore sequenceCore = Core();
			CanonicalJoinPointCore markerCore = Core();
			CanonicalJoinPointCoordinatorStatus coordinatorBefore =
				CanonicalJoinPointCoordinator.Current;
			DeterministicSimulation.ResetCanonicalCutReservation();
			bool planRejected =
				!zeroSequence.IsValid
				&& !zeroMarker.IsValid
				&& ThrowsInvalidData(() => Serialize(zeroSequence))
				&& ThrowsInvalidData(() => Serialize(zeroMarker))
				&& ThrowsInvalidData(
					() => DeserializeRawPlan(zeroSequence))
				&& ThrowsInvalidData(
					() => DeserializeRawPlan(zeroMarker));
			bool coreRejected =
				sequenceCore.ScheduleOrAttach(1, zeroSequence)
				== CanonicalJoinPointAdmissionDecision.RejectedInvalid
				&& markerCore.ScheduleOrAttach(2, zeroMarker)
				== CanonicalJoinPointAdmissionDecision.RejectedInvalid
				&& sequenceCore.State == CanonicalJoinPointState.Empty
				&& markerCore.State == CanonicalJoinPointState.Empty
				&& sequenceCore.AttachedJoinerCount == 0
				&& markerCore.AttachedJoinerCount == 0;
			bool reservationRejected =
				!DeterministicSimulation.TryReserveCanonicalCut(
					zeroSequence)
				&& !DeterministicSimulation.TryReserveCanonicalCut(
					zeroMarker)
				&& !DeterministicSimulation
					.IsCanonicalCutReservationHeldForTests(
						zeroSequence)
				&& !DeterministicSimulation
					.IsCanonicalCutReservationHeldForTests(
						zeroMarker);
			bool leaseRejected =
				!CanonicalJoinPointCoordinator
					.IsClientLeasePlanCompatible(zeroSequence)
				&& !CanonicalJoinPointCoordinator
					.IsClientLeasePlanCompatible(zeroMarker)
				&& !ReadyManager.TryGetClientCanonicalReloadLease(
					valid.Generation, out _, out _, out _);
			CanonicalJoinPointCoordinatorStatus coordinatorAfter =
				CanonicalJoinPointCoordinator.Current;
			bool lowLevelRejected =
				!CanonicalTailCommitment.CreateGenesis(
					valid.Generation,
					valid.CutTick,
					cutSequence: 0,
					valid.MarkerFrameOrdinal,
					valid.ProtocolVersion,
					valid.GameBuild,
					Digest(30)).IsValid
				&& !CanonicalTailCommitment.CreateGenesis(
					valid.Generation,
					valid.CutTick,
					valid.CutSequence,
					markerFrameOrdinal: 0,
					valid.ProtocolVersion,
					valid.GameBuild,
					Digest(31)).IsValid
				&& !new CanonicalBroadcastStamp(
					valid.Generation,
					markerFrameOrdinal: 0,
					frameOrdinal: 1,
					commandSequence: valid.CutSequence,
					CanonicalAuthoritativeFrameKind.Command).IsValid
				&& !new CanonicalBroadcastStamp(
					valid.Generation,
					valid.MarkerFrameOrdinal,
					valid.MarkerFrameOrdinal + 1,
					commandSequence: 0,
					CanonicalAuthoritativeFrameKind.Command).IsValid;
			bool noGlobalMutation =
				coordinatorAfter.State == coordinatorBefore.State
				&& coordinatorAfter.Generation
				== coordinatorBefore.Generation
				&& coordinatorAfter.ProgressRevision
				== coordinatorBefore.ProgressRevision
				&& coordinatorAfter.AttachedJoinerCount
				== coordinatorBefore.AttachedJoinerCount;

			return planRejected
			       && coreRejected
			       && reservationRejected
			       && leaseRejected
			       && lowLevelRejected
			       && noGlobalMutation
				? UnitTestResult.Pass(
					"Zero cut-sequence/marker coordinates were rejected by the wire, core, reservation, lease, genesis, and broadcast-stamp admission layers without changing state")
				: UnitTestResult.Fail(
					$"Zero-coordinate admission escaped: plan={planRejected},"
					+ $"core={coreRejected},reservation="
					+ $"{reservationRejected},lease={leaseRejected},"
					+ $"lowLevel={lowLevelRejected},"
					+ $"noMutation={noGlobalMutation}");
		}

		[UnitTest(
			name: "Canonical broadcast stamp rejects zero and sentinel command sequences",
			category: "Determinism")]
		internal static UnitTestResult
			BroadcastStampRejectsZeroAndSentinelCommandSequences()
		{
			CanonicalJoinPointPlan plan = Plan();
			var exact = new CanonicalBroadcastStamp(
				plan.Generation,
				plan.MarkerFrameOrdinal,
				plan.MarkerFrameOrdinal + 1,
				plan.CutSequence,
				CanonicalAuthoritativeFrameKind.Command);
			var zero = new CanonicalBroadcastStamp(
				plan.Generation,
				plan.MarkerFrameOrdinal,
				plan.MarkerFrameOrdinal + 1,
				commandSequence: 0,
				CanonicalAuthoritativeFrameKind.Command);
			var sentinel = new CanonicalBroadcastStamp(
				plan.Generation,
				plan.MarkerFrameOrdinal,
				plan.MarkerFrameOrdinal + 1,
				ulong.MaxValue,
				CanonicalAuthoritativeFrameKind.Command);

			return exact.IsValid
			       && exact.Generation == plan.Generation
			       && exact.MarkerFrameOrdinal == plan.MarkerFrameOrdinal
			       && exact.FrameOrdinal == plan.MarkerFrameOrdinal + 1
			       && exact.CommandSequence == plan.CutSequence
			       && !zero.IsValid
			       && !sentinel.IsValid
				? UnitTestResult.Pass(
					"Only non-sentinel command sequences form exact journaled canonical broadcast stamps")
				: UnitTestResult.Fail(
					"Canonical broadcast stamp accepted a zero/sentinel sequence or changed an exact valid stamp");
		}

		[UnitTest(
			name: "Published canonical marker arms tail before local observation",
			category: "Determinism")]
		internal static UnitTestResult
			MarkerPartitionsOrderAndIsExcludedFromJournal()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			bool scheduled =
				core.ScheduleOrAttach(1, plan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			bool preMarkerRejected =
				core.AppendAuthoritativeFrame(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.InvalidState;
			bool markerPublished =
				core.TryArmAfterMarkerPublished(
					new CanonicalJoinPointMarker(plan));
			bool markerExcluded =
				core.State == CanonicalJoinPointState.CutScheduled
				&& core.JournalArmed
				&& !core.PostCutJournalOpen
				&& core.JournalCount == 0
				&& core.JournalByteCount == 0
				&& core.LastFrameOrdinal == plan.MarkerFrameOrdinal;
			bool preCutFrameRejected =
				core.AppendAuthoritativeFrame(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.InvalidState;
			bool interleaved =
				core.TryObserveMarker(
					new CanonicalJoinPointMarker(plan))
				&& core.TryOpenPostCutJournal(
					plan.Generation,
					plan.CutTick,
					plan.CutSequence)
				&& AppendCommand(
					core,
					plan,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 1,
					2)
				&& AppendOpinion(
					core,
					plan,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence + 1,
					3)
				&& AppendCommand(
					core,
					plan,
					plan.MarkerFrameOrdinal + 3,
					plan.CutSequence + 2,
					4)
				&& AppendOpinion(
					core,
					plan,
					plan.MarkerFrameOrdinal + 4,
					plan.CutSequence + 2,
					5)
				&& AppendOpinion(
					core,
					plan,
					plan.MarkerFrameOrdinal + 5,
					plan.CutSequence + 2,
					6);
			bool exact =
				core.JournalCount == 5
				&& core.LastFrameOrdinal == plan.MarkerFrameOrdinal + 5
				&& core.LastCommandSequence == plan.CutSequence + 2;

			return scheduled
			       && preMarkerRejected
			       && markerPublished
			       && markerExcluded
			       && preCutFrameRejected
			       && interleaved
			       && exact
				? UnitTestResult.Pass(
					"The marker occupies one canonical ordinal but is excluded from the tail; command and same-sequence opinion frames retain actual send order")
				: UnitTestResult.Fail(
					$"Marker partition drifted: scheduled={scheduled},"
					+ $"preMarker={preMarkerRejected},"
					+ $"published={markerPublished},"
					+ $"excluded={markerExcluded},"
					+ $"preCut={preCutFrameRejected},"
					+ $"interleaved={interleaved},exact={exact},"
					+ $"state={core.State},failure={core.Failure},"
					+ $"journal={core.JournalFailure}");
		}

		[UnitTest(
			name: "Canonical frame order uses observed tick not packet target tick",
			category: "Determinism")]
		internal static UnitTestResult
			FutureCommandThenCurrentOpinionKeepsSendOrder()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			core.ScheduleOrAttach(1, plan);
			bool armed = core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			bool observed =
				core.TryObserveMarker(new CanonicalJoinPointMarker(plan))
				&& core.TryOpenPostCutJournal(
					plan.Generation,
					plan.CutTick,
					plan.CutSequence);
			long futureCommandTargetTick = plan.CutTick + 3;
			long currentOpinionTick = plan.CutTick + 1;
			bool commandAccepted =
				core.AppendAuthoritativeFrame(
					plan.Generation,
					observedAtTick: plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.Command,
					BitConverter.GetBytes(futureCommandTargetTick))
				== CanonicalJournalAppendResult.Accepted;
			bool laggingOpinionAccepted =
				core.AppendAuthoritativeFrame(
					plan.Generation,
					observedAtTick: currentOpinionTick,
					packetTick: currentOpinionTick,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					BitConverter.GetBytes(currentOpinionTick))
				== CanonicalJournalAppendResult.Accepted;
			bool executedOpinionAccepted =
				core.AppendAuthoritativeFrame(
					plan.Generation,
					observedAtTick: currentOpinionTick + 1,
					packetTick: currentOpinionTick + 1,
					plan.MarkerFrameOrdinal + 3,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					BitConverter.GetBytes(currentOpinionTick + 1))
				== CanonicalJournalAppendResult.Accepted;
			bool ready = core.TryCompleteCapture(
				plan.Generation, Digest(2), Digest(3), out _);
			bool captured =
				core.TrySnapshotPrefix(
					plan.Generation,
					plan.MarkerFrameOrdinal + 3,
					out CanonicalJoinPointSnapshot snapshot)
				&& snapshot.JournalPrefix.Frames.Count == 3;
			bool domainTicksMayRegress =
				captured
				&& BitConverter.ToInt64(
					snapshot.JournalPrefix.Frames[0].CopyPayload(), 0)
				== futureCommandTargetTick
				&& BitConverter.ToInt64(
					snapshot.JournalPrefix.Frames[1].CopyPayload(), 0)
				== currentOpinionTick
				&& futureCommandTargetTick > currentOpinionTick
				&& snapshot.JournalPrefix.Frames[0].ObservedAtTick
				== plan.CutTick
				&& snapshot.JournalPrefix.Frames[1].ObservedAtTick
				== currentOpinionTick
				&& snapshot.JournalPrefix.Frames[2].ObservedAtTick
				== currentOpinionTick + 1
				&& snapshot.JournalPrefix.Frames[1].PacketTick
				== currentOpinionTick
				&& snapshot.JournalPrefix.Frames[2].PacketTick
				== currentOpinionTick + 1
				&& snapshot.JournalPrefix.Frames[1].CommandSequence
				== plan.CutSequence
				&& snapshot.JournalPrefix.Frames[2].CommandSequence
				== plan.CutSequence + 1
				&& core.LastCommandSequence == plan.CutSequence + 1
				&& core.LastOpinionCommandSequence
				== plan.CutSequence + 1;

			return armed
			       && commandAccepted
			       && laggingOpinionAccepted
			       && executedOpinionAccepted
			       && observed
			       && ready
			       && domainTicksMayRegress
				? UnitTestResult.Pass(
					"A future-target scheduled command accepts a lagging executed opinion, then advances the independent opinion sequence when execution catches up")
				: UnitTestResult.Fail(
					$"Packet target tick leaked into global ordering: armed="
					+ $"{armed},command={commandAccepted},laggingOpinion="
					+ $"{laggingOpinionAccepted},executedOpinion="
					+ $"{executedOpinionAccepted},observed={observed},ready="
					+ $"{ready},domain={domainTicksMayRegress},state="
					+ $"{core.State},failure={core.Failure},journal="
					+ $"{core.JournalFailure}");
		}

		[UnitTest(
			name: "Overlapping joiners attach to one global cut and identity",
			category: "Determinism")]
		internal static UnitTestResult
			OverlappingJoinersShareOneGenerationAndCut()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			bool scheduled =
				core.ScheduleOrAttach(11, plan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			bool attachedScheduled =
				core.AttachToCurrent(
					12, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AttachedScheduled;
			bool armed = core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			bool capturing =
				core.TryObserveMarker(new CanonicalJoinPointMarker(plan))
				&& core.TryOpenPostCutJournal(
					plan.Generation,
					plan.CutTick,
					plan.CutSequence);
			bool attachedCapturing =
				core.AttachToCurrent(
					13, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AttachedCapturing;
			byte[] save = Digest(7);
			byte[] baseline = Digest(19);
			bool ready =
				core.TryCompleteCapture(
					plan.Generation, save, baseline, out var identity)
				&& ReferenceEquals(identity, core.Identity);
			bool reused =
				core.AttachToCurrent(
					14, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.ReusedReady;
			bool incompatibleRejected =
				core.AttachToCurrent(
					15, plan.ProtocolVersion + 1, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.RejectedIncompatible;
			bool sameGlobalCut =
				core.AttachedJoinerCount == 4
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Identity.Plan == plan
				&& core.CurrentGeneration == plan.Generation;

			return scheduled
			       && attachedScheduled
			       && armed
			       && capturing
			       && attachedCapturing
			       && ready
			       && reused
			       && incompatibleRejected
			       && sameGlobalCut
				? UnitTestResult.Pass(
					"Scheduled, capturing, and ready joiners share one exact global generation/cut while incompatible peers fail admission")
				: UnitTestResult.Fail(
					$"Overlap admission drifted: scheduled={scheduled},"
					+ $"scheduledAttach={attachedScheduled},"
					+ $"armed={armed},"
					+ $"capturing={capturing},"
					+ $"capturingAttach={attachedCapturing},ready={ready},"
					+ $"reuse={reused},incompatible="
					+ $"{incompatibleRejected},count="
					+ $"{core.AttachedJoinerCount},state={core.State}");
		}

		[UnitTest(
			name: "Canonical admission preview is observational until attach commit",
			category: "Determinism")]
		internal static UnitTestResult
			PreviewAttachDoesNotMutateMembership()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			bool scheduled =
				core.ScheduleOrAttach(11, plan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			int beforePreview = core.AttachedJoinerCount;
			bool scheduledPreview =
				core.PreviewAttach(
					12, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AttachedScheduled
				&& core.AttachedJoinerCount == beforePreview
				&& !core.IsAttached(12);
			bool rejectedPreviewsAreObservational =
				core.PreviewAttach(
					0, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.RejectedInvalid
				&& core.PreviewAttach(
					13, plan.ProtocolVersion + 1, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision
					.RejectedIncompatible
				&& core.AttachedJoinerCount == beforePreview
				&& !core.IsAttached(13);
			bool committed =
				core.AttachToCurrent(
					12, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AttachedScheduled
				&& core.AttachedJoinerCount == beforePreview + 1
				&& core.IsAttached(12);
			bool repeatPreview =
				core.PreviewAttach(
					12, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AlreadyAttached
				&& core.AttachedJoinerCount == beforePreview + 1;

			return scheduled
			       && scheduledPreview
			       && rejectedPreviewsAreObservational
			       && committed
			       && repeatPreview
				? UnitTestResult.Pass(
					"Admission preview reports the exact decision without adding membership; only attach commit mutates the joiner set")
				: UnitTestResult.Fail(
					$"Admission preview mutated state: scheduled={scheduled},"
					+ $"preview={scheduledPreview},rejected="
					+ $"{rejectedPreviewsAreObservational},commit={committed},"
					+ $"repeat={repeatPreview},count="
					+ $"{core.AttachedJoinerCount},attached12="
					+ $"{core.IsAttached(12)}");
		}

		[UnitTest(
			name: "Canonical attached joiner transfer is atomic and count preserving",
			category: "Determinism")]
		internal static UnitTestResult
			AttachedJoinerIdentityTransferPreservesMembership()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			bool scheduled =
				core.ScheduleOrAttach(11, plan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			int originalCount = core.AttachedJoinerCount;
			bool preview =
				core.CanTransferAttachedJoiner(11, 12)
				&& core.AttachedJoinerCount == originalCount
				&& core.IsAttached(11)
				&& !core.IsAttached(12);
			int externalCalls = 0;
			bool externalFailureIsObservational =
				!core.TryTransferAttachedJoiner(
					11,
					12,
					() =>
					{
						externalCalls++;
						return false;
					})
				&& !core.TryTransferAttachedJoiner(
					11,
					12,
					() =>
					{
						externalCalls++;
						throw new InvalidOperationException(
							"synthetic Ready transfer failure");
					})
				&& core.AttachedJoinerCount == originalCount
				&& core.IsAttached(11)
				&& !core.IsAttached(12);
			bool transferred =
				core.TryTransferAttachedJoiner(
					11,
					12,
					() =>
					{
						externalCalls++;
						return true;
					})
				&& core.AttachedJoinerCount == originalCount
				&& !core.IsAttached(11)
				&& core.IsAttached(12)
				&& externalCalls == 3;
			bool invalidRejected =
				!core.CanTransferAttachedJoiner(0, 13)
				&& !core.CanTransferAttachedJoiner(12, 0)
				&& !core.CanTransferAttachedJoiner(12, 12)
				&& !core.TryTransferAttachedJoiner(11, 13)
				&& !core.TryTransferAttachedJoiner(
					11,
					14,
					() =>
					{
						externalCalls++;
						return true;
					})
				&& externalCalls == 3
				&& core.AttachedJoinerCount == originalCount;
			bool attached =
				core.AttachToCurrent(
					13, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.AttachedScheduled;
			int attachedCount = core.AttachedJoinerCount;
			bool occupiedTargetRejected =
				!core.CanTransferAttachedJoiner(12, 13)
				&& !core.TryTransferAttachedJoiner(12, 13)
				&& core.AttachedJoinerCount == attachedCount
				&& core.IsAttached(12)
				&& core.IsAttached(13);

			return scheduled
			       && preview
			       && externalFailureIsObservational
			       && transferred
			       && invalidRejected
			       && attached
			       && occupiedTargetRejected
				? UnitTestResult.Pass(
					"Reconnect identity transfer atomically replaced the old attached id while invalid and occupied targets left membership unchanged")
				: UnitTestResult.Fail(
					$"Attached identity transfer drifted: scheduled={scheduled},"
					+ $"preview={preview},external="
					+ $"{externalFailureIsObservational},transfer={transferred},invalid="
					+ $"{invalidRejected},attached={attached},occupied="
					+ $"{occupiedTargetRejected},count="
					+ $"{core.AttachedJoinerCount},old="
					+ $"{core.IsAttached(11)},new={core.IsAttached(12)},"
					+ $"occupiedTarget={core.IsAttached(13)},callbacks="
					+ $"{externalCalls}");
		}

		[UnitTest(
			name: "Canonical join identity is immutable and unsigned",
			category: "Determinism")]
		internal static UnitTestResult IdentityIsImmutableAndUnsigned()
		{
			ulong unsignedCut = (ulong)long.MaxValue + 27UL;
			var plan = new CanonicalJoinPointPlan(
				9,
				400,
				unsignedCut,
				(ulong)long.MaxValue + 91UL,
				12,
				744825);
			byte[] save = Digest(3);
			byte[] baseline = Digest(41);
			bool created = CanonicalJoinPointIdentity.TryCreate(
				plan, save, baseline, out var identity);
			string saveHex = identity?.SaveSha256Hex;
			string baselineHex = identity?.StableBaselineCommitmentHex;
			save[0] ^= 0xff;
			baseline[1] ^= 0xff;
			byte[] saveCopy = identity?.CopySaveSha256();
			byte[] baselineCopy =
				identity?.CopyStableBaselineCommitment();
			saveCopy[2] ^= 0xff;
			baselineCopy[3] ^= 0xff;
			bool immutable =
				identity != null
				&& identity.IsValid
				&& identity.CutSequence == unsignedCut
				&& identity.MarkerFrameOrdinal
				== (ulong)long.MaxValue + 91UL
				&& identity.SaveSha256Hex == saveHex
				&& identity.StableBaselineCommitmentHex == baselineHex
				&& identity.CopySaveSha256()[2] != saveCopy[2]
				&& identity.CopyStableBaselineCommitment()[3]
				!= baselineCopy[3];

			return created && immutable
				? UnitTestResult.Pass(
					"Identity owns both 32-byte hashes and preserves command/ordinal values beyond the signed 64-bit range")
				: UnitTestResult.Fail(
					$"Identity was mutable or signed: created={created},"
					+ $"immutable={immutable},cut="
					+ $"{identity?.CutSequence ?? 0}");
		}

		[UnitTest(
			name: "Canonical join rotation rejects stale callbacks without poisoning",
			category: "Determinism")]
		internal static UnitTestResult
			StaleGenerationIsRejectedWithoutPoisoningCurrentCut()
		{
			CanonicalJoinPointPlan oldPlan = Plan();
			CanonicalJoinPointCore core = Core();
			core.ScheduleOrAttach(1, oldPlan);
			core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(oldPlan));
			core.TryObserveMarker(new CanonicalJoinPointMarker(oldPlan));
			core.TryOpenPostCutJournal(
				oldPlan.Generation,
				oldPlan.CutTick,
				oldPlan.CutSequence);
			core.TryCompleteCapture(
				oldPlan.Generation, Digest(1), Digest(2), out _);
			var nextPlan = new CanonicalJoinPointPlan(
				oldPlan.Generation + 1,
				oldPlan.CutTick + 10,
				oldPlan.CutSequence + 4,
				oldPlan.MarkerFrameOrdinal + 10,
				oldPlan.ProtocolVersion,
				oldPlan.GameBuild);
			bool rotated =
				core.Rotate(2, nextPlan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			bool oldMarkerRejected =
				!core.TryArmAfterMarkerPublished(
					new CanonicalJoinPointMarker(oldPlan))
				&& core.State == CanonicalJoinPointState.CutScheduled
				&& core.Failure == CanonicalJoinPointFailure.None;
			bool armed = core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(nextPlan));
			bool staleObservationRejected =
				!core.TryObserveMarker(
					new CanonicalJoinPointMarker(oldPlan))
				&& core.State == CanonicalJoinPointState.CutScheduled
				&& core.Failure == CanonicalJoinPointFailure.None;
			bool capturing =
				core.TryObserveMarker(
					new CanonicalJoinPointMarker(nextPlan))
				&& core.TryOpenPostCutJournal(
					nextPlan.Generation,
					nextPlan.CutTick,
					nextPlan.CutSequence);
			bool staleAppendRejected =
				core.AppendAuthoritativeFrame(
					oldPlan.Generation,
					nextPlan.CutTick,
					nextPlan.MarkerFrameOrdinal + 1,
					nextPlan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.WrongGeneration
				&& core.State == CanonicalJoinPointState.Capturing
				&& core.JournalCount == 0
				&& core.JournalFailure == CanonicalJournalFailure.None;
			bool currentAppendAccepted = AppendOpinion(
				core,
				nextPlan,
				nextPlan.MarkerFrameOrdinal + 1,
				nextPlan.CutSequence,
				2);
			bool staleCompletionRejected =
				!core.TryCompleteCapture(
					oldPlan.Generation, Digest(3), Digest(4), out _)
				&& core.State == CanonicalJoinPointState.Capturing;
			bool ready = core.TryCompleteCapture(
				nextPlan.Generation, Digest(5), Digest(6), out _);
			bool staleSnapshotRejected =
				!core.TrySnapshotPrefix(
					oldPlan.Generation,
					nextPlan.MarkerFrameOrdinal + 1,
					out _)
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Failure == CanonicalJoinPointFailure.None;
			bool currentSnapshotAccepted =
				core.TrySnapshotPrefix(
					nextPlan.Generation,
					nextPlan.MarkerFrameOrdinal + 1,
					out CanonicalJoinPointSnapshot current)
				&& current.Identity.Generation == nextPlan.Generation
				&& current.JournalPrefix.Frames.Count == 1;

			return rotated
			       && oldMarkerRejected
			       && armed
			       && staleObservationRejected
			       && staleAppendRejected
			       && currentAppendAccepted
			       && capturing
			       && staleCompletionRejected
			       && ready
			       && staleSnapshotRejected
			       && currentSnapshotAccepted
				? UnitTestResult.Pass(
					"Ready/Failed rotation is explicit and every stale marker, append, completion, and snapshot callback is rejected without mutating the current generation")
				: UnitTestResult.Fail(
					$"Generation fence drifted: rotated={rotated},"
					+ $"oldMarker={oldMarkerRejected},armed={armed},"
					+ $"staleObserve={staleObservationRejected},"
					+ $"staleAppend={staleAppendRejected},currentAppend="
					+ $"{currentAppendAccepted},capturing={capturing},"
					+ $"staleComplete={staleCompletionRejected},"
					+ $"ready={ready},staleSnapshot="
					+ $"{staleSnapshotRejected},currentSnapshot="
					+ $"{currentSnapshotAccepted},state={core.State},"
					+ $"failure={core.Failure},journal="
					+ $"{core.JournalFailure}");
		}

		[UnitTest(
			name: "Canonical journal rejects frame and command sequence faults",
			category: "Determinism")]
		internal static UnitTestResult SequenceFaultsFailClosed()
		{
			CanonicalJoinPointPlan plan = Plan();
			var gap = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(8, 4096));
			bool frameGap =
				gap.Append(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.FrameOrdinalGap
				&& gap.Failure
				== CanonicalJournalFailure.FrameOrdinalGap;

			var duplicate = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(8, 4096));
			bool frameDuplicate =
				duplicate.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& duplicate.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& duplicate.Count == 1
				&& duplicate.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.FrameConflict
				&& duplicate.Failure
				== CanonicalJournalFailure.FrameConflict;

			var commandGap = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(8, 4096));
			bool commandDomainGap =
				commandGap.Append(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 2,
					CanonicalAuthoritativeFrameKind.Command,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.CommandSequenceGap
				&& commandGap.Failure
				== CanonicalJournalFailure.CommandSequenceGap;

			var opinionAhead = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(8, 4096));
			bool opinionCannotLeadScheduled =
				opinionAhead.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.OpinionAheadOfScheduled
				&& opinionAhead.Failure
				== CanonicalJournalFailure.OpinionAheadOfScheduled;

			var opinionRegression = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(8, 4096));
			bool opinionCannotRegress =
				opinionRegression.Append(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.Command,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& opinionRegression.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.Accepted
				&& opinionRegression.Append(
					plan.Generation,
					plan.CutTick + 2,
					plan.MarkerFrameOrdinal + 3,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 3 })
				== CanonicalJournalAppendResult.OpinionSequenceRegression
				&& opinionRegression.Failure
				== CanonicalJournalFailure.OpinionSequenceRegression;

			return frameGap
			       && frameDuplicate
			       && commandDomainGap
			       && opinionCannotLeadScheduled
			       && opinionCannotRegress
				? UnitTestResult.Pass(
					"Frame ordinals admit only byte-identical retry; conflicts, gaps, scheduled-command faults, and executed-opinion faults terminate the journal")
				: UnitTestResult.Fail(
					$"Sequence fault was admitted: frameGap={frameGap},"
					+ $"duplicate={frameDuplicate},"
					+ $"commandGap={commandDomainGap},opinionAhead="
					+ $"{opinionCannotLeadScheduled},opinionRegression="
					+ $"{opinionCannotRegress}");
		}

		[UnitTest(
			name: "Canonical journal enforces exact post-cut opinion ticks",
			category: "Determinism")]
		internal static UnitTestResult
			OpinionTicksRejectDuplicateGapFutureAndStale()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalPostCutJournal Journal()
				=> new(
					plan,
					new CanonicalPostCutJournalLimits(8, 4096));

			CanonicalPostCutJournal exact = Journal();
			bool consecutive =
				exact.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& exact.Append(
					plan.Generation,
					plan.CutTick + 2,
					plan.CutTick + 2,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.Accepted
				&& exact.LastOpinionTick == plan.CutTick + 2;

			CanonicalPostCutJournal duplicate = Journal();
			bool duplicateRejected =
				duplicate.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& duplicate.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.DuplicateOpinionTick
				&& duplicate.Failure
				== CanonicalJournalFailure.DuplicateOpinionTick;

			CanonicalPostCutJournal gap = Journal();
			bool gapRejected =
				gap.Append(
					plan.Generation,
					plan.CutTick + 2,
					plan.CutTick + 2,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.OpinionTickGap
				&& gap.Failure == CanonicalJournalFailure.OpinionTickGap;

			CanonicalPostCutJournal future = Journal();
			bool futureRejected =
				future.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.CutTick + 2,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.OpinionTickFuture
				&& future.Failure
				== CanonicalJournalFailure.OpinionTickFuture;

			CanonicalPostCutJournal stale = Journal();
			bool staleRejected =
				stale.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.OpinionTickStale
				&& stale.Failure
				== CanonicalJournalFailure.OpinionTickStale;

			CanonicalPostCutJournal commandRegression = Journal();
			bool commandObservedTickCannotRegress =
				commandRegression.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence + 1,
					CanonicalAuthoritativeFrameKind.Command,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& commandRegression.Append(
					plan.Generation,
					plan.CutTick,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence + 2,
					CanonicalAuthoritativeFrameKind.Command,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.ObservedTickRegression;

			return consecutive
			       && duplicateRejected
			       && gapRejected
			       && futureRejected
			       && staleRejected
			       && commandObservedTickCannotRegress
				? UnitTestResult.Pass(
					"Post-cut opinions start at CutTick+1 and advance exactly one tick, while duplicate, gap, future, stale, and command observed-tick regression faults fail closed")
				: UnitTestResult.Fail(
					$"Opinion tick fence drifted: exact={consecutive},"
					+ $"duplicate={duplicateRejected},gap={gapRejected},"
					+ $"future={futureRejected},stale={staleRejected},"
					+ $"commandRegression="
					+ $"{commandObservedTickCannotRegress}");
		}

		[UnitTest(
			name: "Canonical journal bounds entries and bytes terminally",
			category: "Determinism")]
		internal static UnitTestResult OverflowFailsClosed()
		{
			CanonicalJoinPointPlan plan = Plan();
			var entryBound = new CanonicalPostCutJournal(
				plan, new CanonicalPostCutJournalLimits(1, 4096));
			bool entryOverflow =
				entryBound.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1 })
				== CanonicalJournalAppendResult.Accepted
				&& entryBound.Append(
					plan.Generation,
					plan.CutTick + 2,
					plan.MarkerFrameOrdinal + 2,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 2 })
				== CanonicalJournalAppendResult.Overflow
				&& entryBound.Failure
				== CanonicalJournalFailure.EntryOverflow;

			int oneByteFrame =
				CanonicalAuthoritativeFrame.FixedJournalBytes + 1;
			var byteBound = new CanonicalPostCutJournal(
				plan,
				new CanonicalPostCutJournalLimits(4, oneByteFrame));
			bool byteOverflow =
				byteBound.Append(
					plan.Generation,
					plan.CutTick + 1,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					CanonicalAuthoritativeFrameKind.TickOpinion,
					new byte[] { 1, 2 })
				== CanonicalJournalAppendResult.Overflow
				&& byteBound.Failure
				== CanonicalJournalFailure.ByteOverflow
				&& byteBound.Count == 0;

			return entryOverflow && byteOverflow
				? UnitTestResult.Pass(
					"Entry and byte ceilings terminate the journal without retaining the overflowing frame")
				: UnitTestResult.Fail(
					$"Journal overflow drifted: entry={entryOverflow},"
					+ $"bytes={byteOverflow},entryFailure="
					+ $"{entryBound.Failure},byteFailure="
					+ $"{byteBound.Failure}");
		}

		[UnitTest(
			name: "Canonical prefix snapshot preserves immutable later tail",
			category: "Determinism")]
		internal static UnitTestResult PrefixSnapshotPreservesTail()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			core.ScheduleOrAttach(1, plan);
			core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			core.TryObserveMarker(new CanonicalJoinPointMarker(plan));
			core.TryOpenPostCutJournal(
				plan.Generation,
				plan.CutTick,
				plan.CutSequence);
			AppendOpinion(
				core,
				plan,
				plan.MarkerFrameOrdinal + 1,
				plan.CutSequence,
				11);
			AppendCommand(
				core,
				plan,
				plan.MarkerFrameOrdinal + 2,
				plan.CutSequence + 1,
				12);
			AppendOpinion(
				core,
				plan,
				plan.MarkerFrameOrdinal + 3,
				plan.CutSequence + 1,
				13);
			bool ready = core.TryCompleteCapture(
				plan.Generation, Digest(5), Digest(17), out _);
			bool firstCaptured = core.TrySnapshotPrefix(
				plan.Generation,
				plan.MarkerFrameOrdinal + 2,
				out CanonicalJoinPointSnapshot first);
			byte[] firstPayload =
				first?.JournalPrefix.Frames[0].CopyPayload();
			if (firstPayload != null)
				firstPayload[0] ^= 0xff;
			bool appendedLater = AppendCommand(
				core,
				plan,
				plan.MarkerFrameOrdinal + 4,
				plan.CutSequence + 2,
				14);
			bool completeCaptured = core.TrySnapshotPrefix(
				plan.Generation,
				plan.MarkerFrameOrdinal + 4,
				out CanonicalJoinPointSnapshot complete);
			bool prefixStable =
				firstCaptured
				&& first.JournalPrefix.Frames.Count == 2
				&& first.JournalPrefix.TailFrameCountAtCapture == 1
				&& first.JournalPrefix.Frames[0].CopyPayload()[0] == 11
				&& first.JournalPrefix.ThroughFrameOrdinal
				== plan.MarkerFrameOrdinal + 2;
			bool tailPreserved =
				core.JournalCount == 4
				&& completeCaptured
				&& complete.JournalPrefix.Frames.Count == 4
				&& complete.JournalPrefix.TailFrameCountAtCapture == 0
				&& complete.JournalPrefix.Frames
					.Select(frame => frame.FrameOrdinal)
					.SequenceEqual(
						new[]
						{
							plan.MarkerFrameOrdinal + 1,
							plan.MarkerFrameOrdinal + 2,
							plan.MarkerFrameOrdinal + 3,
							plan.MarkerFrameOrdinal + 4
						});

			return ready
			       && appendedLater
			       && prefixStable
			       && tailPreserved
				? UnitTestResult.Pass(
					"Atomic non-destructive prefixes remain immutable while existing and subsequently appended tail frames stay journalled")
				: UnitTestResult.Fail(
					$"Prefix/tail drifted: ready={ready},"
					+ $"later={appendedLater},prefix={prefixStable},"
					+ $"tail={tailPreserved},count={core.JournalCount},"
					+ $"state={core.State}");
		}

		[UnitTest(
			name: "Invalid canonical prefix cursor does not poison global join",
			category: "Determinism")]
		internal static UnitTestResult
			InvalidPrefixIsRejectedWithoutMutatingReadyState()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			core.ScheduleOrAttach(1, plan);
			core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			core.TryObserveMarker(new CanonicalJoinPointMarker(plan));
			core.TryOpenPostCutJournal(
				plan.Generation,
				plan.CutTick,
				plan.CutSequence);
			bool appended = AppendOpinion(
				core,
				plan,
				plan.MarkerFrameOrdinal + 1,
				plan.CutSequence,
				21);
			bool ready = core.TryCompleteCapture(
				plan.Generation, Digest(9), Digest(27), out _);
			bool futureCursorRejected =
				!core.TrySnapshotPrefix(
					plan.Generation,
					plan.MarkerFrameOrdinal + 2,
					out _)
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Failure == CanonicalJoinPointFailure.None
				&& core.JournalFailure == CanonicalJournalFailure.None;
			bool preCutCursorRejected =
				!core.TrySnapshotPrefix(
					plan.Generation,
					plan.MarkerFrameOrdinal - 1,
					out _)
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Failure == CanonicalJoinPointFailure.None
				&& core.JournalFailure == CanonicalJournalFailure.None;
			bool validCursorStillWorks =
				core.TrySnapshotPrefix(
					plan.Generation,
					plan.MarkerFrameOrdinal + 1,
					out CanonicalJoinPointSnapshot snapshot)
				&& snapshot.JournalPrefix.Frames.Count == 1
				&& snapshot.JournalPrefix.ThroughFrameOrdinal
				== plan.MarkerFrameOrdinal + 1;

			return appended
			       && ready
			       && futureCursorRejected
			       && preCutCursorRejected
			       && validCursorStillWorks
				? UnitTestResult.Pass(
					"Per-client future and pre-cut cursors are rejected without changing the reusable Ready generation")
				: UnitTestResult.Fail(
					$"Invalid cursor poisoned global state: appended={appended},"
					+ $"ready={ready},future={futureCursorRejected},"
					+ $"preCut={preCutCursorRejected},valid="
					+ $"{validCursorStillWorks},state={core.State},"
					+ $"failure={core.Failure},journal="
					+ $"{core.JournalFailure}");
		}

		[UnitTest(
			name: "Canonical journal reuse exposes expiry and capacity rotation",
			category: "Determinism")]
		internal static UnitTestResult
			ReuseExpiryAndCapacityAreObservationalRotationSignals()
		{
			CanonicalJoinPointPlan plan = Plan();
			var expiring = new CanonicalJoinPointCore(
				new CanonicalPostCutJournalLimits(
					maxEntries: 8,
					maxBytes: 4096,
					maxReusableTickSpan: 3));
			expiring.ScheduleOrAttach(1, plan);
			expiring.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			bool opened =
				expiring.TryObserveMarker(
					new CanonicalJoinPointMarker(plan))
				&& expiring.TryOpenPostCutJournal(
					plan.Generation,
					plan.CutTick,
					plan.CutSequence)
				&& expiring.TryCompleteCapture(
					plan.Generation,
					Digest(31),
					Digest(47),
					out _);
			bool ageBoundary =
				opened
				&& !expiring.NeedsRotation(plan.CutTick + 2)
				&& expiring.NeedsRotation(plan.CutTick + 3)
				&& expiring.State == CanonicalJoinPointState.Ready
				&& expiring.TrySnapshotPrefix(
					plan.Generation,
					plan.MarkerFrameOrdinal,
					out _);

			var capacity = new CanonicalJoinPointCore(
				new CanonicalPostCutJournalLimits(
					maxEntries: 1,
					maxBytes: 4096,
					maxReusableTickSpan: 100));
			capacity.ScheduleOrAttach(2, plan);
			capacity.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			capacity.TryObserveMarker(
				new CanonicalJoinPointMarker(plan));
			capacity.TryOpenPostCutJournal(
				plan.Generation,
				plan.CutTick,
				plan.CutSequence);
			bool capacityBoundary =
				AppendOpinion(
					capacity,
					plan,
					plan.MarkerFrameOrdinal + 1,
					plan.CutSequence,
					1)
				&& capacity.TryCompleteCapture(
					plan.Generation,
					Digest(7),
					Digest(23),
					out _)
				&& capacity.NeedsRotation(plan.CutTick + 1)
				&& capacity.State == CanonicalJoinPointState.Ready;

			CanonicalJoinPointPlan rotatedPlan =
				new(
					plan.Generation + 1,
					plan.CutTick + 10,
					plan.CutSequence + 5,
					plan.MarkerFrameOrdinal + 10,
					plan.ProtocolVersion,
					plan.GameBuild);
			bool rotatesExplicitly =
				expiring.Rotate(3, rotatedPlan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew
				&& expiring.State
				== CanonicalJoinPointState.CutScheduled
				&& !expiring.NeedsRotation(rotatedPlan.CutTick);

			return ageBoundary
			       && capacityBoundary
			       && rotatesExplicitly
				? UnitTestResult.Pass(
					"Tick-age expiry and exact capacity expose non-mutating rotation signals, after which the coordinator can install a newer global cut")
				: UnitTestResult.Fail(
					$"Rotation signal drifted: opened={opened},"
					+ $"age={ageBoundary},capacity={capacityBoundary},"
					+ $"rotated={rotatesExplicitly},state="
					+ $"{expiring.State}");
		}

		[UnitTest(
			name: "Canonical rotation prerequisite is atomic across failure seams",
			category: "Determinism")]
		internal static UnitTestResult
			RotationCommitPrerequisiteCannotMixGenerations()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			core.ScheduleOrAttach(1, plan);
			core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			core.TryObserveMarker(new CanonicalJoinPointMarker(plan));
			core.TryOpenPostCutJournal(
				plan.Generation,
				plan.CutTick,
				plan.CutSequence);
			bool ready = core.TryCompleteCapture(
				plan.Generation, Digest(13), Digest(29), out _);
			CanonicalJoinPointIdentity oldIdentity = core.Identity;
			int oldAttachedCount = core.AttachedJoinerCount;
			var nextPlan = new CanonicalJoinPointPlan(
				plan.Generation + 1,
				plan.CutTick + 10,
				plan.CutSequence + 4,
				plan.MarkerFrameOrdinal + 10,
				plan.ProtocolVersion,
				plan.GameBuild);
			int callbackCalls = 0;
			bool rejectedPrerequisite =
				core.Rotate(
					2,
					nextPlan,
					() =>
					{
						callbackCalls++;
						return false;
					})
				== CanonicalJoinPointAdmissionDecision.RejectedInvalidState
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Plan == plan
				&& ReferenceEquals(core.Identity, oldIdentity)
				&& core.AttachedJoinerCount == oldAttachedCount
				&& !core.IsAttached(2);
			bool throwingPrerequisite =
				core.Rotate(
					2,
					nextPlan,
					() =>
					{
						callbackCalls++;
						throw new InvalidOperationException(
							"synthetic Ready rotation failure");
					})
				== CanonicalJoinPointAdmissionDecision.RejectedInvalidState
				&& core.State == CanonicalJoinPointState.Ready
				&& core.Plan == plan
				&& ReferenceEquals(core.Identity, oldIdentity)
				&& core.AttachedJoinerCount == oldAttachedCount;
			bool committed =
				core.Rotate(
					2,
					nextPlan,
					() =>
					{
						callbackCalls++;
						return true;
					})
				== CanonicalJoinPointAdmissionDecision.ScheduledNew
				&& core.State == CanonicalJoinPointState.CutScheduled
				&& core.Plan == nextPlan
				&& core.AttachedJoinerCount == 1
				&& core.IsAttached(2)
				&& !core.IsAttached(1);

			CanonicalJoinPointCore failed = Core();
			failed.ScheduleOrAttach(3, plan);
			failed.Fail(plan.Generation, "synthetic terminal generation");
			bool failedPrerequisiteRejected =
				failed.Rotate(4, nextPlan, () => false)
				== CanonicalJoinPointAdmissionDecision.RejectedInvalidState
				&& failed.State == CanonicalJoinPointState.Failed
				&& failed.Plan == plan
				&& failed.IsAttached(3)
				&& !failed.IsAttached(4);

			CanonicalJoinPointCore empty = Core();
			bool invalidStateDoesNotInvokeCallback =
				empty.Rotate(
					5,
					nextPlan,
					() =>
					{
						callbackCalls++;
						return true;
					})
				== CanonicalJoinPointAdmissionDecision.RejectedInvalidState
				&& callbackCalls == 3
				&& empty.State == CanonicalJoinPointState.Empty;

			return ready
			       && rejectedPrerequisite
			       && throwingPrerequisite
			       && committed
			       && failedPrerequisiteRejected
			       && invalidStateDoesNotInvokeCallback
				? UnitTestResult.Pass(
					"False and throwing Ready prerequisites preserved the exact old Ready/Failed generation; a successful prerequisite transitioned immediately to the new cut")
				: UnitTestResult.Fail(
					$"Rotation transaction mixed generations: ready={ready},"
					+ $"false={rejectedPrerequisite},throw="
					+ $"{throwingPrerequisite},commit={committed},failed="
					+ $"{failedPrerequisiteRejected},invalid="
					+ $"{invalidStateDoesNotInvokeCallback},callbacks="
					+ $"{callbackCalls},state={core.State},generation="
					+ $"{core.CurrentGeneration}");
		}

		[UnitTest(
			name: "Canonical join state machine rejects invalid transitions",
			category: "Determinism")]
		internal static UnitTestResult InvalidTransitionsAreGuarded()
		{
			CanonicalJoinPointPlan plan = Plan();
			CanonicalJoinPointCore core = Core();
			bool emptyGuards =
				!core.TryArmAfterMarkerPublished(
					new CanonicalJoinPointMarker(plan))
				&& !core.TryObserveMarker(
					new CanonicalJoinPointMarker(plan))
				&& !core.TryCompleteCapture(
					plan.Generation, Digest(1), Digest(2), out _)
				&& core.AttachToCurrent(
					1, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.RejectedEmpty
				&& core.State == CanonicalJoinPointState.Empty;
			bool scheduled =
				core.ScheduleOrAttach(1, plan)
				== CanonicalJoinPointAdmissionDecision.ScheduledNew;
			bool prematureReadyRejected =
				!core.TryCompleteCapture(
					plan.Generation, Digest(1), Digest(2), out _)
				&& core.State == CanonicalJoinPointState.CutScheduled;
			bool prematureObservationRejected =
				!core.TryObserveMarker(
					new CanonicalJoinPointMarker(plan))
				&& core.State == CanonicalJoinPointState.CutScheduled;
			bool armed = core.TryArmAfterMarkerPublished(
				new CanonicalJoinPointMarker(plan));
			bool repeatedArmRejected =
				!core.TryArmAfterMarkerPublished(
					new CanonicalJoinPointMarker(plan))
				&& core.State == CanonicalJoinPointState.CutScheduled;
			bool capturing =
				core.TryObserveMarker(new CanonicalJoinPointMarker(plan));
			bool repeatedMarkerRejected =
				!core.TryObserveMarker(new CanonicalJoinPointMarker(plan))
				&& core.State == CanonicalJoinPointState.Capturing;
			bool boundaryOpened =
				core.TryOpenPostCutJournal(
					plan.Generation,
					plan.CutTick,
					plan.CutSequence)
				&& core.PostCutJournalOpen;
			var otherPlan = new CanonicalJoinPointPlan(
				plan.Generation + 1,
				plan.CutTick,
				plan.CutSequence,
				plan.MarkerFrameOrdinal,
				plan.ProtocolVersion,
				plan.GameBuild);
			bool incompatibleRejected =
				core.ScheduleOrAttach(2, otherPlan)
				== CanonicalJoinPointAdmissionDecision.RejectedIncompatible;
			bool wrongFailureRejected =
				!core.Fail(plan.Generation + 1, "wrong generation")
				&& core.State == CanonicalJoinPointState.Capturing;
			bool terminal =
				core.Fail(plan.Generation, "capture aborted")
				&& core.State == CanonicalJoinPointState.Failed
				&& core.AttachToCurrent(
					2, plan.ProtocolVersion, plan.GameBuild)
				== CanonicalJoinPointAdmissionDecision.RejectedFailed
				&& !core.TrySnapshotPrefix(
					plan.Generation, plan.MarkerFrameOrdinal, out _);
			CanonicalJoinPointCore mismatchCore = Core();
			mismatchCore.ScheduleOrAttach(1, plan);
			var sameGenerationMismatch = new CanonicalJoinPointPlan(
				plan.Generation,
				plan.CutTick,
				plan.CutSequence + 1,
				plan.MarkerFrameOrdinal,
				plan.ProtocolVersion,
				plan.GameBuild);
			bool sameGenerationMarkerMismatchIsTerminal =
				!mismatchCore.TryArmAfterMarkerPublished(
					new CanonicalJoinPointMarker(sameGenerationMismatch))
				&& mismatchCore.State == CanonicalJoinPointState.Failed
				&& mismatchCore.Failure
				== CanonicalJoinPointFailure.MarkerMismatch;

			return emptyGuards
			       && scheduled
			       && prematureReadyRejected
			       && prematureObservationRejected
			       && armed
			       && repeatedArmRejected
			       && capturing
			       && repeatedMarkerRejected
			       && boundaryOpened
			       && incompatibleRejected
			       && wrongFailureRejected
			       && terminal
			       && sameGenerationMarkerMismatchIsTerminal
				? UnitTestResult.Pass(
					"Only Empty→CutScheduled→Capturing→Ready/Failed transitions are admitted and the Failed state is terminal")
				: UnitTestResult.Fail(
					$"Invalid transition escaped guards: empty={emptyGuards},"
					+ $"scheduled={scheduled},premature="
					+ $"{prematureReadyRejected},preObserve="
					+ $"{prematureObservationRejected},armed={armed},"
					+ $"repeatArm={repeatedArmRejected},"
					+ $"capturing={capturing},"
					+ $"repeat={repeatedMarkerRejected},incompatible="
					+ $"boundary={boundaryOpened},"
					+ $"{incompatibleRejected},wrongFailure="
					+ $"{wrongFailureRejected},terminal={terminal},"
					+ $"markerMismatch="
					+ $"{sameGenerationMarkerMismatchIsTerminal},"
					+ $"state={core.State}");
		}

		private static CanonicalJoinPointCore Core(
			int maxEntries = 32, int maxBytes = 64 * 1024)
			=> new(new CanonicalPostCutJournalLimits(
				maxEntries, maxBytes));

		private static byte[] Serialize(CanonicalJoinPointPlan plan)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			plan.Serialize(writer);
			return stream.ToArray();
		}

		private static CanonicalJoinPointPlan DeserializeRawPlan(
			CanonicalJoinPointPlan plan)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, true))
			{
				writer.Write(plan.Generation);
				writer.Write(plan.CutTick);
				writer.Write(plan.CutSequence);
				writer.Write(plan.MarkerFrameOrdinal);
				writer.Write(plan.ProtocolVersion);
				writer.Write(plan.GameBuild);
			}
			stream.Position = 0;
			using var reader = new BinaryReader(stream);
			return CanonicalJoinPointPlan.Deserialize(reader);
		}

		private static bool ThrowsInvalidData(System.Action action)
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

		private static CanonicalJoinPointPlan Plan()
			=> new(
				generation: 73,
				cutTick: 1200,
				cutSequence: 900,
				markerFrameOrdinal: 4000,
				protocolVersion: 12,
				gameBuild: 744825);

		private static bool AppendCommand(
			CanonicalJoinPointCore core,
			CanonicalJoinPointPlan plan,
			ulong ordinal,
			ulong commandSequence,
			byte payload)
			=> core.AppendAuthoritativeFrame(
				   plan.Generation,
				   core.LastOpinionTick,
				   ordinal,
				   commandSequence,
				   CanonicalAuthoritativeFrameKind.Command,
				   new[] { payload })
			   == CanonicalJournalAppendResult.Accepted;

		private static bool AppendOpinion(
			CanonicalJoinPointCore core,
			CanonicalJoinPointPlan plan,
			ulong ordinal,
			ulong commandSequence,
			byte payload)
			=> core.AppendAuthoritativeFrame(
				   plan.Generation,
				   core.LastOpinionTick + 1,
				   core.LastOpinionTick + 1,
				   ordinal,
				   commandSequence,
				   CanonicalAuthoritativeFrameKind.TickOpinion,
				   new[] { payload })
			   == CanonicalJournalAppendResult.Accepted;

		private static byte[] Digest(byte seed)
			=> Enumerable.Range(0, CanonicalJoinPointIdentity.Sha256Length)
				.Select(index => unchecked((byte)(seed + index)))
				.ToArray();
	}
}
