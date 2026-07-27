using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class Protocol12VideoLifecycleContractTests
	{
		[UnitTest(
			name: "Protocol 12 video callbacks are detached and generation-guarded on reset",
			category: "Determinism")]
		public static UnitTestResult VideoCallbacksFollowSessionLifecycle()
		{
			// Given
			Type adapter = typeof(DeterministicVideoSequenceAdapter);
			MethodInfo write = AccessTools.Method(adapter, "WriteOnStop");
			MethodInfo reset = AccessTools.Method(adapter, "ResetSessionState");
			MethodInfo resetCore = AccessTools.Method(
				typeof(SessionStateReset), "ResetCore");
			FieldInfo registry = AccessTools.Field(adapter, "Registrations");
			FieldInfo generation = AccessTools.Field(adapter, "_lifecycleGeneration");
			FieldInfo pending = AccessTools.Field(adapter, "_pendingScreen");
			MethodInfo callback = FindOneShotCallback(adapter);

			// When
			bool wired = ReflectionExecutionGraph.Reaches(resetCore, reset);
			bool tracks = ReflectionExecutionGraph.Reaches(
				write, AccessTools.Method(registry.FieldType, "Add"));
			bool detaches = ReflectionExecutionGraph.Reaches(
				                reset, AccessTools.Method(
					                typeof(Delegate), nameof(Delegate.Remove)))
			                && ReflectionExecutionGraph.Reaches(
				                reset, AccessTools.Method(registry.FieldType, "Clear"));
			bool advances = ReadsField(reset, generation) >= 1
			                && WritesField(reset, generation)
			                && ReflectionExecutionGraph.ReadInstructions(reset)
				                .Any(instruction => instruction.Code == OpCodes.Add);
			bool clears = ClearsField(reset, pending);
			bool guarded = callback != null
			               && ReadsField(write, generation) >= 1
			               && ReadsField(callback, generation) >= 1
			               && ReflectionExecutionGraph.ReadInstructions(callback)
				               .Any(instruction =>
					               instruction.Code.FlowControl ==
					               FlowControl.Cond_Branch)
			               && ReflectionExecutionGraph.Reaches(
				               callback, AccessTools.Method(
					               typeof(System.Action), nameof(System.Action.Invoke)));

			// Then
			return wired && tracks && detaches && advances && clears && guarded
				? UnitTestResult.Pass("Video callback registry resets without stale-session continuation")
				: UnitTestResult.Fail(
					$"Video lifecycle drifted: wired={wired}, tracks={tracks}, " +
					$"detaches={detaches}, advances={advances}, clears={clears}, guarded={guarded}");
		}

		private static MethodInfo FindOneShotCallback(Type adapter) =>
			adapter.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
				.SelectMany(type => type.GetMethods(
					BindingFlags.Instance | BindingFlags.Static |
					BindingFlags.Public | BindingFlags.NonPublic))
				.FirstOrDefault(method =>
					method.Name.Contains("WriteOnStop", StringComparison.Ordinal)
					&& ReflectionExecutionGraph.Reaches(
						method, AccessTools.Method(
							typeof(System.Action), nameof(System.Action.Invoke))));

		private static int ReadsField(MethodBase owner, FieldInfo field) =>
			ReflectionExecutionGraph.ReadInstructions(owner)
				.Count(instruction =>
					instruction.Code == OpCodes.Ldsfld
					&& IsField(owner, instruction, field));

		private static bool WritesField(MethodBase owner, FieldInfo field) =>
			ReflectionExecutionGraph.ReadInstructions(owner)
				.Any(instruction =>
					instruction.Code == OpCodes.Stsfld
					&& IsField(owner, instruction, field));

		private static bool ClearsField(MethodBase owner, FieldInfo field)
		{
			var instructions = ReflectionExecutionGraph.ReadInstructions(owner);
			for (int index = 1; index < instructions.Count; index++)
				if (instructions[index - 1].Code == OpCodes.Ldnull
				    && IsField(owner, instructions[index], field))
					return true;
			return false;
		}

		private static bool IsField(
			MethodBase owner,
			ReflectedIlInstruction instruction,
			FieldInfo expected)
		{
			if (instruction.Code.OperandType != OperandType.InlineField
			    || instruction.Operand is not byte[] raw)
				return false;
			try
			{
				return owner.Module.ResolveField(BitConverter.ToInt32(raw, 0))
				       == expected;
			}
			catch (ArgumentException)
			{
				return false;
			}
		}
	}
}
