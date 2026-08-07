using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Scripts.Duplicants;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class MinionLifecycleRepairContractTests
	{
		[UnitTest(
			name: "Minion lifecycle metadata matches installed Native graph",
			category: "Determinism")]
		public static UnitTestResult InstalledLifecycleMetadataMatchesNative()
		{
			bool available =
				AccessTools.Field(typeof(ChoreConsumer), "choreProvider")
					!= null
				&& AccessTools.Field(typeof(ChoreConsumer), "providers")
					!= null
				&& AccessTools.Field(
					typeof(ChoreConsumer), "choreTableInstance") != null
				&& AccessTools.Field(
					typeof(ChoreConsumer), "preconditionSnapshot") != null
				&& AccessTools.Field(
					typeof(ChoreConsumer),
					"lastSuccessfulPreconditionSnapshot") != null
				&& AccessTools.Field(
					typeof(ChoreConsumerState), "hasSolidTransferArm") != null
				&& AccessTools.Field(
					typeof(ChoreConsumerState), "solidTransferArm") != null
				&& AccessTools.Field(
					typeof(ChoreDriver.StatesInstance),
					"choreConsumer") != null
				&& AccessTools.Field(
					typeof(ChoreDriver.StatesInstance), "brain") != null
				&& AccessTools.Field(typeof(Brain), "prefabId") != null
				&& AccessTools.Field(typeof(Brain), "choreConsumer") != null
				&& AccessTools.Field(typeof(Brain), "running") != null
				&& AccessTools.Field(typeof(Brain), "suspend") != null;
			return available
				? UnitTestResult.Pass(
					"Installed Native exposes every native field required by the fail-closed lifecycle contract")
				: UnitTestResult.Fail(
					"Installed lifecycle metadata drifted; Minion readiness must fail closed until the new native graph is audited");
		}

		[UnitTest(
			name: "Minion reconciliation repairs missed initializer injection",
			category: "Determinism")]
		public static UnitTestResult ReconciliationRepairsInitializer()
		{
			MethodInfo reconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");
				MethodInfo eligibility = AccessTools.Method(
					typeof(MinionMultiplayerInitializer),
					"IsEligibleLiveMinion");
			MethodInfo ensure = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"EnsureInitializer");
				MethodInfo addOrGet = ReflectionExecutionGraph
					.ReadInstructions(ensure)
				.Select(instruction => instruction.Operand as MethodInfo)
				.SingleOrDefault(method =>
					method != null
					&& method.Name == "AddOrGet"
					&& method.IsGenericMethod
					&& method.GetGenericArguments().Length == 1
						&& method.GetGenericArguments()[0]
						== typeof(MinionMultiplayerInitializer));
				MethodInfo census = AccessTools.Method(
					typeof(MinionMultiplayerInitializer),
					"CaptureLiveMinionCohort");
				bool sceneWideCensus = ReflectionExecutionGraph
					.ReadInstructions(census)
					.Any(instruction =>
						instruction.Operand is MethodInfo called
						&& called.Name == "FindObjectsByType"
						&& called.IsGenericMethod
						&& called.GetGenericArguments().Length == 1
						&& called.GetGenericArguments()[0]
						== typeof(KPrefabID));
				bool repaired =
					ReflectionExecutionGraph.Reaches(reconcile, eligibility)
					&& ReflectionExecutionGraph.Reaches(reconcile, ensure)
					&& addOrGet != null
					&& sceneWideCensus;
				return repaired
					? UnitTestResult.Pass(
						"Every scene-wide eligible live minion repairs missed initializer injection through the native AddOrGet lifecycle")
					: UnitTestResult.Fail(
						"Minion reconciliation depends on a post-spawn collection or can reject an otherwise eligible live minion solely because prefab injection was missed");
		}

		[UnitTest(
			name: "Minion reconciliation reuses one indexed cohort",
			category: "Determinism")]
		public static UnitTestResult ReconcileUsesOneIndexedCohort()
		{
			Type initializer = typeof(MinionMultiplayerInitializer);
			Type cohortType =
				typeof(MinionMultiplayerInitializer.MinionCohort);
			MethodInfo reconcile = AccessTools.Method(
				initializer, "ReconcileAll");
			MethodInfo capture = AccessTools.Method(
				initializer, "CaptureLiveMinionCohort");
			MethodInfo validate = AccessTools.Method(
				initializer,
				"ValidateAllNativeLifecycle",
				new[] { typeof(string).MakeByRefType(), cohortType });
			MethodInfo finalize = AccessTools.Method(
				initializer, "FinalizeInit", new[] { cohortType });
			MethodInfo ready = AccessTools.Method(
				initializer,
				"IsDeterministicReady",
				new[] { cohortType });
			MethodInfo summary = AccessTools.Method(
				initializer, "ReadinessSummary", new[] { cohortType });
			MethodInfo health = AccessTools.Method(
				initializer,
				"CaptureLifecycleHealth",
				new[] { typeof(GameObject), typeof(KPrefabID), cohortType });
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
			bool indexedMembership =
				new[]
					{
						"BrainRegistrationCount",
						"LiveRegistrationCount"
					}
					.All(name => healthInstructions.Any(instruction =>
						instruction.Operand is MethodInfo method
						&& method.DeclaringType == cohortType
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
					"One scene cohort is threaded through Minion validation and readiness while native registration counts are pre-indexed")
				: UnitTestResult.Fail(
					"Minion reconciliation can rescan the scene or rescan "
					+ $"global registrations per minion: "
					+ $"singleCapture={singleCapture},"
					+ $"cohortThreaded={cohortThreaded},"
					+ $"indexedMembership={indexedMembership},"
					+ $"healthDoesNotRescan={healthDoesNotRescan}");
		}

		[UnitTest(
			name: "Minion lifecycle validates the full cohort before repair",
			category: "Determinism")]
		public static UnitTestResult FullCohortPreflightPrecedesRepair()
		{
			MethodInfo reconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");
			MethodInfo validate = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo ensure = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"EnsureInitializer");
			MethodInfo initialize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"InitializeDeterministic");
			MethodInfo reset = AccessTools.Method(
				typeof(Brain), nameof(Brain.Reset));
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			int validateIndex = CallIndex(instructions, validate);
			int ensureIndex = CallIndex(instructions, ensure);
			bool guarded =
				validateIndex >= 0
				&& ensureIndex > validateIndex
				&& instructions
					.Skip(validateIndex + 1)
					.Take(ensureIndex - validateIndex - 1)
					.Any(instruction =>
						instruction.Code.FlowControl
						== FlowControl.Cond_Branch);
			bool readOnly =
				!ReflectionExecutionGraph.Reaches(validate, ensure)
				&& !ReflectionExecutionGraph.Reaches(validate, initialize)
				&& !ReflectionExecutionGraph.Reaches(validate, reset);
			return guarded && readOnly
				? UnitTestResult.Pass(
					"Every eligible live minion is read-only validated before the first initializer repair or deterministic mutation")
				: UnitTestResult.Fail(
					"Minion reconciliation can partially mutate the cohort before a later native lifecycle failure is discovered");
		}

		[UnitTest(
			name: "Minion lifecycle rejects every half initialized chore graph",
			category: "Determinism")]
		public static UnitTestResult HalfInitializedChoreGraphFailsClosed()
		{
			MinionMultiplayerInitializer.MinionLifecycleHealth healthy =
				Health();
			MinionMultiplayerInitializer.MinionLifecycleHealth[] corrupt =
			{
				Health(consumerSpawned: false),
				Health(consumerStateReady: false),
				Health(consumerPreconditionSnapshotReady: false),
				Health(consumerLastSuccessfulSnapshotReady: false),
				Health(consumerChoreTableReady: false),
				Health(consumerSolidTransferArmReady: false),
				Health(consumerProvidersReady: false),
				Health(driverSpawned: false),
				Health(driverStateMachineReady: false),
				Health(driverBindingsReady: false),
				Health(brainSpawned: false),
				Health(brainBindingsReady: false),
				Health(brainRegistrationCount: 0),
					Health(brainRegistrationCount: 2),
					Health(brainRunning: false),
					Health(prefabReady: false),
					Health(networkIdentityPresent: false),
					Health(networkIdentityValid: false),
					Health(minionIdentityPresent: false),
					Health(minionIdentityRegistered: false),
					Health(sensorsPresent: false),
					Health(stateMachineControllersReady: false),
					Health(reflectionAvailable: false),
				};
			bool rejected = corrupt.All(state => !state.IsReady);
			string diagnostic = Health(
					consumerStateReady: false,
					driverStateMachineReady: false,
					brainBindingsReady: false,
					brainRegistrationCount: 2,
					fieldDiagnostic:
						"consumerState.consumer=False;"
						+ "driver.smi.brain=False;"
						+ "brain.choreConsumer=False")
				.Describe();
			bool concrete =
				diagnostic.Contains("consumerState=False")
				&& diagnostic.Contains("driverSmi=False")
				&& diagnostic.Contains("brainBindings=False")
				&& diagnostic.Contains("brainRegistrations=2")
				&& diagnostic.Contains("consumerState.consumer=False")
				&& diagnostic.Contains("driver.smi.brain=False")
				&& diagnostic.Contains("brain.choreConsumer=False");
			return healthy.IsReady && rejected && concrete
				? UnitTestResult.Pass(
					"Consumer state, scratch/provider graph, driver SMI, brain bindings, registration uniqueness, and running state all fail closed with concrete diagnostics")
				: UnitTestResult.Fail(
					$"Half initialized minion lifecycle was admitted or obscured: "
					+ $"healthy={healthy.IsReady},rejected={rejected},"
					+ $"diagnostic={concrete}");
		}

		[UnitTest(
			name: "Minion lifecycle preflight precedes deterministic enablement",
			category: "Determinism")]
		public static UnitTestResult LifecyclePreflightPrecedesMutation()
		{
			MethodInfo finalize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "FinalizeInit");
			MethodInfo capture = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"CaptureLifecycleHealth",
				new[]
				{
					typeof(MinionMultiplayerInitializer.MinionCohort)
				});
			MethodInfo safe = AccessTools.PropertyGetter(
				typeof(MinionMultiplayerInitializer.MinionLifecycleHealth),
				"IsSafeToApplyDeterministicConfiguration");
			MethodInfo initialize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"InitializeDeterministic");
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(finalize);
			int captureIndex = CallIndex(instructions, capture);
			int safeIndex = CallIndex(instructions, safe);
			int initializeIndex = CallIndex(instructions, initialize);
			bool guarded =
				captureIndex >= 0
				&& safeIndex > captureIndex
				&& initializeIndex > safeIndex
				&& instructions
					.Skip(safeIndex + 1)
					.Take(initializeIndex - safeIndex - 1)
					.Any(instruction =>
						instruction.Code.FlowControl
						== FlowControl.Cond_Branch);
			return guarded
				? UnitTestResult.Pass(
					"Native chore graph health is captured and conditionally admitted before any deterministic component enablement")
				: UnitTestResult.Fail(
					"Deterministic enablement can mutate a half initialized native chore graph before lifecycle safety is proven");
		}

			[UnitTest(
				name: "Minion lifecycle never fabricates native Brain recovery",
				category: "Determinism")]
			public static UnitTestResult BrainRecoveryFailsClosed()
			{
				MethodInfo finalize = AccessTools.Method(
					typeof(MinionMultiplayerInitializer), "FinalizeInit");
				MethodInfo reset = AccessTools.Method(
					typeof(Brain), nameof(Brain.Reset));
				bool stoppedRejected =
					!Health(brainRunning: false)
						.IsSafeToApplyDeterministicConfiguration;
				bool resetAbsent =
					!ReflectionExecutionGraph.Reaches(finalize, reset);
				return stoppedRejected && resetAbsent
					? UnitTestResult.Pass(
						"A native-stopped Brain fails preflight and the initializer never fabricates lifecycle recovery")
					: UnitTestResult.Fail(
						"Minion initialization can reset or admit a native-stopped Brain without an owned disable transition");
			}

		[UnitTest(
			name: "Minion lifecycle preserves legitimate brain suspension",
			category: "Determinism")]
		public static UnitTestResult LegitimateBrainSuspensionIsReady()
		{
			MethodInfo finalize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "FinalizeInit");
			MethodInfo resume = AccessTools.Method(
				typeof(Brain), nameof(Brain.Resume));
			bool admitted = Health(brainSuspended: true).IsReady;
			bool untouched =
				!ReflectionExecutionGraph.Reaches(finalize, resume);
			return admitted && untouched
				? UnitTestResult.Pass(
					"Raw Brain.running remains the readiness invariant while native suspend is diagnosed and preserved")
				: UnitTestResult.Fail(
					"Legitimate Brain suspension is rejected or forcibly resumed");
		}

		[UnitTest(
			name: "Minion deterministic activation follows lifecycle dependencies",
			category: "Determinism")]
		public static UnitTestResult DeterministicActivationIsOrdered()
		{
			MethodInfo initialize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"InitializeDeterministic");
			var instructions =
				ReflectionExecutionGraph.ReadInstructions(initialize);
			int consumer = GenericCallIndex(
				instructions, "SetEnabled", typeof(ChoreConsumer));
			int driver = GenericCallIndex(
				instructions, "SetEnabled", typeof(ChoreDriver));
			int brain = GenericCallIndex(
				instructions, "SetEnabled", typeof(MinionBrain));
			bool ordered =
				consumer >= 0
				&& driver > consumer
				&& brain > driver;
			return ordered
				? UnitTestResult.Pass(
					"Consumer is admitted before driver activation and Brain is enabled last")
				: UnitTestResult.Fail(
					"Minion activation can expose Brain or driver before their native dependencies");
		}

		private static MinionMultiplayerInitializer.MinionLifecycleHealth
			Health(
				bool reflectionAvailable = true,
				bool consumerSpawned = true,
				bool consumerStateReady = true,
				bool consumerPreconditionSnapshotReady = true,
				bool consumerLastSuccessfulSnapshotReady = true,
				bool consumerChoreTableReady = true,
				bool consumerSolidTransferArmReady = true,
				bool consumerProvidersReady = true,
				bool driverSpawned = true,
				bool driverStateMachineReady = true,
				bool driverBindingsReady = true,
				bool brainSpawned = true,
				bool brainBindingsReady = true,
				int brainRegistrationCount = 1,
				bool brainRunning = true,
				bool brainSuspended = false,
				bool prefabReady = true,
				bool networkIdentityPresent = true,
				bool networkIdentityValid = true,
				bool minionIdentityPresent = true,
				bool minionIdentityRegistered = true,
				bool sensorsPresent = true,
				bool stateMachineControllersReady = true,
				string fieldDiagnostic = "synthetic=True")
			=> new(
				reflectionAvailable,
				consumerSpawned,
				consumerStateReady,
				consumerPreconditionSnapshotReady,
				consumerLastSuccessfulSnapshotReady,
				consumerChoreTableReady,
				consumerSolidTransferArmReady,
				consumerProvidersReady,
				driverSpawned,
				driverStateMachineReady,
				driverBindingsReady,
				brainSpawned,
				brainBindingsReady,
				brainRegistrationCount,
				brainRunning,
				brainSuspended,
				prefabReady,
				networkIdentityPresent,
				networkIdentityValid,
				minionIdentityPresent,
				minionIdentityRegistered,
				sensorsPresent,
				stateMachineControllersReady,
				fieldDiagnostic);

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

		private static int GenericCallIndex(
			System.Collections.Generic.IReadOnlyList<
				ReflectedIlInstruction> instructions,
			string name,
			System.Type argument)
		{
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo called
				    && called.Name == name
				    && called.IsGenericMethod
				    && called.GetGenericArguments().Length == 1
				    && called.GetGenericArguments()[0] == argument)
					return index;
			return -1;
		}
	}
}
