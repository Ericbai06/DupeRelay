using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class WorldLoadLifecycleFenceTests
	{
		[UnitTest(
			name: "World load roles carry an exact monotonic operation generation",
			category: "JoinPoint")]
		public static UnitTestResult LoadRolesCarryExactGeneration()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			bool began = machine.TryBegin(
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 41,
				out WorldLoadLifecycleStatus loading,
				out _);
			bool loadingFenced =
				loading.OperationGeneration > 0
				&& loading.Role == WorldLoadRole.ClientSnapshot
				&& loading.Phase == WorldLoadLifecyclePhase.Loading
				&& loading.BlocksWorldDispatch
				&& loading.BlocksSimulationAdvance;
			bool duplicateRejected = !machine.TryBegin(
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 41,
				out _,
				out _);
			bool loaded = machine.TryMarkWorldLoaded(
				loading.OperationGeneration,
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 41,
				generatedWorld: false,
				out WorldLoadLifecycleStatus awaiting,
				out _);
			bool continued = machine.TryBeginContinuation(
				loading.OperationGeneration,
				out WorldLoadLifecycleStatus continuation,
				out _);
			bool completed = machine.TryCompleteContinuation(
				loading.OperationGeneration,
				WorldLoadRole.ClientSnapshot,
				out WorldLoadLifecycleStatus terminal,
				out _);
			bool nextBegan = machine.TryBegin(
				WorldLoadRole.HostBootstrap,
				snapshotGeneration: 0,
				out WorldLoadLifecycleStatus next,
				out _);

			bool passed = began
			              && loadingFenced
			              && duplicateRejected
			              && loaded
			              && awaiting.Phase
			              == WorldLoadLifecyclePhase.AwaitingWorldSpawn
			              && continued
			              && continuation.Phase
			              == WorldLoadLifecyclePhase.Continuing
			              && completed
			              && terminal.Phase
			              == WorldLoadLifecyclePhase.Completed
			              && nextBegan
			              && next.OperationGeneration
			              > loading.OperationGeneration;
			return passed
				? UnitTestResult.Pass(
					"Explicit load role, snapshot, phase, and operation "
					+ "generation remain exact across world replacement")
				: UnitTestResult.Fail(
					$"World-load generation contract drifted: began={began}, "
					+ $"fenced={loadingFenced}, duplicate={duplicateRejected}, "
					+ $"loaded={loaded}, continued={continued}, "
					+ $"completed={completed}, next={nextBegan}");
		}

		[UnitTest(
			name: "Stale asynchronous host callbacks cannot release a newer load",
			category: "JoinPoint")]
		public static UnitTestResult StaleHostCallbacksCannotReleaseNewLoad()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			if (!BeginHostContinuation(
				    machine, out long firstGeneration, out string failure)
			    || !machine.TryCompleteContinuation(
				    firstGeneration,
				    WorldLoadRole.HostBootstrap,
				    out _,
				    out failure)
			    || !BeginHostContinuation(
				    machine, out long secondGeneration, out failure))
				return UnitTestResult.Fail(
					"Could not arrange two host lifecycle generations: "
					+ failure);

			bool staleSuccessRejected =
				!machine.TryCompleteContinuation(
					firstGeneration,
					WorldLoadRole.HostBootstrap,
					out _,
					out _);
			bool staleFailureRejected =
				!machine.TryFail(
					firstGeneration,
					"stale callback",
					out _,
					out _);
			WorldLoadLifecycleStatus current = machine.Status;
			bool newerUnchanged =
				current.OperationGeneration == secondGeneration
				&& current.Phase == WorldLoadLifecyclePhase.Continuing
				&& current.CanConsumePersistedHostBaseline
				&& current.BlocksSimulationAdvance;
			bool exactSuccessAccepted =
				machine.TryCompleteContinuation(
					secondGeneration,
					WorldLoadRole.HostBootstrap,
					out _,
					out _);

			return staleSuccessRejected && staleFailureRejected
			       && newerUnchanged && exactSuccessAccepted
				? UnitTestResult.Pass(
					"LAN or Steam callbacks can only complete their exact "
					+ "world-load generation")
				: UnitTestResult.Fail(
					$"Stale callback fence drifted: success="
					+ $"{staleSuccessRejected}, failure={staleFailureRejected}, "
					+ $"newer={newerUnchanged}, exact={exactSuccessAccepted}");
		}

		[UnitTest(
			name: "Delayed host callbacks bind both start attempt and load generation",
			category: "JoinPoint")]
		public static UnitTestResult DelayedHostCallbacksBindBothGenerations()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			if (!BeginHostContinuation(
				    machine, out long firstGeneration, out string failure))
				return UnitTestResult.Fail(
					"Could not arrange host continuation: " + failure);
			WorldLoadLifecycleStatus first = machine.Status;
			bool exactAccepted =
				WorldLoadLifecycleFence.IsExactHostStartCallback(
					first,
					firstGeneration,
					isCurrentStartAttempt: true);
			bool staleAttemptRejected =
				!WorldLoadLifecycleFence.IsExactHostStartCallback(
					first,
					firstGeneration,
					isCurrentStartAttempt: false);
			if (!machine.TryCompleteContinuation(
				    firstGeneration,
				    WorldLoadRole.HostBootstrap,
				    out _,
				    out failure)
			    || !BeginHostContinuation(
				    machine, out long secondGeneration, out failure))
				return UnitTestResult.Fail(
					"Could not arrange replacement host continuation: "
					+ failure);
			WorldLoadLifecycleStatus second = machine.Status;
			bool staleLoadRejected =
				!WorldLoadLifecycleFence.IsExactHostStartCallback(
					second,
					firstGeneration,
					isCurrentStartAttempt: true);
			bool currentPairAccepted =
				WorldLoadLifecycleFence.IsExactHostStartCallback(
					second,
					secondGeneration,
					isCurrentStartAttempt: true);
			bool ordinaryHostAccepted =
				WorldLoadLifecycleFence.IsExactHostStartCallback(
					second,
					operationGeneration: 0,
					isCurrentStartAttempt: true);
			bool invalidGenerationRejected =
				!WorldLoadLifecycleFence.IsExactHostStartCallback(
					second,
					operationGeneration: -1,
					isCurrentStartAttempt: true);

			return exactAccepted
			       && staleAttemptRejected
			       && staleLoadRejected
			       && currentPairAccepted
			       && ordinaryHostAccepted
			       && invalidGenerationRejected
				? UnitTestResult.Pass(
					"LAN and Steam delayed starts require the exact server "
					+ "attempt and world-load continuation generations")
				: UnitTestResult.Fail(
					$"Delayed host guard drifted: exact={exactAccepted}, "
					+ $"attempt={staleAttemptRejected}, load="
					+ $"{staleLoadRejected}, pair={currentPairAccepted}, "
					+ $"ordinary={ordinaryHostAccepted}, invalid="
					+ $"{invalidGenerationRejected}");
		}

		[UnitTest(
			name: "Reload control pump classifies Steam and LAN receive coupling",
			category: "JoinPoint")]
		public static UnitTestResult ControlPumpClassifiesTransportCoupling()
		{
			WorldLoadControlPumpPlan steamBeforeAdmission =
				WorldLoadControlPumpPolicy.ClassifyTransport(
					WorldLoadTransportPumpKind.Steamworks,
					WorldLoadControlPumpEndpoint.Host,
					exactFrameAdmissionInstalled: false);
			WorldLoadControlPumpPlan steamAfterAdmission =
				WorldLoadControlPumpPolicy.ClassifyTransport(
					WorldLoadTransportPumpKind.Steamworks,
					WorldLoadControlPumpEndpoint.Host,
					exactFrameAdmissionInstalled: true);
			WorldLoadControlPumpPlan lanHostBeforeAdmission =
				WorldLoadControlPumpPolicy.ClassifyTransport(
					WorldLoadTransportPumpKind.Riptide,
					WorldLoadControlPumpEndpoint.Host,
					exactFrameAdmissionInstalled: false);
			WorldLoadControlPumpPlan lanHostAfterAdmission =
				WorldLoadControlPumpPolicy.ClassifyTransport(
					WorldLoadTransportPumpKind.Riptide,
					WorldLoadControlPumpEndpoint.Host,
					exactFrameAdmissionInstalled: true);
			WorldLoadControlPumpPlan lanClientAfterAdmission =
				WorldLoadControlPumpPolicy.ClassifyTransport(
					WorldLoadTransportPumpKind.Riptide,
					WorldLoadControlPumpEndpoint.Client,
					exactFrameAdmissionInstalled: true);

				bool steamSplit =
					steamBeforeAdmission.Action
					== WorldLoadControlPumpAction.CallbacksOnly
					&& !steamBeforeAdmission.CallsTransportUpdate
				&& !steamBeforeAdmission.CallsExplicitReceive
				&& !steamBeforeAdmission.RequiresExactFrameAdmission
				&& steamAfterAdmission.Action
				== WorldLoadControlPumpAction
					.GuardedUpdateAndExplicitReceive
				&& steamAfterAdmission.CallsTransportUpdate
				&& steamAfterAdmission.CallsExplicitReceive
				&& steamAfterAdmission.RequiresExactFrameAdmission;
			bool lanCoupled =
				lanHostBeforeAdmission.Action
				== WorldLoadControlPumpAction.Stopped
				&& !lanHostBeforeAdmission.CallsTransportUpdate
				&& lanHostAfterAdmission.Action
				== WorldLoadControlPumpAction.GuardedUpdate
				&& lanHostAfterAdmission.CallsTransportUpdate
				&& !lanHostAfterAdmission.CallsExplicitReceive
				&& lanHostAfterAdmission.RequiresExactFrameAdmission
				&& lanClientAfterAdmission.Action
				== WorldLoadControlPumpAction
					.GuardedUpdateAndExplicitReceive
				&& lanClientAfterAdmission.CallsTransportUpdate
				&& lanClientAfterAdmission.CallsExplicitReceive
				&& lanClientAfterAdmission.RequiresExactFrameAdmission;

			return steamSplit && lanCoupled
				? UnitTestResult.Pass(
					"Steam can keep callback health without polling receive; "
					+ "Riptide Update remains stopped until exact frame "
					+ "admission guards its coupled callbacks")
				: UnitTestResult.Fail(
					$"Transport pump classification drifted: steam="
					+ $"{steamSplit}, lan={lanCoupled}");
		}

		[UnitTest(
			name: "Reload control frames require exact generation token and connection",
			category: "JoinPoint")]
		public static UnitTestResult ControlFramesRequireExactLeaseProof()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			if (!machine.TryBegin(
				    WorldLoadRole.ClientCanonicalReload,
				    snapshotGeneration: 107,
				    out WorldLoadLifecycleStatus lifecycle,
				    out string failure))
				return UnitTestResult.Fail(
					"Could not arrange canonical client lifecycle: " + failure);
			var lease = new WorldLoadControlPumpLease(
				lifecycle.OperationGeneration,
				canonicalGeneration: 107,
				leaseCapability: 991,
				reconnectToken: 701,
				peerId: 17,
				connectionGeneration: 23);
			var exact = new WorldLoadControlFrameProof(
				canonicalGeneration: 107,
				leaseCapability: 991,
				reconnectToken: 701,
				senderId: 17,
				connectionGeneration: 23);
			bool exactAccepted =
				WorldLoadControlPumpPolicy.ClassifyFrame(
					lifecycle, lease, exact, isDeclaredReloadControl: true)
				== WorldLoadControlFrameAdmission.AdmitControl;
			bool worldStateRejected =
				WorldLoadControlPumpPolicy.ClassifyFrame(
					lifecycle, lease, exact, isDeclaredReloadControl: false)
				== WorldLoadControlFrameAdmission.RejectWorldState;
			bool staleReceiverOperationRejected =
				WorldLoadControlPumpPolicy.ClassifyFrame(
					lifecycle,
					new WorldLoadControlPumpLease(
						lifecycle.OperationGeneration + 1,
						lease.CanonicalGeneration,
						lease.LeaseCapability,
						lease.ReconnectToken,
						lease.PeerId,
						lease.ConnectionGeneration),
					exact,
					isDeclaredReloadControl: true)
					== WorldLoadControlFrameAdmission.RejectInvalidControl;
			bool wrongCanonicalRejected = RejectControl(
					lifecycle,
					lease,
					new WorldLoadControlFrameProof(
						exact.CanonicalGeneration + 1,
						exact.LeaseCapability,
						exact.ReconnectToken,
						exact.SenderId,
						exact.ConnectionGeneration));
			bool swappedCapabilityRejected = RejectControl(
					lifecycle,
					lease,
					new WorldLoadControlFrameProof(
						exact.CanonicalGeneration,
						exact.LeaseCapability + 1,
						exact.ReconnectToken,
						exact.SenderId,
						exact.ConnectionGeneration));
			bool wrongTokenRejected = RejectControl(
					lifecycle,
					lease,
					new WorldLoadControlFrameProof(
						exact.CanonicalGeneration,
						exact.LeaseCapability,
						exact.ReconnectToken + 1,
						exact.SenderId,
						exact.ConnectionGeneration));
			bool wrongPeerRejected = RejectControl(
				lifecycle,
				lease,
				new WorldLoadControlFrameProof(
					exact.CanonicalGeneration,
					exact.LeaseCapability,
					exact.ReconnectToken,
					exact.SenderId + 1,
					exact.ConnectionGeneration));
			bool staleConnectionRejected = RejectControl(
				lifecycle,
				lease,
				new WorldLoadControlFrameProof(
					exact.CanonicalGeneration,
					exact.LeaseCapability,
					exact.ReconnectToken,
					exact.SenderId,
					exact.ConnectionGeneration - 1));

			machine.TryFail(
				lifecycle.OperationGeneration,
				"test terminal",
				out WorldLoadLifecycleStatus terminal,
				out _);
			bool terminalRejected = RejectControl(terminal, lease, exact);
			var joinMachine = new WorldLoadLifecycleStateMachine();
			joinMachine.TryBegin(
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 107,
				out WorldLoadLifecycleStatus joiningClient,
				out _);
			bool joiningRoleRejected =
				RejectControl(joiningClient, lease, exact);

			return exactAccepted
			       && worldStateRejected
				       && staleReceiverOperationRejected
				       && wrongCanonicalRejected
				       && swappedCapabilityRejected
			       && wrongTokenRejected
			       && wrongPeerRejected
			       && staleConnectionRejected
			       && terminalRejected
			       && joiningRoleRejected
				? UnitTestResult.Pass(
					"Only an active canonical role with an exact per-peer "
					+ "operation, cut, token, and rotated connection may "
					+ "enter the load control plane")
				: UnitTestResult.Fail(
						$"Reload control proof drifted: exact={exactAccepted}, "
						+ $"world={worldStateRejected}, operation="
						+ $"{staleReceiverOperationRejected}, canonical="
						+ $"{wrongCanonicalRejected}, token={wrongTokenRejected}, "
						+ $"capability={swappedCapabilityRejected}, "
					+ $"peer={wrongPeerRejected}, connection="
					+ $"{staleConnectionRejected}, terminal="
					+ $"{terminalRejected}, joining={joiningRoleRejected}");
		}

		[UnitTest(
			name: "Wire Ready waits for seal ordered tail and final proof",
			category: "JoinPoint")]
		public static UnitTestResult FinalReadyRejectsEarlyOrUnorderedProof()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			if (!machine.TryBegin(
				    WorldLoadRole.ClientCanonicalReload,
				    snapshotGeneration: 131,
				    out WorldLoadLifecycleStatus lifecycle,
				    out string failure))
				return UnitTestResult.Fail(
					"Could not arrange client reload: " + failure);
			var complete = new WorldLoadFinalReadyProof(
				lifecycle.OperationGeneration,
				canonicalGeneration: 131,
				nativeSnapshotLoaded: true,
				baselineValidated: true,
				fixedSealValidated: true,
				markerFrameOrdinal: 400,
				tailAppliedThroughFrameOrdinal: 417,
				commitFrameOrdinal: 417,
				tickConverged: true,
				commitProofMatched: true);
			bool exactAccepted =
				WorldLoadControlPumpPolicy.CanPublishFinalReady(
					lifecycle, complete);
			bool baselineOnlyRejected = !CanReady(
				lifecycle, complete,
				fixedSeal: false,
				tailThrough: complete.MarkerFrameOrdinal,
				commit: complete.CommitFrameOrdinal,
				tickConverged: false,
				commitMatched: false);
			bool tailGapRejected = !CanReady(
				lifecycle, complete,
				fixedSeal: true,
				tailThrough: complete.CommitFrameOrdinal - 1,
				commit: complete.CommitFrameOrdinal,
				tickConverged: true,
				commitMatched: true);
			bool tailAheadRejected = !CanReady(
				lifecycle, complete,
				fixedSeal: true,
				tailThrough: complete.CommitFrameOrdinal + 1,
				commit: complete.CommitFrameOrdinal,
				tickConverged: true,
				commitMatched: true);
			var stale = new WorldLoadFinalReadyProof(
				complete.OperationGeneration + 1,
				complete.CanonicalGeneration,
				complete.NativeSnapshotLoaded,
				complete.BaselineValidated,
				complete.FixedSealValidated,
				complete.MarkerFrameOrdinal,
				complete.TailAppliedThroughFrameOrdinal,
				complete.CommitFrameOrdinal,
				complete.TickConverged,
				complete.CommitProofMatched);
			bool staleOperationRejected =
				!WorldLoadControlPumpPolicy.CanPublishFinalReady(
					lifecycle, stale);
			var joiningMachine = new WorldLoadLifecycleStateMachine();
			joiningMachine.TryBegin(
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 131,
				out WorldLoadLifecycleStatus joining,
				out _);
			var joiningProof = new WorldLoadFinalReadyProof(
				joining.OperationGeneration,
				complete.CanonicalGeneration,
				complete.NativeSnapshotLoaded,
				complete.BaselineValidated,
				complete.FixedSealValidated,
				complete.MarkerFrameOrdinal,
				complete.TailAppliedThroughFrameOrdinal,
				complete.CommitFrameOrdinal,
				complete.TickConverged,
				complete.CommitProofMatched);
			bool joiningAcceptedOnlyAtFinalProof =
				WorldLoadControlPumpPolicy.CanPublishFinalReady(
					joining, joiningProof);

			return exactAccepted
			       && baselineOnlyRejected
			       && tailGapRejected
			       && tailAheadRejected
			       && staleOperationRejected
			       && joiningAcceptedOnlyAtFinalProof
				? UnitTestResult.Pass(
					"Existing peers and new joiners cannot publish Ready "
					+ "until exact seal validation, gap-free tail catch-up, "
					+ "tick convergence, and commit proof")
				: UnitTestResult.Fail(
					$"Final Ready admission drifted: exact={exactAccepted}, "
					+ $"early={baselineOnlyRejected}, gap={tailGapRejected}, "
					+ $"ahead={tailAheadRejected}, stale="
					+ $"{staleOperationRejected}, joiner="
					+ $"{joiningAcceptedOnlyAtFinalProof}");
		}

		[UnitTest(
			name: "Failed host start is terminal and cannot consume restore state",
			category: "JoinPoint")]
		public static UnitTestResult FailedHostStartIsTerminal()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			if (!BeginHostContinuation(
				    machine, out long generation, out string failure))
				return UnitTestResult.Fail(
					"Could not arrange host continuation: " + failure);
			bool failed = machine.TryFail(
				generation,
				"listen socket failed",
				out WorldLoadLifecycleStatus terminal,
				out _);
			bool lateSuccessRejected =
				!machine.TryCompleteContinuation(
					generation,
					WorldLoadRole.HostBootstrap,
					out _,
					out _);
			bool replacementAllowed = machine.TryBegin(
				WorldLoadRole.Standalone,
				snapshotGeneration: 0,
				out WorldLoadLifecycleStatus replacement,
				out _);

			return failed
			       && terminal.Phase == WorldLoadLifecyclePhase.Failed
			       && terminal.FailureReason == "listen socket failed"
			       && !terminal.CanConsumePersistedHostBaseline
			       && !terminal.BlocksSimulationAdvance
			       && lateSuccessRejected
			       && replacementAllowed
			       && replacement.OperationGeneration > generation
				? UnitTestResult.Pass(
					"Failed bootstrap cannot later restore or release a stale "
					+ "generation and a clean standalone load may proceed")
				: UnitTestResult.Fail(
					$"Failed host-start lifecycle drifted: failed={failed}, "
					+ $"phase={terminal.Phase}, restore="
					+ $"{terminal.CanConsumePersistedHostBaseline}, "
					+ $"late={lateSuccessRejected}, replacement="
					+ $"{replacementAllowed}");
		}

		[UnitTest(
			name: "Failed joining-client load stays fenced until transport teardown",
			category: "JoinPoint")]
		public static UnitTestResult ClientSnapshotFailureRequiresTeardown()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			bool began = machine.TryBegin(
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 61,
				out WorldLoadLifecycleStatus loading,
				out _);
			bool failed = machine.TryFail(
				loading.OperationGeneration,
				"downloaded save could not load",
				out WorldLoadLifecycleStatus terminal,
				out _);
			bool prematureClearRejected =
				!machine.TryClearAfterTeardown(
					loading.OperationGeneration,
					transportTeardownComplete: false,
					out _);
			bool exactTeardownAccepted =
				machine.TryClearAfterTeardown(
					loading.OperationGeneration,
					transportTeardownComplete: true,
					out _);

			return began
			       && failed
			       && terminal.RequiresTeardown
			       && terminal.BlocksWorldDispatch
			       && terminal.BlocksSimulationAdvance
			       && prematureClearRejected
			       && exactTeardownAccepted
				? UnitTestResult.Pass(
					"A failed joining-client replacement cannot resume the "
					+ "old or partial world before transport teardown")
				: UnitTestResult.Fail(
					$"Client load failure fence drifted: began={began}, "
					+ $"failed={failed}, teardown={terminal.RequiresTeardown}, "
					+ $"blocked={terminal.BlocksWorldDispatch}, early="
					+ $"{prematureClearRejected}, exact={exactTeardownAccepted}");
		}

		[UnitTest(
			name: "Symmetric host reload remains teardown-fenced and unsupported",
			category: "JoinPoint")]
		public static UnitTestResult SymmetricReloadRemainsFailClosed()
		{
			WorldLoadSymmetricReloadDependencies.ResetForTests();
			var machine = new WorldLoadLifecycleStateMachine();
			bool began = machine.TryBegin(
				WorldLoadRole.HostCanonicalReload,
				snapshotGeneration: 73,
				out WorldLoadLifecycleStatus loading,
				out _);
			bool loaded = began && machine.TryMarkWorldLoaded(
				loading.OperationGeneration,
				WorldLoadRole.HostCanonicalReload,
				snapshotGeneration: 73,
				generatedWorld: false,
				out _,
				out _);
			WorldLoadLifecycleStatus continuation = default;
			bool continued = loaded && machine.TryBeginContinuation(
				loading.OperationGeneration,
				out continuation,
				out _);
			WorldLoadLifecycleStatus terminal = default;
			bool failed = continued && machine.TryFail(
				loading.OperationGeneration,
				"transport control pump is not integrated",
				out terminal,
				out _);
			bool replacementRejected = !machine.TryBegin(
				WorldLoadRole.Standalone,
				snapshotGeneration: 0,
				out _,
				out _);
			bool prematureClearRejected =
				!machine.TryClearAfterTeardown(
					loading.OperationGeneration,
					transportTeardownComplete: false,
					out _);
			bool teardownAccepted = machine.TryClearAfterTeardown(
				loading.OperationGeneration,
				transportTeardownComplete: true,
				out _);
			WorldLoadLifecycleStatus publicBefore =
				WorldLoadLifecycleFence.Current;
				bool publicScaffoldRejected =
					continuation.CanConsumePersistedHostBaseline
					&& !WorldLoadLifecycleFence.SymmetricReloadSupported
				&& !WorldLoadLifecycleFence.TryBeginHostCanonicalReload(
					snapshotGeneration: 73,
					out _,
					out _)
				&& !WorldLoadLifecycleFence.TryBeginClientCanonicalReload(
					snapshotGeneration: 73,
					out _,
					out _)
				&& !WorldLoadLifecycleFence.TryRecordSuccessfulLoad(
					WorldLoadRole.HostCanonicalReload,
					snapshotGeneration: 73,
					generatedWorld: false,
					out _,
					out _);
			WorldLoadLifecycleStatus publicAfter =
				WorldLoadLifecycleFence.Current;
				bool publicScaffoldNonMutating =
				publicBefore.OperationGeneration
				== publicAfter.OperationGeneration
				&& publicBefore.Role == publicAfter.Role
				&& publicBefore.Phase == publicAfter.Phase
				&& publicBefore.SnapshotGeneration
					== publicAfter.SnapshotGeneration;
				WorldLoadSymmetricReloadDependencies.ResetForTests();

			return failed
			       && terminal.RequiresTeardown
			       && terminal.BlocksWorldDispatch
			       && terminal.BlocksSimulationAdvance
			       && replacementRejected
			       && prematureClearRejected
			       && teardownAccepted
			       && publicScaffoldRejected
			       && publicScaffoldNonMutating
				? UnitTestResult.Pass(
					"Host canonical reload cannot start publicly and a failed "
					+ "internal scaffold stays fenced until exact teardown")
				: UnitTestResult.Fail(
					$"Symmetric reload fail-closed contract drifted: failed="
					+ $"{failed}, teardown={terminal.RequiresTeardown}, "
					+ $"replacement={replacementRejected}, earlyClear="
					+ $"{prematureClearRejected}, clear={teardownAccepted}, "
					+ $"public={publicScaffoldRejected}, nonMutating="
					+ $"{publicScaffoldNonMutating}");
		}

		[UnitTest(
			name: "Existing-peer canonical reload is not a joining client snapshot",
			category: "JoinPoint")]
		public static UnitTestResult ExistingPeerReloadHasDistinctRole()
		{
			var machine = new WorldLoadLifecycleStateMachine();
			bool began = machine.TryBegin(
				WorldLoadRole.ClientCanonicalReload,
				snapshotGeneration: 91,
				out WorldLoadLifecycleStatus loading,
				out _);
			bool joinRoleRejected = !machine.TryMarkWorldLoaded(
				loading.OperationGeneration,
				WorldLoadRole.ClientSnapshot,
				snapshotGeneration: 91,
				generatedWorld: false,
				out _,
				out _);
			bool exactRoleAccepted = machine.TryMarkWorldLoaded(
				loading.OperationGeneration,
				WorldLoadRole.ClientCanonicalReload,
				snapshotGeneration: 91,
				generatedWorld: false,
				out _,
				out _);
			bool continued = exactRoleAccepted
				&& machine.TryBeginContinuation(
					loading.OperationGeneration,
					out _,
					out _);
			WorldLoadLifecycleStatus terminal = default;
			bool failed = continued
				&& machine.TryFail(
					loading.OperationGeneration,
					"preserved client transport proof is unavailable",
					out terminal,
					out _);

			return began
			       && loading.Role == WorldLoadRole.ClientCanonicalReload
			       && joinRoleRejected
			       && exactRoleAccepted
			       && failed
			       && terminal.RequiresTeardown
			       && terminal.BlocksWorldDispatch
				? UnitTestResult.Pass(
					"Already-playing client reload has distinct ownership and "
					+ "remains fenced without preserved transport proof")
				: UnitTestResult.Fail(
					$"Existing-peer load role drifted: began={began}, "
					+ $"role={loading.Role}, joinRejected={joinRoleRejected}, "
					+ $"exact={exactRoleAccepted}, failed={failed}");
		}

		[UnitTest(
			name: "World dispatch fence precedes scheduled callback execution",
			category: "JoinPoint")]
		public static UnitTestResult DispatchFencePrecedesScheduler()
		{
			MethodInfo update = AccessTools.Method(
				typeof(NetworkingComponent),
				"Update");
			MethodInfo fence = AccessTools.PropertyGetter(
				typeof(WorldLoadLifecycleFence),
				nameof(WorldLoadLifecycleFence.ShouldBlockWorldDispatch));
			MethodInfo scheduler = AccessTools.Method(
				typeof(ONI_Together.Misc.UnityTaskScheduler),
				nameof(ONI_Together.Misc.UnityTaskScheduler.Tick));
			if (update == null || fence == null || scheduler == null)
				return UnitTestResult.Fail(
					"World dispatch fence or scheduler method is missing");

			List<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(update).ToList();
			int fenceIndex = instructions.FindIndex(instruction =>
				instruction.Operand is MethodInfo method
				&& ReflectionExecutionGraph.Same(method, fence));
			int schedulerIndex = instructions.FindIndex(instruction =>
				instruction.Operand is MethodInfo method
				&& ReflectionExecutionGraph.Same(method, scheduler));
			return fenceIndex >= 0
			       && schedulerIndex >= 0
			       && fenceIndex < schedulerIndex
				? UnitTestResult.Pass(
					"Fail-closed world-load admission runs before any queued "
					+ "callback can mutate old or replacement world state")
				: UnitTestResult.Fail(
					$"Scheduler escaped the world-load fence: fence="
					+ $"{fenceIndex}, scheduler={schedulerIndex}");
		}

		[UnitTest(
			name: "Canonical save payload is immutable and consumed exactly once",
			category: "JoinPoint")]
		public static UnitTestResult CanonicalSavePayloadIsSingleUse()
		{
			var gate = new CanonicalSaveCaptureGate();
			byte[] source = { 1, 2, 3, 4 };
			bool staged = gate.TryStage(19, source, out _);
			source[0] = 99;
			bool consumed = gate.TryConsume(
				out long generation,
				out byte[] payload,
				out _);
			payload[1] = 88;
			bool duplicateRejected =
				!gate.TryConsume(out _, out _, out _);
			bool staleCloseRejected =
				!gate.TryClose(18, requireConsumed: true, out _);
			bool exactCloseAccepted =
				gate.TryClose(19, requireConsumed: true, out _);
			bool nextStaged = gate.TryStage(
				20,
				new byte[] { 7 },
				out _);
			bool unconsumedFailsClosed =
				!gate.TryClose(20, requireConsumed: true, out _)
				&& !gate.HasActiveCapture;

			return staged
			       && consumed
			       && generation == 19
			       && payload[0] == 1
			       && duplicateRejected
			       && staleCloseRejected
			       && exactCloseAccepted
			       && nextStaged
			       && unconsumedFailsClosed
				? UnitTestResult.Pass(
					"Canonical baseline bytes are cloned, generation-bound, "
					+ "single-use, and an unconsumed save fails closed")
				: UnitTestResult.Fail(
					$"Canonical save capture drifted: staged={staged}, "
					+ $"consumed={consumed}, generation={generation}, "
					+ $"immutable={payload?[0]}, duplicate={duplicateRejected}, "
					+ $"stale={staleCloseRejected}, exact={exactCloseAccepted}, "
					+ $"next={nextStaged}, unconsumed={unconsumedFailsClosed}");
		}

		private static bool BeginHostContinuation(
			WorldLoadLifecycleStateMachine machine,
			out long generation,
			out string failure)
		{
			generation = 0;
			if (!machine.TryBegin(
				    WorldLoadRole.HostBootstrap,
				    snapshotGeneration: 0,
				    out WorldLoadLifecycleStatus loading,
				    out failure))
				return false;
			generation = loading.OperationGeneration;
			return machine.TryMarkWorldLoaded(
				       generation,
				       WorldLoadRole.HostBootstrap,
				       snapshotGeneration: 0,
				       generatedWorld: false,
				       out _,
				       out failure)
			       && machine.TryBeginContinuation(
				       generation,
				       out _,
				       out failure);
		}

		private static bool RejectControl(
			WorldLoadLifecycleStatus lifecycle,
			WorldLoadControlPumpLease lease,
			WorldLoadControlFrameProof proof)
			=> WorldLoadControlPumpPolicy.ClassifyFrame(
				lifecycle,
				lease,
				proof,
				isDeclaredReloadControl: true)
			   == WorldLoadControlFrameAdmission.RejectInvalidControl;

		private static bool CanReady(
			WorldLoadLifecycleStatus lifecycle,
			WorldLoadFinalReadyProof template,
			bool fixedSeal,
			ulong tailThrough,
			ulong commit,
			bool tickConverged,
			bool commitMatched)
			=> WorldLoadControlPumpPolicy.CanPublishFinalReady(
				lifecycle,
				new WorldLoadFinalReadyProof(
					template.OperationGeneration,
					template.CanonicalGeneration,
					template.NativeSnapshotLoaded,
					template.BaselineValidated,
					fixedSeal,
					template.MarkerFrameOrdinal,
					tailThrough,
					commit,
					tickConverged,
					commitMatched));
	}
}
