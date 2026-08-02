using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class Protocol12ConversationStateTests
    {
        [UnitTest(
            name: "Protocol 12 baseline canonicalizes nonserialized conversation state",
            category: "Determinism")]
        public static UnitTestResult BaselineCanonicalizesConversationState()
        {
            var reset = AccessTools.Method(
                typeof(DeterministicConversationState),
                nameof(DeterministicConversationState.ResetForBaseline));
            bool fields = new[]
                {
                    "conversations",
                    "lastConvoTimeByMinion",
                    "minionConversations",
                }
                .All(name => AccessTools.Field(typeof(ConversationManager), name) != null);
            bool boundaries =
                ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.CaptureBaseline)),
                    reset)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.ApplyBaseline),
                        new[]
                        {
                            typeof(long),
                            typeof(DeterministicBaseline),
                        }),
                    reset);
            return fields && boundaries
                ? UnitTestResult.Pass(
                    "Host capture and client apply clear the same three nonserialized conversation collections")
                : UnitTestResult.Fail(
                    $"Conversation baseline canonicalization drifted: "
                    + $"fields={fields}, boundaries={boundaries}");
        }

        [UnitTest(
            name: "Protocol 12 simulation bucket phase advances across every native sub-tick",
            category: "Determinism")]
        public static UnitTestResult SimulationBucketPhaseUsesDeterministicSubTicks()
        {
            bool values =
                DeterministicSimBucketPhase.CanonicalBucketIndex(0, 0, 12) == 0
                && DeterministicSimBucketPhase.CanonicalBucketIndex(0, 11, 12) == 11
                && DeterministicSimBucketPhase.CanonicalBucketIndex(1, 0, 12) == 0
                && DeterministicSimBucketPhase.CanonicalBucketIndex(2, 0, 5) == 4
                && DeterministicSimBucketPhase.CanonicalBucketIndex(2, 1, 5) == 0
                && DeterministicSimBucketPhase.CanonicalBucketIndex(2, 11, 5) == 0;
            bool cursor = false;
            try
            {
                DeterministicSimBucketPhase.Reset();
                cursor = Enumerable.Range(
                        0, DeterministicSimBucketPhase.NativeSubTicksPerProtocolTick)
                    .All(expected =>
                        DeterministicSimBucketPhase.NextSubTickOrdinal(71)
                        == expected);
                try
                {
                    DeterministicSimBucketPhase.NextSubTickOrdinal(71);
                    cursor = false;
                }
                catch (System.InvalidOperationException)
                {
                    cursor &= DeterministicSimBucketPhase
                                  .NextSubTickOrdinal(72) == 0;
                }
            }
            finally
            {
                DeterministicSimBucketPhase.Reset();
            }
            bool patchUsesPhase =
                ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhasePatch), "Prefix"),
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhase),
                        nameof(DeterministicSimBucketPhase.Align)))
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhasePatch), "Prefix"),
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhase),
                        nameof(DeterministicSimBucketPhase.NextSubTickOrdinal)));
            bool fields =
                AccessTools.Field(typeof(StateMachineUpdater), "simBucketGroups") != null
                && AccessTools.Field(
                    typeof(StateMachineUpdater.BucketGroup), "nextUpdateIndex") != null;
            return values && cursor && patchUsesPhase && fields
                ? UnitTestResult.Pass(
                    "Bucket phase follows a continuous 12-sub-tick sequence and rejects extra native ticks")
                : UnitTestResult.Fail(
                    $"Simulation bucket phase drifted: values={values}, "
                    + $"cursor={cursor},patch={patchUsesPhase}, fields={fields}");
        }

        [UnitTest(
            name: "Protocol 12 load-balanced simulation ownership is registration-order independent",
            category: "Determinism")]
        public static UnitTestResult SimulationBucketOwnershipIsStable()
        {
            int ownedBucket =
                DeterministicLoadBalancedRegistration
                    .CanonicalOwnedBucketIndex(
                        "0000002a|0000:Root",
                        "State|Active|0000|000012|SIM_200ms",
                        60);
            bool cursorHistoryIndependent =
                ownedBucket
                == DeterministicLoadBalancedRegistration
                    .CanonicalOwnedBucketIndex(
                        "0000002a|0000:Root",
                        "State|Active|0000|000012|SIM_200ms",
                        60)
                && Enumerable.Range(1, 64)
                    .Select(netId =>
                        DeterministicLoadBalancedRegistration
                            .CanonicalOwnedBucketIndex(
                                $"{netId:x8}|.",
                                "State|Active|0000|000012|SIM_200ms",
                                60))
                    .Distinct()
                    .Count() > 16;
            bool bucketRegistrationIndependent =
                DeterministicSimBucketPhase.CanonicalRegistrationFrame(
                    "Alpha", "Bucket", 0, 60)
                == DeterministicSimBucketPhase.CanonicalRegistrationFrame(
                    "Alpha", "Bucket", 0, 60)
                && DeterministicSimBucketPhase.CanonicalRegistrationFrame(
                    "Alpha", "Bucket", 1, 60)
                != DeterministicSimBucketPhase.CanonicalRegistrationFrame(
                    "Alpha", "Bucket", 0, 60);
            MethodInfo stateRegistration = AccessTools.Method(
                typeof(DeterministicStateMachineRegistrationPatch),
                "Postfix");
            MethodInfo stateUnregistration = AccessTools.Method(
                typeof(DeterministicStateMachineUnregistrationPatch),
                "Postfix");
            bool registry =
                ReflectionExecutionGraph.Reaches(
                    stateRegistration,
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhase),
                        nameof(DeterministicSimBucketPhase
                            .RegisterStateMachineInstance)))
                && ReflectionExecutionGraph.Reaches(
                    stateUnregistration,
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhase),
                        nameof(DeterministicSimBucketPhase
                            .UnregisterStateMachineInstance)));
            MethodInfo stateRestore = AccessTools.Method(
                typeof(DeterministicStateMachineRestoreRegistrationPatch),
                "Prefix");
            MethodInfo stateRestoreFinalizer = AccessTools.Method(
                typeof(DeterministicStateMachineRestoreRegistrationPatch),
                "Finalizer");
            MethodInfo schedulerAdd = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Prefix");
            MethodInfo schedulerAddFinalizer = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Finalizer");
            MethodInfo ratePolicy = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .IsDeterministicUpdateRate));
            UpdateRate[] updateRates = Enum.GetValues(typeof(UpdateRate))
                .Cast<UpdateRate>()
                .ToArray();
            UpdateRate[] simulationRates = updateRates
                .Where(rate => rate.ToString().StartsWith(
                    "SIM_", StringComparison.Ordinal))
                .ToArray();
            UpdateRate[] presentationRates = updateRates
                .Where(rate => rate.ToString().StartsWith(
                    "RENDER_", StringComparison.Ordinal))
                .ToArray();
            bool simulationRatesOnly =
                ratePolicy != null
                && simulationRates.Length > 0
                && presentationRates.Length > 0
                && simulationRates.All(
                    DeterministicLoadBalancedRegistration
                        .IsDeterministicUpdateRate)
                && presentationRates.All(rate =>
                    !DeterministicLoadBalancedRegistration
                        .IsDeterministicUpdateRate(rate));
            bool stableRuntimeEntrypoints =
                ReflectionExecutionGraph.Reaches(
                    stateRestore,
                    AccessTools.Method(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration
                            .PrepareStateMachineStart)))
                && ReflectionExecutionGraph.Reaches(
                    schedulerAdd,
                    AccessTools.Method(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration
                            .PrepareSchedulerAdd)))
                && !AccessTools.Method(
                        typeof(StateMachineController),
                        nameof(StateMachineController.Restore),
                        new[] { typeof(StateMachine.Instance) })
                    .IsGenericMethod
                    && !AccessTools.Method(
                            typeof(SimAndRenderScheduler),
                            "Add",
                            new[] { typeof(object), typeof(bool) })
                        .IsGenericMethod
                    && stateRestore.GetParameters().Length == 3
                    && stateRestore.GetParameters()[0].ParameterType
                    == typeof(StateMachine.Instance)
                    && stateRestore.GetParameters()[1].ParameterType
                    == typeof(StateMachineController)
                    && stateRestore.GetParameters()[2].ParameterType.IsByRef
                    && stateRestoreFinalizer.GetParameters().Length == 6
                    && stateRestoreFinalizer.GetParameters()[1].ParameterType
                    == typeof(bool)
                    && stateRestoreFinalizer.GetParameters()[1].Name
                    == "__runOriginal"
                    && stateRestoreFinalizer.GetParameters()[2].ParameterType
                    == typeof(bool)
                    && stateRestoreFinalizer.GetParameters()[2].Name
                    == "__result"
                    && stateRestoreFinalizer.GetParameters()[3].ParameterType
                    == typeof(StateMachine.Instance)
                    && stateRestoreFinalizer.GetParameters()[4].ParameterType
                    == typeof(StateMachineController)
                    && schedulerAdd.GetParameters().Length == 4
                    && schedulerAdd.GetParameters()[0].ParameterType
                    == typeof(SimAndRenderScheduler)
                    && schedulerAdd.GetParameters()[1].ParameterType
                    == typeof(object)
                    && schedulerAdd.GetParameters()[2].ParameterType
                    == typeof(bool)
                    && schedulerAdd.GetParameters()[3].ParameterType.IsByRef
                    && schedulerAddFinalizer.GetParameters().Length == 5
                    && schedulerAddFinalizer.GetParameters()[1].ParameterType
                    == typeof(bool)
                    && schedulerAddFinalizer.GetParameters()[1].Name
                    == "__runOriginal"
                    && schedulerAddFinalizer.GetParameters()[2].ParameterType
                    == typeof(SimAndRenderScheduler)
                    && schedulerAddFinalizer.GetParameters()[3].ParameterType
                    == typeof(object);
            bool allOwnershipPathsFilterRates =
                ratePolicy != null
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration
                            .TryCaptureHash)),
                    ratePolicy)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration.Rebuild)),
                    ratePolicy)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration
                            .CanonicalizeCursors)),
                    ratePolicy)
                && ReflectionExecutionGraph.Reaches(stateRestore, ratePolicy)
                && ReflectionExecutionGraph.Reaches(schedulerAdd, ratePolicy);
            MethodInfo rebuild = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RebuildRegistrationCursors));
            MethodInfo canonicalize = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .CanonicalizeRegistrationCursors));
            MethodInfo testProvider = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .SetRegistrationCursorProviderForTests));
            MethodInfo resetTestOverrides = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase.ResetTestOverrides));
            MethodInfo tryTestProvider = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                "TryUseRegistrationCursorProviderForTests");
            bool boundaries =
                ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.StartHost),
                        new[] { typeof(ulong), typeof(long) }),
                    rebuild)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.StartHost),
                        new[] { typeof(DeterministicBaseline) }),
                    rebuild)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.CommitBaseline)),
                    rebuild)
                && !ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.ApplyBaseline),
                        new[]
                        {
                            typeof(long),
                            typeof(DeterministicBaseline),
                        }),
                    rebuild)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.CaptureBaseline)),
                    rebuild)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        nameof(DeterministicSimulation.BeforeSimulationTick)),
                    canonicalize);
            bool testIsolation =
                testProvider != null
                && resetTestOverrides != null
                && tryTestProvider != null
                && ReflectionExecutionGraph.Reaches(
                    rebuild, tryTestProvider)
                && ReflectionExecutionGraph.Reaches(
                    canonicalize, tryTestProvider)
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(SessionStateReset), "ResetCore"),
                    resetTestOverrides);
            Assembly assembly =
                typeof(DeterministicSimBucketPhase).Assembly;
            bool noClosedGenericRuntimePatches =
                assembly.GetType(
                    "ONI_Together.Patches.GamePatches."
                    + "DeterministicStateMachineBucketAssignmentPatch") == null
                && assembly.GetType(
                    "ONI_Together.Patches.GamePatches."
                    + "DeterministicSimAndRenderBucketAssignmentPatch") == null
                && assembly.GetType(
                    "ONI_Together.Patches.GamePatches."
                    + "DeterministicStateMachineStartRegistrationPatch") == null;
            bool diagnostics =
                AccessTools.PropertyGetter(
                    typeof(DeterministicLoadBalancedRegistration),
                    nameof(DeterministicLoadBalancedRegistration.LastFailure))
                != null
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(AgentControlQueries), "Simulation"),
                    AccessTools.PropertyGetter(
                        typeof(DeterministicLoadBalancedRegistration),
                        nameof(DeterministicLoadBalancedRegistration
                            .LastFailure)));
            MethodInfo rememberLayout = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RememberLastLayoutDiagnostic));
            MethodInfo getLayout = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .TryGetLayoutDiagnostic));
            MethodInfo capturePlans = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .TryCapturePlanDiagnostics));
            MethodInfo captureDiagnostic = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .TryCaptureDiagnostic));
            MethodInfo simulationQuery = AccessTools.Method(
                typeof(AgentControlQueries), "Simulation");
            bool diagnosticHistory =
            rememberLayout != null
            && getLayout != null
            && capturePlans != null
                && ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimulation),
                        "CreateSyncOpinion"),
                    rememberLayout)
                && ReflectionExecutionGraph.Reaches(
                    simulationQuery, getLayout)
                && !ReflectionExecutionGraph.Reaches(
                    simulationQuery, capturePlans)
                && ReflectionExecutionGraph.Reaches(
                    rememberLayout, captureDiagnostic)
                && !ReflectionExecutionGraph.Reaches(
                    AccessTools.Method(
                        typeof(DeterministicSimBucketPhase),
                        nameof(DeterministicSimBucketPhase
                            .CaptureLayoutHash)),
                    captureDiagnostic);
            return cursorHistoryIndependent && bucketRegistrationIndependent
                   && registry && stableRuntimeEntrypoints
                   && simulationRatesOnly && allOwnershipPathsFilterRates
                   && boundaries && testIsolation
                   && noClosedGenericRuntimePatches && diagnostics
                   && diagnosticHistory
                ? UnitTestResult.Pass(
                    "Owned state-machine and ISim registrations use stable owner keys, defer client rebuild until lifecycle commit, and retain drill-down diagnostics")
                : UnitTestResult.Fail(
                    $"Load-balanced ownership drifted: cursor="
                    + $"{cursorHistoryIndependent},registration="
                    + $"{bucketRegistrationIndependent},registry={registry},"
                    + $"runtime={stableRuntimeEntrypoints},"
                    + $"simRatesOnly={simulationRatesOnly},"
                    + $"ratePaths={allOwnershipPathsFilterRates},"
                    + $"boundaries={boundaries},testIsolation={testIsolation},"
                    + $"noGenericPatches={noClosedGenericRuntimePatches},"
                    + $"diagnostics={diagnostics},history="
                    + $"{diagnosticHistory}");
        }

        [UnitTest(
            name: "Protocol 12 state-machine owner admission precedes native restore bucket selection",
            category: "Determinism")]
        public static UnitTestResult
            StateMachineOwnerAdmissionUsesControllerRestoreBoundary()
        {
            MethodInfo start = AccessTools.Method(
                typeof(StateMachine.Instance),
                nameof(StateMachine.Instance.StartSM));
            MethodInfo onStart = AccessTools.Method(
                typeof(MyAttributes),
                nameof(MyAttributes.OnStart),
                new[] { typeof(object), typeof(KMonoBehaviour) });
            MethodInfo restore = AccessTools.Method(
                typeof(StateMachineController),
                nameof(StateMachineController.Restore),
                new[] { typeof(StateMachine.Instance) });
            MethodInfo goTo = AccessTools.Method(
                typeof(StateMachine.Instance),
                nameof(StateMachine.Instance.GoTo),
                new[] { typeof(StateMachine.BaseState) });
            IReadOnlyList<ReflectedIlInstruction> nativeStart =
                ReflectionExecutionGraph.ReadInstructions(start);
            int onStartIndex = IndexOf(nativeStart, onStart);
            int restoreIndex = IndexOf(nativeStart, restore);
            int goToIndex = IndexOf(nativeStart, goTo);

            MethodInfo admission = AccessTools.Method(
                typeof(DeterministicStateMachineRestoreRegistrationPatch),
                "Prefix");
            MethodInfo finalizer = AccessTools.Method(
                typeof(DeterministicStateMachineRestoreRegistrationPatch),
                "Finalizer");
            MethodInfo addRegistration = AccessTools.Method(
                typeof(DeterministicStateMachineRegistrationPatch),
                "Postfix");
            MethodInfo addRegistrationFinalizer = AccessTools.Method(
                typeof(DeterministicStateMachineRegistrationPatch),
                "Finalizer");
            MethodInfo schedulerAdmission = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Prefix");
            MethodInfo schedulerFinalizer = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Finalizer");
            MethodInfo schedulerPostfix = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Postfix");
            MethodInfo schedulerPatchRollback = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "RollbackAdmission");
            MethodInfo prepare = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .PrepareStateMachineStart));
            MethodInfo unregister = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .UnregisterStateMachineInstance));
            MethodInfo rollback = AccessTools.Method(
                typeof(DeterministicStateMachineRestoreRegistrationPatch),
                "RollbackAdmission");
            MethodInfo stateLifecycleRollback = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RollbackStateMachineLifecycle));
            MethodInfo schedulerLifecycleRollback = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RollbackSchedulerLifecycle));
            MethodInfo commitSchedulerAdmission = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .CommitSchedulerAdmission));
            MethodInfo rollbackSchedulerAdmission = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .RollbackSchedulerAdmission));
            MethodInfo commitStateMachineAdmission = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .CommitStateMachineAdmission));
            MethodInfo rollbackStateMachineAdmission = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .RollbackStateMachineAdmission));
            MethodInfo controllerRemove = AccessTools.Method(
                typeof(StateMachineController),
                nameof(StateMachineController.RemoveStateMachineInstance),
                new[] { typeof(StateMachine.Instance) });
            MethodInfo controllerHas = AccessTools.Method(
                typeof(StateMachineController),
                nameof(StateMachineController.HasStateMachineInstance),
                new[] { typeof(StateMachine.Instance) });
            MethodInfo schedulerRemove = AccessTools.Method(
                typeof(SimAndRenderScheduler),
                nameof(SimAndRenderScheduler.Remove),
                new[] { typeof(object) });
            MethodInfo requireRecovery = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RequireDeterministicLifecycleRecovery));
            MethodInfo clearRecovery = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery));
            MethodInfo captureLayout = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase.CaptureLayoutHash));
            MethodInfo recoveryRequired = AccessTools.PropertyGetter(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .DeterministicLifecycleRecoveryRequired));
            MethodInfo registrationRecoveryRequired =
                AccessTools.PropertyGetter(
                    typeof(DeterministicLoadBalancedRegistration),
                    nameof(DeterministicLoadBalancedRegistration
                        .RecoveryRequired));
            MethodInfo clearRegistrationRecovery = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                nameof(DeterministicLoadBalancedRegistration
                    .ClearRecoveryAfterWorldCleanup));
            MethodInfo cleanup = AccessTools.Method(
                typeof(DeterministicStateMachineRegistrationCleanupPatch),
                "Postfix");
            MethodInfo reset = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase.Reset));
            MethodInfo rebuild = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .RebuildRegistrationCursors));
            MethodInfo canonicalize = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                nameof(DeterministicSimBucketPhase
                    .CanonicalizeRegistrationCursors));
            MethodInfo owner = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                "TryGetOwnerKey",
                new[]
                {
                    typeof(StateMachine.Instance),
                    typeof(string).MakeByRefType(),
                    typeof(bool).MakeByRefType(),
                    typeof(string).MakeByRefType(),
                });
            MethodInfo plan = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                "TryPlanOwnedStateCursors");
            MethodInfo build = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                "BuildOwnedStateCursorOperations");
            MethodInfo apply = AccessTools.Method(
                typeof(DeterministicLoadBalancedRegistration),
                "TryApplyCursorMutations");
            IReadOnlyList<ReflectedIlInstruction> admissionInstructions =
                ReflectionExecutionGraph.ReadInstructions(prepare);
            int ownerIndex = IndexOf(admissionInstructions, owner);
            int planIndex = IndexOf(admissionInstructions, plan);
            int buildIndex = IndexOf(admissionInstructions, build);
            int applyIndex = IndexOf(admissionInstructions, apply);
            IReadOnlyList<ReflectedIlInstruction>
                stateRollbackInstructions =
                    ReflectionExecutionGraph.ReadInstructions(rollback);
            int nativeStateRollbackIndex = IndexOf(
                stateRollbackInstructions,
                stateLifecycleRollback);
            int cursorStateRollbackIndex = IndexOf(
                stateRollbackInstructions,
                rollbackStateMachineAdmission);
            IReadOnlyList<ReflectedIlInstruction>
                schedulerRollbackInstructions =
                    ReflectionExecutionGraph.ReadInstructions(
                        schedulerPatchRollback);
            int nativeSchedulerRollbackIndex = IndexOf(
                schedulerRollbackInstructions,
                schedulerLifecycleRollback);
            int cursorSchedulerRollbackIndex = IndexOf(
                schedulerRollbackInstructions,
                rollbackSchedulerAdmission);
            bool nativeOrder =
                onStartIndex >= 0
                && restoreIndex > onStartIndex
                && goToIndex > restoreIndex;
            bool transactionalOrder =
                ownerIndex >= 0
                && planIndex > ownerIndex
                && buildIndex > planIndex
                && applyIndex > buildIndex;
            bool failClosed =
                ReflectionExecutionGraph.Reaches(admission, prepare)
                && ReflectionExecutionGraph.Reaches(admission, rollback)
                && ReflectionExecutionGraph.Reaches(finalizer, rollback)
                && ReflectionExecutionGraph.Reaches(
                    rollback, stateLifecycleRollback)
                && ReflectionExecutionGraph.Reaches(
                    finalizer, commitStateMachineAdmission)
                && ReflectionExecutionGraph.Reaches(
                    finalizer, rollbackStateMachineAdmission)
                && nativeStateRollbackIndex >= 0
                && cursorStateRollbackIndex > nativeStateRollbackIndex
                && ReflectionExecutionGraph.Reaches(
                    addRegistration, stateLifecycleRollback)
                && ReflectionExecutionGraph.Reaches(
                    addRegistrationFinalizer, stateLifecycleRollback)
                && ReflectionExecutionGraph.Reaches(
                    schedulerAdmission, schedulerLifecycleRollback)
                && ReflectionExecutionGraph.Reaches(
                    schedulerFinalizer, schedulerLifecycleRollback)
                && schedulerPostfix == null
                && ReflectionExecutionGraph.Reaches(
                    schedulerFinalizer, commitSchedulerAdmission)
                && ReflectionExecutionGraph.Reaches(
                    schedulerFinalizer, rollbackSchedulerAdmission)
                && nativeSchedulerRollbackIndex >= 0
                && cursorSchedulerRollbackIndex
                > nativeSchedulerRollbackIndex
                && ReflectionExecutionGraph.Reaches(
                    stateLifecycleRollback, unregister)
                && ReflectionExecutionGraph.Reaches(
                    stateLifecycleRollback, controllerRemove)
                && ReflectionExecutionGraph.Reaches(
                    stateLifecycleRollback, controllerHas)
                && ReflectionExecutionGraph.Reaches(
                    stateLifecycleRollback, requireRecovery)
                && ReflectionExecutionGraph.Reaches(
                    schedulerLifecycleRollback, schedulerRemove)
                && ReflectionExecutionGraph.Reaches(
                    schedulerLifecycleRollback, requireRecovery);
            bool stickyRecovery =
                ReflectionExecutionGraph.Reaches(
                    captureLayout, recoveryRequired)
                && ReflectionExecutionGraph.Reaches(
                    recoveryRequired, registrationRecoveryRequired)
                && ReflectionExecutionGraph.Reaches(
                    rebuild, recoveryRequired)
                && ReflectionExecutionGraph.Reaches(
                    canonicalize, recoveryRequired)
                && ReflectionExecutionGraph.Reaches(
                    cleanup, clearRecovery)
                && ReflectionExecutionGraph.Reaches(
                    cleanup, clearRegistrationRecovery)
                && !ReflectionExecutionGraph.Reaches(
                    reset, clearRecovery);
            bool typedBoundary =
                admission.GetParameters().Length == 3
                && admission.GetParameters()[0].ParameterType
                == typeof(StateMachine.Instance)
                && admission.GetParameters()[1].ParameterType
                == typeof(StateMachineController)
                && admission.GetParameters()[2].ParameterType.IsByRef
                && finalizer.GetParameters().Length == 6
                && finalizer.GetParameters()[1].ParameterType
                == typeof(bool)
                && finalizer.GetParameters()[1].Name == "__runOriginal"
                && finalizer.GetParameters()[2].ParameterType
                == typeof(bool)
                && finalizer.GetParameters()[2].Name == "__result"
                && finalizer.GetParameters()[3].ParameterType
                == typeof(StateMachine.Instance)
                && finalizer.GetParameters()[4].ParameterType
                == typeof(StateMachineController)
                && restore.ReturnType == typeof(bool)
                && schedulerFinalizer.GetParameters().Length == 5
                && schedulerFinalizer.GetParameters()[1].ParameterType
                == typeof(bool)
                && schedulerFinalizer.GetParameters()[1].Name
                == "__runOriginal"
                && typeof(DeterministicSimBucketPhase).Assembly.GetType(
                    "ONI_Together.Patches.GamePatches."
                    + "DeterministicStateMachineStartRegistrationPatch") == null;
            return nativeOrder && transactionalOrder && failClosed
                   && stickyRecovery && typedBoundary
                ? UnitTestResult.Pass(
                    "Owner admission preflights cursor mutations at controller Restore and rolls back native and tracked registration before requiring world cleanup")
                : UnitTestResult.Fail(
                    $"State-machine admission boundary drifted: native="
                    + $"{onStartIndex}->{restoreIndex}->{goToIndex},"
                    + $"transactional={ownerIndex}->{planIndex}->{buildIndex}"
                    + $"->{applyIndex},stateRollback="
                    + $"{nativeStateRollbackIndex}"
                    + $"->{cursorStateRollbackIndex},"
                    + $"schedulerRollback={nativeSchedulerRollbackIndex}"
                    + $"->{cursorSchedulerRollbackIndex},"
                    + $"failClosed={failClosed},sticky={stickyRecovery},"
                    + $"typed={typedBoundary}");
        }

        [UnitTest(
            name: "Protocol 12 lifecycle recovery blocks every bucket acceptance path",
            category: "Determinism")]
        public static UnitTestResult
            LifecycleRecoveryBlocksEveryBucketAcceptancePath()
        {
            bool providerCalled = false;
            try
            {
                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                bool controllerFaultLatched =
                    DeterministicSimBucketPhase
                        .RollbackStateMachineLifecycle(
                            null,
                            null,
                            "fault.controller.register_false")
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryReason
                        .StartsWith(
                            "fault.controller.register_false",
                            StringComparison.Ordinal);
                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                bool schedulerFaultLatched =
                    !DeterministicSimBucketPhase
                        .RollbackSchedulerLifecycle(
                            null,
                            new object(),
                            nativeEntered: true,
                            failure: "fault.scheduler.native_add")
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryReason
                        .StartsWith(
                            "fault.scheduler.native_add",
                            StringComparison.Ordinal);
                DeterministicSimBucketPhase
                    .SetRegistrationCursorProviderForTests(() =>
                    {
                        providerCalled = true;
                        return true;
                    });
                bool rebuildRejected =
                    !DeterministicSimBucketPhase
                        .RebuildRegistrationCursors();
                bool canonicalizeRejected =
                    !DeterministicSimBucketPhase
                        .CanonicalizeRegistrationCursors();
                bool captureRejected = false;
                try
                {
                    DeterministicSimBucketPhase.CaptureLayoutHash();
                }
                catch (InvalidOperationException error)
                {
                    captureRejected = error.Message.Contains(
                        "world reload", StringComparison.Ordinal)
                        && error.Message.Contains(
                            "fault.scheduler.native_add",
                            StringComparison.Ordinal);
                }
                bool compatibility =
                    DeterministicSimBucketPhase
                        .StateMachineAdmissionRecoveryRequired
                    && string.Equals(
                        DeterministicSimBucketPhase
                            .StateMachineAdmissionRecoveryReason,
                        DeterministicSimBucketPhase
                            .DeterministicLifecycleRecoveryReason,
                        StringComparison.Ordinal);
                return controllerFaultLatched && schedulerFaultLatched
                       && rebuildRejected && canonicalizeRejected
                       && captureRejected && !providerCalled
                       && compatibility
                    ? UnitTestResult.Pass(
                        "Sticky lifecycle recovery bypasses test providers and rejects rebuild, canonicalization, and layout hashing until world cleanup")
                    : UnitTestResult.Fail(
                        $"Lifecycle recovery gate drifted: rebuild="
                        + $"{rebuildRejected},canonicalize="
                        + $"{canonicalizeRejected},capture="
                        + $"{captureRejected},provider={providerCalled},"
                        + $"controllerFault={controllerFaultLatched},"
                        + $"schedulerFault={schedulerFaultLatched},"
                        + $"compatibility={compatibility}");
            }
            finally
            {
                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                DeterministicSimBucketPhase.ResetTestOverrides();
            }
        }

        [UnitTest(
            name: "Protocol 12 scheduler admission token finalizes atomically",
            category: "Determinism")]
        public static UnitTestResult SchedulerAdmissionTokenFinalizesAtomically()
        {
            var rollbackOrder = new List<string>();
            Type stateType = typeof(DeterministicSchedulerRegistrationPatch)
                .GetNestedType(
                    "AdmissionState",
                    BindingFlags.NonPublic);
            MethodInfo finalizer = AccessTools.Method(
                typeof(DeterministicSchedulerRegistrationPatch),
                "Finalizer");
            FieldInfo active = AccessTools.Field(stateType, "Active");
            FieldInfo prepared = AccessTools.Field(stateType, "Prepared");
            FieldInfo before = AccessTools.Field(stateType, "Before");
            FieldInfo tokenField = AccessTools.Field(stateType, "Token");
            try
            {
                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                DeterministicLoadBalancedRegistration
                    .ClearRecoveryAfterWorldCleanup();
                var scheduler = (SimAndRenderScheduler)
                    Activator.CreateInstance(
                        typeof(SimAndRenderScheduler),
                        nonPublic: true);
                var updater = new object();
                DeterministicSimBucketPhase.SchedulerRegistrationSnapshot
                    emptyRegistration =
                        DeterministicSimBucketPhase
                            .CaptureSchedulerRegistration(
                                scheduler, updater);

                var committedToken =
                    new DeterministicLoadBalancedRegistration
                        .SchedulerAdmissionToken(
                            new[]
                            {
                                new DeterministicLoadBalancedRegistration
                                    .CursorMutationOperation(
                                        "commit",
                                        () => { },
                                        () => rollbackOrder.Add("commit")),
                            });
                object committedState = Activator.CreateInstance(
                    stateType, nonPublic: true);
                active.SetValue(committedState, true);
                prepared.SetValue(committedState, true);
                before.SetValue(committedState, emptyRegistration);
                tokenField.SetValue(committedState, committedToken);
                object committedResult = finalizer.Invoke(
                    null,
                    new object[]
                    {
                        null,
                        true,
                        scheduler,
                        updater,
                        committedState,
                    });
                bool committed =
                    committedResult == null
                    && !committedToken.Active
                    && DeterministicLoadBalancedRegistration
                        .RollbackSchedulerAdmission(committedToken)
                    && rollbackOrder.Count == 0;

                var faultedToken =
                    new DeterministicLoadBalancedRegistration
                        .SchedulerAdmissionToken(
                            new[]
                            {
                                new DeterministicLoadBalancedRegistration
                                    .CursorMutationOperation(
                                        "first",
                                        () => { },
                                        () => rollbackOrder.Add("first")),
                                new DeterministicLoadBalancedRegistration
                                    .CursorMutationOperation(
                                        "second",
                                        () => { },
                                        () => rollbackOrder.Add("second")),
                            });
                object faultedState = Activator.CreateInstance(
                    stateType, nonPublic: true);
                active.SetValue(faultedState, true);
                prepared.SetValue(faultedState, true);
                before.SetValue(faultedState, emptyRegistration);
                tokenField.SetValue(faultedState, faultedToken);
                var original = new InvalidOperationException(
                    "fault.scheduler.postfix");
                var faultResult = finalizer.Invoke(
                    null,
                    new object[]
                    {
                        original,
                        true,
                        scheduler,
                        updater,
                        faultedState,
                    }) as Exception;
                bool rolledBack =
                    !faultedToken.Active
                    && rollbackOrder.SequenceEqual(
                        new[] { "second", "first" })
                    && DeterministicLoadBalancedRegistration
                        .RollbackSchedulerAdmission(faultedToken)
                    && rollbackOrder.Count == 2
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryRequired
                    && faultResult != null
                    && !ReferenceEquals(faultResult, original)
                    && ReferenceEquals(faultResult.InnerException, original);

                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                int skippedRollbackCount = 0;
                var skippedToken =
                    new DeterministicLoadBalancedRegistration
                        .SchedulerAdmissionToken(
                            new[]
                            {
                                new DeterministicLoadBalancedRegistration
                                    .CursorMutationOperation(
                                        "skipped",
                                        () => { },
                                        () => skippedRollbackCount++),
                            });
                object skippedState = Activator.CreateInstance(
                    stateType, nonPublic: true);
                active.SetValue(skippedState, true);
                prepared.SetValue(skippedState, true);
                before.SetValue(skippedState, emptyRegistration);
                tokenField.SetValue(skippedState, skippedToken);
                var skippedResult = finalizer.Invoke(
                    null,
                    new object[]
                    {
                        null,
                        false,
                        scheduler,
                        updater,
                        skippedState,
                    }) as Exception;
                bool skippedRolledBack =
                    !skippedToken.Active
                    && skippedRollbackCount == 1
                    && skippedResult != null
                    && skippedResult.Message.Contains(
                        "world reload", StringComparison.Ordinal)
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryReason
                        .Contains(
                            "skipped by another prefix",
                            StringComparison.Ordinal);

                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
                var failedRollbackToken =
                    new DeterministicLoadBalancedRegistration
                        .SchedulerAdmissionToken(
                            new[]
                            {
                                new DeterministicLoadBalancedRegistration
                                    .CursorMutationOperation(
                                        "throws",
                                        () => { },
                                        () => throw new InvalidOperationException(
                                            "fault.cursor.rollback")),
                            });
                bool failedRollback =
                    !DeterministicLoadBalancedRegistration
                        .RollbackSchedulerAdmission(failedRollbackToken)
                    && DeterministicLoadBalancedRegistration.RecoveryRequired
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "admission.scheduler_native_rollback",
                            StringComparison.Ordinal)
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryRequired;
                DeterministicSimBucketPhase.Reset();
                bool resetCannotClear =
                    DeterministicLoadBalancedRegistration.RecoveryRequired
                    && DeterministicSimBucketPhase
                        .DeterministicLifecycleRecoveryRequired;

                return committed && rolledBack && skippedRolledBack
                       && failedRollback && resetCannotClear
                    ? UnitTestResult.Pass(
                        "Fault-free Harmony finalization commits once; faults roll scheduler cursors back in reverse order and failed rollback remains latched across Reset")
                    : UnitTestResult.Fail(
                        $"Scheduler admission transaction drifted: commit="
                        + $"{committed},rollback={rolledBack},"
                        + $"skippedRollback={skippedRolledBack},"
                        + $"failedRollback={failedRollback},"
                        + $"resetCannotClear={resetCannotClear},"
                        + $"order={string.Join(",", rollbackOrder)},"
                        + $"failure="
                        + $"{DeterministicLoadBalancedRegistration.LastFailure}");
            }
            catch (Exception error)
            {
                return UnitTestResult.Fail(
                    "Scheduler admission token contract threw: " + error);
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ClearRecoveryAfterWorldCleanup();
                DeterministicSimBucketPhase
                    .ClearDeterministicLifecycleRecovery();
            }
        }

        [UnitTest(
            name: "Protocol 12 bucket diagnostics are opinion-bound and epoch-isolated",
            category: "Determinism")]
        public static UnitTestResult SimulationBucketDiagnosticsAreEpochIsolated()
        {
            const long tick = 987654321;
            var mismatch = new LoadBalancedRegistrationPlanDiagnostic(
                "state",
                "0000002a",
                "state|Example.Domain",
                "state|0000002a|Example.Domain|000001",
                "Current",
                1,
                "Expected",
                2,
                false);
            var registrations = new LoadBalancedRegistrationDiagnostic(
                1,
                1,
                0,
                1,
                11,
                12,
                11,
                0,
                Array.Empty<
                    LoadBalancedRegistrationPartitionDiagnostic>(),
                new[] { mismatch });
            MethodInfo store = AccessTools.Method(
                typeof(DeterministicSimBucketPhase),
                "StoreLayoutDiagnostic");
            FieldInfo terminalField = AccessTools.Field(
                typeof(DeterministicSimBucketPhase),
                "_lastTerminalLayoutDiagnostic");
            object previousTerminal = terminalField?.GetValue(null);
            try
            {
                DeterministicSimBucketPhase.Reset();
                long epochBefore =
                    DeterministicSimBucketPhase.DiagnosticEpoch;
                var diagnostic = new SimBucketLayoutDiagnostic(
                    epochBefore,
                    tick,
                    101,
                    102,
                    103,
                    Array.Empty<SimBucketGroupDiagnostic>(),
                    registrations);
                store?.Invoke(null, new object[] { diagnostic });
                terminalField?.SetValue(null, diagnostic);
                bool retained =
                    DeterministicSimBucketPhase.TryGetLayoutDiagnostic(
                        tick, out SimBucketLayoutDiagnostic stored)
                    && ReferenceEquals(stored, diagnostic)
                    && stored.Registrations.MismatchPlans.Count == 1
                    && !stored.MatchesOpinion;
                DeterministicSimBucketPhase.Reset();
                bool isolated =
                    !DeterministicSimBucketPhase.TryGetLayoutDiagnostic(
                        tick, out _)
                    && DeterministicSimBucketPhase
                           .CurrentLayoutDiagnostic == null
                    && DeterministicSimBucketPhase.DiagnosticEpoch
                    > epochBefore;
                bool terminalRetained =
                    ReferenceEquals(
                        DeterministicSimBucketPhase
                            .LastTerminalLayoutDiagnostic,
                        diagnostic);
                return store != null && terminalField != null
                       && retained && isolated && terminalRetained
                    ? UnitTestResult.Pass(
                        "Reset isolates normal opinion history while preserving the terminal layout diagnostic")
                    : UnitTestResult.Fail(
                        $"Bucket diagnostic isolation drifted: "
                        + $"store={store != null},"
                        + $"terminalField={terminalField != null},"
                        + $"retained={retained},isolated={isolated},"
                        + $"terminalRetained={terminalRetained}");
            }
            catch (Exception error)
            {
                return UnitTestResult.Fail(
                    "Bucket diagnostic isolation threw: " + error);
            }
            finally
            {
                terminalField?.SetValue(null, previousTerminal);
                DeterministicSimBucketPhase.Reset();
            }
        }

        private static int IndexOf(
            IReadOnlyList<ReflectedIlInstruction> instructions,
            MemberInfo member)
        {
            for (int index = 0; index < instructions.Count; index++)
            {
                if (instructions[index].Operand is MemberInfo operand
                    && operand.Module == member.Module
                    && operand.MetadataToken == member.MetadataToken)
                    return instructions[index].Offset;
            }
            return -1;
        }

        [UnitTest(
            name: "Protocol 12 deterministic instantiation immediately owns every persistent prefab identity",
            category: "Determinism")]
        public static UnitTestResult DeterministicInstantiationOwnsPersistentIdentity()
        {
            MethodInfo postfix = AccessTools.Method(
                typeof(DeterministicPrefabInstantiationPatch),
                "Postfix");
            bool policy =
                DeterministicPrefabInstantiationPatch
                    .ShouldEnsurePersistentIdentity(
                        simulating: true,
                        hasSaveLoadRoot: true,
                        hasExistingIdentity: false)
                && DeterministicPrefabInstantiationPatch
                    .ShouldEnsurePersistentIdentity(
                        simulating: true,
                        hasSaveLoadRoot: false,
                        hasExistingIdentity: true)
                && !DeterministicPrefabInstantiationPatch
                    .ShouldEnsurePersistentIdentity(
                        simulating: false,
                        hasSaveLoadRoot: true,
                        hasExistingIdentity: false)
                && !DeterministicPrefabInstantiationPatch
                    .ShouldEnsurePersistentIdentity(
                        simulating: true,
                        hasSaveLoadRoot: false,
                        hasExistingIdentity: false);
            bool genericPath =
                ReflectionExecutionGraph.Reaches(
                    postfix,
                    AccessTools.Method(
                        typeof(NetworkIdentity),
                        nameof(NetworkIdentity
                            .EnsurePersistentPrefabIdentity)))
                && ReflectionExecutionGraph.Reaches(
                    postfix,
                    AccessTools.Method(
                        typeof(NetworkIdentity),
                        nameof(NetworkIdentity.RegisterIdentity)));
            return policy && genericPath
                ? UnitTestResult.Pass(
                    "Every deterministic KInstantiate persistent root is identity-owned before delayed OnPrefabInit or OnSpawn callbacks")
                : UnitTestResult.Fail(
                    $"Deterministic instantiation identity contract drifted: "
                    + $"policy={policy},genericPath={genericPath}");
        }
    }
}
