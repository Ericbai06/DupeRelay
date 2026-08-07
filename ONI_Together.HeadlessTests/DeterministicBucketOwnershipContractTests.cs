namespace ONI_Together.HeadlessTests;

internal static class DeterministicBucketOwnershipContractTests
{
    internal static void OwnedRegistrationsExcludePresentationCursors()
    {
        string root = FindRepositoryRoot();
        string phase = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Patches/GamePatches/DeterministicSimBucketPhasePatch.cs"));
        string ownership = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Patches/GamePatches/DeterministicLoadBalancedRegistration.cs"));
        string simulation = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Networking/Determinism/DeterministicSimulation.cs"));
        string persistence = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Networking/Determinism/DeterministicSimulation.Persistence.cs"));
        string queries = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/DebugTools/DebugMenu.AgentQueries.cs"));
        string server = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Networking/GameServer.cs"));
        string networkConfig = File.ReadAllText(Path.Combine(
            root,
            "ONI_Together/Networking/NetworkConfig.cs"));
        string compactPhase = phase
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

        string capture = Slice(
            phase, "internal static ulong CaptureLayoutHash()", "internal static ulong StableTextHash");
        Require(capture.Contains(
                "DeterministicLoadBalancedRegistration.TryCaptureHash",
                StringComparison.Ordinal),
            "simulation layout hash does not include owned bucket assignments");
        Require(!capture.Contains("nextBucketIdx", StringComparison.Ordinal)
                && !capture.Contains("SchedulerNextBucket", StringComparison.Ordinal)
                && !capture.Contains("bucket.count", StringComparison.Ordinal)
                && !capture.Contains("descriptorCount", StringComparison.Ordinal),
            "simulation opinion still includes process-local cursor or bucket totals");
        Require(!capture.Contains("return 1;", StringComparison.Ordinal)
                && capture.Contains(
                    "throw new InvalidOperationException",
                    StringComparison.Ordinal)
                && capture.Contains(
                    "DeterministicLoadBalancedRegistration.LastFailure",
                    StringComparison.Ordinal),
            "simulation layout capture still masks an invalid owner projection with a sentinel hash");

        string assignmentHash = Slice(
            ownership, "internal static bool TryCaptureHash", "private static bool Rebalance");
        Require(assignmentHash.Contains(
                    "TryCreateCommitment(", StringComparison.Ordinal)
                && !assignmentHash.Contains("SchedulerEntryCursor", StringComparison.Ordinal)
                && !assignmentHash.Contains("nextBucketIdx", StringComparison.Ordinal),
            "owned assignment commitment reads a mutable registration cursor");
        string captureHash = Slice(
            ownership, "internal static bool TryCaptureHash", "#if DEBUG");
        string rebalance = Slice(
            ownership, "private static bool Rebalance()", "private static bool TryBuildPlans");
        Require(captureHash.Contains("TryBuildPlans", StringComparison.Ordinal)
                && rebalance.Contains("TryBuildPlans", StringComparison.Ordinal),
            "hash and rebalance do not consume the same filtered registration plan universe");
        Require(ownership.Contains(
                    "internal static bool TryCaptureDiagnostic",
                    StringComparison.Ordinal)
                && ownership.Contains("\"root\"", StringComparison.Ordinal)
                && ownership.Contains("\"domain\"", StringComparison.Ordinal)
                && ownership.Contains("MismatchCount", StringComparison.Ordinal)
                && ownership.Contains("ExpectedHash", StringComparison.Ordinal)
                && phase.Contains(
                    "RememberLastLayoutDiagnostic(Timeline.CurrentTick)",
                    StringComparison.Ordinal) == false
                && simulation.Contains(
                    ".RememberLastLayoutDiagnostic(Timeline.CurrentTick)",
                    StringComparison.Ordinal)
                && queries.Contains("\"bucketTick\"", StringComparison.Ordinal)
                && queries.Contains("\"simBucketLayoutDiagnostic\"",
                    StringComparison.Ordinal)
                && queries.Contains("MismatchPlans",
                    StringComparison.Ordinal)
                && !queries.Contains("TryCapturePlanDiagnostics",
                    StringComparison.Ordinal)
                && phase.Contains("InitialDetailedOpinionBudget",
                    StringComparison.Ordinal)
                && phase.Contains("ForceRememberLayoutDiagnostic",
                    StringComparison.Ordinal)
                && phase.Contains("LayoutDiagnosticHistory.Clear()",
                    StringComparison.Ordinal)
                && ownership.Contains("MismatchPlans",
                    StringComparison.Ordinal),
            "tick-boundary bucket diagnostics cannot partition or drill into a mismatch");
        string forceDiagnostic = Slice(
            phase,
            "internal static void ForceRememberLayoutDiagnostic",
            "private static bool TryCaptureLayoutDiagnostic");
        string resetDiagnostic = Slice(
            phase, "internal static void Reset()", "[HarmonyPatch(");
        Require(forceDiagnostic.Contains(
                    "_lastTerminalLayoutDiagnostic =",
                    StringComparison.Ordinal)
                && phase.Contains(
                    "LastTerminalLayoutDiagnostic",
                    StringComparison.Ordinal)
                && !resetDiagnostic.Contains(
                    "_lastTerminalLayoutDiagnostic",
                    StringComparison.Ordinal)
                && queries.Contains(
                    "LastTerminalLayoutDiagnostic",
                    StringComparison.Ordinal),
            "terminal layout evidence is not retained across normal history reset");
        Require(queries.Contains(
                    "result[\"syncComponents\"] = active",
                    StringComparison.Ordinal)
                && queries.Contains(
                    "DeterministicSimulation.LastSyncDiagnostics",
                    StringComparison.Ordinal)
                && !queries.Contains(
                    "CaptureCurrentSyncDiagnostics",
                    StringComparison.Ordinal)
                && !queries.Contains("StateHashes()", StringComparison.Ordinal),
            "simulation query does not stay on retained tick-boundary diagnostics");

        string managers = Slice(
            ownership, "private static readonly string[] SimulationManagerFields",
            "private sealed class ReferenceEqualityComparer");
        Require(managers.Contains("\"simEveryTick\"", StringComparison.Ordinal)
                && managers.Contains("\"sim4000ms\"", StringComparison.Ordinal)
                && !managers.Contains("renderEveryTick", StringComparison.Ordinal)
                && !managers.Contains("render200ms", StringComparison.Ordinal),
            "owned registration scan does not isolate simulation managers");
        string ratePolicy = Slice(
            ownership,
            "internal static bool IsDeterministicUpdateRate",
            "private static bool Fail");
        string stateCanonicalization = Slice(
            ownership,
            "internal static bool CanonicalizeCursors()",
            "internal static bool PrepareStateMachineStart");
        string statePlans = Slice(
            ownership,
            "private static bool TryAppendStateMachinePlans",
            "private static bool TryAppendSchedulerPlans");
        string stateCursorPlanning = Slice(
            ownership,
            "private static bool TryPlanOwnedStateCursors",
            "private static bool ApplyOwnedStateCursors");
        string stateCursorApplication = Slice(
            ownership,
            "private static bool ApplyOwnedStateCursors",
            "private static StateMachine.BaseState[] CollectStates");
        string schedulerAdd = Slice(
            ownership,
            "internal static bool PrepareSchedulerAdd",
            "internal static bool TryCaptureHash");
        string schedulerPlans = Slice(
            ownership,
            "private static bool TryAppendSchedulerPlans",
            "private static void PrepareReflection");
        Require(stateCanonicalization.Contains(
                    "TryBuildPlans(out List<RegistrationPlan> plans)",
                    StringComparison.Ordinal)
                && Before(
                    stateCanonicalization,
                    "TryBuildPlans(out List<RegistrationPlan> plans)",
                    "updated.nextBucketIdx = 0")
                && Before(
                    stateCanonicalization,
                    "updated.nextBucketIdx = 0",
                    "ApplyOwnedStateCursors("),
            "tick canonicalization does not preflight the complete owner plan before mutating cursors");
        string beforeSimulationTick = Slice(
            simulation,
            "internal static bool BeforeSimulationTick",
            "internal static void AfterSimulationTick");
        string registrationAdmission = Slice(
            simulation,
            "internal static bool TryAdmitRegistrationInvariantForTick",
            "internal static void AfterSimulationTick");
        string planBuild = Slice(
            ownership,
            "private static bool TryBuildPlans(",
            "private static bool TryValidateOwnerIdentity(");
        string ownerIdentityValidation = Slice(
            ownership,
            "private static bool TryValidateOwnerIdentity(",
            "private static bool TryAppendStateMachinePlans(");
        Require(planBuild.Contains(
                    "TryAppendStateMachinePlans(instance, plans)",
                    StringComparison.Ordinal)
                && planBuild.Contains(
                    "TryAppendSchedulerPlans(plans)",
                    StringComparison.Ordinal)
                && planBuild.Contains(
                    "TryValidateOwnerIdentity(plans)",
                    StringComparison.Ordinal)
                && Before(
                    planBuild,
                    "TryAppendStateMachinePlans(instance, plans)",
                    "TryValidateOwnerIdentity(plans)")
                && Before(
                    planBuild,
                    "TryAppendSchedulerPlans(plans)",
                    "TryValidateOwnerIdentity(plans)")
                && ownerIdentityValidation.Contains(
                    "\"owner.registration_collision\"",
                    StringComparison.Ordinal)
                && ownerIdentityValidation.Contains(
                    "\"owner.key_collision\"",
                    StringComparison.Ordinal),
            "dynamic owner collision validation does not cover the complete state-machine and scheduler plan universe");
        Require(beforeSimulationTick.Contains(
                    "TryAdmitRegistrationInvariantForTick()",
                    StringComparison.Ordinal)
                && Before(
                    beforeSimulationTick,
                    "TryAdmitRegistrationInvariantForTick()",
                    "Timeline.AdvanceOneTick()")
                && registrationAdmission.Contains(
                    ".CanonicalizeRegistrationCursors()",
                    StringComparison.Ordinal)
                && registrationAdmission.Contains(
                    "ReportLocalDesync(",
                    StringComparison.Ordinal)
                && registrationAdmission.Contains(
                    "DeterministicLoadBalancedRegistration.LastFailure",
                    StringComparison.Ordinal)
                && Before(
                    registrationAdmission,
                    ".CanonicalizeRegistrationCursors()",
                    "ReportLocalDesync(")
                && Before(
                    registrationAdmission,
                    "ReportLocalDesync(",
                    "return false;"),
            "a dynamic owner collision does not become terminal desync before the next tick advances");
        Require(ratePolicy.Contains("UpdateRate.SIM_EVERY_TICK",
                    StringComparison.Ordinal)
                && ratePolicy.Contains("UpdateRate.SIM_4000ms",
                    StringComparison.Ordinal)
                && !ratePolicy.Contains("RENDER_", StringComparison.Ordinal)
                && stateCanonicalization.Contains(
                    "!IsDeterministicUpdateRate(action.updateRate)",
                    StringComparison.Ordinal)
                && statePlans.Contains(
                    "!IsDeterministicUpdateRate(action.Rate)",
                    StringComparison.Ordinal)
                && Before(
                    statePlans,
                    "!IsDeterministicUpdateRate(action.Rate)",
                    "UpdateTableHandle.GetValue(entry)")
                && stateCursorPlanning.Contains(
                    "!IsDeterministicUpdateRate(action.updateRate)",
                    StringComparison.Ordinal)
                && schedulerAdd.Contains(
                    "!IsDeterministicUpdateRate(rate)",
                    StringComparison.Ordinal)
                && schedulerPlans.Contains(
                    "!IsDeterministicUpdateRate(rate)",
                    StringComparison.Ordinal),
            "state or scheduler ownership still hashes, rebalances, or canonicalizes presentation update rates");

        Require(ownership.Contains("CanonicalOwnedBucketIndex", StringComparison.Ordinal)
                && ownership.Contains("plans.Sort", StringComparison.Ordinal)
                && ownership.Contains("TryGetOwnerKey", StringComparison.Ordinal)
                && ownership.Contains("field.Name, \"states\"", StringComparison.Ordinal)
                && ownership.Contains("registeredStates", StringComparison.Ordinal)
                && ownership.Contains("plan.Updater == null", StringComparison.Ordinal)
                && !ownership.Contains("|| action.updater == null",
                    StringComparison.Ordinal),
            "owned registration rebuild is not keyed and ordered deterministically");
        Require(ownership.Contains(
                    "controller.HasStateMachineInstance(instance)",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "candidate.serializationSuffix",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "TryValidateOwnerIdentity(plans)",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "\"owner.key_collision\"",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "CanonicalTextToken(prefabTag)",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "TrySelectUniqueChildPathSegment(",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "current.parent.childCount",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "TryCanonicalStateMachineIdentity(",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "TryCanonicalComponentIdentity(",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "TryCanonicalStateMachineOwnerIdentity(",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "object master = instance.GetMaster()",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "componentOrdinal = exactOrdinal",
                    StringComparison.Ordinal)
                && ownership.Contains(
                    "ReferenceEquals(candidate.GetMaster(), master)",
                    StringComparison.Ordinal)
                && !ownership.Contains(
                    "GetSiblingIndex()",
                    StringComparison.Ordinal)
                && !ownership.Contains(
                    "SameNameSiblingCount",
                    StringComparison.Ordinal)
                && !ownership.Contains(
                    "TryCommitDeterministicSpawnAdmission",
                    StringComparison.Ordinal),
            "SIM owner identity still depends on order, lacks suffix/collision admission, or mutates lifecycle state");
        string stateAdmission = Slice(
            ownership,
            "internal static bool PrepareStateMachineStart",
            "internal static bool PrepareSchedulerAdd");
        Require(stateAdmission.Contains(
                    "\"admission.state_owner\"",
                    StringComparison.Ordinal)
                && schedulerAdd.Contains(
                    "\"admission.scheduler_owner\"",
                    StringComparison.Ordinal)
                && Before(
                    stateAdmission,
                    "TryGetOwnerKey(",
                    "TryPlanOwnedStateCursors(")
                && Before(
                    stateAdmission,
                    "TryPlanOwnedStateCursors(",
                    "BuildOwnedStateCursorOperations(")
                && Before(
                    stateAdmission,
                    "BuildOwnedStateCursorOperations(",
                    "TryApplyCursorMutations(")
                && stateAdmission.Contains(
                    "out StateMachineAdmissionToken token",
                    StringComparison.Ordinal)
                && !stateCursorPlanning.Contains(
                    "state.updateActions[index] =",
                    StringComparison.Ordinal)
                && stateCursorApplication.Contains(
                    "mutation.State.updateActions[mutation.Index] =",
                    StringComparison.Ordinal)
                && stateCursorApplication.Contains(
                    "mutation.Original",
                    StringComparison.Ordinal)
                && Before(
                    schedulerAdd,
                    "TryGetOwnerKey(",
                    "SchedulerEntryCursor.SetValue("),
            "dynamic Restore or scheduler Add can mutate native registration state before semantic owner admission");
        string unregistration = Slice(
            phase,
            "internal static class DeterministicStateMachineUnregistrationPatch",
            "[HarmonyPatch(typeof(Game), \"OnCleanUp\")]");
        Require(unregistration.Contains(
                    "HasStateMachineInstance(__0)",
                    StringComparison.Ordinal),
            "state-machine removal forgets save-history instances still retained by the owning controller");
        Require(ownership.Contains("LastFailure", StringComparison.Ordinal)
                && ownership.Contains("\"plan.state_owner\"", StringComparison.Ordinal)
                && ownership.Contains("\"plan.scheduler_owner\"", StringComparison.Ordinal)
                && ownership.Contains("component.gameObject.IsNullOrDestroyed()",
                    StringComparison.Ordinal)
                && queries.Contains("\"simBucketRegistrationFailure\"",
                    StringComparison.Ordinal),
            "registration rebuild lacks structured diagnostics or stale-object isolation");
        Require(server.Contains("internal static void FailStart(string reason)",
                    StringComparison.Ordinal)
                && networkConfig.Contains("GameServer.FailStart(ex.Message)",
                    StringComparison.Ordinal),
            "LAN startup overwrites the owning subsystem's terminal reason");
        string restoreAdmission = Slice(
            phase,
            "internal static class DeterministicStateMachineRestoreRegistrationPatch",
            "internal static class DeterministicSchedulerRegistrationPatch");
        string stateRegistrationAdmission = Slice(
            phase,
            "internal static class DeterministicStateMachineRegistrationPatch",
            "internal static class DeterministicStateMachineRestoreRegistrationPatch");
        string schedulerAdmission = Slice(
            phase,
            "internal static class DeterministicSchedulerRegistrationPatch",
            "internal static class DeterministicStateMachineUnregistrationPatch");
        string lifecycleRecovery = Slice(
            phase,
            "internal static bool DeterministicLifecycleRecoveryRequired",
            "#if DEBUG");
        string failedAdmissionRollback = Slice(
            restoreAdmission,
            "\"state-machine owner admission failed: \"",
            "[HarmonyFinalizer]");
        Require(compactPhase.Contains(
                    "typeof(StateMachineController),nameof(StateMachineController.Restore),typeof(StateMachine.Instance)",
                    StringComparison.Ordinal)
                && compactPhase.Contains(
                    "privatestaticvoidPrefix(StateMachine.Instance__0,StateMachineController__instance,outAdmissionState__state)",
                    StringComparison.Ordinal)
                && compactPhase.Contains(
                    "Exception__exception,bool__runOriginal,bool__result,StateMachine.Instance__0,StateMachineController__instance,AdmissionState__state",
                    StringComparison.Ordinal)
                && compactPhase.Contains(
                    "typeof(SimAndRenderScheduler),\"Add\",typeof(object),",
                    StringComparison.Ordinal)
                && compactPhase.Contains(
                    "privatestaticvoidPrefix(SimAndRenderScheduler__instance,object__0,bool__1,outAdmissionState__state)",
                    StringComparison.Ordinal)
                && !compactPhase.Contains(
                    "typeof(StateMachine.Instance),nameof(StateMachine.Instance.StartSM)",
                    StringComparison.Ordinal)
                && !phase.Contains(
                    "DeterministicStateMachineStartRegistrationPatch",
                    StringComparison.Ordinal)
                && !phase.Contains(
                    "DeterministicStateMachineBucketAssignmentPatch",
                    StringComparison.Ordinal)
                && !phase.Contains(
                    "DeterministicSimAndRenderBucketAssignmentPatch",
                    StringComparison.Ordinal),
            "runtime registration interception is not confined to safe non-generic entrypoints");
        Require(restoreAdmission.Contains(
                    "PrepareStateMachineStart(",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "out __state.Token",
                    StringComparison.Ordinal)
                && Before(
                    restoreAdmission,
                    "PrepareStateMachineStart(",
                    "\"state-machine owner admission failed: \"")
                && failedAdmissionRollback.Contains(
                    "DeterministicLoadBalancedRegistration.LastFailure",
                    StringComparison.Ordinal)
                && failedAdmissionRollback.Contains(
                    "throw WorldReloadRequired();",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains("catch", StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "throw WorldReloadRequired(error);",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "bool __runOriginal",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "bool __result",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "CommitStateMachineAdmission(__state.Token)",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "RollbackStateMachineAdmission(state.Token)",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "state-machine restore was skipped by another",
                    StringComparison.Ordinal)
                && restoreAdmission.Contains(
                    "state-machine restore returned false",
                    StringComparison.Ordinal)
                && Before(
                    restoreAdmission,
                    "RollbackStateMachineLifecycle(",
                    "RollbackStateMachineAdmission(state.Token)")
                && !restoreAdmission.Contains(
                    "IsRunning()",
                    StringComparison.Ordinal),
            "state-machine Restore does not transactionally require the Native bool result and original execution");
        Require(lifecycleRecovery.Contains(
                    "controller.RemoveStateMachineInstance(instance)",
                    StringComparison.Ordinal)
                && lifecycleRecovery.Contains(
                    "!controller.HasStateMachineInstance(instance)",
                    StringComparison.Ordinal)
                && lifecycleRecovery.Contains(
                    "RequireDeterministicLifecycleRecovery(",
                    StringComparison.Ordinal)
                && Before(
                    lifecycleRecovery,
                    "UnregisterStateMachineInstance(instance)",
                    "controller.RemoveStateMachineInstance(instance)")
                && Before(
                    lifecycleRecovery,
                    "controller.HasStateMachineInstance(instance)",
                    "controller.RemoveStateMachineInstance(instance)")
                && lifecycleRecovery.Contains(
                    "DeterministicLoadBalancedRegistration.RecoveryRequired",
                    StringComparison.Ordinal)
                && lifecycleRecovery.Contains(
                    "DeterministicLoadBalancedRegistration.LastFailure",
                    StringComparison.Ordinal),
            "state-machine lifecycle rollback does not clean native and tracked registration before latching recovery");
        Require(stateRegistrationAdmission.Contains(
                    "RegisterStateMachineInstance(__0)",
                    StringComparison.Ordinal)
                && stateRegistrationAdmission.Contains(
                    "RollbackStateMachineLifecycle(",
                    StringComparison.Ordinal)
                && stateRegistrationAdmission.Contains(
                    "state-machine controller Add did not register instance",
                    StringComparison.Ordinal)
                && stateRegistrationAdmission.Contains(
                    "state-machine deterministic registration returned false",
                    StringComparison.Ordinal)
                && stateRegistrationAdmission.Contains(
                    "state-machine controller Add or postfix threw",
                    StringComparison.Ordinal)
                && Before(
                    stateRegistrationAdmission,
                    "__instance.HasStateMachineInstance(__0)",
                    "RegisterStateMachineInstance(__0)")
                && stateRegistrationAdmission.Contains(
                    "[HarmonyFinalizer]",
                    StringComparison.Ordinal),
            "controller Add can create tracked ghost state or remove an instance that native registration never owned");
        Require(schedulerAdmission.Contains(
                    "PrepareSchedulerAdd(",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "out __state.Token",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "scheduler owner admission failed:",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "scheduler owner admission threw",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "scheduler Add or postfix threw",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "scheduler Add was skipped by another prefix",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "bool __runOriginal",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "&& after.IsComplete",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "__state.Before.IsPartial",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "__state.AdmissionSatisfiedBeforeCall = true",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "if (after.IsComplete)",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "idempotent scheduler Add lost a preexisting native",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "RollbackSchedulerLifecycle(",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "CommitSchedulerAdmission(__state.Token)",
                    StringComparison.Ordinal)
                && schedulerAdmission.Contains(
                    "RollbackSchedulerAdmission(state.Token)",
                    StringComparison.Ordinal)
                && Before(
                    schedulerAdmission,
                    "RollbackSchedulerLifecycle(",
                    "RollbackSchedulerAdmission(state.Token)")
                && !schedulerAdmission.Contains(
                    "[HarmonyPostfix]",
                    StringComparison.Ordinal)
                && Before(
                    schedulerAdmission,
                    "&& __runOriginal",
                    "CommitSchedulerAdmission(__state.Token)")
                && schedulerAdmission.Contains(
                    "[HarmonyFinalizer]",
                    StringComparison.Ordinal),
            "scheduler admission does not reject skipped/partial Add or revalidate an idempotent duplicate before committing cursor state");
        string captureLayout = Slice(
            phase,
            "internal static ulong CaptureLayoutHash()",
            "#if DEBUG");
        string rebuildRegistration = Slice(
            phase,
            "internal static bool RebuildRegistrationCursors()",
            "internal static bool CanonicalizeRegistrationCursors()");
        string canonicalizeRegistration = Slice(
            phase,
            "internal static bool CanonicalizeRegistrationCursors()",
            "internal static void ClearRegisteredStateMachines()");
        string phaseReset = Slice(
            phase,
            "internal static void Reset()",
            "[HarmonyPatch(");
        string cleanup = Slice(
            phase,
            "internal static class DeterministicStateMachineRegistrationCleanupPatch",
            "\n}");
        Require(captureLayout.Contains(
                    "DeterministicLifecycleRecoveryRequired",
                    StringComparison.Ordinal)
                && captureLayout.Contains(
                    "world reload",
                    StringComparison.Ordinal)
                && rebuildRegistration.Contains(
                    "DeterministicLifecycleRecoveryRequired",
                    StringComparison.Ordinal)
                && canonicalizeRegistration.Contains(
                    "DeterministicLifecycleRecoveryRequired",
                    StringComparison.Ordinal)
                && cleanup.Contains(
                    "ClearDeterministicLifecycleRecovery()",
                    StringComparison.Ordinal)
                && cleanup.Contains(
                    "ClearRecoveryAfterWorldCleanup()",
                    StringComparison.Ordinal)
                && !phaseReset.Contains(
                    "ClearDeterministicLifecycleRecovery()",
                    StringComparison.Ordinal),
            "lifecycle recovery is not sticky until Game.OnCleanUp or does not stop rebuild, canonicalization, and layout acceptance");

        string captureBaseline = Slice(
            simulation, "internal static DeterministicBaseline CaptureBaseline()", "internal static bool ApplyBaseline");
        Require(Before(
                captureBaseline, "DeterministicEntityRegistry.ReconcileAll()",
                ".RebuildRegistrationCursors()"),
            "host baseline rebuilds bucket ownership before entity identities");
        string applyBaseline = Slice(
            simulation,
            "internal static bool ApplyBaseline",
            "internal static bool CanMirrorDeferredLifecycleRegistrationForState");
        string commitBaseline = Slice(
            simulation,
            "internal static bool CommitBaseline",
            "private static bool ReconcileEntitySimulation");
        Require(!applyBaseline.Contains(
                ".RebuildRegistrationCursors()", StringComparison.Ordinal),
            "client baseline rebuilds buckets while authoritative lifecycle identities are deferred");
        Require(Before(
                commitBaseline, "ReconcileEntitySimulation()",
                ".RebuildRegistrationCursors()")
                && Before(
                    commitBaseline, ".RebuildRegistrationCursors()",
                    "_activeBaselineGeneration = generation"),
            "client baseline does not rebuild bucket ownership after lifecycle binding and before activation");
        Require(Before(
                persistence, "ReconcileAndApplyPersistedManifest(",
                ".RebuildRegistrationCursors()"),
            "persisted host baseline rebuilds bucket ownership before restoring identities");
    }

    private static bool Before(string value, string first, string second)
    {
        int firstIndex = value.IndexOf(first, StringComparison.Ordinal);
        int secondIndex = value.IndexOf(second, StringComparison.Ordinal);
        return firstIndex >= 0 && secondIndex > firstIndex;
    }

    private static string Slice(string value, string start, string end)
    {
        int startIndex = value.IndexOf(start, StringComparison.Ordinal);
        int endIndex = value.IndexOf(end, startIndex + start.Length,
            StringComparison.Ordinal);
        Require(startIndex >= 0 && endIndex > startIndex,
            $"source contract slice is missing: {start} -> {end}");
        return value[startIndex..endIndex];
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together/ONI_Together.csproj")))
                return current.FullName;
        }
        throw new InvalidOperationException("could not locate ONI_Together repository root");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
