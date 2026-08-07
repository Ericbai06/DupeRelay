using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Scripts.Creatures;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class CreatureLifecycleRepairContractTests
	{
		[UnitTest(
			name: "Creature lifecycle metadata matches installed Native graph",
			category: "Determinism")]
		public static UnitTestResult InstalledLifecycleMetadataMatchesNative()
		{
			bool available =
				Field(typeof(ChoreConsumer), "choreProvider")
				&& Field(typeof(ChoreConsumer), "providers")
				&& Field(typeof(ChoreConsumer), "choreTableInstance")
				&& Field(typeof(ChoreConsumer), "preconditionSnapshot")
				&& Field(
					typeof(ChoreConsumer),
					"lastSuccessfulPreconditionSnapshot")
				&& Field(
					typeof(ChoreConsumerState), "hasSolidTransferArm")
				&& Field(
					typeof(ChoreConsumerState), "solidTransferArm")
				&& Field(
					typeof(ChoreDriver.StatesInstance), "choreConsumer")
				&& Field(typeof(ChoreDriver.StatesInstance), "brain")
				&& Field(typeof(Brain), "prefabId")
				&& Field(typeof(Brain), "choreConsumer")
				&& Field(typeof(Brain), "running")
				&& Field(typeof(Brain), "suspend")
				&& Field(typeof(SaveLoadRoot), "registered")
				&& Field(typeof(SaveLoadRoot), "hasOnSpawnRun");
			return available
				? UnitTestResult.Pass(
					"Installed Native exposes every field required by the Creature fail-closed lifecycle graph")
				: UnitTestResult.Fail(
					"Installed Creature lifecycle metadata drifted and must be re-audited");
		}

		[UnitTest(
			name: "Creature lifecycle census is scene wide and collection exact",
			category: "Determinism")]
		public static UnitTestResult CensusIsSceneWideAndCollectionExact()
		{
			MethodInfo census = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"CaptureCreatureCensus");
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(census);
			bool sceneWide =
				CallsFindObjectsByType<KPrefabID>(instructions)
				&& CallsFindObjectsByType<SaveLoadRoot>(instructions)
				&& CallsFindObjectsByType<CreatureBrain>(instructions);
			MethodInfo brainSnapshot = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"SnapshotBrainRegistrations");
			bool brainCollection =
				ReflectionExecutionGraph.Reaches(
					census, brainSnapshot);
			bool saveCollection =
				ReflectionExecutionGraph.ReachesType(
					census, typeof(SaveLoader));
			bool registrations = brainCollection && saveCollection;
			return sceneWide && registrations
				? UnitTestResult.Pass(
					"KPrefabID, SaveLoadRoot, and CreatureBrain scene census is unioned with both native registration collections")
				: UnitTestResult.Fail(
					"Creature validation can omit a scene object or trust "
					+ $"Components.Brains as its only census: "
					+ $"sceneWide={sceneWide},"
					+ $"brainCollection={brainCollection},"
					+ $"saveCollection={saveCollection}");
		}

		[UnitTest(
			name: "Creature reconciliation reuses one cohort census with constant-time membership",
			category: "Determinism")]
		public static UnitTestResult ReconcileUsesOneIndexedCohort()
		{
			Type initializer = typeof(CreatureMultiplayerInitializer);
			Type censusType =
				typeof(CreatureMultiplayerInitializer.CreatureCensus);
			MethodInfo reconcile = AccessTools.Method(
				initializer, "ReconcileAll");
			MethodInfo capture = AccessTools.Method(
				initializer, "CaptureCreatureCensus");
			MethodInfo validate = AccessTools.Method(
				initializer,
				"ValidateAllNativeLifecycle",
				new[] { typeof(string).MakeByRefType(), censusType });
			MethodInfo finalize = AccessTools.Method(
				initializer, "FinalizeInit", new[] { censusType });
			MethodInfo ready = AccessTools.Method(
				initializer,
				"IsDeterministicReady",
				new[] { censusType });
			MethodInfo summary = AccessTools.Method(
				initializer, "ReadinessSummary", new[] { censusType });
			MethodInfo health = AccessTools.Method(
				initializer,
				"CaptureLifecycleHealth",
				new[] { typeof(GameObject), censusType });
			var reconcileInstructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			var healthInstructions =
				ReflectionExecutionGraph.ReadInstructions(health);
			bool singleCapture =
				CallCount(reconcileInstructions, capture) == 1;
			bool cohortThreaded =
				CallCount(reconcileInstructions, validate) == 1
				&& CallCount(reconcileInstructions, finalize) == 1
				&& CallCount(reconcileInstructions, ready) == 1
				&& CallCount(reconcileInstructions, summary) == 1;
			string[] countMethods =
			{
				"PrefabCount",
				"SaveRootCount",
				"SaveRegistrationCount",
				"CreatureBrainCount",
				"BrainRegistrationCount"
			};
			bool indexedMembership = countMethods.All(name =>
				healthInstructions.Any(instruction =>
					instruction.Operand is MethodInfo method
					&& method.DeclaringType == censusType
					&& method.Name == name));
			bool healthDoesNotRescan =
				!ReflectionExecutionGraph.Reaches(health, capture)
				&& !healthInstructions.Any(instruction =>
					instruction.Operand is MethodInfo method
					&& method.Name == "FindObjectsByType")
				&& !healthInstructions.Any(instruction =>
					instruction.Operand is MethodInfo method
					&& method.DeclaringType == typeof(Enumerable)
					&& method.Name == nameof(Enumerable.Count));
			return singleCapture
			       && cohortThreaded
			       && indexedMembership
			       && healthDoesNotRescan
				? UnitTestResult.Pass(
					"One scene census is threaded through validation, finalization, readiness, and diagnostics while reference counts are pre-indexed")
				: UnitTestResult.Fail(
					"Creature reconciliation can rescan the scene or perform "
					+ $"per-creature linear membership checks: "
					+ $"singleCapture={singleCapture},"
					+ $"cohortThreaded={cohortThreaded},"
					+ $"indexedMembership={indexedMembership},"
					+ $"healthDoesNotRescan={healthDoesNotRescan}");
		}

		[UnitTest(
			name: "Creature reconciliation validates the full cohort before repair",
			category: "Determinism")]
		public static UnitTestResult FullCohortPreflightPrecedesRepair()
		{
			MethodInfo reconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo validate = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo ensure = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"EnsureInitializer");
			MethodInfo finalize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "FinalizeInit");
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			int validateIndex = CallIndex(instructions, validate);
			int ensureIndex = CallIndex(instructions, ensure);
			int finalizeIndex = CallIndex(instructions, finalize);
			bool guarded =
				validateIndex >= 0
				&& ensureIndex > validateIndex
				&& finalizeIndex > validateIndex
				&& instructions
					.Skip(validateIndex + 1)
					.Take(Math.Min(ensureIndex, finalizeIndex)
					      - validateIndex - 1)
					.Any(instruction =>
						instruction.Code.FlowControl
						== FlowControl.Cond_Branch);
			return guarded
				? UnitTestResult.Pass(
					"Every eligible live creature is validated before the first initializer repair or enable")
				: UnitTestResult.Fail(
					"Creature reconciliation can partially mutate the cohort before a later lifecycle failure");
		}

		[UnitTest(
			name: "Creature native lifecycle barrier is pure and non throwing",
			category: "Determinism")]
		public static UnitTestResult NativeBarrierIsPureAndNonThrowing()
		{
			MethodInfo validate = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo ensure = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"EnsureInitializer");
			MethodInfo initialize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"InitializeDeterministic");
			MethodInfo reset = AccessTools.Method(
				typeof(Brain), nameof(Brain.Reset));
			MethodInfo resume = AccessTools.Method(
				typeof(Brain), nameof(Brain.Resume));
			MethodInfo enabledSetter = AccessTools.PropertySetter(
				typeof(Behaviour), nameof(Behaviour.enabled));
			bool pure =
				!ReflectionExecutionGraph.Reaches(validate, ensure)
				&& !ReflectionExecutionGraph.Reaches(validate, initialize)
				&& !ReflectionExecutionGraph.Reaches(validate, reset)
				&& !ReflectionExecutionGraph.Reaches(validate, resume)
				&& !ReflectionExecutionGraph.Reaches(
					validate, enabledSetter)
				&& !ReflectionExecutionGraph.ReachesConstructor(
					validate, typeof(ChoreConsumerState));
			bool catches =
				validate.GetMethodBody()?.ExceptionHandlingClauses.Any(
					clause =>
						clause.Flags
						== ExceptionHandlingClauseOptions.Clause
						&& clause.CatchType == typeof(Exception))
				== true;
			return pure && catches
				? UnitTestResult.Pass(
					"Creature validation observes only and converts census/reflection faults into diagnostics")
				: UnitTestResult.Fail(
					"Creature validation can mutate native lifecycle state or leak an exception");
		}

		[UnitTest(
			name: "Creature lifecycle rejects every half initialized graph",
			category: "Determinism")]
		public static UnitTestResult HalfInitializedGraphFailsClosed()
		{
			CreatureMultiplayerInitializer.CreatureLifecycleHealth healthy =
				Health();
			CreatureMultiplayerInitializer.CreatureLifecycleHealth[] corrupt =
			{
				Health(reflectionAvailable: false),
				Health(prefabReady: false),
				Health(saveLoadRootReady: false),
				Health(identityReady: false),
				Health(consumerSpawned: false),
				Health(consumerStateReady: false),
				Health(preconditionSnapshotReady: false),
				Health(lastSuccessfulSnapshotReady: false),
				Health(choreTableReady: false),
				Health(solidTransferArmReady: false),
				Health(providersReady: false),
				Health(driverSpawned: false),
				Health(driverStatePresent: false),
				Health(driverActivationReady: false),
				Health(driverBindingsReady: false),
				Health(brainReady: false),
				Health(controllersReady: false)
			};
			bool rejected = corrupt.All(
				health =>
					!health.IsSafeToApplyDeterministicConfiguration
					&& !health.IsReady);
			bool stoppedDriverRepairable =
				Health(driverStateMachineRunning: false)
					.IsSafeToApplyDeterministicConfiguration
				&& !Health(driverStateMachineRunning: false).IsReady;
			return healthy.IsReady && rejected && stoppedDriverRepairable
				? UnitTestResult.Pass(
					"Every structural gap fails before mutation while a complete stopped driver is only ready after native activation")
				: UnitTestResult.Fail(
					"Creature health conflates safe driver activation with missing or half-spawned native state");
		}

		[UnitTest(
			name: "Creature brain suspension is legal and never resumed",
			category: "Determinism")]
		public static UnitTestResult BrainSuspensionIsPreserved()
		{
			MethodInfo finalize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "FinalizeInit");
			bool suspensionReady = Health(brainSuspended: true).IsReady;
			bool untouched =
				!ReflectionExecutionGraph.Reaches(
					finalize,
					AccessTools.Method(typeof(Brain), nameof(Brain.Resume)))
				&& !ReflectionExecutionGraph.Reaches(
					finalize,
					AccessTools.Method(typeof(Brain), nameof(Brain.Reset)));
			return suspensionReady && untouched
				? UnitTestResult.Pass(
					"Raw Brain.running controls readiness while legitimate suspend remains untouched")
				: UnitTestResult.Fail(
					"Creature readiness rejects or overrides native Brain suspension");
		}

		[UnitTest(
			name: "Creature graph requires chore components but keeps Sensors optional",
			category: "Determinism")]
		public static UnitTestResult RequiredComponentsMatchCritterShape()
		{
			MethodInfo ready = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"IsDeterministicReady");
			Type[] required = GenericArguments(
				ready, "IsRequiredEnabled");
			Type[] optional = GenericArguments(
				ready, "IsEnabledIfPresent");
			bool exact =
				new[]
					{
						typeof(ChoreConsumer),
						typeof(ChoreDriver),
						typeof(CreatureBrain)
					}
					.All(required.Contains)
				&& optional.Contains(typeof(Sensors))
				&& !required.Contains(typeof(Sensors));
			return exact
				? UnitTestResult.Pass(
					"Brain-backed critters require their chore graph while species without Sensors remain valid")
				: UnitTestResult.Fail(
					"Creature readiness copied a duplicant-only component assumption or omitted its chore graph");
		}

		[UnitTest(
			name: "Creature deterministic activation follows graph dependencies",
			category: "Determinism")]
		public static UnitTestResult ActivationFollowsDependencies()
		{
			MethodInfo initialize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"InitializeDeterministic");
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(initialize);
			int consumer = GenericCallIndex<ChoreConsumer>(instructions);
			int driver = GenericCallIndex<ChoreDriver>(instructions);
			int brain = GenericCallIndex<CreatureBrain>(instructions);
			bool ordered =
				consumer >= 0 && driver > consumer && brain > driver;
			return ordered
				? UnitTestResult.Pass(
					"Consumer is active before driver and CreatureBrain is enabled last")
				: UnitTestResult.Fail(
					"Creature Brain or driver can run before its lifecycle dependencies");
		}

		[UnitTest(
			name: "Creature lifecycle classifies Puft and Crab explicitly",
			category: "Determinism")]
		public static UnitTestResult PuftAndCrabAreCovered()
		{
			bool covered =
				CreatureMultiplayerInitializer.ClassifyCreatureKind(
					"PuftAlpha") == "puft"
				&& CreatureMultiplayerInitializer.ClassifyCreatureKind(
					"PuftAlphaBaby") == "puft"
				&& CreatureMultiplayerInitializer.ClassifyCreatureKind(
					"Crab") == "crab"
				&& CreatureMultiplayerInitializer.ClassifyCreatureKind(
					"CrabBaby") == "crab"
				&& CreatureMultiplayerInitializer.ClassifyCreatureKind(
					"Hatch") == "generic";
			return covered
				? UnitTestResult.Pass(
					"Puft and Crab failures remain visible as explicit classes without excluding other critters")
				: UnitTestResult.Fail(
					"Puft or Crab escaped Creature lifecycle diagnostics");
		}

		private static CreatureMultiplayerInitializer.CreatureLifecycleHealth
			Health(
				bool reflectionAvailable = true,
				bool prefabReady = true,
				bool saveLoadRootReady = true,
				bool identityReady = true,
				bool consumerSpawned = true,
				bool consumerStateReady = true,
				bool preconditionSnapshotReady = true,
				bool lastSuccessfulSnapshotReady = true,
				bool choreTableReady = true,
				bool solidTransferArmReady = true,
				bool providersReady = true,
				bool driverSpawned = true,
				bool driverStatePresent = true,
				bool driverStateMachineRunning = true,
				bool driverActivationReady = true,
				bool driverBindingsReady = true,
				bool brainReady = true,
				bool brainSuspended = false,
				bool controllersReady = true)
			=> new(
				reflectionAvailable,
				prefabReady,
				saveLoadRootReady,
				identityReady,
				consumerSpawned,
				consumerStateReady,
				preconditionSnapshotReady,
				lastSuccessfulSnapshotReady,
				choreTableReady,
				solidTransferArmReady,
				providersReady,
				driverSpawned,
				driverStatePresent,
				driverStateMachineRunning,
				driverActivationReady,
				driverBindingsReady,
				brainReady,
				brainSuspended,
				controllersReady,
				"synthetic=True");

		private static bool Field(Type type, string name)
			=> AccessTools.Field(type, name) != null;

		private static bool CallsFindObjectsByType<T>(
			System.Collections.Generic.IReadOnlyList<
				ReflectedIlInstruction> instructions)
			=> instructions.Any(instruction =>
				instruction.Operand is MethodInfo method
				&& method.Name == "FindObjectsByType"
				&& method.IsGenericMethod
				&& method.GetGenericArguments().Length == 1
				&& method.GetGenericArguments()[0] == typeof(T));

		private static int CallIndex(
			System.Collections.Generic.IReadOnlyList<
				ReflectedIlInstruction> instructions,
			MethodInfo method)
		{
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo called
				    && ReflectionExecutionGraph.Same(called, method))
					return index;
			return -1;
		}

		private static int CallCount(
			System.Collections.Generic.IReadOnlyList<
				ReflectedIlInstruction> instructions,
			MethodInfo method)
			=> instructions.Count(instruction =>
				instruction.Operand is MethodInfo called
				&& ReflectionExecutionGraph.Same(called, method));

		private static int GenericCallIndex<T>(
			System.Collections.Generic.IReadOnlyList<
				ReflectedIlInstruction> instructions)
		{
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo method
				    && method.Name == "SetEnabled"
				    && method.IsGenericMethod
				    && method.GetGenericArguments().Length == 1
				    && method.GetGenericArguments()[0] == typeof(T))
					return index;
			return -1;
		}

		private static Type[] GenericArguments(
			MethodInfo method, string calledName)
			=> ReflectionExecutionGraph.ReadInstructions(method)
				.Select(instruction => instruction.Operand as MethodInfo)
				.Where(called =>
					called != null
					&& called.Name == calledName
					&& called.IsGenericMethod
					&& called.GetGenericArguments().Length == 1)
				.Select(called => called.GetGenericArguments()[0])
				.Distinct()
				.ToArray();
	}
}
