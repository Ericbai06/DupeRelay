using System;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12BaselineFlushFailureContractTests
	{
		[UnitTest(
			name: "Protocol 12 rejects a failed baseline flush in the same frame",
			category: "Determinism")]
		public static UnitTestResult FlushExceptionRejectsCurrentGeneration()
		{
			// Given
			const long generation = 73;
			FieldInfo snapshot = AccessTools.Field(
				typeof(ReadyManager), "_clientSnapshotGeneration");
			FlushFixtureState original = CaptureState(snapshot);
			bool escaped = false;
			string handlerMessage = null;
			string escapedException = null;

			// When
			try
			{
				PrepareFlush(
					generation, snapshot, message => handlerMessage = message);
				SetFlushing(true);
				AccessTools.Method(
						typeof(DeterministicSimulationPatch),
						"RunBaselineFlushFrame")
					.Invoke(null, new object[]
					{
						new System.Action(() => throw new NotSupportedException(
							"Harmony reverse patch was not applied"))
					});
			}
			catch (TargetInvocationException exception)
			{
				escaped = true;
				Exception inner = exception.InnerException ?? exception;
				escapedException =
					$"{inner.GetType().FullName}: {inner.Message}\n{inner.StackTrace}";
			}
			bool rejected = !DeterministicSimulation.HasBaseline(generation);
			bool cleaned = !DeterministicSimulation.IsBaselineFlushing
			               && FlushGeneration() == 0;
			bool handled = handlerMessage?.Contains(
				nameof(NotSupportedException)) == true;
			bool worldHandler = WorldPacketRegistersFailureHandler();

			// Then
			RestoreState(original);
			return !escaped && rejected && cleaned
			       && handled && worldHandler
				? UnitTestResult.Pass("Flush failure rejected and cleaned its baseline generation")
				: UnitTestResult.Fail(
					$"Flush failure escaped or lingered: escaped={escaped}, " +
					$"rejected={rejected}, cleaned={cleaned}, handled={handled}, " +
					$"worldHandler={worldHandler}, exception={escapedException}");
		}

		private static void PrepareFlush(
			long generation, FieldInfo snapshot, Action<string> failureHandler)
		{
			DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(false);
			MultiplayerSession.InSession = true;
			snapshot.SetValue(null, generation);
			if (!DeterministicSimulation.ApplyBaseline(
				    generation, Protocol12DeterministicFixture.CreateBaseline())
			    || !DeterministicSimulation.RequestBaselineFlush(
				    generation, failureHandler))
				throw new InvalidOperationException("Baseline flush fixture setup failed");
		}

		private static bool WorldPacketRegistersFailureHandler()
		{
			MethodInfo start = AccessTools.Method(
				typeof(WorldDataPacket), "TryBeginFinalObservation");
			return ReflectionExecutionGraph.Reaches(
				       start, AccessTools.Method(
					       typeof(DeterministicSimulation), "RequestBaselineFlush"))
			       && ReflectionExecutionGraph.Reaches(
				       start, AccessTools.Method(
					       typeof(WorldDataPacket), "RejectGridBaseline"));
		}

		private static long FlushGeneration() =>
			(long)AccessTools.Field(
					typeof(DeterministicSimulation), "_baselineFlushGeneration")
				.GetValue(null);

		private static void SetFlushing(bool value) =>
			AccessTools.Field(
					typeof(DeterministicSimulation), "_baselineFlushing")
				.SetValue(null, value);

		private static FlushFixtureState CaptureState(FieldInfo snapshot) =>
			new()
			{
				Snapshot = snapshot,
				SnapshotGeneration = (long)snapshot.GetValue(null),
				IsHost = MultiplayerSession.IsTransportHost,
				InSession = MultiplayerSession.InSession
			};

		private static void RestoreState(FlushFixtureState original)
		{
			DeterministicSimulation.Reset();
			SnapshotGridObservation.Cancel();
			original.Snapshot.SetValue(null, original.SnapshotGeneration);
				MultiplayerSession.SetTransportHost(original.IsHost);
			MultiplayerSession.InSession = original.InSession;
		}

		private sealed class FlushFixtureState
		{
			internal FieldInfo Snapshot;
			internal long SnapshotGeneration;
			internal bool IsHost;
			internal bool InSession;
		}
	}
}
