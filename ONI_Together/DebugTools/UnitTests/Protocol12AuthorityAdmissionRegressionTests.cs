using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.Tools.Build;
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
			name: "Protocol 12 admits speed changes only from a verified deterministic timeline",
			category: "Determinism")]
		public static UnitTestResult SpeedChangeAdmissionRequiresVerifiedTimeline()
		{
			FieldInfo simulating = AccessTools.Field(typeof(DeterministicSimulation), "_simulating");
			bool originalSimulating = (bool)simulating.GetValue(null);
			try
			{
				simulating.SetValue(null, true);
				var direct = new DispatchContext(47, senderIsHost: false);
				var verifiedTimeline = direct.AsVerifiedHostBroadcast();
				var packet = new SpeedChangePacket(SpeedChangePacket.SpeedState.Double);
				bool directRejected = !PacketHandler.CanDispatchPacket(
					packet, direct, localIsHost: true);
				bool timelineAccepted = PacketHandler.CanDispatchPacket(
					packet, verifiedTimeline, localIsHost: true);
				return packet is IDeterministicGameCommand && directRejected && timelineAccepted
					? UnitTestResult.Pass("Speed changes reject direct transport and admit only the verified deterministic timeline")
					: UnitTestResult.Fail(
						$"Speed admission drifted: marked={packet is IDeterministicGameCommand}, " +
						$"directRejected={directRejected}, timelineAccepted={timelineAccepted}");
			}
			finally
			{
				simulating.SetValue(null, originalSimulating);
			}
		}

		[UnitTest(
			name: "Protocol 12 isolates one desync reporter and halts only after matching verified quorum",
			category: "Determinism")]
		public static UnitTestResult VerifiedDesyncReportBindsBothOpinionsAndStopsSession()
		{
			MethodInfo accept = AccessTools.Method(typeof(DeterministicSimulation), "AcceptRemoteDesync");
			MethodInfo isolate = AccessTools.Method(typeof(DeterministicSimulation), "IsolateDesyncReporter");
			MethodInfo escalate = AccessTools.Method(typeof(DeterministicSimulation), "EscalateSessionDesync");
			MethodInfo broadcast = AccessTools.Method(typeof(PacketSender), "SendToAllClients");
			MethodInfo playerLookup = AccessTools.Method(
				typeof(MultiplayerSession), nameof(MultiplayerSession.GetPlayer));
			MethodInfo historyLookup = typeof(Dictionary<long, DeterministicSyncOpinion>)
				.GetMethod("TryGetValue");
			FieldInfo[] reportFields = typeof(DeterministicDesyncReportPacket)
				.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			bool carriesExpectedAndActual = reportFields.Any(field =>
				field.FieldType == typeof(DeterministicSyncOpinion)
				&& field.Name.IndexOf("expected", StringComparison.OrdinalIgnoreCase) >= 0)
				&& reportFields.Any(field =>
					field.FieldType == typeof(DeterministicSyncOpinion)
					&& field.Name.IndexOf("actual", StringComparison.OrdinalIgnoreCase) >= 0);
			bool acceptsBothOpinions = accept?.GetParameters().Count(parameter =>
				parameter.ParameterType == typeof(DeterministicSyncOpinion)) == 2;
			bool reportIsVerifiedAgainstHistory =
				ReflectionExecutionGraph.Reaches(
					AccessTools.Method(typeof(DeterministicDesyncReportPacket), "OnDispatched"), accept)
				&& ReflectionExecutionGraph.Reaches(accept, playerLookup)
				&& ReflectionExecutionGraph.Reaches(accept, historyLookup);
			FieldInfo quorum = AccessTools.Field(typeof(DeterministicSimulation), "RemoteDesyncQuorum");
			bool oneReporterIsIsolatedBeforeQuorum = quorum?.GetRawConstantValue() is int value
				&& value == 2
				&& ReflectionExecutionGraph.Reaches(accept, isolate);
			bool matchingQuorumStopsEveryPeer = ReflectionExecutionGraph.Reaches(accept, escalate)
				&& ReflectionExecutionGraph.Reaches(escalate, broadcast);
			return carriesExpectedAndActual && acceptsBothOpinions && reportIsVerifiedAgainstHistory
			       && oneReporterIsIsolatedBeforeQuorum && matchingQuorumStopsEveryPeer
				? UnitTestResult.Pass("One verified reporter is isolated; only matching verified quorum halts the session")
				: UnitTestResult.Fail(
					"Desync reports must bind expected and actual opinions, isolate each reporter, and broadcast only after verified matching quorum");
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
			FieldInfo simulating = AccessTools.Field(
				typeof(DeterministicSimulation), "_simulating");
			bool originalTransportHost = MultiplayerSession.IsTransportHost;
			bool originalSimulating = (bool)simulating.GetValue(null);
			try
			{
				MultiplayerSession.SetTransportHost(false);
				simulating.SetValue(null, true);
				bool simulationIsNotTransportAuthority = !MultiplayerSession.IsTransportHost;
				bool emissionReadsOnlyTransportAuthority =
					ReflectionExecutionGraph.Reaches(afterTick, transportHost)
					&& simulationIsNotTransportAuthority;
				return simulationIsNotTransportAuthority && emissionReadsOnlyTransportAuthority
				? UnitTestResult.Pass("Client simulation cannot inherit transport-host tick emission")
				: UnitTestResult.Fail(
					"Deterministic tick emission did not separate transport authority from simulation state");
			}
			finally
			{
				simulating.SetValue(null, originalSimulating);
				MultiplayerSession.SetTransportHost(originalTransportHost);
			}
		}

		[UnitTest(
			name: "Protocol 12 simulation never promotes a client to transport host authority",
			category: "Determinism")]
		public static UnitTestResult SimulationDoesNotAliasHostAuthority()
		{
			FieldInfo simulating = AccessTools.Field(
				typeof(DeterministicSimulation), "_simulating");
			bool originalTransportHost = MultiplayerSession.IsTransportHost;
			bool originalSimulating = (bool)simulating.GetValue(null);
			try
			{
				MultiplayerSession.SetTransportHost(false);
				simulating.SetValue(null, true);
				return !MultiplayerSession.IsTransportHost
					? UnitTestResult.Pass("Simulation state cannot confer transport host authority")
					: UnitTestResult.Fail("Simulation state still aliases host authority");
			}
			finally
			{
				simulating.SetValue(null, originalSimulating);
				MultiplayerSession.SetTransportHost(originalTransportHost);
			}
		}

		[UnitTest(
			name: "Protocol 12 StartHost derives elapsed simulation time only from deterministic input",
			category: "Determinism")]
		public static UnitTestResult StartHostDoesNotReadUnityElapsedTime()
		{
			MethodInfo startHost = AccessTools.Method(
				typeof(DeterministicSimulation), "StartHost", new[] { typeof(ulong), typeof(long) });
			MethodInfo unityTime = AccessTools.PropertyGetter(typeof(Time), nameof(Time.time));
			return startHost != null && unityTime != null
			       && !ReflectionExecutionGraph.Reaches(startHost, unityTime)
				? UnitTestResult.Pass("StartHost elapsed time is independent of Unity wall-clock time")
				: UnitTestResult.Fail("StartHost reads Unity wall-clock time instead of deterministic input");
		}

		[UnitTest(
			name: "Protocol 12 gameplay command marker excludes social and presentation packets",
			category: "Determinism")]
		public static UnitTestResult GameplayCommandClassificationIsExact()
		{
			IPacket[] gameplay =
			{
				new BuildRequestPacket(), new ResearchRequestPacket(),
				new AssignmentRequestPacket(), new RedAlertStatePacket()
			};
			IPacket[] socialOrPresentation =
			{
				new ChatMessagePacket(), new PingPacket(), new TrailPointsPacket(),
				new TrailDeletePacket(), new PlayerCursorPacket()
			};
			bool gameplayMarked = gameplay.All(packet =>
				packet is IDeterministicGameCommand
				&& DeterministicSimulation.IsGameplayCommand(packet));
			bool socialExcluded = socialOrPresentation.All(packet =>
				packet is not IDeterministicGameCommand
				&& !DeterministicSimulation.IsGameplayCommand(packet));
			return gameplayMarked && socialExcluded
				? UnitTestResult.Pass("Gameplay commands schedule deterministically while social and presentation packets do not")
				: UnitTestResult.Fail("Gameplay command classification conflated gameplay with social or presentation relay traffic");
		}

		[UnitTest(
			name: "Protocol 12 host initialization reconciles critter and minion identities before simulation",
			category: "Determinism")]
		public static UnitTestResult HostStartReconcilesEntityIdentityRegistries()
		{
			Assembly assembly = typeof(DeterministicSimulation).Assembly;
			MethodInfo startHost = AccessTools.Method(
				typeof(DeterministicSimulation), "StartHost", new[] { typeof(ulong), typeof(long) });
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicSimulation), "ReconcileEntitySimulation");
			MethodInfo rebuild = AccessTools.Method(
				typeof(ONI_Together.Patches.GamePatches
					.DeterministicSimBucketPhase),
				nameof(ONI_Together.Patches.GamePatches
					.DeterministicSimBucketPhase.RebuildRegistrationCursors));
			MethodInfo reconcileCritters = AccessTools.Method(
				assembly.GetType("ONI_Together.Scripts.Creatures.CreatureMultiplayerInitializer"),
				"ReconcileAll");
			MethodInfo reconcileMinions = AccessTools.Method(
				assembly.GetType("ONI_Together.Scripts.Duplicants.MinionMultiplayerInitializer"),
				"ReconcileAll");
			bool reconcilesBeforeSimulation = ReflectionExecutionGraph.Reaches(startHost, reconcile)
				&& ReflectionExecutionGraph.Reaches(reconcile, reconcileCritters)
				&& ReflectionExecutionGraph.Reaches(reconcile, reconcileMinions);
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(startHost);
			int reconciliationOffset = instructions
				.Where(instruction =>
					instruction.Operand is MethodBase called
					&& ReflectionExecutionGraph.Same(called, reconcile))
				.Select(instruction => instruction.Offset)
				.DefaultIfEmpty(-1)
				.First();
			int rebuildOffset = instructions
				.Where(instruction =>
					instruction.Operand is MethodBase called
					&& ReflectionExecutionGraph.Same(called, rebuild))
				.Select(instruction => instruction.Offset)
				.DefaultIfEmpty(-1)
				.First();
			bool finalRebuild =
				reconciliationOffset >= 0
				&& rebuildOffset > reconciliationOffset;
			return reconcilesBeforeSimulation && finalRebuild
				? UnitTestResult.Pass(
					"Fresh host reconciles critter and minion lifecycles before the final simulation registration rebuild")
				: UnitTestResult.Fail(
					"Fresh host can canonicalize registrations before entity "
					+ $"lifecycle repair: reconcile={reconciliationOffset},"
					+ $"rebuild={rebuildOffset}");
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
