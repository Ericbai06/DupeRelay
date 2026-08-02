using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ONI_Together.DebugTools.UnitTests;

public static class ReconnectFailureTests
{
	[UnitTest(name: "In-game handshake mismatch is terminal", category: "Networking")]
	public static UnitTestResult InGameMismatchCannotRemainConnected()
	{
		if (!GameClient.ShouldTerminateConnectionValidation(inMenu: false)
		    || GameClient.ShouldTerminateConnectionValidation(inMenu: true))
			return UnitTestResult.Fail("World-load validation mismatch could remain silently connected");

		return UnitTestResult.Pass("In-game validation failures terminate the reconnect state machine");
	}

	[UnitTest(name: "Reconnect start failures retain finite retry policy", category: "Networking")]
	public static UnitTestResult ReconnectStartFailureUsesFiniteRetryPolicy()
	{
		if (!GameClient.ShouldRetryReconnectStartFailure(inGame: true, attempt: 1)
		    || GameClient.ShouldRetryReconnectStartFailure(inGame: false, attempt: 1)
		    || !GameClient.ShouldRetryReconnectStartFailure(
			    inGame: false, allowPreGameReconnect: true, attempt: 1)
		    || GameClient.ShouldRetryReconnectStartFailure(inGame: true, attempt: 5))
			return UnitTestResult.Fail("Reconnect start failure can loop forever or stop before its retry budget");

		if (!GameClient.ShouldRetryConnection(
			    isInGame: false,
			    allowPreGameReconnect: true,
			    Networking.States.ClientState.Connecting,
			    attempt: 0)
		    || GameClient.ShouldRetryConnection(
			    isInGame: false,
			    allowPreGameReconnect: true,
			    Networking.States.ClientState.Connecting,
			    attempt: 5))
			return UnitTestResult.Fail("Agent join retries are not bounded by the transport retry budget");
		if (GameClient.ShouldRetryConnection(
			    isInGame: true,
			    allowPreGameReconnect: false,
			    Networking.States.ClientState.Disconnected,
			    attempt: 0,
			    worldStateTrusted: false))
			return UnitTestResult.Fail(
				"A terminal deterministic world was admitted to transport reconnect");

		return UnitTestResult.Pass(
			"Reconnect startup and Debug Agent joins are bounded and require a trustworthy world");
	}

	[UnitTest(
		name: "Deterministic terminal fault fences every delayed reconnect",
		category: "Networking")]
	public static UnitTestResult TerminalWorldFaultFencesReconnect()
	{
		const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
		FieldInfo generationField = typeof(GameClient).GetField(
			"_sessionControlGeneration", flags);
		if (generationField == null)
			return UnitTestResult.Fail(
				"Session-control generation could not be isolated");
		long originalGeneration = (long)generationField.GetValue(null);
		try
		{
			GameClient.ResetTerminalWorldFault();
			long before = GameClient.CaptureSessionControlGeneration();
			GameClient.MarkTerminalWorldFault("synthetic deterministic mismatch");
			long after = GameClient.CaptureSessionControlGeneration();
			bool latched = !GameClient.IsWorldStateTrusted
			               && GameClient.TerminalWorldFault.Contains(
				               "deterministic mismatch",
				               StringComparison.Ordinal)
			               && after > before
			               && !GameClient.IsCurrentSessionControlGeneration(before);
			bool noRetry = !GameClient.ShouldRetryConnection(
				isInGame: true,
				Networking.States.ClientState.Disconnected,
				attempt: 0);
			GameClient.MarkTerminalWorldFault("later transport callback");
			bool firstCauseWins =
				GameClient.TerminalWorldFault.Contains(
					"synthetic deterministic mismatch",
					StringComparison.Ordinal);
			long afterRepeat = GameClient.CaptureSessionControlGeneration();
			bool idempotentFence = afterRepeat == after;
			return latched && noRetry && firstCauseWins && idempotentFence
				? UnitTestResult.Pass(
					"First terminal world fault invalidates delayed work and blocks reconnect")
				: UnitTestResult.Fail(
					$"Terminal reconnect fence drifted: latched={latched},"
					+ $"retry={noRetry},firstCause={firstCauseWins},"
					+ $"idempotentFence={idempotentFence}");
		}
		finally
		{
			GameClient.ResetTerminalWorldFault();
			GameClient.ResetReconnectState();
			ReadyManager.ResetSessionState();
			generationField.SetValue(null, originalGeneration);
		}
	}

