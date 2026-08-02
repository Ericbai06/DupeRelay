using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class WorldLifecycleAdmissionContractTests
	{
		[UnitTest(
			name: "Duplicant prefab template owns its lifecycle initializer before spawn",
			category: "Determinism")]
		public static UnitTestResult DuplicantTemplateInjectsLifecycleOwner()
		{
			MethodInfo template = AccessTools.Method(
				typeof(global::DuplicantPatch),
				nameof(global::DuplicantPatch.Postfix));
			MethodInfo spawnFallback = AccessTools.Method(
				typeof(global::DuplicantSpawnPatch),
				nameof(global::DuplicantSpawnPatch.Postfix));
			bool templateInjection = CallsAddOrGetInitializer(template);
			bool fallbackInjection = CallsAddOrGetInitializer(spawnFallback);
			return templateInjection && fallbackInjection
				? UnitTestResult.Pass(
					"BaseMinion templates and the idempotent BaseOnSpawn fallback both install the deterministic lifecycle owner")
				: UnitTestResult.Fail(
					$"Duplicant initializer injection drifted: "
					+ $"template={templateInjection},fallback={fallbackInjection}");
		}

		[UnitTest(
			name: "Entity reconciliation validates both native cohorts before mutation",
			category: "Determinism")]
		public static UnitTestResult ReconciliationUsesTwoPhaseLifecycleBarrier()
		{
			MethodInfo preflight = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateEntityNativeLifecycle");
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicSimulation),
				"ReconcileEntitySimulation");
			MethodInfo registryValidate = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ValidateAll));
			MethodInfo creatureValidate = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo minionValidate = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo creatureValidationBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateCreatureNativeLifecycle");
			MethodInfo minionValidationBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateMinionNativeLifecycle");
			MethodInfo creatureReconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo minionReconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");

			IReadOnlyList<ReflectedIlInstruction> reconcileIl =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			int registryIndex = CallIndex(reconcileIl, registryValidate);
			int preflightIndex = CallIndex(reconcileIl, preflight);
			int creatureReconcileIndex =
				CallIndex(reconcileIl, creatureReconcile);
			int minionReconcileIndex =
				CallIndex(reconcileIl, minionReconcile);
			bool ordered =
				registryIndex >= 0
				&& preflightIndex > registryIndex
				&& creatureReconcileIndex > preflightIndex
				&& minionReconcileIndex > preflightIndex;
			bool fullCohort =
				ReflectionExecutionGraph.Reaches(
					preflight, creatureValidate)
				&& ReflectionExecutionGraph.Reaches(
					preflight, minionValidate)
				&& ReflectionExecutionGraph.NoConditionalBranchBetweenCalls(
					preflight,
					creatureValidationBoundary,
					minionValidationBoundary);
			bool readOnly =
				!ReflectionExecutionGraph.Reaches(
					preflight, creatureReconcile)
				&& !ReflectionExecutionGraph.Reaches(
					preflight, minionReconcile)
				&& !ReachesLifecycleMutation(preflight);

			return ordered && fullCohort && readOnly
				? UnitTestResult.Pass(
					"Registry and both complete native cohorts are read-only validated before the first initializer repair or deterministic component mutation")
				: UnitTestResult.Fail(
					$"Global lifecycle barrier drifted: ordered={ordered},"
					+ $"fullCohort={fullCohort},readOnly={readOnly},"
					+ $"registry={registryIndex},preflight={preflightIndex},"
					+ $"creatureReconcile={creatureReconcileIndex},"
					+ $"minionReconcile={minionReconcileIndex}");
		}

		[UnitTest(
			name: "Baseline capture gates native health before canonicalization",
			category: "Determinism")]
		public static UnitTestResult BaselineCapturePreflightIsReadOnlyAndEarly()
		{
			MethodInfo capture = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.CaptureBaseline));
			MethodInfo preflight = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateEntityNativeLifecycle");
			MethodInfo flush = AccessTools.Method(
				typeof(DeterministicSimulation),
				"FlushHostGeneratedCommandInbox");
			MethodInfo resetConversation = AccessTools.Method(
				typeof(DeterministicConversationState),
				nameof(DeterministicConversationState.ResetForBaseline));
			MethodInfo reconcileRegistry = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ReconcileAll));
			MethodInfo retireLifecycle = AccessTools.Method(
				typeof(NetworkIdentityRegistry),
				nameof(NetworkIdentityRegistry
					.RetireDepletedElementLifecycles));
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(capture);
			int gate = CallIndex(instructions, preflight);
			int firstMutation = new[]
				{
					CallIndex(instructions, flush),
					CallIndex(instructions, resetConversation),
					CallIndex(instructions, reconcileRegistry),
					CallIndex(instructions, retireLifecycle)
				}
				.Where(index => index >= 0)
				.DefaultIfEmpty(-1)
				.Min();
			MethodInfo createOpinion = AccessTools.Method(
				typeof(DeterministicSimulation), "CreateSyncOpinion");
			MethodInfo productionHash = AccessTools.Method(
				typeof(ProductionStateHash),
				nameof(ProductionStateHash.CaptureCurrent));
			bool hashObservationUnaffected =
				!ReflectionExecutionGraph.Reaches(createOpinion, preflight)
				&& !ReflectionExecutionGraph.Reaches(
					productionHash, preflight);

			return gate >= 0
			       && firstMutation > gate
			       && !ReachesLifecycleMutation(preflight)
			       && hashObservationUnaffected
				? UnitTestResult.Pass(
					"Baseline capture rejects incomplete native lifecycles before command, registry, or cleanup mutation while periodic hashes remain observation-only")
				: UnitTestResult.Fail(
					$"Baseline lifecycle gate drifted: gate={gate},"
					+ $"firstMutation={firstMutation},"
					+ $"preflightReadOnly={!ReachesLifecycleMutation(preflight)},"
					+ $"hashObservationUnaffected={hashObservationUnaffected}");
		}

		[UnitTest(
			name: "Fresh, client, and persisted restore paths gate native health first",
			category: "Determinism")]
		public static UnitTestResult RestorePathsPreflightBeforeMutation()
		{
			MethodInfo preflight = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateEntityNativeLifecycle");
			MethodInfo freshHost = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.StartHost),
				new[] { typeof(ulong), typeof(long) });
			MethodInfo persistedHost = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.StartHost),
				new[] { typeof(DeterministicBaseline) });
			MethodInfo clientApply = AccessTools.Method(
				typeof(DeterministicSimulation),
				"ApplyBaseline",
				new[]
				{
					typeof(DeterministicBaselineAdmissionIdentity),
					typeof(DeterministicBaseline)
				});
			MethodInfo resetBuckets = AccessTools.Method(
				typeof(DeterministicSimBucketPhase),
				nameof(DeterministicSimBucketPhase.Reset));

			bool freshEarly = BeforeCalls(
				freshHost, preflight, resetBuckets);
			bool persistedEarly = BeforeCalls(
				persistedHost, preflight, resetBuckets)
				&& BeforeCallNamed(
					persistedHost,
					preflight,
					nameof(DeterministicEntityRegistry
						.ReconcileAndApplyPersistedManifest));
			bool clientEarly = BeforeCalls(
				clientApply, preflight, resetBuckets)
				&& BeforeCallNamed(
					clientApply, preflight, "Restore");

			return freshEarly && persistedEarly && clientEarly
				? UnitTestResult.Pass(
					"Fresh host start, client baseline apply, and persisted host restore all fail before bucket, registry, timeline, RNG, or initializer mutation")
				: UnitTestResult.Fail(
					$"Restore lifecycle gate drifted: fresh={freshEarly},"
					+ $"client={clientEarly},persisted={persistedEarly}");
		}

		[UnitTest(
			name: "Native lifecycle failures preserve cohort and field diagnostics",
			category: "Determinism")]
		public static UnitTestResult LifecycleFailureDiagnosticIsConcrete()
		{
			MethodInfo preflight = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateEntityNativeLifecycle");
			string[] literals = ReflectionExecutionGraph
				.ReadInstructions(preflight)
				.Where(instruction => instruction.Code == OpCodes.Ldstr)
				.Select(instruction => instruction.Operand as string)
				.Where(value => value != null)
				.ToArray();
			bool concrete =
				literals.Any(value => value.Contains(
					"operation=", StringComparison.Ordinal))
				&& literals.Any(value => value.Contains(
					"creatures=[", StringComparison.Ordinal))
				&& literals.Any(value => value.Contains(
					"minions=[", StringComparison.Ordinal));
			MethodInfo creatureBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateCreatureNativeLifecycle");
			MethodInfo minionBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateMinionNativeLifecycle");
			bool exceptionIsolation = new[]
				{
					creatureBoundary,
					minionBoundary
				}
				.All(method =>
					method.GetMethodBody()?.ExceptionHandlingClauses
						.Any(clause =>
							clause.Flags
							== ExceptionHandlingClauseOptions.Clause
							&& clause.CatchType == typeof(Exception))
					== true
					&& ReflectionExecutionGraph.ReadInstructions(method)
						.Any(instruction =>
							instruction.Code == OpCodes.Ldstr
							&& instruction.Operand is string value
							&& value.Contains(
								"validationException=",
								StringComparison.Ordinal)));
			return concrete && exceptionIsolation
				? UnitTestResult.Pass(
					"Global failures retain the operation plus each cohort's stable entity and native field census, even when the other validator throws")
				: UnitTestResult.Fail(
					$"Global lifecycle failure flattened or discarded "
					+ $"cohort diagnostics: concrete={concrete},"
					+ $"exceptionIsolation={exceptionIsolation}");
		}

		[UnitTest(
			name: "Native lifecycle test provider is explicit and reset owned",
			category: "Determinism")]
		public static UnitTestResult NativeLifecycleTestProviderIsBounded()
		{
			MethodInfo preflight = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateEntityNativeLifecycle");
			MethodInfo providerInvoke = AccessTools.Method(
				typeof(DeterministicSimulation
					.NativeLifecycleValidationProviderForTests),
				"Invoke");
			MethodInfo creatureBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateCreatureNativeLifecycle");
			MethodInfo minionBoundary = AccessTools.Method(
				typeof(DeterministicSimulation),
				"TryValidateMinionNativeLifecycle");
			MethodInfo resetProvider = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation
					.ResetNativeLifecycleValidationProviderForTests));
			MethodInfo reset = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.Reset));
			FieldInfo providerField = AccessTools.Field(
				typeof(DeterministicSimulation),
				"_nativeLifecycleValidationProviderForTests");
			bool shape =
				ReflectionExecutionGraph.Reaches(
					preflight, providerInvoke)
				&& ReflectionExecutionGraph.Reaches(
					preflight, creatureBoundary)
				&& ReflectionExecutionGraph.Reaches(
					preflight, minionBoundary)
				&& ReflectionExecutionGraph.Reaches(
					reset, resetProvider);
			int calls = 0;
			bool admitted = false;
			try
			{
				DeterministicSimulation
					.SetNativeLifecycleValidationProviderForTests(
						(string operation, out string diagnostic) =>
						{
							calls++;
							diagnostic = "fixture=" + operation;
							return true;
						});
				object[] arguments =
					{ "bounded seam contract", null };
				admitted = (bool)preflight.Invoke(null, arguments);
			}
			finally
			{
				DeterministicSimulation
					.ResetNativeLifecycleValidationProviderForTests();
			}
			bool cleaned = providerField.GetValue(null) == null;
			return shape && admitted && calls == 1 && cleaned
				? UnitTestResult.Pass(
					"Only an explicit Debug provider bypasses native Unity census, and both direct cleanup and deterministic reset own its lifetime")
				: UnitTestResult.Fail(
					$"Native lifecycle test seam drifted: shape={shape},"
					+ $"admitted={admitted},calls={calls},cleaned={cleaned}");
		}

		[UnitTest(
			name: "Entity reconciliation test provider is explicit and reset owned",
			category: "Determinism")]
		public static UnitTestResult EntityReconcileTestProviderIsBounded()
		{
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicSimulation),
				"ReconcileEntitySimulation");
			MethodInfo providerInvoke = AccessTools.Method(
				typeof(DeterministicSimulation
					.EntitySimulationReconcileProviderForTests),
				"Invoke");
			MethodInfo registryValidate = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ValidateAll));
			MethodInfo creatureReconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo minionReconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");
			MethodInfo resetProvider = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation
					.ResetEntitySimulationReconcileProviderForTests));
			MethodInfo reset = AccessTools.Method(
				typeof(DeterministicSimulation),
				nameof(DeterministicSimulation.Reset));
			FieldInfo providerField = AccessTools.Field(
				typeof(DeterministicSimulation),
				"_entitySimulationReconcileProviderForTests");
			bool shape =
				ReflectionExecutionGraph.Reaches(
					reconcile, providerInvoke)
				&& ReflectionExecutionGraph.Reaches(
					reconcile, registryValidate)
				&& ReflectionExecutionGraph.Reaches(
					reconcile, creatureReconcile)
				&& ReflectionExecutionGraph.Reaches(
					reconcile, minionReconcile)
				&& ReflectionExecutionGraph.Reaches(
					reset, resetProvider);
			int calls = 0;
			bool reconciled = false;
			try
			{
				DeterministicSimulation
					.SetEntitySimulationReconcileProviderForTests(
						(string operation, out string diagnostic) =>
						{
							calls++;
							diagnostic = "fixture=" + operation;
							return true;
						});
				reconciled = (bool)reconcile.Invoke(null, null);
			}
			finally
			{
				DeterministicSimulation
					.ResetEntitySimulationReconcileProviderForTests();
			}
			bool cleaned = providerField.GetValue(null) == null;
			return shape && reconciled && calls == 1 && cleaned
				? UnitTestResult.Pass(
					"Only an explicit Debug provider bypasses entity mutation while the default graph still owns registry, creature, and minion reconciliation")
				: UnitTestResult.Fail(
					$"Entity reconciliation test seam drifted: shape={shape},"
					+ $"reconciled={reconciled},calls={calls},"
					+ $"cleaned={cleaned}");
		}

		private static bool CallsAddOrGetInitializer(MethodInfo method)
			=> ReflectionExecutionGraph.ReadInstructions(method)
				.Any(instruction =>
					instruction.Operand is MethodInfo called
					&& called.Name == "AddOrGet"
					&& called.IsGenericMethod
					&& called.GetGenericArguments().Length == 1
					&& called.GetGenericArguments()[0]
					== typeof(MinionMultiplayerInitializer));

		private static bool ReachesLifecycleMutation(MethodInfo method)
		{
			MethodInfo creatureReconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo minionReconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");
			MethodInfo creatureInitialize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"InitializeDeterministic");
			MethodInfo minionInitialize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"InitializeDeterministic");
			MethodInfo brainReset = AccessTools.Method(
				typeof(Brain), nameof(Brain.Reset));
			MethodInfo enabledSetter = AccessTools.PropertySetter(
				typeof(UnityEngine.Behaviour),
				nameof(UnityEngine.Behaviour.enabled));
			return new MethodInfo[]
				{
					creatureReconcile,
					minionReconcile,
					creatureInitialize,
					minionInitialize,
					brainReset,
					enabledSetter
				}
				.Any(target =>
					ReflectionExecutionGraph.Reaches(method, target));
		}

		private static bool BeforeCalls(
			MethodInfo owner, MethodInfo first, MethodInfo second)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(owner);
			int firstIndex = CallIndex(instructions, first);
			int secondIndex = CallIndex(instructions, second);
			return firstIndex >= 0 && secondIndex > firstIndex;
		}

		private static bool BeforeCallNamed(
			MethodInfo owner, MethodInfo first, string secondName)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(owner);
			int firstIndex = CallIndex(instructions, first);
			int secondIndex = -1;
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo called
				    && called.Name == secondName)
				{
					secondIndex = index;
					break;
				}
			return firstIndex >= 0 && secondIndex > firstIndex;
		}

		private static int CallIndex(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			MethodInfo method)
		{
			if (method == null)
				return -1;
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo called
				    && ReflectionExecutionGraph.Same(called, method))
					return index;
			return -1;
		}
	}
}
