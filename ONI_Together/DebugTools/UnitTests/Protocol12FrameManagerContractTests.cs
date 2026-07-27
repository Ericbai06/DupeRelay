using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12FrameManagerContractTests
	{
		[UnitTest(
			name: "Protocol 12 owns every deterministic frame manager entry",
			category: "Determinism")]
		public static UnitTestResult FrameManagerEntriesArePatchedAndDriven()
		{
			// Given
			var patches = new Dictionary<Type, (Type Target, string Method)>
			{
				[typeof(DeterministicCircuitManagerPatch)] =
					(typeof(CircuitManager), nameof(CircuitManager.RenderEveryTick)),
				[typeof(DeterministicLogicCircuitManagerPatch)] =
					(typeof(LogicCircuitManager), nameof(LogicCircuitManager.RenderEveryTick)),
				[typeof(DeterministicSolidConduitFlowPatch)] =
					(typeof(SolidConduitFlow), nameof(SolidConduitFlow.RenderEveryTick)),
				[typeof(DeterministicPathfindingPatch)] =
					(typeof(Pathfinding), nameof(Pathfinding.RenderEveryTick)),
				[typeof(DeterministicCellChangeMonitorPatch)] =
					(typeof(CellChangeMonitor), nameof(CellChangeMonitor.RenderEveryTick)),
				[typeof(DeterministicGameSchedulerPatch)] =
					(typeof(GameScheduler), "Update")
			};
			MethodInfo runner = AccessTools.Method(
				typeof(DeterministicFrameManagers), "RunBeforeSimulation");

			// When
			bool patchesExact = patches.All(entry =>
				Targets(entry.Key, entry.Value.Target, entry.Value.Method));
			bool directCalls = patches.Values.Take(5).All(entry =>
				ReflectionExecutionGraph.Reaches(
					runner, AccessTools.Method(entry.Target, entry.Method)));
			FieldInfo schedulerField = typeof(DeterministicFrameManagers).GetField(
				"GameSchedulerUpdate", BindingFlags.NonPublic | BindingFlags.Static);
			bool schedulerResolved = schedulerField?.GetValue(null) is MethodInfo update
			                         && update.DeclaringType == typeof(GameScheduler)
			                         && update.Name == "Update";
			bool schedulerLoaded = ReferencesStaticField(runner, schedulerField);
			bool schedulerCall = schedulerResolved && schedulerLoaded;

			// Then
			return patchesExact && directCalls && schedulerCall
				? UnitTestResult.Pass("Frame manager patches and deterministic driver cover all six entries")
				: UnitTestResult.Fail(
					$"Frame manager contract failed: patches={patchesExact}, " +
					$"directCalls={directCalls}, schedulerResolved={schedulerResolved}, " +
					$"schedulerLoaded={schedulerLoaded}");
		}

		private static bool Targets(Type patch, Type target, string method)
		{
			return patch.CustomAttributes
				.Where(attribute => attribute.AttributeType == typeof(HarmonyPatch))
				.Any(attribute =>
					attribute.ConstructorArguments.Any(argument =>
						argument.ArgumentType == typeof(Type)
						&& Equals(argument.Value, target))
					&& attribute.ConstructorArguments.Any(argument =>
						argument.ArgumentType == typeof(string)
						&& Equals(argument.Value, method)));
		}

		private static bool ReferencesStaticField(MethodInfo method, FieldInfo field)
		{
			byte[] il = method?.GetMethodBody()?.GetILAsByteArray();
			if (il == null || field == null)
				return false;
			for (int index = 0; index <= il.Length - 5; index++)
				if (il[index] == 0x7e
				    && BitConverter.ToInt32(il, index + 1) == field.MetadataToken)
					return true;
			return false;
		}
	}
}