	[UnitTest(
		name: "Terminal world fault cancels baseline admission without erasing its first cause",
		category: "Networking")]
	public static UnitTestResult
		TerminalWorldFaultCancelsBaselineAdmissionAndPreservesCause()
	{
		bool originalSession = MultiplayerSession.InSession;
		bool originalHost = MultiplayerSession.IsTransportHost;
		const long generation = 17;
		try
		{
			ReadyManager.ResetSessionState();
			DeterministicSimulation.Reset();
			GameClient.ResetTerminalWorldFault();
			MultiplayerSession.InSession = true;
			MultiplayerSession.SetTransportHost(false);
			bool arranged =
				ReadyManager.TryBeginClientSnapshot(generation)
				&& DeterministicSimulation.ApplyBaseline(
					generation,
					Protocol12DeterministicFixture.CreateBaseline(tick: 9))
				&& DeterministicSimulation.HasBaseline(generation);
			if (!arranged)
				return UnitTestResult.Fail(
					"Could not arrange a pending client baseline admission");

			DeterministicSimulation.AcceptSessionDesync(
				reporterId: 41,
				tick: 9,
				reason: "synthetic terminal baseline cause");

			bool admissionCancelled =
				!DeterministicSimulation.HasBaseline(generation)
				&& DeterministicSimulation.IsBaselineRejected(generation)
				&& ReadyManager.ClientSnapshotGeneration == 0
				&& WorldDataPacket.GetTransferStatus() == null;
			bool causePreserved =
				DeterministicSimulation.IsDesynced
				&& DeterministicSimulation.DesyncReason.Contains(
					"synthetic terminal baseline cause",
					StringComparison.Ordinal)
				&& GameClient.TerminalWorldFault.Contains(
					"synthetic terminal baseline cause",
					StringComparison.Ordinal);
			return admissionCancelled && causePreserved
				? UnitTestResult.Pass(
					"Terminal cleanup invalidates mutation and commit ownership while retaining the first deterministic cause")
				: UnitTestResult.Fail(
					$"Terminal baseline cleanup drifted: cancelled="
					+ $"{admissionCancelled},cause={causePreserved}");
		}
		finally
		{
			ReadyManager.ResetSessionState();
			DeterministicSimulation.Reset();
			GameClient.ResetTerminalWorldFault();
			MultiplayerSession.SetTransportHost(originalHost);
			MultiplayerSession.InSession = originalSession;
		}
	}

	[UnitTest(
		name: "Deterministic desync and reconnect production paths share the terminal trust gate",
		category: "Networking")]
	public static UnitTestResult TerminalWorldFaultProductionPathsAreClosed()
	{
		MethodInfo reportLocalDesync = AccessTools.Method(
			typeof(DeterministicSimulation), "ReportLocalDesync");
		MethodInfo markTerminal = AccessTools.Method(
			typeof(GameClient), nameof(GameClient.MarkTerminalWorldFault));
		MethodInfo retry = AccessTools.Method(
			typeof(GameClient),
			nameof(GameClient.ShouldRetryConnection),
			new[]
			{
				typeof(bool),
				typeof(ClientState),
				typeof(int),
			});
		MethodInfo trust = AccessTools.PropertyGetter(
			typeof(GameClient), nameof(GameClient.IsWorldStateTrusted));
		MethodInfo autoReconnect = IteratorMoveNext("AutoReconnectCoroutine");
		MethodInfo generationFence = AccessTools.Method(
			typeof(GameClient),
			nameof(GameClient.IsCurrentSessionControlGeneration));
		MethodInfo resetWorldMutation = AccessTools.Method(
			typeof(WorldDataPacket), "ResetSessionState");
		MethodInfo cancelBaselineAdmission = AccessTools.Method(
			typeof(DeterministicSimulation), "CancelBaselineAdmission");
		MethodInfo[] worldLoadTerminalRoots =
		{
			markTerminal,
			AccessTools.Method(typeof(GameClient), "FailWorldBaseline"),
			AccessTools.Method(typeof(GameClient), "RejectWorldBaseline"),
			AccessTools.Method(typeof(GameClient), "FailWorldLoadPhase"),
			AccessTools.Method(typeof(GameClient), "FailConnectionValidation"),
			AccessTools.Method(typeof(GameClient), "HandleHostProtocolRejection"),
			AccessTools.Method(typeof(GameClient), "CancelPendingSessionJoin"),
		};

		bool desyncMarksTerminal = ReflectionExecutionGraph.Reaches(
			reportLocalDesync, markTerminal);
		bool retryReadsTrust = ReflectionExecutionGraph.Reaches(retry, trust);
		bool delayedReconnectIsFenced = ReflectionExecutionGraph.Reaches(
			autoReconnect, generationFence);
		bool terminalPathsCancelTransactions =
			worldLoadTerminalRoots.All(root =>
				ReflectionExecutionGraph.Reaches(root, resetWorldMutation)
				&& ReflectionExecutionGraph.Reaches(
					root, cancelBaselineAdmission));
		return desyncMarksTerminal && retryReadsTrust
		       && delayedReconnectIsFenced
		       && terminalPathsCancelTransactions
			? UnitTestResult.Pass(
				"Desync marks the terminal latch, every delayed reconnect is fenced, and every terminal root cancels world-load transactions")
			: UnitTestResult.Fail(
				$"Terminal production graph drifted: desync={desyncMarksTerminal},"
				+ $"trust={retryReadsTrust},fence={delayedReconnectIsFenced},"
				+ $"cleanup={terminalPathsCancelTransactions}");
	}

