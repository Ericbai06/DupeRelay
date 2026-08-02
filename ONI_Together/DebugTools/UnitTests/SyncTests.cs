using System;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class SyncTests
	{
		[UnitTest(name: "Deterministic baseline capture is the active world synchronization boundary", category: "Sync")]
		public static UnitTestResult BaselineIsActiveWorldSynchronizationBoundary()
		{
			bool captures = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(WorldDataRequestPacket), "SendWorldData"),
				AccessTools.Method(typeof(DeterministicSimulation), "CaptureBaseline"));
			if (!captures)
				return UnitTestResult.Fail(
					"World join synchronization bypassed deterministic baseline capture");
			UnitTestResult transaction =
				BaselineStartTransactionIsStageAware();
			if (transaction.State != TestState.Passed)
				return transaction;
			UnitTestResult diagnostic =
				BaselineTerminalDiagnosticHasServerSessionLifetime();
			if (diagnostic.State != TestState.Passed)
				return diagnostic;
			UnitTestResult production =
				BaselineStartProductionGraphIsFailClosed();
			return production.State == TestState.Passed
				? UnitTestResult.Pass(
					"World join baseline capture is transactional, commitment-aware, and fail-closed")
				: production;
		}

		private static UnitTestResult BaselineStartTransactionIsStageAware()
		{
			int removedTransfers = 0;
			int forgottenTicks = 0;
			var transaction = new WorldBaselineTransferTransaction(
				41,
				7,
				(_, _) => removedTransfers++,
				_ => forgottenTicks++);
			if (transaction.FailureOutcome !=
			    WorldBaselineTransferStartOutcome.RecoverableFailure)
			{
				return UnitTestResult.Fail(
					"Admission failure was not recoverable");
			}
			transaction.Advance(
				WorldBaselineTransferStartStage.CaptureStarted);
			if (transaction.FailureOutcome !=
			    WorldBaselineTransferStartOutcome.TerminalFailure)
			{
				return UnitTestResult.Fail(
					"An in-capture failure was not terminal");
			}
			transaction.Advance(
				WorldBaselineTransferStartStage.CaptureCompleted);
			if (transaction.FailureOutcome !=
			    WorldBaselineTransferStartOutcome.RecoverableFailure)
			{
				return UnitTestResult.Fail(
					"A post-capture transfer failure was not isolated to the client");
			}
			transaction.OwnClientTick();
			transaction.OwnPublishedTransfer();
			transaction.Dispose();
			transaction.Dispose();
			if (removedTransfers != 1 || forgottenTicks != 1)
			{
				return UnitTestResult.Fail(
					$"Failure cleanup was not exactly once: transfers="
					+ $"{removedTransfers},ticks={forgottenTicks}");
			}

			var committed = new WorldBaselineTransferTransaction(
				42,
				8,
				(_, _) => removedTransfers++,
				_ => forgottenTicks++);
			committed.OwnClientTick();
			committed.OwnPublishedTransfer();
			committed.Advance(
				WorldBaselineTransferStartStage.InitialSendCompleted);
			committed.Commit();
			committed.Dispose();
			return removedTransfers == 1 && forgottenTicks == 1
				? UnitTestResult.Pass(
					"Capture-only terminal classification and owned-state cleanup held")
				: UnitTestResult.Fail(
					"Committed transfer state was cleaned prematurely");
		}

		private static UnitTestResult
			BaselineTerminalDiagnosticHasServerSessionLifetime()
		{
			var store = new WorldBaselineTransferDiagnosticStore();
			long firstSession = store.BeginServerSession();
			bool retained = store.RetainTerminal(
				41,
				7,
				WorldBaselineTransferStartStage.CaptureStarted,
				new InvalidOperationException("first-capture-failure"),
				System.DateTime.UtcNow);
			bool overwritten = store.RetainTerminal(
				41,
				7,
				WorldBaselineTransferStartStage.CaptureStarted,
				new InvalidOperationException("later-failure"),
				System.DateTime.UtcNow);
			bool found = store.TryGetTerminal(
				out WorldBaselineTransferDiagnostic diagnostic);
			JObject projected =
				AgentControlQueries.ProjectBaselineTerminalDiagnostic(
					found, diagnostic) as JObject;
			JToken absent =
				AgentControlQueries.ProjectBaselineTerminalDiagnostic(
					available: false, diagnostic);
			long secondSession = store.BeginServerSession();
			bool cleared = !store.TryGetTerminal(out _);

			bool resetCannotClear = !ReflectionExecutionGraph.Reaches(
				AccessTools.Method(
					typeof(WorldDataRequestPacket), "ResetSessionState"),
				AccessTools.Method(
					typeof(WorldDataRequestPacket), "BeginServerSession"));
			bool successfulStartClears = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(GameServer), nameof(GameServer.Start)),
				AccessTools.Method(
					typeof(WorldDataRequestPacket), "BeginServerSession"));
			return retained && !overwritten && found && diagnostic.IsValid
			       && diagnostic.ServerSessionGeneration == firstSession
			       && diagnostic.Reason.Contains(
				       "first-capture-failure", StringComparison.Ordinal)
			       && !diagnostic.Reason.Contains(
				       "later-failure", StringComparison.Ordinal)
			       && projected != null
			       && (string)projected["stage"] == "CaptureStarted"
			       && ((string)projected["reason"])?.Contains(
				       "first-capture-failure",
				       StringComparison.Ordinal) == true
			       && (long)projected["snapshotGeneration"] == 7
			       && (string)projected["target"] == "41"
			       && (long)projected["serverSessionGeneration"]
			       == firstSession
			       && absent.Type == JTokenType.Null
			       && secondSession > firstSession && cleared
			       && resetCannotClear && successfulStartClears
				? UnitTestResult.Pass(
					"First terminal capture cause survives ordinary reset and clears only on server start")
				: UnitTestResult.Fail(
					"Terminal baseline diagnostic lifetime or first-cause retention drifted");
		}

		private static UnitTestResult
			BaselineStartProductionGraphIsFailClosed()
		{
			var injected = new InvalidOperationException("capture-fault");
			var captureTransaction = new WorldBaselineTransferTransaction(
				41, 7, (_, _) => { }, _ => { });
			captureTransaction.Advance(
				WorldBaselineTransferStartStage.CaptureStarted);
			bool captureFaultTerminal = false;
			try
			{
				WorldBaselineTransferTestSeam.SetFaultForTests(
					WorldBaselineTransferStartStage.CaptureStarted,
					injected);
				WorldBaselineTransferTestSeam.ThrowIfRequested(
					WorldBaselineTransferStartStage.CaptureStarted);
			}
			catch (InvalidOperationException exception)
			{
				captureFaultTerminal =
					ReferenceEquals(exception, injected)
					&& captureTransaction.FailureOutcome
					== WorldBaselineTransferStartOutcome.TerminalFailure;
			}
			finally
			{
				captureTransaction.Dispose();
				WorldBaselineTransferTestSeam.ResetForTests();
			}

			var postCaptureTransaction =
				new WorldBaselineTransferTransaction(
					42, 8, (_, _) => { }, _ => { });
			postCaptureTransaction.Advance(
				WorldBaselineTransferStartStage.CaptureCompleted);
			bool postCaptureFaultRecoverable = false;
			try
			{
				WorldBaselineTransferTestSeam.SetFaultForTests(
					WorldBaselineTransferStartStage.CaptureCompleted,
					injected);
				WorldBaselineTransferTestSeam.ThrowIfRequested(
					WorldBaselineTransferStartStage.CaptureCompleted);
			}
			catch (InvalidOperationException exception)
			{
				postCaptureFaultRecoverable =
					ReferenceEquals(exception, injected)
					&& postCaptureTransaction.FailureOutcome
					== WorldBaselineTransferStartOutcome.RecoverableFailure;
			}
			finally
			{
				postCaptureTransaction.Dispose();
				WorldBaselineTransferTestSeam.ResetForTests();
			}

			var start = AccessTools.Method(
				typeof(WorldDataRequestPacket), "TryStartWorldData");
			bool recordsCommitment = ReflectionExecutionGraph.Reaches(
				start,
				AccessTools.Method(
					typeof(ReadyManager),
					"RecordExpectedRegistrationCommitment"));
			bool freezesSession = ReflectionExecutionGraph.Reaches(
				start,
				AccessTools.Method(
					typeof(DeterministicSimulation),
					nameof(DeterministicSimulation.AcceptSessionDesync)));
			var markRuntimeError = AccessTools.Method(
				typeof(GameServer),
				nameof(GameServer.MarkRuntimeError),
				new[] { typeof(string) });
			bool marksServerError = ReflectionExecutionGraph.Reaches(
				start, markRuntimeError);
			bool runtimeErrorHasNoCleanup =
				!ReflectionExecutionGraph.Reaches(
					markRuntimeError,
					AccessTools.Method(
						typeof(GameServer),
						nameof(GameServer.FailStart),
						new[] { typeof(string) }))
				&& !ReflectionExecutionGraph.Reaches(
					markRuntimeError,
					AccessTools.Method(
						typeof(SessionStateReset),
						nameof(SessionStateReset.Reset)))
				&& !ReflectionExecutionGraph.Reaches(
					markRuntimeError,
					AccessTools.Method(
						typeof(ReadyManager), "AbortSyncBarrier"));
			return captureFaultTerminal && postCaptureFaultRecoverable
			       && recordsCommitment && freezesSession
			       && marksServerError && runtimeErrorHasNoCleanup
				? UnitTestResult.Pass(
					"Capture-stage fault freezes the observable server while post-capture faults remain recoverable")
				: UnitTestResult.Fail(
					"Baseline start lost precise fault staging, commitment, runtime error, or terminal freeze");
		}
	}
}
