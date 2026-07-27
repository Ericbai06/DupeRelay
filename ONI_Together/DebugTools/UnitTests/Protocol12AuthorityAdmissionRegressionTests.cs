using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using Shared.Interfaces.Networking;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12AuthorityAdmissionRegressionTests
	{
		[UnitTest(
			name: "Protocol 12 rejects client submission of host-internal coroutine continuation",
			category: "Determinism")]
		public static UnitTestResult ClientCannotSubmitCoroutineContinuation()
		{
			var continuation = new DeterministicCoroutineContinuePacket();
			bool markedHostOnly = continuation is IHostOnlyPacket;
			bool rejected = !PacketHandler.CanDispatchPacket(
				continuation, new DispatchContext(47, senderIsHost: false), localIsHost: true);

			return markedHostOnly && rejected
				? UnitTestResult.Pass("Client-origin coroutine continuation is rejected before scheduler dispatch")
				: UnitTestResult.Fail(
					$"Coroutine continuation admission drifted: hostOnly={markedHostOnly}, rejected={rejected}");
		}

		[UnitTest(
			name: "Protocol 12 treats a client desync report as diagnostic evidence, not a terminal host stop",
			category: "Determinism")]
		public static UnitTestResult ClientDesyncReportDoesNotLatchHostDesync()
		{
			MethodInfo accept = AccessTools.Method(typeof(DeterministicSimulation), "AcceptRemoteDesync");
			MethodInfo pause = AccessTools.Method(typeof(DeterministicSimulation), "PauseForDesync");
			MethodInfo broadcast = AccessTools.Method(typeof(PacketSender), "SendToAllClients");
			bool reportPathIsDiagnostic = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(DeterministicDesyncReportPacket), "OnDispatched"), accept)
				&& !ReflectionExecutionGraph.Reaches(accept, pause)
				&& !ReflectionExecutionGraph.Reaches(accept, broadcast);
			return reportPathIsDiagnostic
				? UnitTestResult.Pass("A lone client report neither latches host desync nor broadcasts a session stop")
				: UnitTestResult.Fail(
					$"Client desync handling drifted: diagnostic={reportPathIsDiagnostic}");
		}

		[UnitTest(
			name: "Protocol 12 defers baseline, join, and save work until gameplay and presentation are quiescent",
			category: "Determinism")]
		public static UnitTestResult PersistenceDefersDuringGameplayOrPresentationWork()
		{
			MethodInfo busy = AccessTools.PropertyGetter(
				typeof(DeterministicBaselineReadiness),
				nameof(DeterministicBaselineReadiness.IsBusy));
			MethodInfo capture = AccessTools.Method(typeof(DeterministicSimulation), "CaptureBaseline");
			MethodInfo saveReady = AccessTools.Method(typeof(DeterministicSaveCoordinator), "RunReady");
			MethodInfo deferredJoin = AccessTools.Method(typeof(WorldDataRequestPacket), "SendDeferredReady");
			bool runtimeBusy;
			bool captureRejected;
			bool quiescent;
			DeterministicGameplayCoroutineScheduler.Reset();
			try
			{
				DeterministicGameplayCoroutineScheduler.Start(WaitIndefinitely());
				runtimeBusy = DeterministicBaselineReadiness.IsBusy;
				captureRejected = ThrowsInvalidOperation(() =>
				{
					DeterministicSimulation.CaptureBaseline();
				});
			}
			finally
			{
				DeterministicGameplayCoroutineScheduler.Reset();
			}
			quiescent = !DeterministicBaselineReadiness.IsBusy;

			bool lifecycleDefersAndRetries =
				ReflectionExecutionGraph.Reaches(capture,
					AccessTools.Method(typeof(DeterministicBaselineReadiness), "RequireQuiescent"))
				&& ReflectionExecutionGraph.Reaches(saveReady, busy)
				&& ReflectionExecutionGraph.Reaches(deferredJoin, busy)
				&& ReflectionExecutionGraph.Reaches(
					AccessTools.Method(typeof(DeterministicSimulation), "AfterSimulationTick"), saveReady)
				&& ReflectionExecutionGraph.Reaches(
					AccessTools.Method(typeof(DeterministicSimulation), "AfterSimulationTick"), deferredJoin);

			return runtimeBusy && captureRejected && quiescent && lifecycleDefersAndRetries
				? UnitTestResult.Pass("Busy gameplay blocks persistence and the next deterministic tick retries after quiescence")
				: UnitTestResult.Fail(
					$"Persistence gate drifted: busy={runtimeBusy}, rejected={captureRejected}, " +
					$"quiescent={quiescent}, lifecycle={lifecycleDefersAndRetries}");
		}

		[UnitTest(
			name: "Protocol 12 has no active legacy world, plant, clock, or no-op DLC state fanout",
			category: "Determinism")]
		public static UnitTestResult LegacyStateFanoutIsInactive()
		{
			Assembly assembly = typeof(PacketHandler).Assembly;
			Type worldSyncer = assembly.GetType("ONI_Together.Networking.Components.WorldStateSyncer");
			MethodInfo update = AccessTools.Method(worldSyncer, "Update");
			bool worldUpdateDoesNotSend = update != null
				&& !ReflectionExecutionGraph.ReachesPacketSender(update);
			bool removedStateSurfaces = new[]
			{
				"ONI_Together.Networking.Components.PlantGrowthSyncer",
				"ONI_Together.Patches.GamePatches.GameClockPatch",
				"ONI_Together.Networking.Packets.DLC.Aquatic.OxyCoralBubblePacket",
				"ONI_Together.Networking.Packets.DLC.Aquatic.MinnowPoiStatePacket",
				"ONI_Together.Networking.Packets.DLC.SpacedOut.ArtifactSpawnStatePacket",
				"ONI_Together.Networking.Packets.DLC.SpacedOut.ArtifactPoiOneTimeStatePacket",
				"ONI_Together.Networking.Packets.DLC.SpacedOut.ArtifactAnalysisStatePacket",
			}.All(name => assembly.GetType(name, throwOnError: false) == null);
			return worldUpdateDoesNotSend && removedStateSurfaces
				? UnitTestResult.Pass("Legacy periodic state fanout and no-op receiver packets are absent from runtime dispatch")
				: UnitTestResult.Fail(
					$"Legacy state fanout drifted: worldUpdate={worldUpdateDoesNotSend}, removed={removedStateSurfaces}");
		}

		[UnitTest(
			name: "Protocol 12 emits deterministic ticks only from the transport host",
			category: "Determinism")]
		public static UnitTestResult DeterministicTickEmissionUsesTransportHost()
		{
			MethodInfo afterTick = AccessTools.Method(typeof(DeterministicSimulation), "AfterSimulationTick");
			MethodInfo transportHost = AccessTools.PropertyGetter(
				typeof(MultiplayerSession), nameof(MultiplayerSession.IsTransportHost));
			MethodInfo simulatedHost = AccessTools.PropertyGetter(
				typeof(MultiplayerSession), nameof(MultiplayerSession.IsTransportHost));
			bool transportGuard = ReflectionExecutionGraph.Reaches(afterTick, transportHost)
			                     && !ReflectionExecutionGraph.Reaches(afterTick, simulatedHost);
			return transportGuard
				? UnitTestResult.Pass("Client simulation cannot inherit transport-host tick emission")
				: UnitTestResult.Fail("Deterministic tick emission reads simulation-derived IsHost");
		}

		private static bool ThrowsInvalidOperation(System.Action action)
		{
			try
			{
				action();
				return false;
			}
			catch (InvalidOperationException)
			{
				return true;
			}
		}

		private static IEnumerator WaitIndefinitely()
		{
			yield return new NeverReadyYield();
		}

		private sealed class NeverReadyYield : CustomYieldInstruction
		{
			public override bool keepWaiting => true;
		}
	}
}
