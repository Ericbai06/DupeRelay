using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalJoinPointCoordinatorTests
	{
		[UnitTest(
			name: "Unsupported canonical admission is observational",
			category: "Determinism")]
		internal static UnitTestResult
			UnsupportedAdmissionDoesNotAllocateOrMutate()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				CanonicalJoinPointCoordinatorStatus before =
					CanonicalJoinPointCoordinator.Current;
				CanonicalJoinPointAdmission admission =
					CanonicalJoinPointCoordinator.PlanOrAttachForTests(
						joinerId: 41,
						symmetricReloadSupported: false,
						Plan(generation: 7));
				CanonicalJoinPointCoordinatorStatus after =
					CanonicalJoinPointCoordinator.Current;
				bool exact =
					admission.Result
					== CanonicalJoinPointAdmissionResult.Unsupported
					&& before.State == CanonicalJoinPointState.Empty
					&& after.State == CanonicalJoinPointState.Empty
					&& after.Generation == before.Generation
					&& after.AttachedJoinerCount
					== before.AttachedJoinerCount
					&& after.ProgressRevision
					== before.ProgressRevision
					&& !CanonicalJoinPointCoordinator.BlocksOrdinarySave;
				return exact
					? UnitTestResult.Pass(
						"Unsupported admission changed no generation, attachment, progress, or save fence state")
					: UnitTestResult.Fail(
						$"Unsupported admission mutated coordinator: "
						+ $"result={admission.Result},before="
						+ $"{before.State}/{before.Generation}/"
						+ $"{before.ProgressRevision},after={after.State}/"
						+ $"{after.Generation}/{after.ProgressRevision},"
						+ $"attached={after.AttachedJoinerCount}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		[UnitTest(
			name: "Ordinary save stays queued throughout canonical cut ownership",
			category: "Determinism")]
		internal static UnitTestResult
			CanonicalCutDefersQueuedOrdinarySaveWithoutMutation()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			DeterministicSaveCoordinator.Reset();
			try
			{
				CanonicalJoinPointAdmission admission =
					CanonicalJoinPointCoordinator.PlanOrAttachForTests(
						joinerId: 42,
						symmetricReloadSupported: true,
						Plan(generation: 8));
				DeterministicSaveCoordinator.Enqueue(
					loader: null,
					filename: "must-not-run.sav",
					isAutoSave: true,
					updateSavePointer: true);
				DeterministicSaveCoordinator.RunReady();
				bool exact =
					admission.Accepted
					&& CanonicalJoinPointCoordinator.BlocksOrdinarySave
					&& DeterministicSaveCoordinator
						.PendingCountForTests == 1
					&& !DeterministicSaveCoordinator.IsExecuting;
				return exact
					? UnitTestResult.Pass(
						"The cut ownership fence left the queued save untouched for a later post-restore tick")
					: UnitTestResult.Fail(
						$"Ordinary save crossed the cut: admission="
						+ $"{admission.Result},blocked="
						+ $"{CanonicalJoinPointCoordinator.BlocksOrdinarySave},"
						+ $"pending="
						+ $"{DeterministicSaveCoordinator.PendingCountForTests},"
						+ $"executing={DeterministicSaveCoordinator.IsExecuting}");
			}
			finally
			{
				DeterministicSaveCoordinator.Reset();
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		[UnitTest(
			name: "Canonical capture waits for exact boundary opinion",
			category: "Determinism")]
		internal static UnitTestResult
			CaptureCannotRunBeforeBoundaryOpinionPublication()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				CanonicalJoinPointPlan plan = Plan(generation: 9);
				if (!ArrangeObservedMarker(plan, joinerId: 43))
					return UnitTestResult.Fail(
						"Could not arrange the observed canonical marker");
				int saveCalls = 0;
				bool premature =
					CanonicalJoinPointCoordinator
						.TryCaptureObservedBoundaryAfterTickForTests(
							plan.CutTick,
							plan.CutSequence,
							() => Baseline(plan),
							(_, _) =>
							{
								saveCalls++;
								return ("premature.sav", new byte[] { 1 });
							},
							out _);
				bool boundary =
					CanonicalJoinPointCoordinator
						.TryCompleteBoundaryOpinionBroadcast(
							plan.Generation,
							plan.CutTick,
							plan.CutSequence,
							allSent: true,
							out string boundaryFailure);
				bool captured =
					CanonicalJoinPointCoordinator
						.TryCaptureObservedBoundaryAfterTickForTests(
							plan.CutTick,
							plan.CutSequence,
							() => Baseline(plan),
							(_, _) =>
							{
								saveCalls++;
								return (
									"exact.sav",
									new byte[] { 1, 2, 3, 4 });
							},
							out string captureFailure);
				bool exact =
					!premature
					&& boundary
					&& captured
					&& saveCalls == 1
					&& CanonicalJoinPointCoordinator.Current.State
					== CanonicalJoinPointState.Ready;
				return exact
					? UnitTestResult.Pass(
						"Save capture ran exactly once, only after the exact cut opinion opened the post-cut journal")
					: UnitTestResult.Fail(
						$"Boundary capture ordering drifted: premature="
						+ $"{premature},boundary={boundary},captured="
						+ $"{captured},saveCalls={saveCalls},"
						+ $"boundaryFailure={boundaryFailure},"
						+ $"captureFailure={captureFailure}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		[UnitTest(
			name: "Canonical artifact reuses one save and stable baseline commitment",
			category: "Determinism")]
		internal static UnitTestResult
			ArtifactIsCachedImmutableAndGenerationNormalized()
		{
			string firstCommitment = CaptureCommitment(
				generation: 10,
				elapsed: 3.25,
				out bool firstImmutable,
				out int firstSaveCalls);
			string secondCommitment = CaptureCommitment(
				generation: 11,
				elapsed: 3.25,
				out bool secondImmutable,
				out int secondSaveCalls);
			string changedCommitment = CaptureCommitment(
				generation: 12,
				elapsed: 3.5,
				out bool changedImmutable,
				out int changedSaveCalls);
			bool exact =
				firstCommitment.Length == 64
				&& firstCommitment == secondCommitment
				&& firstCommitment != changedCommitment
				&& firstImmutable
				&& secondImmutable
				&& changedImmutable
				&& firstSaveCalls == 1
				&& secondSaveCalls == 1
				&& changedSaveCalls == 1;
			return exact
				? UnitTestResult.Pass(
					"Each generation captured one cached immutable save; equal baselines shared a generation-normalized commitment and changed state did not")
				: UnitTestResult.Fail(
					$"Canonical artifact identity drifted: first="
					+ $"{firstCommitment},second={secondCommitment},"
					+ $"changed={changedCommitment},immutable="
					+ $"{firstImmutable}/{secondImmutable}/"
					+ $"{changedImmutable},saveCalls={firstSaveCalls}/"
					+ $"{secondSaveCalls}/{changedSaveCalls}");
		}

		[UnitTest(
			name: "Canonical host reload handoff is immutable and one-shot",
			category: "Determinism")]
		internal static UnitTestResult
			HostReloadHandoffCannotBeRetakenOrMutated()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				CanonicalJoinPointPlan plan = Plan(generation: 13);
				string firstFailure = null;
				if (!ArrangeObservedMarker(plan, joinerId: 45)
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
						    () => Baseline(plan),
						    (_, _) => (
							    "handoff.sav",
							    new byte[] { 7, 8, 9 }),
						    out _)
				    || !CanonicalJoinPointCoordinator
					    .TryTakeHostReloadCapture(
						    out CanonicalHostReloadHandoff handoff,
						    out firstFailure))
					return UnitTestResult.Fail(
						"Could not create host reload handoff: "
						+ firstFailure);
				byte[] first = handoff.CopySaveBytes();
				first[0] ^= 0xff;
				byte[] second = handoff.CopySaveBytes();
				bool retaken =
					CanonicalJoinPointCoordinator
						.TryTakeHostReloadCapture(
							out _,
							out string secondFailure);
				bool exact =
					handoff.Generation == plan.Generation
					&& handoff.Baseline.Tick == plan.CutTick
					&& first[0] != second[0]
					&& !retaken
					&& !string.IsNullOrEmpty(secondFailure);
				return exact
					? UnitTestResult.Pass(
						"The reload controller receives one immutable cut capture and duplicate consumption fails closed")
					: UnitTestResult.Fail(
						$"Host handoff drifted: generation="
						+ $"{handoff.Generation},retaken={retaken},"
						+ $"immutable={first[0] != second[0]},"
						+ $"failure={secondFailure}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		[UnitTest(
			name: "WorldData provider exposes only the exact published canonical seal",
			category: "Determinism")]
		internal static UnitTestResult
			WorldDataProviderRejectsPrematureStaleAndNonHostReads()
		{
			bool originalHost = MultiplayerSession.IsTransportHost;
			const long generation = 34;
			const ulong joinerId = 134;
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				MultiplayerSession.SetTransportHost(true);
				bool installed =
					WorldDataRequestPacket
						.HasCanonicalWorldSealProviderForTests;
				bool premature =
					WorldDataRequestPacket
						.TryGetCanonicalWorldSealForTests(
							generation, out _, out string prematureFailure);
				CanonicalJoinPointPlan plan = Plan(generation);
				bool published =
					ArrangeObservedMarker(plan, joinerId)
					&& CanonicalJoinPointCoordinator
						.TryCompleteBoundaryOpinionBroadcast(
							plan.Generation,
							plan.CutTick,
							plan.CutSequence,
							allSent: true,
							out _)
					&& CanonicalJoinPointCoordinator
						.TryCaptureObservedBoundaryAfterTickForTests(
							plan.CutTick,
							plan.CutSequence,
							() => Baseline(plan),
							(_, _) => (
								"world-seal.sav",
								new byte[] { 5, 4, 3, 2, 1 }),
							out _)
					&& TryPublishSyntheticSeal(generation);
				CanonicalJoinPointArtifact publishedArtifact = null;
				bool exactRead =
					published
					&& CanonicalJoinPointCoordinator.TryGetReadyArtifact(
						joinerId,
						out publishedArtifact)
					&& WorldDataRequestPacket
						.TryGetCanonicalWorldSealForTests(
							generation,
							out WorldDataRequestPacket
								.CanonicalWorldSealArtifact worldSeal,
							out _)
					&& worldSeal.MatchesPublishedIdentity(
						publishedArtifact.Identity);
				bool mismatchedBaselineRejected =
					exactRead
					&& TryCreateSyntheticPostReloadSeal(
						out CanonicalPostReloadSeal syntheticSeal)
					&& !WorldDataRequestPacket.CanonicalWorldSealArtifact
						.TryCreatePublished(
							publishedArtifact.Identity,
							hostPresentationTick: 0,
							Baseline(plan, elapsed: 99.0),
							syntheticSeal.Grid,
							syntheticSeal.Lifecycle,
							out _,
							out string mismatchFailure)
					&& mismatchFailure?.Contains(
						"frozen_baseline_identity_mismatch")
					== true;
				bool stale =
					WorldDataRequestPacket
						.TryGetCanonicalWorldSealForTests(
							generation + 1, out _, out string staleFailure);
				MultiplayerSession.SetTransportHost(false);
				bool nonHost =
					WorldDataRequestPacket
						.TryGetCanonicalWorldSealForTests(
							generation, out _, out string nonHostFailure);
				CanonicalJoinPointCoordinator.ResetSessionState();
				MultiplayerSession.SetTransportHost(true);
				bool afterReset =
					WorldDataRequestPacket
						.TryGetCanonicalWorldSealForTests(
							generation, out _, out string resetFailure);
				bool exact =
					installed
					&& !premature
					&& published
					&& exactRead
					&& mismatchedBaselineRejected
					&& !stale
					&& !nonHost
					&& !afterReset
					&& !string.IsNullOrWhiteSpace(prematureFailure)
					&& !string.IsNullOrWhiteSpace(staleFailure)
					&& !string.IsNullOrWhiteSpace(nonHostFailure)
					&& !string.IsNullOrWhiteSpace(resetFailure);
				return exact
					? UnitTestResult.Pass(
						"WorldData consumes one cached post-reload seal, and premature, stale-generation, reset, and non-host reads fail closed")
					: UnitTestResult.Fail(
						$"Canonical WorldData provider drifted: installed="
						+ $"{installed},premature={premature},published="
						+ $"{published},exactRead={exactRead},"
						+ $"mismatchRejected={mismatchedBaselineRejected},"
						+ $"stale={stale},"
						+ $"nonHost={nonHost},afterReset={afterReset},"
						+ $"prematureFailure={prematureFailure},"
						+ $"staleFailure={staleFailure},"
						+ $"nonHostFailure={nonHostFailure},"
						+ $"resetFailure={resetFailure}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
				MultiplayerSession.SetTransportHost(originalHost);
			}
		}

		[UnitTest(
			name: "Canonical reload offers stage before and activate after the boundary opinion",
			category: "Determinism")]
		internal static UnitTestResult
			ReloadLeaseStagingAndBarrierActivationStayPhaseSeparated()
		{
			const BindingFlags methods =
				BindingFlags.Static
				| BindingFlags.Public
				| BindingFlags.NonPublic;
			MethodInfo markerCommit =
				typeof(CanonicalJoinPointCoordinator).GetMethod(
					"CommitPublishedMarkerLocked", methods);
			MethodInfo stage =
				typeof(CanonicalJoinPointCoordinator).GetMethod(
					"TryStagePreCutPeerReloadOffersLocked", methods);
			MethodInfo boundary =
				typeof(CanonicalJoinPointCoordinator).GetMethod(
					nameof(CanonicalJoinPointCoordinator
						.TryCompleteBoundaryOpinionBroadcast),
					methods);
			MethodInfo activate =
				typeof(CanonicalJoinPointCoordinator).GetMethod(
					"TryActivatePreCutPeerReloadsLocked", methods);
			MethodInfo postTick =
				typeof(CanonicalJoinPointCoordinator).GetMethod(
					nameof(CanonicalJoinPointCoordinator
						.TryProcessPendingBoundaryAfterTick),
					methods);
			MethodInfo readyStage = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager.TryStageCanonicalPeerReloadOffer),
				methods);
			MethodInfo readyActivate = typeof(ReadyManager).GetMethod(
				nameof(ReadyManager.TryActivateStagedCanonicalPeerReload),
				methods);
			bool markerReachesStage =
				ReflectionExecutionGraph.ReachesWithinType(
					markerCommit, stage);
			bool stageReachesReadyStage =
				ReflectionExecutionGraph.ReachesWithinType(
					stage, readyStage);
			bool stageReachesReadyActivate =
				ReflectionExecutionGraph.ReachesWithinType(
					stage, readyActivate);
			bool boundaryReachesActivate =
				ReflectionExecutionGraph.ReachesWithinType(
					boundary, activate);
			bool activateReachesReadyActivate =
				ReflectionExecutionGraph.ReachesWithinType(
					activate, readyActivate);
			bool markerReachesActivate =
				ReflectionExecutionGraph.ReachesWithinType(
					markerCommit, activate);
			bool postTickReachesStage =
				ReflectionExecutionGraph.ReachesWithinType(
					postTick, stage);
			bool postTickReachesActivate =
				ReflectionExecutionGraph.ReachesWithinType(
					postTick, activate);
			bool exact =
				markerCommit != null
				&& stage != null
				&& boundary != null
				&& activate != null
				&& postTick != null
				&& readyStage != null
				&& readyActivate != null
				&& markerReachesStage
				&& stageReachesReadyStage
				&& !stageReachesReadyActivate
				&& boundaryReachesActivate
				&& activateReachesReadyActivate
				&& !markerReachesActivate
				&& !postTickReachesStage
				&& !postTickReachesActivate;
			return exact
				? UnitTestResult.Pass(
					"Marker commit sends immutable lease offers without changing Ready state; only successful exact-boundary opinion completion activates the barriers")
				: UnitTestResult.Fail(
					"Canonical lease offer staging and boundary activation "
					+ $"drifted: markerStage={markerReachesStage},"
					+ $"stageReadyStage={stageReachesReadyStage},"
					+ $"stageReadyActivate={stageReachesReadyActivate},"
					+ $"boundaryActivate={boundaryReachesActivate},"
					+ $"activateReadyActivate={activateReachesReadyActivate},"
					+ $"markerActivate={markerReachesActivate},"
					+ $"postTickStage={postTickReachesStage},"
					+ $"postTickActivate={postTickReachesActivate}");
		}

		[UnitTest(
			name: "Canonical capture terminal failures release the exact schedule fence",
			category: "Determinism")]
		internal static UnitTestResult
			CaptureFailureAlwaysReleasesCanonicalReservation()
		{
			string[] stages =
			[
				"capture",
				"save",
				"identity-commit",
			];
			var failures = new List<string>();
			for (int index = 0; index < stages.Length; index++)
			{
				if (!CaptureFailureReleasesReservation(
					    generation: 20 + index,
					    stages[index],
					    out string detail))
					failures.Add($"{stages[index]}: {detail}");
			}
			return failures.Count == 0
				? UnitTestResult.Pass(
					"Capture, save, and identity-commit terminal paths each failed the generation and released its exact deterministic schedule fence")
				: UnitTestResult.Fail(string.Join("; ", failures));
		}

		[UnitTest(
			name: "Canonical capture remains fenced until artifact exposure",
			category: "Determinism")]
		internal static UnitTestResult
			CaptureCommitCannotExposeOrAdmitCommandBeforeFenceRelease()
		{
			using (var fixture = new CanonicalHostSchedulerTestScope())
			{
				string boundaryFailure = null;
				if (!fixture.Ready
				    || !DeterministicSimulation.TryPlanCanonicalCut(
					    generation: 32,
					    markerFrameOrdinal: 2032,
					    ProtocolCompatibility.CurrentProtocolVersion,
					    ProtocolCompatibility.GameBuild,
					    out CanonicalJoinPointPlan plan)
				    || !ArrangeObservedMarker(plan, joinerId: 232)
				    || !CanonicalJoinPointCoordinator
					    .TryCompleteBoundaryOpinionBroadcast(
						    plan.Generation,
						    plan.CutTick,
						    plan.CutSequence,
						    allSent: true,
						    out boundaryFailure)
				    || !DeterministicSimulation
					    .TryReserveCanonicalCut(plan))
					return UnitTestResult.Fail(
						"Could not arrange fenced capture: "
						+ boundaryFailure);

				bool snapshotVisibleDuringRelease = true;
				bool handoffVisibleDuringRelease = true;
				bool commandAdmittedDuringRelease = true;
				bool captured =
					CanonicalJoinPointCoordinator
						.TryCaptureObservedBoundaryWithReleaseProbeForTests(
							plan.CutTick,
							plan.CutSequence,
							() => Baseline(plan),
							(_, _) => (
								"atomic-capture.sav",
								new byte[] { 6, 5, 4 }),
							exactPlan =>
							{
								snapshotVisibleDuringRelease =
									CanonicalJoinPointCoordinator
										.Current.SnapshotReady;
								handoffVisibleDuringRelease =
									CanonicalJoinPointCoordinator
										.TryTakeHostReloadCapture(
											out _,
											out _);
								commandAdmittedDuringRelease =
									DeterministicSimulation
										.ScheduleHostCommand(
											new SpeedChangePacket(
												SpeedChangePacket
													.SpeedState.Normal));
								return DeterministicSimulation
									.TryReleaseCanonicalCutReservation(
										exactPlan);
							},
							out string captureFailure);
				bool handoffVisibleAfterRelease =
					CanonicalJoinPointCoordinator
						.TryTakeHostReloadCapture(out _, out _);
				bool commandAdmittedAfterRelease =
					DeterministicSimulation.ScheduleHostCommand(
						new SpeedChangePacket(
							SpeedChangePacket.SpeedState.Normal));
				bool exact =
					captured
					&& !snapshotVisibleDuringRelease
					&& !handoffVisibleDuringRelease
					&& !commandAdmittedDuringRelease
					&& handoffVisibleAfterRelease
					&& commandAdmittedAfterRelease;
				return exact
					? UnitTestResult.Pass(
						"Staged capture remained invisible and ordinary command admission stayed fenced until the exact reservation release")
					: UnitTestResult.Fail(
						$"Capture fence visibility drifted: captured="
						+ $"{captured},snapshotDuring="
						+ $"{snapshotVisibleDuringRelease},handoffDuring="
						+ $"{handoffVisibleDuringRelease},commandDuring="
						+ $"{commandAdmittedDuringRelease},handoffAfter="
						+ $"{handoffVisibleAfterRelease},commandAfter="
						+ $"{commandAdmittedAfterRelease},failure="
						+ captureFailure);
			}
		}

		[UnitTest(
			name: "Post-marker terminal paths clear reservation and retain terminal fence",
			category: "Determinism")]
		internal static UnitTestResult
			BoundaryFailureCannotPermanentlyOwnScheduleReservation()
		{
			using (var fixture = new CanonicalHostSchedulerTestScope())
			{
				if (!fixture.Ready
				    || !DeterministicSimulation.TryPlanCanonicalCut(
					    generation: 33,
					    markerFrameOrdinal: 2033,
					    ProtocolCompatibility.CurrentProtocolVersion,
					    ProtocolCompatibility.GameBuild,
					    out CanonicalJoinPointPlan plan)
				    || !ArrangeObservedMarker(plan, joinerId: 233)
				    || !DeterministicSimulation
					    .TryReserveCanonicalCut(plan))
					return UnitTestResult.Fail(
						"Could not arrange post-marker failure");
				bool completed =
					CanonicalJoinPointCoordinator
						.TryCompleteBoundaryOpinionBroadcast(
							plan.Generation,
							plan.CutTick,
							plan.CutSequence,
							allSent: false,
							out string failure);
				CanonicalJoinPointCoordinatorStatus status =
					CanonicalJoinPointCoordinator.Current;
				bool exact =
					!completed
					&& status.State == CanonicalJoinPointState.Failed
					&& !DeterministicSimulation
						.IsCanonicalCutReservationHeldForTests(plan)
					&& DeterministicSimulation
						.IsCanonicalTerminalFenceHeldForTests(plan)
					&& !string.IsNullOrWhiteSpace(failure);
				return exact
					? UnitTestResult.Pass(
						"A failed frozen-peer boundary broadcast dropped exact reservation ownership but kept command admission terminally fenced")
					: UnitTestResult.Fail(
						$"Post-marker terminal cleanup drifted: completed="
						+ $"{completed},state={status.State},reservation="
						+ $"{DeterministicSimulation
							.IsCanonicalCutReservationHeldForTests(plan)},"
						+ $"terminal={DeterministicSimulation
							.IsCanonicalTerminalFenceHeldForTests(plan)},"
						+ $"failure={failure}");
			}
		}

		[UnitTest(
			name: "Marker publication exceptions terminate the exact cut generation",
			category: "Determinism")]
		internal static UnitTestResult
			MarkerPublisherThrowReleasesReservationAndKeepsTerminalFence()
		{
			using (var fixture = new CanonicalHostSchedulerTestScope())
			{
				if (!fixture.Ready
				    || !DeterministicSimulation.TryPlanCanonicalCut(
					    generation: 35,
					    markerFrameOrdinal: 2035,
					    ProtocolCompatibility.CurrentProtocolVersion,
					    ProtocolCompatibility.GameBuild,
					    out CanonicalJoinPointPlan plan)
				    || !CanonicalJoinPointCoordinator
					    .PlanOrAttachForTests(
						    joinerId: 235,
						    symmetricReloadSupported: true,
						    plan)
					    .Accepted
				    || !DeterministicSimulation.TryReserveCanonicalCut(plan))
					return UnitTestResult.Fail(
						"Could not arrange throwing marker publication");
				bool published =
					CanonicalJoinPointCoordinator
						.TryPublishPlannedCutWithThrowForTests(
							plan.Generation, out string failure);
				CanonicalJoinPointCoordinatorStatus status =
					CanonicalJoinPointCoordinator.Current;
				bool duplicateRelease =
					DeterministicSimulation
						.TryReleaseCanonicalCutReservation(plan);
				bool exact =
					!published
					&& status.State == CanonicalJoinPointState.Failed
					&& !DeterministicSimulation
						.IsCanonicalCutReservationHeldForTests(plan)
					&& DeterministicSimulation
						.IsCanonicalTerminalFenceHeldForTests(plan)
					&& !duplicateRelease
					&& failure?.Contains(
						"stage=canonical_marker_publication")
					== true
					&& failure.Contains(
						"synthetic marker target snapshot failure");
				return exact
					? UnitTestResult.Pass(
						"A thrown target snapshot failed the generation, released exact reservation ownership once, and retained the terminal command fence")
					: UnitTestResult.Fail(
						$"Thrown marker publication cleanup drifted: "
						+ $"published={published},state={status.State},"
						+ $"reservation={DeterministicSimulation
							.IsCanonicalCutReservationHeldForTests(plan)},"
						+ $"terminal={DeterministicSimulation
							.IsCanonicalTerminalFenceHeldForTests(plan)},"
						+ $"duplicateRelease={duplicateRelease},"
						+ $"failure={failure}");
			}
		}

		[UnitTest(
			name: "Uncommitted save admission probe is observational",
			category: "Determinism")]
		internal static UnitTestResult
			RequireCommittedAdmissionCannotAttachRequester()
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			try
			{
				CanonicalJoinPointAdmission planned =
					CanonicalJoinPointCoordinator.PlanOrAttachForTests(
						joinerId: 81,
						symmetricReloadSupported: true,
						Plan(generation: 31));
				CanonicalJoinPointCoordinatorStatus before =
					CanonicalJoinPointCoordinator.Current;
				bool admitted =
					CanonicalJoinPointCoordinator
						.TryRequireCommittedAdmission(
							joinerId: 82,
							out _,
							out _);
				CanonicalJoinPointCoordinatorStatus after =
					CanonicalJoinPointCoordinator.Current;
				bool exact =
					planned.Accepted
					&& !admitted
					&& after.State == before.State
					&& after.Generation == before.Generation
					&& after.AttachedJoinerCount
					== before.AttachedJoinerCount
					&& after.ProgressRevision
					== before.ProgressRevision;
				return exact
					? UnitTestResult.Pass(
						"An unrelated raw save requester could not attach, advance, or otherwise mutate the planned canonical generation")
					: UnitTestResult.Fail(
						$"Committed-admission probe mutated state: admitted="
						+ $"{admitted},before={before.State}/"
						+ $"{before.Generation}/{before.AttachedJoinerCount}/"
						+ $"{before.ProgressRevision},after={after.State}/"
						+ $"{after.Generation}/{after.AttachedJoinerCount}/"
						+ $"{after.ProgressRevision}");
			}
			finally
			{
				CanonicalJoinPointCoordinator.ResetSessionState();
			}
		}

		private static bool CaptureFailureReleasesReservation(
			long generation,
			string stage,
			out string detail)
		{
			detail = null;
			using (var fixture = new CanonicalHostSchedulerTestScope())
			{
				string boundaryFailure = null;
				if (!fixture.Ready
				    || !DeterministicSimulation.TryPlanCanonicalCut(
					    generation,
					    markerFrameOrdinal: (ulong)(2000 + generation),
					    ProtocolCompatibility.CurrentProtocolVersion,
					    ProtocolCompatibility.GameBuild,
					    out CanonicalJoinPointPlan plan)
				    || !ArrangeObservedMarker(
					    plan, (ulong)(200 + generation))
				    || !CanonicalJoinPointCoordinator
					    .TryCompleteBoundaryOpinionBroadcast(
						    plan.Generation,
						    plan.CutTick,
						    plan.CutSequence,
						    allSent: true,
						    out boundaryFailure)
				    || !DeterministicSimulation
					    .TryReserveCanonicalCut(plan))
				{
					detail =
						$"arrangement failed; boundary={boundaryFailure}";
					return false;
				}

				Func<DeterministicBaseline> capture = stage == "capture"
					? () => throw new InvalidOperationException(
						"synthetic capture failure")
					: () => Baseline(plan);
				Func<long, DeterministicBaseline,
					(string FileName, byte[] Bytes)> save =
					stage switch
					{
						"save" => (_, _) =>
							throw new InvalidOperationException(
								"synthetic save failure"),
						"identity-commit" => (_, _) =>
						{
							CanonicalJoinPointCoordinator.TryFailReload(
								plan.Generation,
								"synthetic concurrent terminal transition");
							return (
								"identity-race.sav",
								new byte[] { 9, 8, 7 });
						},
						_ => (_, _) => (
							"capture-failure.sav",
							new byte[] { 1, 2, 3 }),
					};

				bool captured =
					CanonicalJoinPointCoordinator
						.TryCaptureObservedBoundaryAfterTick(
							plan.CutTick,
							plan.CutSequence,
							capture,
							save,
							out string captureFailure);
				CanonicalJoinPointCoordinatorStatus status =
					CanonicalJoinPointCoordinator.Current;
				bool reservationWasReleased =
					!DeterministicSimulation
						.IsCanonicalCutReservationHeldForTests(plan);
				bool terminalFenceInstalled =
					DeterministicSimulation
						.IsCanonicalTerminalFenceHeldForTests(plan);
				bool exact =
					!captured
					&& status.State == CanonicalJoinPointState.Failed
					&& reservationWasReleased
					&& terminalFenceInstalled
					&& !string.IsNullOrWhiteSpace(captureFailure);
				if (!exact)
					detail =
						$"captured={captured},state={status.State},"
						+ $"released={reservationWasReleased},"
						+ $"terminal={terminalFenceInstalled},"
						+ $"failure={captureFailure}";
				return exact;
			}
		}

		private sealed class CanonicalHostSchedulerTestScope : IDisposable
		{
			private readonly bool _originalSession;
			private readonly bool _originalHost;
			private readonly ulong _originalHostId;

			internal bool Ready { get; }

			internal CanonicalHostSchedulerTestScope()
			{
				_originalSession = MultiplayerSession.InSession;
				_originalHost = MultiplayerSession.IsTransportHost;
				_originalHostId = MultiplayerSession.HostUserID;
				CanonicalJoinPointCoordinator.ResetSessionState();
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 1;
				FieldInfo random = typeof(DeterministicSimulation).GetField(
					"_random",
					BindingFlags.Static | BindingFlags.NonPublic);
				if (random == null)
					return;
				random.SetValue(null, new DeterministicRandom(1));
				Ready = true;
			}

			public void Dispose()
			{
				DeterministicSimulation.Reset();
				CanonicalJoinPointCoordinator.ResetSessionState();
				MultiplayerSession.SetTransportHost(_originalHost);
				MultiplayerSession.HostUserID = _originalHostId;
				MultiplayerSession.InSession = _originalSession;
			}
		}

		private static string CaptureCommitment(
			long generation,
			double elapsed,
			out bool immutable,
			out int saveCalls)
		{
			CanonicalJoinPointCoordinator.ResetSessionState();
			int calls = 0;
			saveCalls = 0;
			immutable = false;
			CanonicalJoinPointPlan plan = Plan(generation);
			if (!ArrangeObservedMarker(
				    plan, (ulong)(100 + generation))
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
					    () => Baseline(plan, elapsed),
					    (_, _) =>
					    {
						    calls++;
						    return (
							    "cached.sav",
							    new byte[] { 4, 3, 2, 1 });
					    },
					    out _)
			    || !TryPublishSyntheticSeal(plan.Generation)
			    || !CanonicalJoinPointCoordinator.TryGetReadyArtifact(
				    (ulong)(100 + generation),
				    out CanonicalJoinPointArtifact first)
			    || !CanonicalJoinPointCoordinator.TryGetReadyArtifact(
				    (ulong)(100 + generation),
				    out CanonicalJoinPointArtifact second))
			{
				saveCalls = calls;
				return string.Empty;
			}

			byte[] firstBytes = first.CopySaveBytes();
			firstBytes[0] ^= 0xff;
			immutable =
				ReferenceEquals(first, second)
				&& first.CopySaveBytes()[0] != firstBytes[0]
				&& first.SaveByteCount == 4;
			saveCalls = calls;
			return first.Identity.StableBaselineCommitmentHex;
		}

		private static bool ArrangeObservedMarker(
			CanonicalJoinPointPlan plan, ulong joinerId)
		{
			CanonicalJoinPointAdmission admission =
				CanonicalJoinPointCoordinator.PlanOrAttachForTests(
					joinerId,
					symmetricReloadSupported: true,
					plan);
			return admission.Accepted
			       && CanonicalJoinPointCoordinator
				       .TryArmPublishedCutForTests(
					       plan.Generation,
					       new Dictionary<ulong, long>())
			       && CanonicalJoinPointCoordinator
				       .TryObserveMarkerExecution(
					       plan.Generation,
					       plan.CutTick,
					       plan.CutSequence,
					       out _);
		}

		private static bool TryPublishSyntheticSeal(long generation)
			=> TryCreateSyntheticPostReloadSeal(
				   out CanonicalPostReloadSeal seal)
			   && CanonicalJoinPointCoordinator
				   .TryPublishPostReloadSealForTests(
					   generation,
					   seal,
					   hostReloadCompleted: true,
					   out _);

		private static bool TryCreateSyntheticPostReloadSeal(
			out CanonicalPostReloadSeal seal)
		{
			seal = default;
			byte[] gridDigest =
				Enumerable.Repeat((byte)0x2a, 32).ToArray();
			byte[] lifecycleDigest =
				Enumerable.Repeat((byte)0x5c, 32).ToArray();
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
			       && (seal = new CanonicalPostReloadSeal(
				       grid, lifecycle)).IsValid;
		}

		private static DeterministicBaseline Baseline(
			CanonicalJoinPointPlan plan, double elapsed = 0d)
			=> Protocol12DeterministicFixture.CreateBaseline(
				tick: plan.CutTick,
				elapsedSimulationTime: elapsed,
				commandSequence: plan.CutSequence);

		private static CanonicalJoinPointPlan Plan(long generation)
			=> new(
				generation,
				cutTick: 20,
				cutSequence: 7,
				markerFrameOrdinal: (ulong)(1000 + generation),
				protocolVersion:
				ProtocolCompatibility.CurrentProtocolVersion,
				gameBuild: ProtocolCompatibility.GameBuild);
	}
}
