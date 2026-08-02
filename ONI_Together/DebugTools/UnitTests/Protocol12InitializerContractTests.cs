using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Components;
using ONI_Together.Patches.GamePatches;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12InitializerContractTests
	{
		[UnitTest(
			name: "Protocol 12 creature reconciliation uses the prefab injection eligibility filter",
			category: "Determinism")]
		public static UnitTestResult CreatureReconciliationMatchesInjectionFilter()
		{
			MethodInfo reconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo eligibility = AccessTools.Method(
				typeof(AnimSyncEligibility),
				nameof(AnimSyncEligibility.IsAnimatedCritter));
			MethodInfo ensureInitializer = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "EnsureInitializer");
			return ReflectionExecutionGraph.Reaches(reconcile, eligibility)
			       && ReflectionExecutionGraph.Reaches(reconcile, ensureInitializer)
				? UnitTestResult.Pass(
					"Creature reconciliation shares the animated-critter filter and repairs missed prefab injection")
				: UnitTestResult.Fail(
					"Creature reconciliation drifted from the prefab eligibility or repair path");
		}

		[UnitTest(
			name: "Protocol 12 initializer identity admission accepts signed nonzero deterministic NetIDs",
			category: "Determinism")]
		public static UnitTestResult InitializerIdentityUsesNonzeroNetIdContract()
		{
			MethodInfo validity = AccessTools.Method(
				typeof(NetworkIdentityRegistry),
				nameof(NetworkIdentityRegistry.IsValidNetId));
			bool initializersUseContract = new[]
				{
					typeof(MinionMultiplayerInitializer),
					typeof(CreatureMultiplayerInitializer)
				}
				.All(type => ReflectionExecutionGraph.Reaches(
					AccessTools.Method(type, "IsDeterministicReady"), validity));
			bool values = NetworkIdentityRegistry.IsValidNetId(7)
			              && NetworkIdentityRegistry.IsValidNetId(-2091606429)
			              && !NetworkIdentityRegistry.IsValidNetId(0);
			return initializersUseContract && values
				? UnitTestResult.Pass(
					"Initializers accept positive and negative deterministic hashes while rejecting zero")
				: UnitTestResult.Fail(
					$"Initializer NetID contract drifted: call={initializersUseContract}, values={values}");
		}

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
			MethodInfo rebuild = AccessTools.Method(
				typeof(DeterministicSimBucketPhase),
				nameof(DeterministicSimBucketPhase.RebuildRegistrationCursors));
			FieldInfo activeGeneration = AccessTools.Field(
				typeof(DeterministicSimulation), "_activeBaselineGeneration");
			IReadOnlyList<ReflectedIlInstruction> commitIl =
				ReflectionExecutionGraph.ReadInstructions(commit);

			// When
			int reconcileIndex = IndexOf(commitIl, reconcile);
			int rebuildIndex = IndexOf(commitIl, rebuild);
			int activationIndex = IndexOf(commitIl, activeGeneration);
			bool reconcilesBoth =
				ReflectionExecutionGraph.Reaches(
					reconcile, AccessTools.Method(typeof(CreatureMultiplayerInitializer), "ReconcileAll"))
				&& ReflectionExecutionGraph.Reaches(
					reconcile, AccessTools.Method(typeof(MinionMultiplayerInitializer), "ReconcileAll"));

			// Then
			return reconcileIndex >= 0
			       && rebuildIndex > reconcileIndex
			       && activationIndex > rebuildIndex
			       && reconcilesBoth
				? UnitTestResult.Pass(
					"Baseline activation follows lifecycle-bound entity reconciliation and simulation registration rebuild")
				: UnitTestResult.Fail(
					$"Baseline reconcile invariant drifted: reconcile={reconcileIndex}, " +
					$"rebuild={rebuildIndex}, activate={activationIndex}, "
					+ $"both={reconcilesBoth}");
		}

		[UnitTest(
			name: "Protocol 12 manifest restore separates authority binding from local allocation",
			category: "Determinism")]
		public static UnitTestResult ManifestRestoreReconcilesBeforeBinding()
		{
			Type manifestType =
				typeof(IReadOnlyList<DeterministicEntityManifestEntry>);
			Type byRefInt = typeof(int).MakeByRefType();
			Type byRefString = typeof(string).MakeByRefType();
			MethodInfo runtimeReconcileAndApply = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ReconcileAndApplyManifest),
				new[]
				{
					manifestType,
					typeof(int),
					typeof(bool),
					byRefInt
				});
			MethodInfo persistedReconcileAndApply = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ReconcileAndApplyPersistedManifest),
				new[]
				{
					manifestType,
					typeof(int),
					typeof(bool),
					typeof(bool),
					byRefInt,
					byRefString
				});
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ReconcileAll));
			MethodInfo prepareAuthority = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				"PrepareForAuthoritativeManifestBinding");
			MethodInfo applyRuntime = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ApplyManifest),
				new[]
				{
					manifestType,
					typeof(int),
					typeof(bool),
					byRefInt
				});
			MethodInfo applyPersisted = AccessTools.Method(
				typeof(DeterministicEntityRegistry), "ApplyBindings");
			MethodInfo registerIdentity = AccessTools.Method(
				typeof(NetworkIdentity),
				nameof(NetworkIdentity.RegisterIdentity));
			MethodInfo captureAllocator = AccessTools.Method(
				typeof(NetworkIdentityRegistry),
				nameof(NetworkIdentityRegistry.CaptureDeterministicAllocatorState));
			MethodInfo persistedHost = AccessTools.Method(
				typeof(DeterministicSimulation),
				"StartHost",
				new[] { typeof(DeterministicBaseline) });
			MethodInfo clientBaseline = AccessTools.Method(
				typeof(DeterministicSimulation),
				"ApplyBaseline",
				new[] { typeof(long), typeof(DeterministicBaseline) });

			bool hostPath = ReflectionExecutionGraph.Reaches(
				persistedHost, persistedReconcileAndApply);
			bool clientPath = ReflectionExecutionGraph.Reaches(
				clientBaseline, runtimeReconcileAndApply);
			IReadOnlyList<ReflectedIlInstruction> runtimeInstructions =
				ReflectionExecutionGraph.ReadInstructions(
					runtimeReconcileAndApply);
			IReadOnlyList<ReflectedIlInstruction> persistedInstructions =
				ReflectionExecutionGraph.ReadInstructions(
					persistedReconcileAndApply);
			int runtimePrepare = IndexOf(runtimeInstructions, prepareAuthority);
			int runtimeApply = IndexOf(runtimeInstructions, applyRuntime);
			int persistedReconcile = IndexOf(persistedInstructions, reconcile);
			int persistedApply = IndexOf(
				persistedInstructions, applyPersisted);
			bool runtimeOrdered =
				runtimePrepare >= 0 && runtimeApply > runtimePrepare;
			bool persistedOrdered =
				persistedReconcile >= 0 && persistedApply > persistedReconcile;
			bool runtimeDoesNotAllocate =
				!ReflectionExecutionGraph.Reaches(
					runtimeReconcileAndApply, reconcile)
				&& !ReflectionExecutionGraph.Reaches(
					prepareAuthority, registerIdentity)
				&& IndexOf(
					ReflectionExecutionGraph.ReadInstructions(applyRuntime),
					captureAllocator) < 0;
			return hostPath && clientPath && runtimeOrdered && persistedOrdered
			       && runtimeDoesNotAllocate
				? UnitTestResult.Pass(
					"Persisted host loads reconcile normally while runtime client recovery prepares unbound identities without consuming the local allocator before transactional authority binding")
				: UnitTestResult.Fail(
					$"Manifest restore bypassed reconcile or reordered binding: "
					+ $"hostPath={hostPath}, clientPath={clientPath}, "
					+ $"runtimeOrder={runtimePrepare}->{runtimeApply}, "
					+ $"persistedOrder={persistedReconcile}->{persistedApply}, "
					+ $"runtimeNoAllocate={runtimeDoesNotAllocate}");
		}

		[UnitTest(
			name: "Protocol 12 state hashing is a read-only observation",
			category: "Determinism")]
		public static UnitTestResult StateHashObservationNeverAllocates()
		{
			MethodInfo capture = AccessTools.Method(
				typeof(ProductionStateHash), nameof(ProductionStateHash.CaptureCurrent));
			MethodInfo reconcile = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.ReconcileAll));
			MethodInfo validate = AccessTools.Method(
				typeof(DeterministicEntityRegistry),
				nameof(DeterministicEntityRegistry.TryValidateAll));
			MethodInfo requireReady = AccessTools.Method(
				typeof(ProductionStateHash), "RequireObservationReady");
			MethodInfo register = AccessTools.Method(
				typeof(NetworkIdentity), nameof(NetworkIdentity.RegisterIdentity));
			MethodInfo gameplayHash = AccessTools.Method(
				typeof(ProductionStateHash), "HashEntityGameplayState");
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(capture);
			int validationIndex = IndexOf(instructions, requireReady);
			int gameplayHashIndex = IndexOf(instructions, gameplayHash);
			bool reachesReconcile =
				ReflectionExecutionGraph.Reaches(capture, reconcile);
			bool reachesRegistration =
				ReflectionExecutionGraph.Reaches(capture, register);
			bool reachesValidation =
				ReflectionExecutionGraph.Reaches(capture, validate);
			bool observerPure =
				!reachesReconcile && !reachesRegistration && reachesValidation;
			return observerPure && validationIndex >= 0
			                    && gameplayHashIndex > validationIndex
				? UnitTestResult.Pass(
					"Production hashing validates complete bindings without reconciling or allocating identities")
				: UnitTestResult.Fail(
					$"State hash observation mutated or reordered its boundary: "
					+ $"reconcile={reachesReconcile}, "
					+ $"register={reachesRegistration}, "
					+ $"validation={reachesValidation}@{validationIndex}, "
					+ $"gameplay={gameplayHashIndex}");
		}

		[UnitTest(
			name: "Protocol 12 repairs initializer gaps but rejects native lifecycle gaps",
			category: "Determinism")]
		public static UnitTestResult
			InitializerRepairBoundaryIsExact()
		{
			Type[] initializers =
			{
				typeof(CreatureMultiplayerInitializer),
				typeof(MinionMultiplayerInitializer)
			};
			MethodInfo netIdValidity = AccessTools.Method(
				typeof(NetworkIdentityRegistry),
				nameof(NetworkIdentityRegistry.IsValidNetId));
			MethodInfo registerIdentity = AccessTools.Method(
				typeof(NetworkIdentity),
				nameof(NetworkIdentity.RegisterIdentity));
			var failures = new List<string>();

			foreach (Type type in initializers)
			{
				MethodInfo reconcile =
					AccessTools.Method(type, "ReconcileAll");
				MethodInfo ensure =
					AccessTools.Method(type, "EnsureInitializer");
				MethodInfo ready =
					AccessTools.Method(type, "IsDeterministicReady");
				MethodInfo required =
					AccessTools.Method(type, "IsRequiredEnabled");

				bool repairsOnlyInitializer =
					reconcile != null
					&& ensure != null
					&& ReflectionExecutionGraph.Reaches(
						reconcile, ensure)
					&& CallsOnlyInitializerAddOrGet(ensure, type)
					&& !ReflectionExecutionGraph.Reaches(
						ensure, registerIdentity);
				bool invalidNetIdRejected =
					ready != null
					&& netIdValidity != null
					&& ReflectionExecutionGraph.Reaches(
						ready, netIdValidity)
					&& !NetworkIdentityRegistry.IsValidNetId(0);
				bool missingNativeComponentRejected =
					ready != null
					&& required != null
					&& ReflectionExecutionGraph.Reaches(
						ready, required)
					&& RequiredComponentHelperFailsClosed(required)
					&& RequiresNativeGameplayComponents(
						ready,
						type == typeof(MinionMultiplayerInitializer)
							? new[]
							{
								typeof(ChoreDriver),
								typeof(ChoreConsumer),
								typeof(MinionBrain),
								typeof(Sensors)
							}
							: new[] { typeof(CreatureBrain) });
				bool deepLifecycleRejected =
					reconcile != null
					&& ready != null
					&& HasDeepLifecycleGate(
						type, reconcile, ready);
				bool reconcileFailsClosed =
					reconcile != null
					&& ready != null
					&& RejectsFalseReadiness(reconcile, ready);
				bool pureBarrierCoversRequiredComponents =
					reconcile != null
					&& ensure != null
					&& ready != null
					&& HasAtomicNativeLifecycleBarrier(
						type, reconcile, ensure, ready);
				bool sceneCensusChecksCollectionMembership =
					reconcile != null
					&& HasSceneWideCollectionCensus(
						type, reconcile);

				if (!repairsOnlyInitializer
				    || !invalidNetIdRejected
				    || !missingNativeComponentRejected
				    || !deepLifecycleRejected
				    || !reconcileFailsClosed
				    || !pureBarrierCoversRequiredComponents
				    || !sceneCensusChecksCollectionMembership)
					failures.Add(
						$"{type.Name}: repairOnlyInitializer="
						+ $"{repairsOnlyInitializer},"
						+ $"invalidNetIdRejected={invalidNetIdRejected},"
						+ $"missingNativeRejected="
						+ $"{missingNativeComponentRejected},"
						+ $"deepLifecycleRejected="
						+ $"{deepLifecycleRejected},"
						+ $"reconcileFailsClosed="
						+ $"{reconcileFailsClosed},"
						+ $"pureBarrierRequiredCoverage="
						+ $"{pureBarrierCoversRequiredComponents},"
						+ $"sceneCollectionCensus="
						+ $"{sceneCensusChecksCollectionMembership}");
			}

			return failures.Count == 0
				? UnitTestResult.Pass(
					"Reconciliation repairs only a missed initializer "
					+ "injection while invalid NetIDs, missing native "
					+ "gameplay components, and incomplete native "
					+ "lifecycles remain fail-closed")
				: UnitTestResult.Fail(
					"Initializer repair boundary drifted: "
					+ string.Join(" | ", failures));
		}

		private static bool CallsOnlyInitializerAddOrGet(
			MethodInfo ensure,
			Type initializer)
		{
			MethodInfo[] addOrGetCalls =
				ReflectionExecutionGraph.ReadInstructions(ensure)
					.Select(instruction =>
						instruction.Operand as MethodInfo)
					.Where(method =>
						method != null
						&& method.Name == "AddOrGet"
						&& method.IsGenericMethod)
					.ToArray();
			return addOrGetCalls.Length == 1
			       && addOrGetCalls[0].GetGenericArguments().Length == 1
			       && addOrGetCalls[0].GetGenericArguments()[0]
			       == initializer;
		}

		private static bool RequiredComponentHelperFailsClosed(
			MethodInfo required)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(required);
			bool observesPresence = instructions.Any(instruction =>
				instruction.Operand is MethodInfo method
				&& method.Name == "TryGetComponent"
				&& method.IsGenericMethod);
			MethodInfo enabled = AccessTools.PropertyGetter(
				typeof(UnityEngine.Behaviour),
				nameof(UnityEngine.Behaviour.enabled));
			bool observesEnabled = instructions.Any(instruction =>
				instruction.Operand is MethodInfo method
				&& ReflectionExecutionGraph.Same(method, enabled));
			bool hasFalseResult = instructions.Any(instruction =>
				instruction.Code == OpCodes.Ldc_I4_0);
			return observesPresence && observesEnabled && hasFalseResult;
		}

		private static bool RequiresNativeGameplayComponents(
			MethodInfo ready,
			IEnumerable<Type> expected)
		{
			Type[] requiredTypes = RequiredNativeGameplayComponents(ready);
			return expected.All(requiredTypes.Contains);
		}

		private static Type[] RequiredNativeGameplayComponents(
			MethodInfo ready)
			=> ReflectionExecutionGraph.ReadInstructions(ready)
				.Select(instruction =>
					instruction.Operand as MethodInfo)
				.Where(method =>
					method != null
					&& method.Name == "IsRequiredEnabled"
					&& method.IsGenericMethod
					&& method.GetGenericArguments().Length == 1)
				.Select(method => method.GetGenericArguments()[0])
				.Distinct()
				.ToArray();

		private static bool HasDeepLifecycleGate(
			Type initializer,
			MethodInfo reconcile,
			MethodInfo ready)
		{
			const BindingFlags flags =
				BindingFlags.Instance
				| BindingFlags.Static
				| BindingFlags.Public
				| BindingFlags.NonPublic;
			MethodInfo[] validates = initializer
				.GetMethods(flags)
				.Where(method =>
					method.Name == "ValidateAllNativeLifecycle"
					&& method.ReturnType == typeof(bool))
				.ToArray();
			if (validates.Any(validate =>
				    ReflectionExecutionGraph.Reaches(
					    reconcile, validate)
				    || ReflectionExecutionGraph.Reaches(
					    ready, validate)))
				return true;

			MethodInfo[] captures = initializer
				.GetMethods(flags)
				.Where(method =>
					method.Name == "CaptureLifecycleHealth"
					&& ReflectionExecutionGraph.Reaches(
						ready, method))
				.ToArray();
			return captures.Any(capture =>
				capture.ReturnType
					.GetProperties(
						BindingFlags.Instance
						| BindingFlags.Public
						| BindingFlags.NonPublic)
					.Where(property =>
						property.PropertyType == typeof(bool))
					.Where(property =>
						property.Name is "IsReady"
							or "IsStructurallyReady"
							or "IsValid")
					.Select(property => property.GetGetMethod(true))
					.Any(method =>
						method != null
						&& ReflectionExecutionGraph.Reaches(
							ready, method)));
		}

		private static bool RejectsFalseReadiness(
			MethodInfo reconcile,
			MethodInfo ready)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			int readyIndex = -1;
			for (int index = 0; index < instructions.Count; index++)
				if (instructions[index].Operand is MethodInfo method
				    && ReflectionExecutionGraph.Same(method, ready))
				{
					readyIndex = index;
					break;
				}
			if (readyIndex < 0)
				return false;

			bool conditional = instructions
				.Skip(readyIndex + 1)
				.Take(4)
				.Any(instruction =>
					instruction.Code.FlowControl
					== FlowControl.Cond_Branch);
			bool falseReturn = HasFalseReturnAfter(
				instructions, readyIndex + 1);
			return conditional && falseReturn;
		}

		private static bool HasFalseReturnAfter(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			int start)
		{
			for (int index = start;
			     index < instructions.Count - 1;
			     index++)
			{
				if (instructions[index].Code != OpCodes.Ldc_I4_0)
					continue;
				int next = NextNonNop(instructions, index + 1);
				if (next >= 0
				    && instructions[next].Code == OpCodes.Ret)
					return true;
				if (next < 0)
					continue;
				int local = StoredLocal(instructions[next]);
				if (local < 0)
					continue;
				for (int candidate = next + 1;
				     candidate < instructions.Count - 1;
				     candidate++)
				{
					if (LoadedLocal(instructions[candidate]) != local)
						continue;
					int returnIndex =
						NextNonNop(instructions, candidate + 1);
					if (returnIndex >= 0
					    && instructions[returnIndex].Code
					    == OpCodes.Ret)
						return true;
				}
			}
			return false;
		}

		private static int NextNonNop(
			IReadOnlyList<ReflectedIlInstruction> instructions,
			int start)
		{
			for (int index = start; index < instructions.Count; index++)
				if (instructions[index].Code != OpCodes.Nop)
					return index;
			return -1;
		}

		private static int StoredLocal(
			ReflectedIlInstruction instruction)
		{
			if (instruction.Code == OpCodes.Stloc_0) return 0;
			if (instruction.Code == OpCodes.Stloc_1) return 1;
			if (instruction.Code == OpCodes.Stloc_2) return 2;
			if (instruction.Code == OpCodes.Stloc_3) return 3;
			if (instruction.Code == OpCodes.Stloc
			    || instruction.Code == OpCodes.Stloc_S)
				return instruction.Operand is int index ? index : -1;
			return -1;
		}

		private static int LoadedLocal(
			ReflectedIlInstruction instruction)
		{
			if (instruction.Code == OpCodes.Ldloc_0) return 0;
			if (instruction.Code == OpCodes.Ldloc_1) return 1;
			if (instruction.Code == OpCodes.Ldloc_2) return 2;
			if (instruction.Code == OpCodes.Ldloc_3) return 3;
			if (instruction.Code == OpCodes.Ldloc
			    || instruction.Code == OpCodes.Ldloc_S)
				return instruction.Operand is int index ? index : -1;
			return -1;
		}

		private static bool HasAtomicNativeLifecycleBarrier(
			Type initializer,
			MethodInfo reconcile,
			MethodInfo ensure,
			MethodInfo ready)
		{
			MethodInfo barrier = DirectNativeLifecycleBarrier(
				initializer, reconcile);
			MethodInfo finalize = AccessTools.Method(
				initializer, "FinalizeInit");
			MethodInfo initialize = AccessTools.Method(
				initializer, "InitializeDeterministic");
			if (barrier == null || finalize == null
			    || initialize == null)
				return false;
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			int barrierIndex = IndexOf(instructions, barrier);
			int ensureIndex = IndexOf(instructions, ensure);
			int finalizeIndex = IndexOf(instructions, finalize);
			Type[] required =
				RequiredNativeGameplayComponents(ready);
			bool coversEveryRequiredPresence =
				required.Length > 0
				&& required.All(component =>
					ReflectionExecutionGraph.ReachesType(
						barrier, component));
			MethodInfo netIdValidity = AccessTools.Method(
				typeof(NetworkIdentityRegistry),
				nameof(NetworkIdentityRegistry.IsValidNetId));
			bool coversIdentityAdmission =
				netIdValidity != null
				&& ReflectionExecutionGraph.Reaches(
					barrier, netIdValidity);
			MethodInfo enabledSetter = AccessTools.PropertySetter(
				typeof(UnityEngine.Behaviour),
				nameof(UnityEngine.Behaviour.enabled));
			bool pure =
				!ReflectionExecutionGraph.Reaches(
					barrier, ensure)
				&& !ReflectionExecutionGraph.Reaches(
					barrier, initialize)
				&& !ReflectionExecutionGraph.Reaches(
					barrier, enabledSetter)
				&& !ReachesNamedCall(barrier, "AddOrGet");
			return barrierIndex >= 0
			       && ensureIndex > barrierIndex
			       && finalizeIndex > barrierIndex
			       && coversEveryRequiredPresence
			       && coversIdentityAdmission
			       && pure;
		}

		private static bool HasSceneWideCollectionCensus(
			Type initializer,
			MethodInfo reconcile)
		{
			MethodInfo barrier = DirectNativeLifecycleBarrier(
				initializer, reconcile);
			if (barrier == null)
				return false;
			bool sceneWide = ReachesGenericCall(
				barrier,
				"FindObjectsByType",
				typeof(KPrefabID),
				typeof(SaveLoadRoot));
			FieldInfo collection = AccessTools.Field(
				typeof(global::Components),
				initializer == typeof(MinionMultiplayerInitializer)
					? "LiveMinionIdentities"
					: "Brains");
			return sceneWide
			       && collection != null
			       && ReachesField(barrier, collection);
		}

		private static MethodInfo DirectNativeLifecycleBarrier(
			Type initializer,
			MethodInfo reconcile)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(reconcile);
			const BindingFlags flags =
				BindingFlags.Instance
				| BindingFlags.Static
				| BindingFlags.Public
				| BindingFlags.NonPublic;
			return initializer.GetMethods(flags)
				.Where(method =>
					method.Name == "ValidateAllNativeLifecycle"
					&& method.ReturnType == typeof(bool))
				.FirstOrDefault(method =>
					IndexOf(instructions, method) >= 0);
		}

		private static bool ReachesNamedCall(
			MethodBase start,
			string methodName)
			=> TraverseLocalCalls(start).Any(method =>
				ReflectionExecutionGraph.ReadInstructions(method)
					.Any(instruction =>
						instruction.Operand is MethodInfo called
						&& called.Name == methodName));

		private static bool ReachesGenericCall(
			MethodBase start,
			string methodName,
			params Type[] acceptedArguments)
			=> TraverseLocalCalls(start).Any(method =>
				ReflectionExecutionGraph.ReadInstructions(method)
					.Any(instruction =>
						instruction.Operand is MethodInfo called
						&& called.Name == methodName
						&& called.IsGenericMethod
						&& called.GetGenericArguments().Any(
							acceptedArguments.Contains)));

		private static bool ReachesField(
			MethodBase start,
			FieldInfo target)
			=> TraverseLocalCalls(start).Any(method =>
				ReflectionExecutionGraph.ReadInstructions(method)
					.Any(instruction =>
						IsFieldReference(
							method, instruction, target)));

		private static bool IsFieldReference(
			MethodBase owner,
			ReflectedIlInstruction instruction,
			FieldInfo target)
		{
			if (instruction.Operand is FieldInfo field)
				return field.Module == target.Module
				       && field.MetadataToken == target.MetadataToken;
			if (instruction.Code.OperandType
			    != OperandType.InlineField
			    || instruction.Operand is not byte[] raw
			    || raw.Length != sizeof(int))
				return false;
			try
			{
				FieldInfo resolved = owner.Module.ResolveField(
					BitConverter.ToInt32(raw, 0));
				return resolved.Module == target.Module
				       && resolved.MetadataToken
				       == target.MetadataToken;
			}
			catch (ArgumentException)
			{
				return false;
			}
		}

		private static IEnumerable<MethodBase> TraverseLocalCalls(
			MethodBase start)
		{
			var pending = new Queue<MethodBase>();
			var visited = new HashSet<MethodBase>();
			pending.Enqueue(start);
			while (pending.Count > 0)
			{
				MethodBase method = pending.Dequeue();
				if (method == null || !visited.Add(method))
					continue;
				yield return method;
				foreach (MethodBase called in
				         ReflectionExecutionGraph
					         .ReadInstructions(method)
					         .Select(instruction =>
						         instruction.Operand as MethodBase)
					         .Where(called =>
						         called != null
						         && called.Module.Assembly
						         == start.Module.Assembly))
					pending.Enqueue(called);
			}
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
