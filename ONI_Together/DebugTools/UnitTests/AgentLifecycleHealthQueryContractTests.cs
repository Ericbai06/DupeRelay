#if DEBUG
using System;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ONI_Together.Networking.States;
using ONI_Together.Patches.GamePatches;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class AgentLifecycleHealthQueryContractTests
	{
		[UnitTest(
			name: "Agent session lifecycle health is tri-state and keeps recovery sticky",
			category: "AgentControl")]
		internal static UnitTestResult ProjectionPreservesTriStateRecovery()
		{
			var unavailable = new AgentLifecycleHealthProjection(
				false,
				"must-not-leak",
				null,
				"not_evaluated:scene=frontend");
			var failed = new AgentLifecycleHealthProjection(
				true,
				"registration rollback failed",
				false,
				"creatures=[healthy];minions=[broken]");
			var fallback = new AgentLifecycleHealthProjection(
				true,
				" ",
				true,
				"creatures=[healthy];minions=[healthy]");
			JObject unavailableJson = unavailable.ToJson();
			JObject failedJson = failed.ToJson();
			JObject fallbackJson = fallback.ToJson();
			bool unavailableContract =
				unavailableJson.Value<bool>("recoveryRequired") == false
				&& unavailableJson["recoveryReason"]?.Type == JTokenType.Null
				&& unavailableJson["nativeLifecycleHealthy"]?.Type
					== JTokenType.Null
				&& unavailableJson.Value<string>(
					"nativeLifecycleDiagnostic")
					== "not_evaluated:scene=frontend"
				&& !unavailableJson.Value<bool>("nativeLifecycleCached")
				&& unavailableJson["nativeLifecycleObservationAgeMs"]?.Type
					== JTokenType.Null;
			bool failedContract =
				failedJson.Value<bool>("recoveryRequired")
				&& failedJson.Value<string>("recoveryReason")
					== "registration rollback failed"
				&& failedJson.Value<bool>("nativeLifecycleHealthy") == false
				&& failedJson.Value<string>("nativeLifecycleDiagnostic")
					== "creatures=[healthy];minions=[broken]";
			bool fallbackContract =
				fallbackJson.Value<bool>("recoveryRequired")
				&& fallbackJson.Value<string>("recoveryReason")
					== "deterministic lifecycle recovery is required"
				&& fallbackJson.Value<bool>("nativeLifecycleHealthy");
			return unavailableContract && failedContract && fallbackContract
				? UnitTestResult.Pass(
					"query.session distinguishes unavailable, unhealthy, and healthy lifecycle observations without hiding sticky recovery")
				: UnitTestResult.Fail(
					$"Lifecycle health projection drifted: "
					+ $"unavailable={unavailableContract},"
					+ $"failed={failedContract},fallback={fallbackContract}");
		}

		[UnitTest(
			name: "Agent native lifecycle diagnostics are budgeted across rapid session polling",
			category: "AgentControl")]
		internal static UnitTestResult NativeLifecycleCensusUsesStableKeyCache()
		{
			var cache = new AgentNativeLifecycleDiagnosticCache();
			var key = new AgentNativeLifecycleCacheKey(
				"backend",
				true,
				"client",
				"InGame",
				"ReadyCommitted",
				41,
				false,
				null);
			bool Differs(
				string scene = "backend",
				bool inSession = true,
				string role = "client",
				string state = "InGame",
				string readyState = "ReadyCommitted",
				long snapshotGeneration = 41,
				bool recoveryRequired = false,
				string recoveryReason = null)
				=> !key.Equals(new AgentNativeLifecycleCacheKey(
					scene,
					inSession,
					role,
					state,
					readyState,
					snapshotGeneration,
					recoveryRequired,
					recoveryReason));
			int captures = 0;
			AgentNativeLifecycleObservation Capture()
				=> new(
					true, $"capture={++captures}");

			AgentNativeLifecycleObservation initial =
				cache.GetOrCapture(
					key,
					10f,
					Capture,
					out bool initialHit,
					out long initialAge);
			bool rapidPollsCached = true;
			long lastAge = -1;
			for (int index = 1; index <= 49; index++)
			{
				AgentNativeLifecycleObservation repeated =
					cache.GetOrCapture(
						key,
						10f + index * 0.1f,
						Capture,
						out bool hit,
						out long age);
				rapidPollsCached &=
					hit
					&& repeated.Diagnostic == initial.Diagnostic;
				lastAge = age;
			}
			cache.GetOrCapture(
				key,
				15.01f,
				Capture,
				out bool expiredHit,
				out long expiredAge);
			var snapshotChanged = new AgentNativeLifecycleCacheKey(
				"backend",
				true,
				"client",
				"InGame",
				"ReadyCommitted",
				42,
				false,
				null);
			cache.GetOrCapture(
				snapshotChanged,
				15.02f,
				Capture,
				out bool snapshotHit,
				out long snapshotAge);
			var recoveryChanged = new AgentNativeLifecycleCacheKey(
				"backend",
				true,
				"client",
				"InGame",
				"ReadyCommitted",
				42,
				true,
				"rollback failed");
			cache.GetOrCapture(
				recoveryChanged,
				15.03f,
				Capture,
				out bool recoveryHit,
				out long recoveryAge);

			bool initialFresh =
				!initialHit
				&& initialAge == 0
				&& initial.Diagnostic == "capture=1";
			bool ttlBudget =
				AgentNativeLifecycleDiagnosticCache.TimeToLiveSeconds
					>= 5f
				&& rapidPollsCached
				&& lastAge >= 4800
				&& !expiredHit
				&& expiredAge == 0;
			bool boundaryInvalidation =
				!snapshotHit
				&& snapshotAge == 0
				&& !recoveryHit
				&& recoveryAge == 0
				&& Differs(scene: "frontend")
				&& Differs(inSession: false)
				&& Differs(role: "host")
				&& Differs(state: "Connected")
				&& Differs(readyState: "WorldBaseline")
				&& Differs(snapshotGeneration: 42)
				&& Differs(recoveryRequired: true)
				&& Differs(recoveryReason: "changed")
				&& captures == 4;
			return initialFresh && ttlBudget && boundaryInvalidation
				? UnitTestResult.Pass(
					"100 ms query.session polling reuses one census for five seconds while snapshot and recovery changes force immediate refresh")
				: UnitTestResult.Fail(
					$"Lifecycle diagnostic budget drifted: "
					+ $"initial={initialFresh},ttl={ttlBudget},"
					+ $"boundary={boundaryInvalidation},"
					+ $"captures={captures},lastAge={lastAge}");
		}

		[UnitTest(
			name: "Agent native lifecycle scans run only at stable world boundaries",
			category: "AgentControl")]
		internal static UnitTestResult ValidationIsDeferredDuringWorldTransfer()
		{
			bool frontendDeferred =
				!AgentControlQueries.IsNativeLifecycleValidationStable(
					false,
					false,
					false,
					ServerState.Stopped,
					ClientState.Disconnected,
					"None");
			bool localWorldStable =
				AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					false,
					false,
					ServerState.Stopped,
					ClientState.Disconnected,
					"None");
			bool hostIdleStable =
				AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					true,
					ServerState.Started,
					ClientState.Disconnected,
					"HostReady");
			bool hostCommittedStable =
				AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					true,
					ServerState.Started,
					ClientState.Disconnected,
					"ReadyCommitted");
			bool hostTransferDeferred =
				!AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					true,
					ServerState.Started,
					ClientState.Disconnected,
					"WorldBaseline");
			bool hostStartDeferred =
				!AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					true,
					ServerState.Starting,
					ClientState.Disconnected,
					"HostReady");
			bool clientCommittedStable =
				AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					false,
					ServerState.Stopped,
					ClientState.InGame,
					"ReadyCommitted");
			bool clientTransferDeferred =
				!AgentControlQueries.IsNativeLifecycleValidationStable(
					true,
					true,
					false,
					ServerState.Stopped,
					ClientState.LoadingWorld,
					"Loading");
			bool all =
				frontendDeferred
				&& localWorldStable
				&& hostIdleStable
				&& hostCommittedStable
				&& hostTransferDeferred
				&& hostStartDeferred
				&& clientCommittedStable
				&& clientTransferDeferred;
			return all
				? UnitTestResult.Pass(
					"Whole-world lifecycle scans are deferred during frontend, host baseline transfer, and client world loading")
				: UnitTestResult.Fail(
					$"Lifecycle validation stability gate drifted: "
					+ $"frontend={frontendDeferred},local={localWorldStable},"
					+ $"hostIdle={hostIdleStable},"
					+ $"hostCommitted={hostCommittedStable},"
					+ $"hostTransfer={hostTransferDeferred},"
					+ $"hostStart={hostStartDeferred},"
					+ $"clientCommitted={clientCommittedStable},"
					+ $"clientTransfer={clientTransferDeferred}");
		}

		[UnitTest(
			name: "Agent lifecycle health query validates both cohorts without repair or latch clearing",
			category: "AgentControl")]
		internal static UnitTestResult QueryIsReadOnlyAndGeneralized()
		{
			MethodInfo session = AccessTools.Method(
				typeof(AgentControlQueries), "Session");
			MethodInfo capture = AccessTools.Method(
				typeof(AgentControlQueries), "CaptureLifecycleHealth");
			MethodInfo validate = AccessTools.Method(
				typeof(AgentControlQueries),
				"CaptureNativeLifecycleObservation");
			MethodInfo creatureBoundary = AccessTools.Method(
				typeof(AgentControlQueries),
				"TryValidateCreatureNativeLifecycle");
			MethodInfo minionBoundary = AccessTools.Method(
				typeof(AgentControlQueries),
				"TryValidateMinionNativeLifecycle");
			MethodInfo creatureValidate = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo minionValidate = AccessTools.Method(
				typeof(MinionMultiplayerInitializer),
				"ValidateAllNativeLifecycle");
			MethodInfo creatureReconcile = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "ReconcileAll");
			MethodInfo minionReconcile = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "ReconcileAll");
			MethodInfo creatureFinalize = AccessTools.Method(
				typeof(CreatureMultiplayerInitializer), "FinalizeInit");
			MethodInfo minionFinalize = AccessTools.Method(
				typeof(MinionMultiplayerInitializer), "FinalizeInit");
			MethodInfo clearLifecycleRecovery = AccessTools.Method(
				typeof(DeterministicSimBucketPhase),
				"ClearDeterministicLifecycleRecovery");
			MethodInfo requireLifecycleRecovery = AccessTools.Method(
				typeof(DeterministicSimBucketPhase),
				"RequireDeterministicLifecycleRecovery");
			MethodInfo clearRegistrationRecovery = AccessTools.Method(
				typeof(DeterministicLoadBalancedRegistration),
				"ClearRecoveryAfterWorldCleanup");
			MethodInfo recoveryRequired = AccessTools.PropertyGetter(
				typeof(DeterministicSimBucketPhase),
				"DeterministicLifecycleRecoveryRequired");
			MethodInfo recoveryReason = AccessTools.PropertyGetter(
				typeof(DeterministicSimBucketPhase),
				"DeterministicLifecycleRecoveryReason");

			bool exposed =
				ReflectionExecutionGraph.Reaches(session, capture)
				&& ReflectionExecutionGraph.Reaches(
					capture, recoveryRequired)
				&& ReflectionExecutionGraph.Reaches(capture, recoveryReason);
			bool bothCohorts =
				ReflectionExecutionGraph.Reaches(
					validate, creatureValidate)
				&& ReflectionExecutionGraph.Reaches(
					validate, minionValidate)
				&& ReflectionExecutionGraph
					.NoConditionalBranchBetweenCalls(
						validate, creatureBoundary, minionBoundary);
			bool readOnly =
				!ReflectionExecutionGraph.Reaches(
					capture, creatureReconcile)
				&& !ReflectionExecutionGraph.Reaches(
					capture, minionReconcile)
				&& !ReflectionExecutionGraph.Reaches(
					capture, creatureFinalize)
				&& !ReflectionExecutionGraph.Reaches(
					capture, minionFinalize)
				&& !ReflectionExecutionGraph.Reaches(
					capture, clearLifecycleRecovery)
				&& !ReflectionExecutionGraph.Reaches(
					capture, requireLifecycleRecovery)
				&& !ReflectionExecutionGraph.Reaches(
					capture, clearRegistrationRecovery);
			return exposed && bothCohorts && readOnly
				? UnitTestResult.Pass(
					"query.session observes aggregated recovery and both native lifecycle cohorts without mutation")
				: UnitTestResult.Fail(
					$"Lifecycle health query contract drifted: "
					+ $"exposed={exposed},bothCohorts={bothCohorts},"
					+ $"readOnly={readOnly}");
		}
	}
}
#endif
