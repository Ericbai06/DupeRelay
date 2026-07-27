using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Components;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12InitializerContractTests
	{
		[UnitTest(
			name: "Protocol 12 initializers enable gameplay and disable legacy sync components",
			category: "Determinism")]
		public static UnitTestResult DeterministicInitializersOwnGameplayComponents()
		{
			// Given
			MethodInfo minion = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "InitializeDeterministic");
			MethodInfo creature = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "InitializeDeterministic");
			Type[] minionGameplay =
				{ typeof(ChoreDriver), typeof(ChoreConsumer), typeof(MinionBrain), typeof(Sensors) };
			Type[] minionLegacy =
			{
				typeof(RemoteDuplicantPresenter), typeof(RemoteMotionPresenter),
				typeof(AnimStateSyncer), typeof(ClientReceiver_ChoreErrands),
				typeof(ClientReceiver_StatusItems), typeof(DuplicantStateSender),
				typeof(DuplicantChoreBroadcaster), typeof(StatusBroadcaster)
			};
			Type[] creatureGameplay = { typeof(CreatureBrain), typeof(Sensors) };
			Type[] creatureLegacy =
			{
				typeof(RemoteMotionPresenter), typeof(AnimStateSyncer),
				typeof(ClientReceiver_StatusItems), typeof(StatusBroadcaster)
			};

			// When
			bool minionExact = minionGameplay.All(type => SetsEnabled(minion, type, true))
			                   && minionLegacy.All(type => SetsEnabled(minion, type, false))
			                   && EnablesStateMachines(minion);
			bool creatureExact =
				creatureGameplay.All(type => SetsEnabled(creature, type, true))
				&& creatureLegacy.All(type => SetsEnabled(creature, type, false))
				&& EnablesStateMachines(creature);

			// Then
			return minionExact && creatureExact
				? UnitTestResult.Pass("Deterministic initializers retain gameplay and suppress legacy sync")
				: UnitTestResult.Fail("A deterministic initializer left gameplay or legacy ownership inverted");
		}

		[UnitTest(
			name: "Protocol 12 initializer admission waits on simulation control without realtime timers",
			category: "Determinism")]
		public static UnitTestResult InitializersUseControlAdmissionWithoutRealtimeTimer()
		{
			// Given
			Type[] initializers =
			{
				typeof(MinionMultiplayerInitializer),
				typeof(CreatureMultiplayerInitializer)
			};
			MethodInfo controls = AccessTools.PropertyGetter(
				typeof(DeterministicSimulation), nameof(DeterministicSimulation.ControlsSimulation));

			// When
			bool admitted = initializers.All(type =>
				ReflectionExecutionGraph.Reaches(
					AccessTools.Method(type, "OnSpawn"), controls)
				&& WaitsOnlyForControl(type));

			// Then
			return admitted
				? UnitTestResult.Pass("Initializers admit on deterministic control without realtime timers")
				: UnitTestResult.Fail("Initializer admission uses a realtime timer or bypasses control");
		}

		[UnitTest(
			name: "Protocol 12 reconciles all deterministic entities before baseline commit",
			category: "Determinism")]
		public static UnitTestResult BaselineCommitReconcilesBeforeActivation()
		{
			// Given
			MethodInfo commit = AccessTools.Method(
				typeof(DeterministicSimulation), "CommitBaseline");
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicSimulation), "ReconcileEntitySimulation");
			FieldInfo activeGeneration = AccessTools.Field(
				typeof(DeterministicSimulation), "_activeBaselineGeneration");
			IReadOnlyList<ReflectedIlInstruction> commitIl =
				ReflectionExecutionGraph.ReadInstructions(commit);

			// When
			int reconcileIndex = IndexOf(commitIl, reconcile);
			int activationIndex = IndexOf(commitIl, activeGeneration);
			bool reconcilesBoth =
				ReflectionExecutionGraph.Reaches(
					reconcile, AccessTools.Method(typeof(CreatureMultiplayerInitializer), "ReconcileAll"))
				&& ReflectionExecutionGraph.Reaches(
					reconcile, AccessTools.Method(typeof(MinionMultiplayerInitializer), "ReconcileAll"));

			// Then
			return reconcileIndex >= 0 && activationIndex > reconcileIndex && reconcilesBoth
				? UnitTestResult.Pass("Baseline activation follows creature and minion reconciliation")
				: UnitTestResult.Fail(
					$"Baseline reconcile invariant drifted: reconcile={reconcileIndex}, " +
					$"activate={activationIndex}, both={reconcilesBoth}");
		}

		[UnitTest(
			name: "Protocol 12 rejects global entities missing initializers or required components",
			category: "Determinism")]
		public static UnitTestResult GlobalEntityReconciliationIsStrict()
		{
			// Given
			Type[] initializers =
			{
				typeof(CreatureMultiplayerInitializer),
				typeof(MinionMultiplayerInitializer)
			};

			// When
			bool strict = initializers.All(type =>
			{
				MethodInfo reconcile = AccessTools.Method(type, "ReconcileAll");
				MethodInfo ready = AccessTools.Method(type, "IsDeterministicReady");
				MethodInfo required = AccessTools.Method(type, "IsRequiredEnabled");
				return ReflectionExecutionGraph.ReachesType(reconcile, type)
				       && ReflectionExecutionGraph.Reaches(reconcile, ready)
				       && ReflectionExecutionGraph.Reaches(ready, required);
			});

			// Then
			return strict
				? UnitTestResult.Pass("Global entity reconciliation requires initializer and gameplay components")
				: UnitTestResult.Fail("Global entity reconciliation permits a partial deterministic entity");
		}

		private static bool SetsEnabled(
			MethodInfo initializer, Type component, bool enabled)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(initializer);
			for (int index = 1; index < instructions.Count; index++)
			{
				if (instructions[index].Operand is not MethodInfo called
				    || !called.IsGenericMethod || called.Name != "SetEnabled"
				    || called.GetGenericArguments().Single() != component)
					continue;
				return IsBoolean(instructions[index - 1].Code, enabled);
			}
			return false;
		}

		private static bool EnablesStateMachines(MethodInfo initializer)
		{
			MethodInfo setter = AccessTools.PropertySetter(
				typeof(UnityEngine.Behaviour), nameof(UnityEngine.Behaviour.enabled));
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(initializer);
			for (int index = 1; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo called
				    && ReflectionExecutionGraph.Same(called, setter)
				    && IsBoolean(instructions[index - 1].Code, true))
					return true;
			return false;
		}

		private static bool WaitsOnlyForControl(Type initializer)
		{
			MethodInfo wait = AccessTools.Method(initializer, "WaitForSessionAndInit");
			Type stateMachine = wait
				.GetCustomAttribute<IteratorStateMachineAttribute>()
				?.StateMachineType;
			MethodInfo moveNext = AccessTools.Method(stateMachine, "MoveNext");
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(moveNext);
			bool waitsForControl = instructions.Any(instruction =>
				instruction.Operand is ConstructorInfo constructor
				&& constructor.DeclaringType == typeof(UnityEngine.WaitUntil));
			bool usesRealtimeTimer = instructions.Any(instruction =>
				instruction.Operand is ConstructorInfo constructor
				&& constructor.DeclaringType == typeof(UnityEngine.WaitForSecondsRealtime));
			return waitsForControl && !usesRealtimeTimer;
		}

		private static int IndexOf(
			IReadOnlyList<ReflectedIlInstruction> instructions, MemberInfo member)
		{
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MemberInfo operand
				    && operand.Module == member.Module
				    && operand.MetadataToken == member.MetadataToken)
					return instructions[index].Offset;
			if (member is FieldInfo field)
			{
				byte[] il = instructions.Count == 0
					? null
					: AccessTools.Method(
							typeof(DeterministicSimulation), "CommitBaseline")
						.GetMethodBody()?.GetILAsByteArray();
				if (il != null)
					for (int index = 0; index <= il.Length - 5; index++)
						if (il[index] == 0x80
						    && BitConverter.ToInt32(il, index + 1) == field.MetadataToken)
							return index;
			}
			return -1;
		}

		private static bool IsBoolean(OpCode code, bool value)
			=> code == (value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
	}
}
