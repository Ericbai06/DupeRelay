using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12BaselineFlushContractTests
	{
		private const byte CallOpcode = 0x28;
		private const byte CallVirtualOpcode = 0x6f;
		private const int TokenInstructionSize = 5;

		[UnitTest(
			name: "Protocol 12 baseline flush runs only the original zero-delta simulation frame",
			category: "Determinism")]
		public static UnitTestResult FlushUsesOriginalZeroDeltaSimulation()
		{
			MethodInfo prefix = AccessTools.Method(
				typeof(DeterministicSimulationPatch), "Prefix");
			MethodInfo begin = AccessTools.Method(
				typeof(DeterministicSimulation), "TryBeginBaselineFlushFrame");
			MethodInfo original = AccessTools.Method(
				typeof(DeterministicSimulationPatch), "SimEveryTickOriginal");
			MethodInfo run = AccessTools.Method(
				typeof(DeterministicSimulationPatch), "RunBaselineFlushFrame");
			MethodInfo afterTick = AccessTools.Method(
				typeof(DeterministicSimulation), "AfterSimulationTick");
			bool reversePatch = original.CustomAttributes.Any(attribute =>
				attribute.AttributeType == typeof(HarmonyReversePatch));

			bool dedicatedPath = DirectlyCalls(prefix, begin)
			                     && DirectlyCalls(prefix, run)
			                     && ReflectionExecutionGraph.Reaches(prefix, original)
			                     && NestedCallUsesZeroFloat(original)
			                     && ReflectionExecutionGraph.Reaches(
				                     run, AccessTools.Method(
					                     typeof(DeterministicSimulation),
					                     "EndBaselineFlushFrame"))
			                     && ReflectionExecutionGraph.Reaches(
				                     run, AccessTools.Method(
					                     typeof(DeterministicSimulation),
					                     "RejectBaselineFlush"))
			                     && !DirectlyCalls(prefix, afterTick);
			return reversePatch && dedicatedPath
				? UnitTestResult.Pass("Baseline flush uses the original zero-delta sim without AfterTick")
				: UnitTestResult.Fail(
					$"Baseline flush frame drifted: reverse={reversePatch}, path={dedicatedPath}");
		}

		[UnitTest(
			name: "Protocol 12 opens and closes baseline flush with snapshot lifecycle",
			category: "Determinism")]
		public static UnitTestResult FlushFollowsSnapshotLifecycle()
		{
			MethodInfo beginApply = AccessTools.Method(
				typeof(WorldDataPacket), "TryBeginFinalObservation");
			MethodInfo complete = AccessTools.Method(
				typeof(WorldDataPacket), "CompleteObservedSnapshot");
			MethodInfo reset = AccessTools.Method(
				typeof(WorldDataPacket), "ResetSnapshotProgress");
			bool opens = ReferencesMethodToken(
				beginApply, AccessTools.Method(
					typeof(DeterministicSimulation), "RequestBaselineFlush"));
			bool closes = ReferencesMethodToken(
				complete, AccessTools.Method(
					typeof(DeterministicSimulation), "CompleteBaselineFlush"));
			bool cancels = ReferencesMethodToken(
				reset, AccessTools.Method(
					typeof(DeterministicSimulation), "CancelBaselineFlush"));

			return opens && closes && cancels
				? UnitTestResult.Pass("Snapshot apply owns the complete baseline flush lifecycle")
				: UnitTestResult.Fail(
					$"Baseline flush lifecycle drifted: open={opens}, close={closes}, cancel={cancels}");
		}

		[UnitTest(
			name: "Protocol 12 applies one flush frame per active snapshot generation",
			category: "Determinism")]
		public static UnitTestResult FlushGenerationResetsAppliedMarker()
		{
			FieldInfo snapshot = AccessTools.Field(
				typeof(ReadyManager), "_clientSnapshotGeneration");
			FieldInfo generation = AccessTools.Field(
				typeof(DeterministicSimulation), "_baselineFlushGeneration");
			FieldInfo applied = AccessTools.Field(
				typeof(DeterministicSimulation), "_baselineFlushAppliedGeneration");
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool originalSession = MultiplayerSession.InSession;
			long originalSnapshot = (long)snapshot.GetValue(null);
			long originalGeneration = (long)generation.GetValue(null);
			long originalApplied = (long)applied.GetValue(null);
			bool preservesSame;
			bool clearsNew;
			try
			{
				MultiplayerSession.SetTransportHost(false);
				MultiplayerSession.InSession = true;
				snapshot.SetValue(null, 41L);
				generation.SetValue(null, 41L);
				applied.SetValue(null, 41L);
				preservesSame = DeterministicSimulation.RequestBaselineFlush(41)
				                && (long)applied.GetValue(null) == 41L;
				snapshot.SetValue(null, 42L);
				clearsNew = DeterministicSimulation.RequestBaselineFlush(42)
				            && (long)generation.GetValue(null) == 42L
				            && (long)applied.GetValue(null) == 0L;
			}
			finally
			{
				snapshot.SetValue(null, originalSnapshot);
				generation.SetValue(null, originalGeneration);
				applied.SetValue(null, originalApplied);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
			return preservesSame && clearsNew
				? UnitTestResult.Pass("Flush marker resets only when snapshot generation changes")
				: UnitTestResult.Fail(
					$"Flush generation marker drifted: same={preservesSame}, new={clearsNew}");
		}

		[UnitTest(
			name: "Protocol 12 isolates and restores RNG during baseline flush frames",
			category: "Determinism")]
		public static UnitTestResult FlushIsolatesRandomState()
		{
			MethodInfo begin = AccessTools.Method(
				typeof(DeterministicSimulation), "TryBeginBaselineFlushFrame");
			MethodInfo end = AccessTools.Method(
				typeof(DeterministicSimulation), "EndBaselineFlushFrame");
			MethodInfo cancel = AccessTools.Method(
				typeof(DeterministicSimulation), "CancelBaselineFlush");
			bool unity = ReflectionExecutionGraph.Reaches(
				             begin, AccessTools.Method(typeof(UnityEngine.Random), "InitState"))
			             && ReflectionExecutionGraph.Reaches(
				             end, AccessTools.PropertySetter(
					             typeof(UnityEngine.Random), "state"));
			bool krandom = ReachesKRandomIsolation(begin)
			               && ReflectionExecutionGraph.Reaches(
				               end, AccessTools.Method(
					               typeof(DeterministicKRandom), "SetCurrent"));
			bool stableSeeds = ReachesRandomStateHash("NextIndependentSeed")
			                   && ReachesRandomStateHash("NextLegacyRandomSeed");
			bool cancelRestores = ReflectionExecutionGraph.Reaches(cancel, end);

			return unity && krandom && stableSeeds && cancelRestores
				? UnitTestResult.Pass("Flush RNG scope clones baseline state and restores interfaces")
				: UnitTestResult.Fail(
					$"Flush RNG isolation drifted: unity={unity}, krandom={krandom}, " +
					$"seeds={stableSeeds}, cancel={cancelRestores}");
		}

		[UnitTest(
			name: "Protocol 12 suppresses gameplay coroutines during baseline flush",
			category: "Determinism")]
		public static UnitTestResult FlushSuppressesGameplayCoroutines()
		{
			MethodInfo flushing = AccessTools.PropertyGetter(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.IsBaselineFlushing));
			MethodBase[] entries =
			{
				AccessTools.Method(typeof(DeterministicGameplayCoroutineRunner), "TrySchedule"),
				AccessTools.Method(typeof(DeterministicGameStartDelayedPatch), "Prefix"),
				AccessTools.Method(typeof(DeterministicNamedGameplayCoroutinePatch), "Prefix"),
				AccessTools.Method(typeof(DeterministicWorldDamageScheduler), "Start")
			};
			bool allGuarded = entries.All(entry =>
				ReflectionExecutionGraph.Reaches(entry, flushing));

			return allGuarded
				? UnitTestResult.Pass("Every baseline callback coroutine entry checks the flush scope")
				: UnitTestResult.Fail("A gameplay coroutine entry bypasses baseline flush suppression");
		}

		private static bool ReachesKRandomIsolation(MethodInfo begin) =>
			new[] { "Capture", "Restore", "SetCurrent" }
				.Select(name => AccessTools.Method(typeof(DeterministicKRandom), name))
				.All(method => ReflectionExecutionGraph.Reaches(begin, method));

		private static bool ReachesRandomStateHash(string methodName) =>
			ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(DeterministicSimulation), methodName),
				AccessTools.PropertyGetter(typeof(DeterministicRandom), "StateHash"));

		private static bool DirectlyCalls(MethodBase caller, MethodBase target) =>
			ReflectionExecutionGraph.ReadInstructions(caller)
				.Any(instruction => instruction.Operand is MethodBase called
				                    && ReflectionExecutionGraph.Same(called, target));

		private static bool ReferencesMethodToken(MethodInfo caller, MethodInfo target)
		{
			byte[] il = caller?.GetMethodBody()?.GetILAsByteArray();
			if (il == null || target == null)
				return false;
			for (int index = 0; index <= il.Length - TokenInstructionSize; index++)
				if ((il[index] == CallOpcode || il[index] == CallVirtualOpcode)
				    && BitConverter.ToInt32(il, index + 1) == target.MetadataToken)
					return true;
			return false;
		}

		private static bool CallsWithZeroFloat(MethodBase caller, MethodBase target)
		{
			var instructions = ReflectionExecutionGraph.ReadInstructions(caller);
			for (int index = 1; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodBase called
				    && ReflectionExecutionGraph.Same(called, target)
				    && instructions[index - 1].Operand is float value
				    && value == 0f)
					return true;
			return false;
		}

		private static bool NestedCallUsesZeroFloat(MethodBase target) =>
			typeof(DeterministicSimulationPatch)
				.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
				.SelectMany(type => type.GetMethods(
					BindingFlags.Instance | BindingFlags.Static |
					BindingFlags.Public | BindingFlags.NonPublic))
				.Any(method => CallsWithZeroFloat(method, target));
	}
}