	[UnitTest(name: "Approved world-load failure is terminal and single-shot", category: "Networking")]
	public static UnitTestResult ApprovedWorldLoadFailureIsSingleShot()
	{
		int loadAttempts = 0;
		int failures = 0;
		Exception observed = null;
		bool completed = ReadyManager.TryRunApprovedWorldLoad(
			() =>
			{
				loadAttempts++;
				throw new InvalidOperationException("synthetic load failure");
			},
			exception =>
			{
				failures++;
				observed = exception;
			});
		if (completed || loadAttempts != 1 || failures != 1
		    || observed is not InvalidOperationException)
		{
			return UnitTestResult.Fail("Approved load was retried or its exception escaped terminal handling");
		}

		return UnitTestResult.Pass("Approved load exceptions are consumed once by terminal cleanup");
	}

	[UnitTest(
		name: "Loading approval ends before the local world-load callback",
		category: "Networking")]
	public static UnitTestResult LoadingApprovalEndsBeforeWorldLoadCallback()
	{
		const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
		FieldInfo tokenField = typeof(ReadyManager).GetField(
			"_reconnectToken", flags);
		FieldInfo generationField = typeof(ReadyManager).GetField(
			"_clientSnapshotGeneration", flags);
		FieldInfo pendingTokenField = typeof(ReadyManager).GetField(
			"_pendingLoadingToken", flags);
		FieldInfo pendingLoadField = typeof(ReadyManager).GetField(
			"_pendingWorldLoad", flags);
		if (tokenField == null || generationField == null
		    || pendingTokenField == null || pendingLoadField == null)
			return UnitTestResult.Fail(
				"Loading approval state could not be arranged");

		const ulong token = 99;
		const long generation = 7;
		bool callbackObservedCompletedPhase = false;
		int callbackCount = 0;
		try
		{
				ReadyManager.ResetSessionState();
				tokenField.SetValue(null, token);
			generationField.SetValue(null, generation);
			pendingTokenField.SetValue(null, token);
			pendingLoadField.SetValue(null, (System.Action)(() =>
			{
				callbackCount++;
				callbackObservedCompletedPhase =
					!GameClient.HasPendingWorldLoad
					&& ReadyManager.ReconnectToken == token
					&& ReadyManager.ClientSnapshotGeneration == generation;
			}));
				GameClient.BeginLoadingApprovalWaitForTests(
					token, generation, now: 0f, timeoutSeconds: 10);

			bool accepted = ReadyManager.AcceptLoadingApproval(
				token, generation);
			return accepted && callbackCount == 1
			       && callbackObservedCompletedPhase
			       && !GameClient.HasPendingWorldLoad
			       && ReadyManager.ReconnectToken == token
			       && ReadyManager.ClientSnapshotGeneration == generation
				? UnitTestResult.Pass(
					"Approved local loading starts after the approval phase while preserving reconnect proof")
				: UnitTestResult.Fail(
					"Approved loading retained the phase, lost its proof, or ran more than once");
		}
		finally
		{
				ReadyManager.ResetSessionState();
			}
	}

	[UnitTest(name: "Successful transport handshake restores reconnect budget", category: "Networking")]
	public static UnitTestResult SuccessfulTransportHandshakeRestoresRetryBudget()
	{
		const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
		FieldInfo attemptField = typeof(GameClient).GetField("_reconnectAttempt", flags);
		FieldInfo reconnectingField = typeof(GameClient).GetField("_autoReconnecting", flags);
		FieldInfo debugPreGameJoinField = typeof(GameClient).GetField(
			"_debugPreGameJoin", flags);
		if (attemptField == null || reconnectingField == null
		    || debugPreGameJoinField == null)
			return UnitTestResult.Fail("Reconnect state fields could not be inspected");

		int previousAttempt = (int)attemptField.GetValue(null);
		bool previousReconnecting = (bool)reconnectingField.GetValue(null);
		bool previousDebugPreGameJoin =
			(bool)debugPreGameJoinField.GetValue(null);
		try
		{
			attemptField.SetValue(null, 3);
			reconnectingField.SetValue(null, true);
			debugPreGameJoinField.SetValue(null, true);

			GameClient.ResetReconnectBudgetAfterSuccessfulTransportConnection();
			if ((int)attemptField.GetValue(null) != 0
			    || (bool)reconnectingField.GetValue(null))
				return UnitTestResult.Fail("Successful handshake retained a partially spent retry budget");
			if (!(bool)debugPreGameJoinField.GetValue(null))
				return UnitTestResult.Fail("Successful transport handshake closed the Debug join window too early");

			return UnitTestResult.Pass(
				"Every successful transport handshake restores a full world-load reconnect budget");
		}
		finally
		{
			attemptField.SetValue(null, previousAttempt);
			reconnectingField.SetValue(null, previousReconnecting);
			debugPreGameJoinField.SetValue(
				null, previousDebugPreGameJoin);
		}
	}

	private static MethodInfo IteratorMoveNext(string methodName)
	{
		MethodInfo iterator = AccessTools.Method(typeof(GameClient), methodName);
		IteratorStateMachineAttribute attribute = iterator?
			.GetCustomAttribute<IteratorStateMachineAttribute>();
		return AccessTools.Method(attribute?.StateMachineType, "MoveNext");
	}
}
