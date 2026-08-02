using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using ONI_Together.Diagnostics;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
#if DEBUG
    internal sealed class LoadBalancedRegistrationPartitionDiagnostic
    {
        internal readonly string Scope;
        internal readonly string Key;
        internal readonly int Count;
        internal readonly int MismatchCount;
        internal readonly ulong CurrentHash;
        internal readonly ulong ExpectedHash;

        internal LoadBalancedRegistrationPartitionDiagnostic(
            string scope,
            string key,
            int count,
            int mismatchCount,
            ulong currentHash,
            ulong expectedHash)
        {
            Scope = scope;
            Key = key;
            Count = count;
            MismatchCount = mismatchCount;
            CurrentHash = currentHash;
            ExpectedHash = expectedHash;
        }
    }

    internal sealed class LoadBalancedRegistrationDiagnostic
    {
        internal readonly int Count;
        internal readonly int StateCount;
        internal readonly int SchedulerCount;
        internal readonly int MismatchCount;
        internal readonly ulong CurrentHash;
        internal readonly ulong ExpectedHash;
        internal readonly ulong StateHash;
        internal readonly ulong SchedulerHash;
        internal readonly IReadOnlyList<
            LoadBalancedRegistrationPartitionDiagnostic> Partitions;
        internal readonly IReadOnlyList<
            LoadBalancedRegistrationPlanDiagnostic> MismatchPlans;
        internal readonly IReadOnlyList<
            LoadBalancedRegistrationPlanDiagnostic> RetainedPlans;

        internal LoadBalancedRegistrationDiagnostic(
            int count,
            int stateCount,
            int schedulerCount,
            int mismatchCount,
            ulong currentHash,
            ulong expectedHash,
            ulong stateHash,
            ulong schedulerHash,
            IReadOnlyList<LoadBalancedRegistrationPartitionDiagnostic> partitions,
            IReadOnlyList<LoadBalancedRegistrationPlanDiagnostic> mismatchPlans,
            IReadOnlyList<LoadBalancedRegistrationPlanDiagnostic>
                retainedPlans = null)
        {
            Count = count;
            StateCount = stateCount;
            SchedulerCount = schedulerCount;
            MismatchCount = mismatchCount;
            CurrentHash = currentHash;
            ExpectedHash = expectedHash;
            StateHash = stateHash;
            SchedulerHash = schedulerHash;
            Partitions = partitions;
            MismatchPlans = mismatchPlans;
            RetainedPlans = retainedPlans ?? mismatchPlans;
        }
    }

    internal sealed class LoadBalancedRegistrationPlanDiagnostic
    {
        internal readonly string Kind;
        internal readonly string OwnerRoot;
        internal readonly string Domain;
        internal readonly string StableKey;
        internal readonly string CurrentBucket;
        internal readonly int CurrentFrame;
        internal readonly string ExpectedBucket;
        internal readonly int ExpectedFrame;
        internal readonly bool MatchesExpected;

        internal LoadBalancedRegistrationPlanDiagnostic(
            string kind,
            string ownerRoot,
            string domain,
            string stableKey,
            string currentBucket,
            int currentFrame,
            string expectedBucket,
            int expectedFrame,
            bool matchesExpected)
        {
            Kind = kind;
            OwnerRoot = ownerRoot;
            Domain = domain;
            StableKey = stableKey;
            CurrentBucket = currentBucket;
            CurrentFrame = currentFrame;
            ExpectedBucket = expectedBucket;
            ExpectedFrame = expectedFrame;
            MatchesExpected = matchesExpected;
        }
    }
#endif

    /// <summary>
    /// Owns load-balanced registrations whose native bucket choice otherwise
    /// depends on process-local component and state-transition order.
    /// </summary>
    internal static class DeterministicLoadBalancedRegistration
    {
        private static readonly HashSet<StateMachine.Instance> StateMachines =
            new(ReferenceEqualityComparer<StateMachine.Instance>.Instance);
        private readonly struct StateCursorMutation
        {
            internal readonly string StableKey;
            internal readonly StateMachine.BaseState State;
            internal readonly int Index;
            internal readonly StateMachine.UpdateAction Original;
            internal readonly StateMachine.UpdateAction Updated;

            internal StateCursorMutation(
                string stableKey,
                StateMachine.BaseState state,
                int index,
                StateMachine.UpdateAction original,
                StateMachine.UpdateAction updated)
            {
                StableKey = stableKey;
                State = state;
                Index = index;
                Original = original;
                Updated = updated;
            }
        }

        internal sealed class CursorMutationOperation
        {
            internal readonly string StableKey;
            internal readonly System.Action Apply;
            internal readonly System.Action Rollback;

            internal CursorMutationOperation(
                string stableKey,
                System.Action apply,
                System.Action rollback)
            {
                StableKey = stableKey;
                Apply = apply;
                Rollback = rollback;
            }
        }

        internal sealed class SchedulerAdmissionToken
        {
            internal readonly CursorMutationOperation[] Mutations;
            internal bool Active;

            internal SchedulerAdmissionToken(
                CursorMutationOperation[] mutations)
            {
                Mutations =
                    mutations ?? Array.Empty<CursorMutationOperation>();
                Active = true;
            }
        }

        internal sealed class StateMachineAdmissionToken
        {
            internal readonly CursorMutationOperation[] Mutations;
            internal bool Active;

            internal StateMachineAdmissionToken(
                CursorMutationOperation[] mutations)
            {
                Mutations =
                    mutations ?? Array.Empty<CursorMutationOperation>();
                Active = true;
            }
        }

        private static readonly FieldInfo UpdateTable =
            AccessTools.Field(typeof(StateMachine.Instance), "updateTable");
        private static readonly Type UpdateTableEntryType =
            typeof(StateMachine.Instance).GetNestedType(
                "UpdateTableEntry",
                BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo UpdateTableBucket =
            AccessTools.Field(UpdateTableEntryType, "bucket");
        private static readonly FieldInfo UpdateTableHandle =
            AccessTools.Field(UpdateTableEntryType, "handle");
        private static readonly FieldInfo SchedulerInstance =
            AccessTools.Field(typeof(SimAndRenderScheduler), "_instance");
        private static readonly FieldInfo SchedulerBucketTable =
            AccessTools.Field(typeof(SimAndRenderScheduler), "bucketTable");
        private static readonly Type SchedulerEntryType =
            typeof(SimAndRenderScheduler).GetNestedType(
                "Entry", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo SchedulerEntryBuckets =
            AccessTools.Field(SchedulerEntryType, "buckets");
        private static readonly FieldInfo SchedulerEntryCursor =
            AccessTools.Field(SchedulerEntryType, "nextBucketIdx");
        private static readonly Type SchedulerHandleType =
            typeof(SimAndRenderScheduler).GetNestedType(
                "Handle", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo SchedulerHandleBucket =
            AccessTools.Field(SchedulerHandleType, "bucket");
        private static readonly FieldInfo SchedulerHandleValue =
            AccessTools.Field(SchedulerHandleType, "handle");
        private static readonly FieldInfo SchedulerAvailableInterfaces =
            AccessTools.Field(
                typeof(SimAndRenderScheduler), "availableInterfaces");
        private static readonly string[] SimulationManagerFields =
        {
            "simEveryTick",
            "sim33ms",
            "sim200ms",
            "sim1000ms",
            "sim4000ms",
        };
        internal static string LastFailure { get; private set; } = string.Empty;
        internal static bool RecoveryRequired { get; private set; }

        private sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T>
            where T : class
        {
            internal static readonly ReferenceEqualityComparer<T> Instance = new();

            public bool Equals(T left, T right)
                => ReferenceEquals(left, right);

            public int GetHashCode(T value)
                => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }

        private sealed class StateAction
        {
            internal readonly int EntryIndex;
            internal readonly UpdateRate Rate;
            internal readonly object Updater;
            internal readonly StateMachineUpdater.BaseUpdateBucket[] Buckets;
            internal readonly string Domain;

            internal StateAction(
                int entryIndex,
                UpdateRate rate,
                object updater,
                StateMachineUpdater.BaseUpdateBucket[] buckets,
                string domain)
            {
                EntryIndex = entryIndex;
                Rate = rate;
                Updater = updater;
                Buckets = buckets;
                Domain = domain;
            }
        }

        private sealed class RegistrationPlan
        {
            internal readonly string Kind;
            internal readonly string OwnerKey;
            internal readonly string Domain;
            internal readonly string StableKey;
            internal readonly object Data;
            internal readonly object Updater;
            internal readonly UpdateRate Rate;
            internal readonly StateMachineUpdater.BaseUpdateBucket CurrentBucket;
            internal readonly object CurrentHandle;
            internal readonly StateMachineUpdater.BaseUpdateBucket TargetBucket;
            internal readonly Action<object, StateMachineUpdater.BaseUpdateBucket>
                ApplyHandle;
            internal object CurrentEntries;
            internal object TargetEntries;
            internal MethodInfo Free;
            internal MethodInfo FreeTarget;
            internal MethodInfo Add;
            internal MethodInfo AddCurrent;
            internal object CurrentInvalidHandle;
            internal object TargetInvalidHandle;
            internal float CurrentFrameTime;

            internal RegistrationPlan(
                string kind,
                string ownerKey,
                string domain,
                string stableKey,
                object data,
                object updater,
                UpdateRate rate,
                StateMachineUpdater.BaseUpdateBucket currentBucket,
                object currentHandle,
                StateMachineUpdater.BaseUpdateBucket targetBucket,
                Action<object, StateMachineUpdater.BaseUpdateBucket> applyHandle)
            {
                Kind = kind;
                OwnerKey = ownerKey;
                Domain = domain;
                StableKey = stableKey;
                Data = data;
                Updater = updater;
                Rate = rate;
                CurrentBucket = currentBucket;
                CurrentHandle = currentHandle;
                TargetBucket = targetBucket;
                ApplyHandle = applyHandle;
            }
        }

        internal interface IRegistrationTransactionOperation
        {
            string StableKey { get; }
            void FreeCurrent();
            object AddTarget();
            bool IsValidTargetHandle(object handle);
            void ApplyTarget(object handle);
            void FreeTarget(object handle);
            object RestoreCurrent();
            bool IsValidCurrentHandle(object handle);
            void ApplyCurrent(object handle);
        }

        private sealed class PreparedRegistrationOperation
            : IRegistrationTransactionOperation
        {
            private readonly RegistrationPlan _plan;

            internal PreparedRegistrationOperation(RegistrationPlan plan)
            {
                _plan = plan
                    ?? throw new ArgumentNullException(nameof(plan));
            }

            public string StableKey => _plan.StableKey;

            public void FreeCurrent()
                => InvokeFree(
                    _plan.Free,
                    _plan.CurrentEntries,
                    _plan.CurrentHandle,
                    _plan.CurrentInvalidHandle);

            public object AddTarget()
                => InvokeAdd(
                    _plan.Add,
                    _plan.TargetBucket,
                    StateMachineUpdater.Instance.GetFrameTime(
                        _plan.Rate, _plan.TargetBucket.frame));

            public bool IsValidTargetHandle(object handle)
                => IsValidHandle(handle, _plan.TargetInvalidHandle);

            public void ApplyTarget(object handle)
                => _plan.ApplyHandle(handle, _plan.TargetBucket);

            public void FreeTarget(object handle)
                => InvokeFree(
                    _plan.FreeTarget,
                    _plan.TargetEntries,
                    handle,
                    _plan.TargetInvalidHandle);

            public object RestoreCurrent()
                => InvokeAdd(
                    _plan.AddCurrent,
                    _plan.CurrentBucket,
                    _plan.CurrentFrameTime);

            public bool IsValidCurrentHandle(object handle)
                => IsValidHandle(handle, _plan.CurrentInvalidHandle);

            public void ApplyCurrent(object handle)
                => _plan.ApplyHandle(handle, _plan.CurrentBucket);

            private static void InvokeFree(
                MethodInfo free,
                object entries,
                object handle,
                object invalidHandle)
            {
                object result = free.Invoke(entries, new[] { handle });
                if (free.ReturnType != typeof(void)
                    && !Equals(result, invalidHandle))
                    throw new InvalidOperationException(
                        "Native compacted registration refused the handle");
            }

            private static bool IsValidHandle(
                object handle, object invalidHandle)
                => handle != null && !Equals(handle, invalidHandle);

            private object InvokeAdd(
                MethodInfo add,
                StateMachineUpdater.BaseUpdateBucket bucket,
                float frameTime)
            {
                return add.Invoke(
                    bucket,
                    new[]
                    {
                        _plan.Data,
                        (object)frameTime,
                        _plan.Updater,
                    });
            }
        }

        private sealed class RegistrationTransactionJournalEntry
        {
            internal readonly IRegistrationTransactionOperation Operation;
            internal readonly int Index;
            internal bool CurrentFreed;
            internal object TargetHandle;
            internal bool TargetAdded;
            internal bool TargetRemoved;
            internal object RestoredHandle;
            internal bool CurrentRestored;
            internal bool CannotRestore;

            internal RegistrationTransactionJournalEntry(
                IRegistrationTransactionOperation operation,
                int index)
            {
                Operation = operation;
                Index = index;
            }
        }

        private sealed class RegistrationTransactionFailure
        {
            internal readonly string Phase;
            internal readonly int PlanIndex;
            internal readonly string StableKey;
            internal readonly Exception Error;
            internal readonly int FreedCount;
            internal readonly int AddedCount;
            internal readonly IReadOnlyList<string> RollbackErrors;

            internal bool RollbackSucceeded => RollbackErrors.Count == 0;

            internal RegistrationTransactionFailure(
                string phase,
                int planIndex,
                string stableKey,
                Exception error,
                int freedCount,
                int addedCount,
                IReadOnlyList<string> rollbackErrors)
            {
                Phase = phase;
                PlanIndex = planIndex;
                StableKey = stableKey;
                Error = error;
                FreedCount = freedCount;
                AddedCount = addedCount;
                RollbackErrors = rollbackErrors;
            }
        }

#if DEBUG
        internal sealed class RegistrationTransactionOperationForTests
            : IRegistrationTransactionOperation
        {
            private readonly System.Action _freeCurrent;
            private readonly Func<object> _addTarget;
            private readonly System.Action<object> _applyTarget;
            private readonly System.Action<object> _freeTarget;
            private readonly Func<object> _restoreCurrent;
            private readonly System.Action<object> _applyCurrent;

            internal RegistrationTransactionOperationForTests(
                string stableKey,
                System.Action freeCurrent,
                Func<object> addTarget,
                System.Action<object> applyTarget,
                System.Action<object> freeTarget,
                Func<object> restoreCurrent,
                System.Action<object> applyCurrent)
            {
                StableKey = stableKey;
                _freeCurrent = freeCurrent;
                _addTarget = addTarget;
                _applyTarget = applyTarget;
                _freeTarget = freeTarget;
                _restoreCurrent = restoreCurrent;
                _applyCurrent = applyCurrent;
            }

            public string StableKey { get; }

            public void FreeCurrent() => _freeCurrent();
            public object AddTarget() => _addTarget();
            public bool IsValidTargetHandle(object handle)
                => handle != null;
            public void ApplyTarget(object handle) => _applyTarget(handle);
            public void FreeTarget(object handle) => _freeTarget(handle);
            public object RestoreCurrent() => _restoreCurrent();
            public bool IsValidCurrentHandle(object handle)
                => handle != null;
            public void ApplyCurrent(object handle) => _applyCurrent(handle);
        }

        internal static bool ExecuteRegistrationTransactionForTests(
            IEnumerable<RegistrationTransactionOperationForTests> operations)
        {
            if (RecoveryRequired)
                return FailRecoveryRequired("test_transaction");
            LastFailure = string.Empty;
            if (operations == null)
                return Fail("rebalance.test_input", "operations=null");
            List<IRegistrationTransactionOperation> ordered = operations
                .Cast<IRegistrationTransactionOperation>()
                .OrderBy(operation => operation.StableKey, StringComparer.Ordinal)
                .ToList();
            if (ordered.Count == 0)
                return Fail("rebalance.test_input", "operations=empty");
            for (int index = 0; index < ordered.Count; index++)
            {
                if (string.IsNullOrEmpty(ordered[index].StableKey)
                    || (index > 0
                        && string.Equals(
                            ordered[index - 1].StableKey,
                            ordered[index].StableKey,
                            StringComparison.Ordinal)))
                    return Fail(
                        "rebalance.test_input",
                        $"index={index},stableKey="
                        + $"{StructuredValue(ordered[index].StableKey)}");
            }
            if (TryExecuteRegistrationTransaction(
                    ordered, out RegistrationTransactionFailure failure))
                return true;
            return RecordTransactionFailure(failure, false);
        }

        internal static void ResetRegistrationTransactionForTests()
        {
            LastFailure = string.Empty;
            RecoveryRequired = false;
        }

        internal sealed class CursorMutationOperationForTests
        {
            internal readonly string StableKey;
            internal readonly System.Action Apply;
            internal readonly System.Action Rollback;

            internal CursorMutationOperationForTests(
                string stableKey,
                System.Action apply,
                System.Action rollback)
            {
                StableKey = stableKey;
                Apply = apply;
                Rollback = rollback;
            }
        }

        internal static bool ExecuteCursorMutationTransactionForTests(
            IEnumerable<CursorMutationOperationForTests> mutations)
        {
            LastFailure = string.Empty;
            RecoveryRequired = false;
            if (mutations == null)
                return Fail("cursor.test_input", "mutations=null");
            var operations = mutations.Select(mutation =>
                    new CursorMutationOperation(
                        mutation.StableKey,
                        mutation.Apply,
                        mutation.Rollback))
                .ToArray();
            if (TryApplyCursorMutations(
                    operations,
                    out string failure,
                    out bool rollbackSucceeded))
                return true;
            return RecordCursorMutationFailure(
                "cursor.test_transaction",
                failure,
                rollbackSucceeded,
                false);
        }

        internal static bool TryPrepareCursorAdmissionForTests(
            IEnumerable<CursorMutationOperationForTests> mutations,
            out SchedulerAdmissionToken token)
        {
            token = null;
            LastFailure = string.Empty;
            RecoveryRequired = false;
            if (mutations == null)
                return Fail("cursor.test_input", "mutations=null");
            CursorMutationOperation[] operations = mutations
                .Select(mutation => new CursorMutationOperation(
                    mutation.StableKey,
                    mutation.Apply,
                    mutation.Rollback))
                .OrderBy(
                    mutation => mutation.StableKey,
                    StringComparer.Ordinal)
                .ToArray();
            if (!TryApplyCursorMutations(
                    operations,
                    out string failure,
                    out bool rollbackSucceeded))
                return RecordCursorMutationFailure(
                    "cursor.test_admission",
                    failure,
                    rollbackSucceeded,
                    false);
            token = operations.Length == 0
                ? null
                : new SchedulerAdmissionToken(operations);
            return true;
        }

        internal static bool TryPrepareStateCursorAdmissionForTests(
            IEnumerable<CursorMutationOperationForTests> mutations,
            out StateMachineAdmissionToken token)
        {
            token = null;
            LastFailure = string.Empty;
            RecoveryRequired = false;
            if (mutations == null)
                return Fail("cursor.test_input", "mutations=null");
            CursorMutationOperation[] operations = mutations
                .Select(mutation => new CursorMutationOperation(
                    mutation.StableKey,
                    mutation.Apply,
                    mutation.Rollback))
                .OrderBy(
                    mutation => mutation.StableKey,
                    StringComparer.Ordinal)
                .ToArray();
            if (!TryApplyCursorMutations(
                    operations,
                    out string failure,
                    out bool rollbackSucceeded))
                return RecordCursorMutationFailure(
                    "cursor.test_state_admission",
                    failure,
                    rollbackSucceeded,
                    false);
            token = operations.Length == 0
                ? null
                : new StateMachineAdmissionToken(operations);
            return true;
        }
#endif

        private sealed class HashAggregate
        {
            internal int Count { get; private set; }
            private ulong _sum;
            private ulong _xor;

            internal void Add(ulong descriptor)
            {
                Count++;
                _sum += descriptor;
                _xor ^= RotateLeft(descriptor, (int)(descriptor & 63));
            }

            internal ulong Finish()
            {
                ulong hash = 1469598103934665603UL;
                hash = Mix(hash, unchecked((uint)Count));
                hash = Mix(hash, _sum);
                return Mix(hash, _xor);
            }
        }

        internal static int CanonicalOwnedBucketIndex(
            string ownerKey, string registrationDomain, int count)
        {
            if (string.IsNullOrEmpty(ownerKey))
                throw new ArgumentException(
                    "Owner key must be non-empty", nameof(ownerKey));
            if (string.IsNullOrEmpty(registrationDomain))
                throw new ArgumentException(
                    "Registration domain must be non-empty",
                    nameof(registrationDomain));
            if (count <= 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            ulong hash = DeterministicSimBucketPhase.StableTextHash(ownerKey);
            hash = Mix(
                hash,
                DeterministicSimBucketPhase.StableTextHash(
                    registrationDomain));
            return (int)(hash % (ulong)count);
        }

        internal static bool RegisterStateMachineInstance(
            StateMachine.Instance instance)
        {
            if (instance?.GetStateMachine() == null)
                return false;
            StateMachines.Add(instance);
            return true;
        }

        internal static void UnregisterStateMachineInstance(
            StateMachine.Instance instance)
        {
            if (instance != null)
                StateMachines.Remove(instance);
        }

        internal static void Clear()
            => StateMachines.Clear();

        internal static void ClearRecoveryAfterWorldCleanup()
        {
            StateMachines.Clear();
            LastFailure = string.Empty;
            RecoveryRequired = false;
        }

        internal static bool Rebuild()
        {
            if (RecoveryRequired)
                return FailRecoveryRequired("rebuild");
            if (!RecoveryRequired)
                LastFailure = string.Empty;
            StateMachines.Clear();
            StateMachineController[] controllers =
                UnityEngine.Object.FindObjectsByType<StateMachineController>(
                    UnityEngine.FindObjectsSortMode.None);
            foreach (StateMachineController controller in controllers)
            {
                foreach (StateMachine.Instance instance in controller)
                {
                    if (instance == null || instance.gameObject == null
                        || instance.gameObject.IsNullOrDestroyed())
                        continue;
                    if (!RegisterStateMachineInstance(instance))
                        return Fail(
                            "scan.state_machine",
                            $"controller={DescribeComponent(controller)},"
                            + $"instance={DescribeStateMachine(instance)}");
                }
            }
            if (StateMachines.Count == 0)
                return Fail(
                    "scan.empty",
                    $"controllers={controllers.Length}");
            if (!Rebalance())
                return false;
            return CanonicalizeCursors();
        }

        internal static bool CanonicalizeCursors()
        {
            if (RecoveryRequired)
                return FailRecoveryRequired("canonicalize_cursors");
            if (!RecoveryRequired)
                LastFailure = string.Empty;
            if (!TryBuildPlans(out List<RegistrationPlan> plans)
                || plans.Count == 0)
            {
                if (plans.Count == 0 && string.IsNullOrEmpty(LastFailure))
                    Fail(
                        "canonicalize.plan_empty",
                        $"trackedStateMachines={StateMachines.Count}");
                return false;
            }
            var deterministicMachines = new HashSet<StateMachine>(
                ReferenceEqualityComparer<StateMachine>.Instance);
            foreach (StateMachine.Instance instance in StateMachines.ToArray())
            {
                if (instance == null || instance.gameObject == null
                    || instance.gameObject.IsNullOrDestroyed())
                    continue;
                if (!TryGetOwnerKey(
                        instance,
                        out string _,
                        out bool deterministic,
                        out string ownerFailure))
                    return Fail(
                        "canonicalize.owner",
                        $"reason={ownerFailure},"
                        + $"instance={DescribeStateMachine(instance)}");
                if (deterministic)
                    deterministicMachines.Add(instance.GetStateMachine());
            }
            if (deterministicMachines.Count == 0)
                return Fail(
                    "canonicalize.empty",
                    $"trackedStateMachines={StateMachines.Count}");
            var mutations = new List<StateCursorMutation>();
            foreach (StateMachine machine in deterministicMachines)
            {
                foreach (StateMachine.BaseState state in CollectStates(machine))
                {
                    if (state?.updateActions == null)
                        continue;
                    for (int index = 0;
                         index < state.updateActions.Count;
                         index++)
                    {
                        StateMachine.UpdateAction action =
                            state.updateActions[index];
                        if (!IsDeterministicUpdateRate(action.updateRate))
                            continue;
                        if (action.buckets == null
                            || action.buckets.Length == 0)
                            return Fail(
                                "canonicalize.action",
                                $"machine={DescribeType(machine?.GetType())},"
                                + $"state={state.longName ?? state.name ?? string.Empty},"
                                + $"action={index},table={action.updateTableIdx},"
                                + $"rate={action.updateRate},buckets="
                                + $"{action.buckets?.Length ?? -1}");
                        StateMachine.UpdateAction updated = action;
                        updated.nextBucketIdx = 0;
                        string stateName =
                            state.longName ?? state.name ?? string.Empty;
                        mutations.Add(new StateCursorMutation(
                            $"canonicalize|"
                            + $"{DescribeType(machine.GetType())}|"
                            + $"{stateName}|{index:D6}|"
                            + $"{action.updateTableIdx:D6}|"
                            + $"{action.updateRate}",
                            state,
                            index,
                            action,
                            updated));
                    }
                }
            }
            return ApplyOwnedStateCursors(
                mutations, "canonicalize.cursor_apply");
        }

        internal static bool PrepareStateMachineStart(
            StateMachine.Instance instance,
            out StateMachineAdmissionToken token)
        {
            token = null;
            if (RecoveryRequired)
                return FailRecoveryRequired("prepare_state_machine_start");
            if (!RecoveryRequired)
                LastFailure = string.Empty;
            if (instance == null)
                return Fail("admission.state_owner", "instance=null");
            if (!TryGetOwnerKey(
                    instance,
                    out string ownerKey,
                    out bool deterministic,
                    out string ownerFailure))
                return Fail(
                    "admission.state_owner",
                    $"reason={ownerFailure},"
                    + $"instance={DescribeStateMachine(instance)}");
            if (!deterministic)
                return true;
            StateMachine machine = instance.GetStateMachine();
            StateMachine.BaseState state = machine?.GetDefaultState();
            if (state == null)
                return Fail(
                    "admission.state_default",
                    $"instance={DescribeStateMachine(instance)}");
            while (state.defaultState != null)
                state = state.defaultState;
            StateMachine.BaseState[] branch =
                state.branch is { Length: > 0 }
                    ? state.branch
                    : new[] { state };
            string machineDomain =
                machine.GetType().FullName ?? machine.GetType().Name;
            var mutations = new List<StateCursorMutation>();
            foreach (StateMachine.BaseState branchState in branch)
            {
                if (!TryPlanOwnedStateCursors(
                        branchState,
                        ownerKey,
                        machineDomain,
                        mutations))
                    return false;
            }
            CursorMutationOperation[] operations =
                BuildOwnedStateCursorOperations(mutations);
            if (TryApplyCursorMutations(
                    operations,
                    out string failure,
                    out bool rollbackSucceeded))
            {
                token = operations.Length == 0
                    ? null
                    : new StateMachineAdmissionToken(operations);
                return true;
            }
            return RecordCursorMutationFailure(
                "admission.state_cursor_apply",
                failure,
                rollbackSucceeded,
                true);
        }

        internal static bool PrepareSchedulerAdd(
            object updater,
            bool loadBalance,
            out SchedulerAdmissionToken token)
        {
            token = null;
            if (RecoveryRequired)
                return FailRecoveryRequired("prepare_scheduler_add");
            if (!RecoveryRequired)
                LastFailure = string.Empty;
            if (updater == null)
                return Fail("admission.scheduler_owner", "updater=null");
            if (updater is not Component component)
                return true;
            if (!TryGetOwnerKey(
                    component,
                    out string ownerKey,
                    out bool deterministic,
                    out string ownerFailure))
                return Fail(
                    "admission.scheduler_owner",
                    $"reason={ownerFailure},"
                    + $"component={DescribeComponent(component)}");
            if (!deterministic || !loadBalance)
                return true;
            if (SchedulerInstance?.GetValue(null) is not
                    SimAndRenderScheduler scheduler
                || SchedulerBucketTable?.GetValue(scheduler) is not
                    IDictionary table
                || SchedulerAvailableInterfaces?.GetValue(scheduler) is not
                    IDictionary interfaces
                || SchedulerEntryBuckets == null
                || SchedulerEntryCursor == null)
                return false;
            Type updaterType = updater.GetType();
            var mutations = new List<CursorMutationOperation>();
            foreach (DictionaryEntry pair in interfaces)
            {
                if (pair.Key is not Type interfaceType
                    || pair.Value is not UpdateRate rate
                    || !IsDeterministicUpdateRate(rate)
                    || !interfaceType.IsAssignableFrom(updaterType))
                    continue;
                string bucketId = MakeBucketId(updaterType, rate);
                if (!table.Contains(bucketId))
                    continue;
                object entry = table[bucketId];
                if (entry == null
                    || SchedulerEntryBuckets.GetValue(entry) is not
                        Array buckets
                    || buckets.Length <= 0
                    || SchedulerEntryCursor.GetValue(entry) is not
                        int originalCursor)
                    return Fail(
                        "admission.scheduler_cursor_plan",
                        $"bucketId={StructuredValue(bucketId)},"
                        + $"entry={entry != null},"
                        + $"buckets="
                        + $"{(entry == null
                            ? null
                            : SchedulerEntryBuckets.GetValue(entry) as Array)
                            ?.Length ?? -1},"
                        + $"cursor="
                        + $"{entry != null
                            && SchedulerEntryCursor.GetValue(entry) is int}");
                int updatedCursor = CanonicalOwnedBucketIndex(
                    ownerKey,
                    $"scheduler|{bucketId}",
                    buckets.Length);
                object capturedEntry = entry;
                string capturedBucketId = bucketId;
                string interfaceName =
                    interfaceType.FullName ?? interfaceType.Name;
                mutations.Add(new CursorMutationOperation(
                    $"scheduler|{capturedBucketId}|{interfaceName}",
                    () =>
                    {
                        SchedulerEntryCursor.SetValue(
                            capturedEntry, updatedCursor);
                        table[capturedBucketId] = capturedEntry;
                    },
                    () =>
                    {
                        SchedulerEntryCursor.SetValue(
                            capturedEntry, originalCursor);
                        table[capturedBucketId] = capturedEntry;
                    }));
            }
            if (TryApplyCursorMutations(
                    mutations,
                    out string failure,
                    out bool rollbackSucceeded))
            {
                token = mutations.Count == 0
                    ? null
                    : new SchedulerAdmissionToken(mutations.ToArray());
                return true;
            }
            return RecordCursorMutationFailure(
                "admission.scheduler_cursor_apply",
                failure,
                rollbackSucceeded,
                true);
        }

        internal static void CommitSchedulerAdmission(
            SchedulerAdmissionToken token)
        {
            if (token != null)
                token.Active = false;
        }

        internal static bool RollbackSchedulerAdmission(
            SchedulerAdmissionToken token)
        {
            if (token == null || !token.Active)
                return true;
            token.Active = false;
            var errors = new List<string>();
            for (int index = token.Mutations.Length - 1;
                 index >= 0;
                 index--)
            {
                CursorMutationOperation mutation =
                    token.Mutations[index];
                try
                {
                    mutation.Rollback();
                }
                catch (Exception error)
                {
                    errors.Add(
                        $"key={StructuredValue(mutation.StableKey)},"
                        + $"type={StructuredValue(DescribeType(
                            error.GetType()))},"
                        + $"message={StructuredValue(error.Message)}");
                }
            }
            if (errors.Count == 0)
                return true;
            return RecordCursorMutationFailure(
                "admission.scheduler_native_rollback",
                "operation=native_add,"
                + "rollbackSucceeded=false,"
                + $"rollbackErrors={StructuredValue(
                    string.Join("|", errors))}",
                false,
                true);
        }

        internal static void CommitStateMachineAdmission(
            StateMachineAdmissionToken token)
        {
            if (token != null)
                token.Active = false;
        }

        internal static bool RollbackStateMachineAdmission(
            StateMachineAdmissionToken token)
        {
            if (token == null || !token.Active)
                return true;
            token.Active = false;
            var errors = new List<string>();
            for (int index = token.Mutations.Length - 1;
                 index >= 0;
                 index--)
            {
                CursorMutationOperation mutation =
                    token.Mutations[index];
                try
                {
                    mutation.Rollback();
                }
                catch (Exception error)
                {
                    errors.Add(
                        $"key={StructuredValue(mutation.StableKey)},"
                        + $"type={StructuredValue(DescribeType(
                            error.GetType()))},"
                        + $"message={StructuredValue(error.Message)}");
                }
            }
            if (errors.Count == 0)
                return true;
            return RecordCursorMutationFailure(
                "admission.state_native_rollback",
                "operation=native_restore,"
                + "rollbackSucceeded=false,"
                + $"rollbackErrors={StructuredValue(
                    string.Join("|", errors))}",
                false,
                true);
        }

        internal static bool TryCaptureHash(out ulong hash)
        {
            if (!TryBuildPlans(out List<RegistrationPlan> plans)
                || !TryCreateCommitment(
                    plans,
                    plan => plan.CurrentBucket,
                    out DeterministicRegistrationCommitment commitment))
            {
                hash = 0;
                return false;
            }
            hash = commitment.CompactHash;
            return true;
        }

        internal static bool TryCaptureCurrentCommitment(
            out DeterministicRegistrationCommitment commitment)
        {
            commitment = default;
            return TryBuildPlans(out List<RegistrationPlan> plans)
                   && TryCreateCommitment(
                       plans,
                       plan => plan.CurrentBucket,
                       out commitment);
        }

        internal static bool TryCaptureCommitment(
            out DeterministicRegistrationCommitment commitment)
        {
            commitment = default;
            return TryBuildPlans(out List<RegistrationPlan> plans)
                   && TryCreateCommitment(
                       plans,
                       plan => plan.TargetBucket,
                       out commitment);
        }

#if DEBUG
        internal static bool TryCaptureDiagnostic(
            out LoadBalancedRegistrationDiagnostic diagnostic,
            int mismatchPlanLimit = 128)
        {
            diagnostic = null;
            if (mismatchPlanLimit < 0
                || !TryBuildPlans(out List<RegistrationPlan> plans)
                || plans.Count == 0)
                return false;
            var current = new HashAggregate();
            var expected = new HashAggregate();
            var state = new HashAggregate();
            var scheduler = new HashAggregate();
            var partitions = new Dictionary<
                string,
                (HashAggregate Current, HashAggregate Expected, int Mismatches)>(
                StringComparer.Ordinal);
            int stateCount = 0;
            int schedulerCount = 0;
            int mismatchCount = 0;
            var mismatchPlans =
                new List<LoadBalancedRegistrationPlanDiagnostic>(
                    Math.Min(mismatchPlanLimit, plans.Count));
            var retainedPlans =
                new List<LoadBalancedRegistrationPlanDiagnostic>(
                    Math.Min(mismatchPlanLimit, plans.Count));
            foreach (RegistrationPlan plan in plans)
            {
                ulong currentDescriptor =
                    Descriptor(plan.StableKey, plan.CurrentBucket);
                ulong expectedDescriptor =
                    Descriptor(plan.StableKey, plan.TargetBucket);
                current.Add(currentDescriptor);
                expected.Add(expectedDescriptor);
                if (string.Equals(
                        plan.Kind, "state", StringComparison.Ordinal))
                {
                    stateCount++;
                    state.Add(currentDescriptor);
                }
                else
                {
                    schedulerCount++;
                    scheduler.Add(currentDescriptor);
                }
                bool mismatch = !ReferenceEquals(
                    plan.CurrentBucket, plan.TargetBucket);
                if (retainedPlans.Count < mismatchPlanLimit)
                    retainedPlans.Add(ToPlanDiagnostic(plan));
                if (mismatch)
                {
                    mismatchCount++;
                    if (mismatchPlans.Count < mismatchPlanLimit)
                        mismatchPlans.Add(ToPlanDiagnostic(plan));
                }
                AddPartition(
                    partitions,
                    "kind",
                    plan.Kind,
                    currentDescriptor,
                    expectedDescriptor,
                    mismatch);
                AddPartition(
                    partitions,
                    "root",
                    OwnerRoot(plan.OwnerKey),
                    currentDescriptor,
                    expectedDescriptor,
                    mismatch);
                AddPartition(
                    partitions,
                    "domain",
                    $"{plan.Kind}|{plan.Domain}",
                    currentDescriptor,
                    expectedDescriptor,
                    mismatch);
            }
            diagnostic = new LoadBalancedRegistrationDiagnostic(
                plans.Count,
                stateCount,
                schedulerCount,
                mismatchCount,
                current.Finish(),
                expected.Finish(),
                state.Finish(),
                scheduler.Finish(),
                partitions
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair =>
                    {
                        int separator = pair.Key.IndexOf('|');
                        return new LoadBalancedRegistrationPartitionDiagnostic(
                            pair.Key.Substring(0, separator),
                            pair.Key.Substring(separator + 1),
                            pair.Value.Current.Count,
                            pair.Value.Mismatches,
                            pair.Value.Current.Finish(),
                            pair.Value.Expected.Finish());
                    })
                    .ToArray(),
                    mismatchPlans
                        .OrderBy(plan => plan.StableKey, StringComparer.Ordinal)
                        .ToArray(),
                    retainedPlans
                        .OrderBy(plan => plan.StableKey, StringComparer.Ordinal)
                        .ToArray());
            return true;
        }

        internal static bool TryCapturePlanDiagnostics(
            string ownerRoot,
            string domain,
            int limit,
            out IReadOnlyList<LoadBalancedRegistrationPlanDiagnostic> diagnostics)
        {
            diagnostics = Array.Empty<LoadBalancedRegistrationPlanDiagnostic>();
            if (limit <= 0
                || !TryBuildPlans(out List<RegistrationPlan> plans))
                return false;
            diagnostics = plans
                .Where(plan =>
                    (string.IsNullOrEmpty(ownerRoot)
                     || string.Equals(
                         OwnerRoot(plan.OwnerKey),
                         ownerRoot,
                         StringComparison.Ordinal))
                    && (string.IsNullOrEmpty(domain)
                        || string.Equals(
                            $"{plan.Kind}|{plan.Domain}",
                            domain,
                            StringComparison.Ordinal)))
                .OrderBy(plan => plan.StableKey, StringComparer.Ordinal)
                .Take(limit)
                .Select(ToPlanDiagnostic)
                .ToArray();
            return true;
        }

        private static LoadBalancedRegistrationPlanDiagnostic ToPlanDiagnostic(
            RegistrationPlan plan)
            => new(
                plan.Kind,
                OwnerRoot(plan.OwnerKey),
                $"{plan.Kind}|{plan.Domain}",
                plan.StableKey,
                BucketKey(plan.CurrentBucket),
                plan.CurrentBucket.frame,
                BucketKey(plan.TargetBucket),
                plan.TargetBucket.frame,
                ReferenceEquals(plan.CurrentBucket, plan.TargetBucket));

        private static void AddPartition(
            IDictionary<
                string,
                (HashAggregate Current, HashAggregate Expected, int Mismatches)>
                partitions,
            string scope,
            string key,
            ulong current,
            ulong expected,
            bool mismatch)
        {
            string partitionKey = $"{scope}|{key ?? string.Empty}";
            if (!partitions.TryGetValue(
                    partitionKey,
                    out (HashAggregate Current, HashAggregate Expected,
                        int Mismatches) value))
                value = (new HashAggregate(), new HashAggregate(), 0);
            value.Current.Add(current);
            value.Expected.Add(expected);
            if (mismatch)
                value.Mismatches++;
            partitions[partitionKey] = value;
        }
#endif

        private static ulong Aggregate(
            IEnumerable<RegistrationPlan> plans,
            Func<RegistrationPlan, ulong> descriptor)
        {
            var aggregate = new HashAggregate();
            foreach (RegistrationPlan plan in plans)
                aggregate.Add(descriptor(plan));
            return aggregate.Finish();
        }

        private static bool TryCreateCommitment(
            IEnumerable<RegistrationPlan> plans,
            Func<RegistrationPlan, StateMachineUpdater.BaseUpdateBucket>
                bucketSelector,
            out DeterministicRegistrationCommitment commitment)
        {
            commitment = default;
            if (plans == null || bucketSelector == null)
                return false;
            return DeterministicRegistrationCommitment.TryCreate(
                plans.Select(plan =>
                {
                    StateMachineUpdater.BaseUpdateBucket bucket =
                        bucketSelector(plan);
                    return new DeterministicRegistrationDescriptor(
                        plan.Kind,
                        plan.StableKey,
                        bucket?.GetType().FullName
                        ?? bucket?.GetType().Name
                        ?? string.Empty,
                        bucket?.name ?? string.Empty,
                        bucket?.frame ?? -1);
                }),
                out commitment);
        }

        private static ulong Descriptor(
            string stableKey,
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            ulong descriptor =
                DeterministicSimBucketPhase.StableTextHash(stableKey);
            descriptor = Mix(
                descriptor,
                DeterministicSimBucketPhase.StableTextHash(
                    bucket.GetType().FullName ?? bucket.GetType().Name));
            descriptor = Mix(
                descriptor,
                DeterministicSimBucketPhase.StableTextHash(
                    bucket.name ?? string.Empty));
            return Mix(descriptor, unchecked((uint)bucket.frame));
        }

        private static string OwnerRoot(string ownerKey)
        {
            int separator = ownerKey?.IndexOf('|') ?? -1;
            return separator < 0 ? ownerKey ?? string.Empty : ownerKey.Substring(0, separator);
        }

        private static string BucketKey(
            StateMachineUpdater.BaseUpdateBucket bucket)
            => $"{bucket.GetType().FullName ?? bucket.GetType().Name}|"
               + $"{bucket.name ?? string.Empty}";

        private static bool Rebalance()
        {
            if (RecoveryRequired)
                return FailRecoveryRequired("rebalance");
            try
            {
                if (!TryBuildPlans(out List<RegistrationPlan> plans)
                    || plans.Count == 0)
                {
                    if (plans.Count == 0 && string.IsNullOrEmpty(LastFailure))
                        Fail(
                            "plan.empty",
                            $"trackedStateMachines={StateMachines.Count}");
                    return false;
                }
                plans.Sort((left, right) => string.CompareOrdinal(
                    left.StableKey, right.StableKey));
                for (int index = 1; index < plans.Count; index++)
                {
                    if (string.Equals(
                            plans[index - 1].StableKey,
                            plans[index].StableKey,
                            StringComparison.Ordinal))
                        throw new InvalidOperationException(
                            "Ambiguous deterministic bucket registration key "
                            + plans[index].StableKey);
                }
                foreach (RegistrationPlan plan in plans)
                {
                    try
                    {
                        PrepareReflection(plan);
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(
                            $"Could not prepare registration plan "
                            + $"{plan.StableKey}: {error.Message}",
                            error);
                    }
                }
                var operations = plans
                    .Select(plan =>
                        (IRegistrationTransactionOperation)
                        new PreparedRegistrationOperation(plan))
                    .ToArray();
                if (!TryExecuteRegistrationTransaction(
                        operations,
                        out RegistrationTransactionFailure failure))
                    return RecordTransactionFailure(failure, true);
                return true;
            }
            catch (Exception error)
            {
                return Fail(
                    "rebalance.exception",
                    $"type={DescribeType(error.GetType())},"
                    + $"message={error.Message},stack={error}");
            }
        }

        private static bool TryExecuteRegistrationTransaction(
            IReadOnlyList<IRegistrationTransactionOperation> operations,
            out RegistrationTransactionFailure failure)
        {
            failure = null;
            var journal = operations
                .Select((operation, index) =>
                    new RegistrationTransactionJournalEntry(operation, index))
                .ToArray();
            string phase = "free";
            int planIndex = -1;
            try
            {
                for (planIndex = 0; planIndex < journal.Length; planIndex++)
                {
                    RegistrationTransactionJournalEntry entry =
                        journal[planIndex];
                    entry.Operation.FreeCurrent();
                    entry.CurrentFreed = true;
                }
                phase = "add";
                for (planIndex = 0; planIndex < journal.Length; planIndex++)
                {
                    RegistrationTransactionJournalEntry entry =
                        journal[planIndex];
                    entry.TargetHandle = entry.Operation.AddTarget();
                    if (!entry.Operation.IsValidTargetHandle(
                            entry.TargetHandle))
                        throw new InvalidOperationException(
                            "Native load-balanced registration returned "
                            + "an invalid handle");
                    entry.TargetAdded = true;
                    phase = "apply_handle";
                    entry.Operation.ApplyTarget(entry.TargetHandle);
                    phase = "add";
                }
                return true;
            }
            catch (Exception error)
            {
                int freedCount =
                    journal.Count(entry => entry.CurrentFreed);
                int addedCount =
                    journal.Count(entry => entry.TargetAdded);
                IReadOnlyList<string> rollbackErrors =
                    RollbackRegistrationTransaction(journal);
                failure = new RegistrationTransactionFailure(
                    phase,
                    planIndex,
                    planIndex >= 0 && planIndex < journal.Length
                        ? journal[planIndex].Operation.StableKey
                        : string.Empty,
                    UnwrapInvocationException(error),
                    freedCount,
                    addedCount,
                    rollbackErrors);
                return false;
            }
        }

        private static IReadOnlyList<string> RollbackRegistrationTransaction(
            IReadOnlyList<RegistrationTransactionJournalEntry> journal)
        {
            var errors = new List<string>();
            for (int index = journal.Count - 1; index >= 0; index--)
            {
                RegistrationTransactionJournalEntry entry = journal[index];
                if (!entry.TargetAdded)
                    continue;
                try
                {
                    entry.Operation.FreeTarget(entry.TargetHandle);
                    entry.TargetRemoved = true;
                }
                catch (Exception error)
                {
                    entry.CannotRestore = true;
                    errors.Add(RollbackError(
                        "free_target", entry, error));
                }
            }
            for (int index = 0; index < journal.Count; index++)
            {
                RegistrationTransactionJournalEntry entry = journal[index];
                if (!entry.CurrentFreed || entry.CannotRestore)
                    continue;
                try
                {
                    entry.RestoredHandle =
                        entry.Operation.RestoreCurrent();
                    if (!entry.Operation.IsValidCurrentHandle(
                            entry.RestoredHandle))
                        throw new InvalidOperationException(
                            "Rollback registration returned an invalid handle");
                    entry.CurrentRestored = true;
                }
                catch (Exception error)
                {
                    entry.CannotRestore = true;
                    errors.Add(RollbackError(
                        "restore_current", entry, error));
                }
            }
            for (int index = 0; index < journal.Count; index++)
            {
                RegistrationTransactionJournalEntry entry = journal[index];
                if (!entry.CurrentRestored || entry.CannotRestore)
                    continue;
                try
                {
                    entry.Operation.ApplyCurrent(entry.RestoredHandle);
                    entry.CurrentFreed = false;
                }
                catch (Exception error)
                {
                    entry.CannotRestore = true;
                    errors.Add(RollbackError(
                        "apply_current_handle", entry, error));
                }
            }
            return errors;
        }

        private static bool RecordTransactionFailure(
            RegistrationTransactionFailure failure,
            bool log)
        {
            // Free compacts native storage and Add appends. Even when every
            // inverse call succeeds, the public API cannot prove that the
            // original entry indices and iteration order were reconstructed.
            // Any failure after entering this executor therefore requires a
            // completed world cleanup before registration can be trusted.
            RecoveryRequired = true;
            string rollbackErrors = failure.RollbackErrors.Count == 0
                ? "none"
                : string.Join("|", failure.RollbackErrors);
            LastFailure =
                "stage=rebalance.transaction;"
                + $"phase={StructuredValue(failure.Phase)};"
                + $"planIndex={failure.PlanIndex};"
                + $"stableKey={StructuredValue(failure.StableKey)};"
                + $"operationErrorType="
                + $"{StructuredValue(DescribeType(failure.Error?.GetType()))};"
                + $"operationError="
                + $"{StructuredValue(failure.Error?.Message)};"
                + $"freed={failure.FreedCount};"
                + $"added={failure.AddedCount};"
                + $"rollbackSucceeded="
                + $"{failure.RollbackSucceeded.ToString().ToLowerInvariant()};"
                + $"rollbackErrorCount={failure.RollbackErrors.Count};"
                + "nativeMutationAttempted=true;"
                + $"recoveryRequired="
                + $"{RecoveryRequired.ToString().ToLowerInvariant()};"
                + "recoveryReason=native_registration_order_unproven;"
                + $"rollbackErrors={StructuredValue(rollbackErrors)}";
            if (log)
                ProductionLog.LogError(
                    "[DeterministicSimBucketPhase] Could not canonicalize "
                    + "owned load-balanced registrations: " + LastFailure);
            return false;
        }

        private static string RollbackError(
            string phase,
            RegistrationTransactionJournalEntry entry,
            Exception error)
        {
            Exception actual = UnwrapInvocationException(error);
            return $"phase={StructuredValue(phase)},"
                   + $"planIndex={entry.Index},"
                   + $"stableKey={StructuredValue(entry.Operation.StableKey)},"
                   + $"type={StructuredValue(DescribeType(actual.GetType()))},"
                   + $"message={StructuredValue(actual.Message)}";
        }

        private static Exception UnwrapInvocationException(Exception error)
            => error is TargetInvocationException invocation
               && invocation.InnerException != null
                ? invocation.InnerException
                : error;

        private static bool TryBuildPlans(
            out List<RegistrationPlan> plans)
        {
            plans = new List<RegistrationPlan>();
            if (RecoveryRequired)
                return FailRecoveryRequired("build_plans");
            if (UpdateTable == null
                || UpdateTableBucket == null
                || UpdateTableHandle == null)
                return Fail(
                    "plan.state_reflection",
                    $"updateTable={UpdateTable != null},"
                    + $"bucket={UpdateTableBucket != null},"
                    + $"handle={UpdateTableHandle != null}");
            foreach (StateMachine.Instance instance in StateMachines.ToArray())
            {
                if (instance == null || instance.gameObject == null
                    || instance.gameObject.IsNullOrDestroyed())
                    continue;
                if (!TryAppendStateMachinePlans(instance, plans))
                    return false;
            }
            return TryAppendSchedulerPlans(plans)
                   && TryValidateOwnerIdentity(plans);
        }

        private static bool TryValidateOwnerIdentity(
            IEnumerable<RegistrationPlan> plans)
        {
            var owners = new Dictionary<string, object>(
                StringComparer.Ordinal);
            var stableKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (RegistrationPlan plan in plans)
            {
                if (string.IsNullOrEmpty(plan.OwnerKey)
                    || string.IsNullOrEmpty(plan.StableKey)
                    || plan.Data == null)
                    return Fail(
                        "owner.identity_deferred",
                        $"kind={plan.Kind},key={plan.OwnerKey ?? "<null>"},"
                        + $"data={plan.Data != null}");
                if (!stableKeys.Add(plan.StableKey))
                    return Fail(
                        "owner.registration_collision",
                        $"kind={plan.Kind},stableKey={plan.StableKey}");
                if (!owners.TryGetValue(plan.OwnerKey, out object existing))
                {
                    owners.Add(plan.OwnerKey, plan.Data);
                    continue;
                }
                if (!ReferenceEquals(existing, plan.Data))
                    return Fail(
                        "owner.key_collision",
                        $"kind={plan.Kind},key={plan.OwnerKey},"
                        + $"existing={DescribeType(existing.GetType())},"
                        + $"candidate={DescribeType(plan.Data.GetType())}");
            }
            return true;
        }

        private static bool TryAppendStateMachinePlans(
            StateMachine.Instance instance,
            ICollection<RegistrationPlan> plans)
        {
            if (!TryGetOwnerKey(
                    instance,
                    out string ownerKey,
                    out bool deterministic,
                    out string ownerFailure))
                return Fail(
                    "plan.state_owner",
                    $"reason={ownerFailure},"
                    + $"instance={DescribeStateMachine(instance)}");
            if (!deterministic)
                return true;
            object updateTable = UpdateTable.GetValue(instance);
            if (updateTable == null)
                return true;
            if (updateTable is not Array table)
                return Fail(
                    "plan.state_table",
                    $"instance={DescribeStateMachine(instance)},"
                    + $"tableType={DescribeType(updateTable.GetType())}");
            if (table.Length == 0)
                return true;
            if (!TryBuildActionMap(
                    instance.GetStateMachine(),
                    out Dictionary<int, StateAction> actions,
                    out string actionFailure))
                return Fail(
                    "plan.state_actions",
                    $"instance={DescribeStateMachine(instance)},"
                    + $"reason={actionFailure}");
            for (int entryIndex = 0;
                 entryIndex < table.Length;
                 entryIndex++)
            {
                object entry = table.GetValue(entryIndex);
                if (entry == null
                    || UpdateTableBucket.GetValue(entry) is not
                        StateMachineUpdater.BaseUpdateBucket current)
                    continue;
                if (!actions.TryGetValue(entryIndex, out StateAction action))
                    return Fail(
                        "plan.state_entry",
                        $"instance={DescribeStateMachine(instance)},"
                        + $"entry={entryIndex},action=false,"
                        + $"actions={actions.Count},table={table.Length},"
                        + $"bucket={DescribeBucket(current)}");
                if (!IsDeterministicUpdateRate(action.Rate))
                    continue;
                if (UpdateTableHandle.GetValue(entry) is not { } handle)
                    return Fail(
                        "plan.state_entry",
                        $"instance={DescribeStateMachine(instance)},"
                        + $"entry={entryIndex},action=true,handle=false,"
                        + $"rate={action.Rate},actions={actions.Count},"
                        + $"table={table.Length},bucket="
                        + $"{DescribeBucket(current)}");
                int targetIndex = CanonicalOwnedBucketIndex(
                    ownerKey, action.Domain, action.Buckets.Length);
                StateMachineUpdater.BaseUpdateBucket target =
                    action.Buckets[targetIndex];
                if (target == null)
                    return Fail(
                        "plan.state_target",
                        $"instance={DescribeStateMachine(instance)},"
                        + $"entry={entryIndex},target={targetIndex},"
                        + $"buckets={action.Buckets.Length},"
                        + $"domain={action.Domain}");
                int capturedIndex = entryIndex;
                plans.Add(new RegistrationPlan(
                    "state",
                    ownerKey,
                    action.Domain,
                    $"state|{ownerKey}|{action.Domain}|"
                    + $"{entryIndex:D6}",
                    instance,
                    action.Updater,
                    action.Rate,
                    current,
                    handle,
                    target,
                    (newHandle, newBucket) =>
                    {
                        object updated = table.GetValue(capturedIndex);
                        UpdateTableHandle.SetValue(updated, newHandle);
                        UpdateTableBucket.SetValue(updated, newBucket);
                        table.SetValue(updated, capturedIndex);
                    }));
            }
            return true;
        }

        private static bool TryAppendSchedulerPlans(
            ICollection<RegistrationPlan> plans)
        {
            if (SchedulerInstance?.GetValue(null) is not
                    SimAndRenderScheduler scheduler
                || SchedulerBucketTable?.GetValue(scheduler) is not
                    IDictionary table
                || SchedulerEntryBuckets == null
                || SchedulerHandleBucket == null
                || SchedulerHandleValue == null)
                return Fail(
                    "plan.scheduler_reflection",
                    $"scheduler={SchedulerInstance?.GetValue(null) != null},"
                    + $"table={SchedulerBucketTable?.GetValue(
                        SchedulerInstance?.GetValue(null)) is IDictionary},"
                    + $"entryBuckets={SchedulerEntryBuckets != null},"
                    + $"handleBucket={SchedulerHandleBucket != null},"
                    + $"handleValue={SchedulerHandleValue != null}");
            foreach (string managerFieldName in SimulationManagerFields)
            {
                FieldInfo managerField = AccessTools.Field(
                    typeof(SimAndRenderScheduler), managerFieldName);
                object manager = managerField?.GetValue(scheduler);
                if (manager == null)
                    return Fail(
                        "plan.scheduler_manager",
                        $"manager={managerFieldName},field={managerField != null}");
                FieldInfo handlesField =
                    AccessTools.Field(manager.GetType(), "updaterHandles");
                FieldInfo bucketIdsField =
                    AccessTools.Field(manager.GetType(), "bucketIds");
                PropertyInfo rateProperty =
                    AccessTools.Property(manager.GetType(), "updateRate");
                if (handlesField?.GetValue(manager) is not IDictionary handles
                    || bucketIdsField?.GetValue(manager) is not
                        IDictionary bucketIds
                    || rateProperty?.GetValue(manager) is not UpdateRate rate
                    || !IsDeterministicUpdateRate(rate))
                    return Fail(
                        "plan.scheduler_manager_reflection",
                        $"manager={managerFieldName},"
                        + $"type={DescribeType(manager.GetType())},"
                        + $"handles={handlesField?.GetValue(manager) is IDictionary},"
                        + $"bucketIds={bucketIdsField?.GetValue(manager) is IDictionary},"
                        + $"rateProperty={rateProperty != null},"
                        + $"rate={rateProperty?.GetValue(manager)}");
                var registrations = new List<DictionaryEntry>();
                foreach (DictionaryEntry registration in handles)
                    registrations.Add(registration);
                foreach (DictionaryEntry registration in registrations)
                {
                    if (registration.Key is not Component component)
                        continue;
                    if (component == null || component.gameObject == null
                        || component.gameObject.IsNullOrDestroyed())
                        continue;
                    if (!TryGetOwnerKey(
                            component,
                            out string ownerKey,
                            out bool deterministic,
                            out string ownerFailure))
                        return Fail(
                            "plan.scheduler_owner",
                            $"manager={managerFieldName},"
                            + $"reason={ownerFailure},"
                            + $"component={DescribeComponent(component)}");
                    if (!deterministic)
                        continue;
                    Type updaterType = registration.Key.GetType();
                    if (!bucketIds.Contains(updaterType)
                        || bucketIds[updaterType] is not string bucketId
                        || !table.Contains(bucketId))
                        return Fail(
                            "plan.scheduler_bucket",
                            $"manager={managerFieldName},"
                            + $"component={DescribeComponent(component)},"
                            + $"updater={DescribeType(updaterType)},"
                            + $"hasBucketId={bucketIds.Contains(updaterType)},"
                            + $"bucketId={bucketIds[updaterType]},"
                            + $"tableContains="
                            + $"{bucketIds[updaterType] is string id
                                && table.Contains(id)}");
                    object entry = table[bucketId];
                    if (entry == null
                        || SchedulerEntryBuckets.GetValue(entry) is not
                            Array buckets
                        || buckets.Length <= 0
                        || registration.Value == null
                        || SchedulerHandleBucket.GetValue(
                            registration.Value) is not
                            StateMachineUpdater.BaseUpdateBucket current
                        || SchedulerHandleValue.GetValue(
                            registration.Value) is not { } handle)
                        return Fail(
                            "plan.scheduler_entry",
                            $"manager={managerFieldName},"
                            + $"component={DescribeComponent(component)},"
                            + $"bucketId={bucketId},entry={entry != null},"
                            + $"buckets="
                            + $"{(SchedulerEntryBuckets.GetValue(entry) as Array)?.Length
                                ?? -1},handleBox={registration.Value != null},"
                            + $"current="
                            + $"{SchedulerHandleBucket.GetValue(registration.Value)
                                is StateMachineUpdater.BaseUpdateBucket},"
                            + $"value="
                            + $"{SchedulerHandleValue.GetValue(registration.Value)
                                != null}");
                    int targetIndex = CanonicalOwnedBucketIndex(
                        ownerKey,
                        $"scheduler|{bucketId}",
                        buckets.Length);
                    if (buckets.GetValue(targetIndex) is not
                        StateMachineUpdater.BaseUpdateBucket target)
                        return Fail(
                            "plan.scheduler_target",
                            $"manager={managerFieldName},"
                            + $"component={DescribeComponent(component)},"
                            + $"bucketId={bucketId},target={targetIndex},"
                            + $"buckets={buckets.Length}");
                    object key = registration.Key;
                    object nativeHandle = registration.Value;
                    plans.Add(new RegistrationPlan(
                        "scheduler",
                        ownerKey,
                        bucketId,
                        $"scheduler|{ownerKey}|{bucketId}",
                        key,
                        manager,
                        rate,
                        current,
                        handle,
                        target,
                        (newHandle, newBucket) =>
                        {
                            SchedulerHandleValue.SetValue(
                                nativeHandle, newHandle);
                            SchedulerHandleBucket.SetValue(
                                nativeHandle, newBucket);
                            handles[key] = nativeHandle;
                        }));
                }
            }
            return true;
        }

        private static void PrepareReflection(RegistrationPlan plan)
        {
            plan.CurrentEntries = GetBucketEntries(plan.CurrentBucket);
            plan.TargetEntries = GetBucketEntries(plan.TargetBucket);
            plan.AddCurrent = FindBucketAdd(plan.CurrentBucket, plan);
            plan.Add = FindBucketAdd(plan.TargetBucket, plan);
            plan.Free = FindEntriesFree(
                plan.CurrentEntries, plan.CurrentHandle.GetType());
            if (plan.Add.ReturnType == typeof(void))
                throw new MissingMethodException(
                    plan.TargetBucket.GetType().FullName,
                    "Add(data,float,updater) must return a handle");
            plan.CurrentInvalidHandle =
                FindInvalidHandle(plan.CurrentHandle.GetType());
            plan.TargetInvalidHandle =
                FindInvalidHandle(plan.Add.ReturnType);
            plan.CurrentFrameTime = GetCurrentFrameTime(plan);
            plan.FreeTarget = FindEntriesFree(
                plan.TargetEntries, plan.Add.ReturnType);
        }

        private static object GetBucketEntries(
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            FieldInfo entriesField =
                AccessTools.Field(bucket.GetType(), "entries");
            return entriesField?.GetValue(bucket)
                   ?? throw new InvalidOperationException(
                       "Native update bucket has no compacted entries");
        }

        private static MethodInfo FindBucketAdd(
            StateMachineUpdater.BaseUpdateBucket bucket,
            RegistrationPlan plan)
        {
            return bucket.GetType()
                .GetMethods(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic)
                .SingleOrDefault(method =>
                {
                    if (!string.Equals(
                            method.Name, "Add", StringComparison.Ordinal))
                        return false;
                    ParameterInfo[] parameters = method.GetParameters();
                    return parameters.Length == 3
                           && parameters[0].ParameterType.IsInstanceOfType(
                               plan.Data)
                           && parameters[1].ParameterType == typeof(float)
                           && (plan.Updater == null
                               ? !parameters[2].ParameterType.IsValueType
                               : parameters[2].ParameterType.IsInstanceOfType(
                                   plan.Updater));
                })
                ?? throw new MissingMethodException(
                    bucket.GetType().FullName,
                    "Add(data,float,updater)");
        }

        private static MethodInfo FindEntriesFree(
            object entries,
            Type handleType)
            => AccessTools.Method(
                   entries.GetType(),
                   "Free",
                   new[] { handleType })
               ?? throw new MissingMethodException(
                   entries.GetType().FullName, "Free(handle)");

        private static object FindInvalidHandle(Type handleType)
        {
            Type declaringType = handleType?.DeclaringType;
            FieldInfo invalidHandle =
                (declaringType == null
                    ? null
                    : AccessTools.Field(declaringType, "InvalidHandle"))
                ?? AccessTools.Field(handleType, "InvalidHandle");
            return invalidHandle?.GetValue(null)
                   ?? throw new MissingFieldException(
                       declaringType?.FullName ?? handleType?.FullName,
                       "InvalidHandle");
        }

        private static float GetCurrentFrameTime(RegistrationPlan plan)
        {
            MethodInfo getData = AccessTools.Method(
                plan.CurrentEntries.GetType(),
                "GetData",
                new[] { plan.CurrentHandle.GetType() });
            object entry = getData?.Invoke(
                plan.CurrentEntries, new[] { plan.CurrentHandle });
            FieldInfo lastUpdateTime =
                entry == null
                    ? null
                    : AccessTools.Field(
                        entry.GetType(), "lastUpdateTime");
            if (lastUpdateTime?.GetValue(entry) is float frameTime)
                return frameTime;
            throw new MissingFieldException(
                entry?.GetType().FullName
                ?? plan.CurrentEntries.GetType().FullName,
                "lastUpdateTime");
        }

        private static bool TryBuildActionMap(
            StateMachine machine,
            out Dictionary<int, StateAction> actions,
            out string failure)
        {
            actions = new Dictionary<int, StateAction>();
            if (machine == null)
            {
                failure = "machine=null";
                return false;
            }
            string machineDomain =
                machine.GetType().FullName ?? machine.GetType().Name;
            foreach (StateMachine.BaseState state in CollectStates(machine))
            {
                if (state?.updateActions == null)
                    continue;
                for (int index = 0;
                     index < state.updateActions.Count;
                     index++)
                {
                    StateMachine.UpdateAction action =
                        state.updateActions[index];
                    if (action.updateTableIdx < 0
                        || action.buckets == null
                        || action.buckets.Length == 0
                        || actions.ContainsKey(action.updateTableIdx))
                    {
                        failure =
                            $"machine={machineDomain},"
                            + $"state={state.longName ?? state.name ?? string.Empty},"
                            + $"action={index},table={action.updateTableIdx},"
                            + $"rate={action.updateRate},buckets="
                            + $"{action.buckets?.Length ?? -1},"
                            + $"updater={DescribeType(action.updater?.GetType())},"
                            + $"duplicate={actions.ContainsKey(action.updateTableIdx)}";
                        return false;
                    }
                    string stateName =
                        state.longName ?? state.name ?? string.Empty;
                    actions.Add(
                        action.updateTableIdx,
                        new StateAction(
                            action.updateTableIdx,
                            action.updateRate,
                            action.updater,
                            action.buckets,
                            $"{machineDomain}|{stateName}|"
                            + $"{index:D4}|{action.updateTableIdx:D6}|"
                            + $"{action.updateRate}"));
                }
            }
            failure = string.Empty;
            return true;
        }

        private static bool TryPlanOwnedStateCursors(
            StateMachine.BaseState state,
            string ownerKey,
            string machineDomain,
            ICollection<StateCursorMutation> mutations)
        {
            if (state?.updateActions == null)
                return true;
            for (int index = 0;
                 index < state.updateActions.Count;
                 index++)
            {
                StateMachine.UpdateAction action =
                    state.updateActions[index];
                if (!IsDeterministicUpdateRate(action.updateRate))
                    continue;
                if (action.buckets == null || action.buckets.Length == 0)
                    return false;
                string stateName =
                    state.longName ?? state.name ?? string.Empty;
                StateMachine.UpdateAction updated = action;
                updated.nextBucketIdx = CanonicalOwnedBucketIndex(
                    ownerKey,
                    $"{machineDomain}|{stateName}|{index:D4}|"
                    + $"{action.updateTableIdx:D6}|{action.updateRate}",
                    action.buckets.Length);
                mutations.Add(new StateCursorMutation(
                    $"admission|{machineDomain}|{stateName}|"
                    + $"{index:D6}|{action.updateTableIdx:D6}|"
                    + $"{action.updateRate}",
                    state, index, action, updated));
            }
            return true;
        }

        private static bool ApplyOwnedStateCursors(
            IReadOnlyList<StateCursorMutation> mutations,
            string failureStage)
        {
            CursorMutationOperation[] operations =
                BuildOwnedStateCursorOperations(mutations);
            if (TryApplyCursorMutations(
                    operations,
                    out string failure,
                    out bool rollbackSucceeded))
                return true;
            return RecordCursorMutationFailure(
                failureStage, failure, rollbackSucceeded, true);
        }

        private static CursorMutationOperation[]
            BuildOwnedStateCursorOperations(
                IEnumerable<StateCursorMutation> mutations)
        {
            return (mutations ?? Array.Empty<StateCursorMutation>())
                .Select(mutation =>
                new CursorMutationOperation(
                    mutation.StableKey,
                    () => mutation.State.updateActions[mutation.Index] =
                        mutation.Updated,
                    () => mutation.State.updateActions[mutation.Index] =
                        mutation.Original))
                .ToArray();
        }

        private static bool TryApplyCursorMutations(
            IEnumerable<CursorMutationOperation> mutations,
            out string failure,
            out bool rollbackSucceeded)
        {
            failure = string.Empty;
            rollbackSucceeded = true;
            CursorMutationOperation[] ordered = (mutations
                    ?? Array.Empty<CursorMutationOperation>())
                .OrderBy(
                    mutation => mutation.StableKey,
                    StringComparer.Ordinal)
                .ToArray();
            int attempted = -1;
            try
            {
                for (attempted = 0;
                     attempted < ordered.Length;
                     attempted++)
                    ordered[attempted].Apply();
                return true;
            }
            catch (Exception error)
            {
                var rollbackErrors = new List<string>();
                for (int index = Math.Min(
                         attempted, ordered.Length - 1);
                     index >= 0;
                     index--)
                {
                    try
                    {
                        ordered[index].Rollback();
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add(
                            $"key={StructuredValue(
                                ordered[index].StableKey)},"
                            + $"type={StructuredValue(DescribeType(
                                rollbackError.GetType()))},"
                            + $"message={StructuredValue(
                                rollbackError.Message)}");
                    }
                }
                rollbackSucceeded = rollbackErrors.Count == 0;
                failure =
                    $"planIndex={attempted},"
                    + $"stableKey={StructuredValue(
                        attempted >= 0 && attempted < ordered.Length
                            ? ordered[attempted].StableKey
                            : string.Empty)},"
                    + $"operationErrorType={StructuredValue(
                        DescribeType(error.GetType()))},"
                    + $"operationError={StructuredValue(error.Message)},"
                    + $"rollbackSucceeded="
                    + $"{rollbackSucceeded.ToString().ToLowerInvariant()},"
                    + $"rollbackErrors={StructuredValue(
                        rollbackErrors.Count == 0
                            ? "none"
                            : string.Join("|", rollbackErrors))}";
                return false;
            }
        }

        private static bool RecordCursorMutationFailure(
            string stage,
            string failure,
            bool rollbackSucceeded,
            bool log)
        {
            RecoveryRequired = !rollbackSucceeded;
            LastFailure =
                $"stage={stage};{failure};"
                + $"recoveryRequired="
                + $"{RecoveryRequired.ToString().ToLowerInvariant()}";
            if (log)
                ProductionLog.LogError(
                    "[DeterministicSimBucketPhase] Could not commit cursor "
                    + "transaction: " + LastFailure);
            return false;
        }

        private static StateMachine.BaseState[] CollectStates(
            StateMachine machine)
        {
            var states = new HashSet<StateMachine.BaseState>(
                ReferenceEqualityComparer<StateMachine.BaseState>.Instance);
            if (machine == null)
                return Array.Empty<StateMachine.BaseState>();
            CollectStateGraph(machine?.GetDefaultState(), states);
            for (Type type = machine.GetType();
                 type != null && typeof(StateMachine).IsAssignableFrom(type);
                 type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(
                             BindingFlags.Instance
                             | BindingFlags.Public
                             | BindingFlags.NonPublic
                             | BindingFlags.DeclaredOnly))
                {
                    if (typeof(StateMachine.BaseState).IsAssignableFrom(
                            field.FieldType)
                        && field.GetValue(machine) is
                            StateMachine.BaseState state)
                        CollectStateGraph(state, states);
                    else if (string.Equals(
                                 field.Name, "states",
                                 StringComparison.Ordinal)
                             && field.GetValue(machine) is IEnumerable
                                 registeredStates)
                    {
                        foreach (object value in registeredStates)
                            if (value is StateMachine.BaseState registeredState)
                                CollectStateGraph(registeredState, states);
                    }
                }
            }
            return states.ToArray();
        }

        private static void CollectStateGraph(
            StateMachine.BaseState state,
            ISet<StateMachine.BaseState> states)
        {
            if (state == null || !states.Add(state))
                return;
            CollectStateGraph(state.defaultState, states);
            CollectStateGraph(state.parent, states);
            if (state.branch == null)
                return;
            foreach (StateMachine.BaseState branch in state.branch)
                CollectStateGraph(branch, states);
        }

        private static bool TryGetOwnerKey(
            StateMachine.Instance instance,
            out string ownerKey,
            out bool deterministic,
            out string failure)
        {
            ownerKey = string.Empty;
            deterministic = false;
            failure = string.Empty;
            if (instance == null)
            {
                failure = "state.instance_null";
                return false;
            }
            GameObject gameObject = instance?.gameObject;
            if (!TryGetOwnerKey(
                    gameObject,
                    out string rootKey,
                    out deterministic,
                    out failure))
                return false;
            if (!deterministic)
                return true;
            StateMachineController[] controllers =
                gameObject.GetComponents<StateMachineController>();
            int owningControllerCount = 0;
            foreach (StateMachineController controller in controllers)
                if (controller.HasStateMachineInstance(instance))
                    owningControllerCount++;
            if (owningControllerCount != 1)
            {
                failure =
                    $"state.controller_count:{owningControllerCount}";
                return false;
            }
            object master = instance.GetMaster();
            string masterOwnerKey = rootKey;
            if (master is Component masterComponent)
            {
                if (!TryGetOwnerKey(
                        masterComponent,
                        out masterOwnerKey,
                        out bool masterDeterministic,
                        out string masterFailure))
                {
                    failure = "state.master_component:" + masterFailure;
                    return false;
                }
                if (!masterDeterministic)
                {
                    failure = "state.master_component_not_deterministic";
                    return false;
                }
            }
            string suffix = instance.serializationSuffix ?? string.Empty;
            if (!TryCanonicalStateMachineIdentity(
                    instance.GetType().FullName ?? instance.GetType().Name,
                    suffix,
                    out string stateMachineIdentity))
            {
                failure = "state.identity_invalid";
                return false;
            }
            int identityMatches = 0;
            foreach (StateMachineController controller in controllers)
            {
                foreach (StateMachine.Instance candidate in controller)
                {
                    if (candidate == null
                        || !ReferenceEquals(candidate.GetMaster(), master)
                        || !TryCanonicalStateMachineIdentity(
                            candidate.GetType().FullName
                            ?? candidate.GetType().Name,
                        candidate.serializationSuffix
                        ?? string.Empty,
                        out string candidateIdentity)
                    || !string.Equals(
                        candidateIdentity,
                        stateMachineIdentity,
                        StringComparison.Ordinal))
                        continue;
                    identityMatches++;
                }
            }
            if (identityMatches != 1)
            {
                failure =
                    $"state.master_identity_count:{identityMatches}";
                return false;
            }
            if (TryCanonicalStateMachineOwnerIdentity(
                    masterOwnerKey,
                    instance.GetType().FullName ?? instance.GetType().Name,
                    suffix,
                    out ownerKey))
                return true;
            failure = "state.owner_identity_invalid";
            return false;
        }

        private static bool TryGetOwnerKey(
            Component component,
            out string ownerKey,
            out bool deterministic,
            out string failure)
        {
            ownerKey = string.Empty;
            deterministic = false;
            failure = string.Empty;
            if (component == null)
            {
                failure = "component.null";
                return false;
            }
            if (!TryGetOwnerKey(
                    component.gameObject,
                    out string rootKey,
                    out deterministic,
                    out failure))
                return false;
            if (!deterministic)
                return true;
            Type componentType = component.GetType();
            Component[] peers =
                component.gameObject.GetComponents(componentType);
            // Unity preserves component sequence in prefab and save
            // serialization. The same-type slot is therefore structural
            // identity, not the process-local scheduler registration order.
            int componentOrdinal = -1;
            int exactOrdinal = 0;
            int referenceMatches = 0;
            foreach (Component peer in peers)
            {
                if (peer == null || peer.GetType() != componentType)
                    continue;
                if (ReferenceEquals(peer, component))
                {
                    componentOrdinal = exactOrdinal;
                    referenceMatches++;
                }
                exactOrdinal++;
            }
            if (referenceMatches != 1 || componentOrdinal < 0)
            {
                failure =
                    $"component.slot_unavailable:type="
                    + $"{DescribeType(componentType)},"
                    + $"matches={referenceMatches},peers={exactOrdinal}";
                return false;
            }
            if (!TryCanonicalComponentIdentity(
                    componentType.FullName ?? componentType.Name,
                    componentOrdinal,
                    out string componentIdentity))
            {
                failure = "component.identity_invalid";
                return false;
            }
            ownerKey =
                $"{rootKey}|component|"
                + componentIdentity;
            return true;
        }

        private static bool TryGetOwnerKey(
            GameObject gameObject,
            out string ownerKey,
            out bool deterministic,
            out string failure)
        {
            ownerKey = string.Empty;
            deterministic = false;
            failure = string.Empty;
            if (gameObject == null || gameObject.IsNullOrDestroyed())
            {
                failure = "root.game_object_unavailable";
                return false;
            }
            SaveLoadRoot root =
                gameObject.GetComponentInParent<SaveLoadRoot>();
            if (root == null
            || !DeterministicEntityRegistry.IsLiveGameplayRoot(root))
                return true;
            deterministic = true;
            NetworkIdentity identity =
                root.gameObject.GetComponent<NetworkIdentity>();
            if (identity == null)
            {
                failure = "root.identity_missing";
                return false;
            }
            if (identity.NetId == 0)
            {
                failure = "root.net_id_zero";
                return false;
            }
            if (!NetworkIdentityRegistry.IsRegistered(
                    identity, identity.NetId))
            {
                failure = "root.not_registered";
                return false;
            }
            if (identity.LifecycleRevision == 0)
            {
                failure = "root.lifecycle_zero";
                return false;
            }
            if (NetworkIdentityRegistry.IsLifecycleTombstoned(
                    identity.NetId))
            {
                failure = "root.lifecycle_tombstoned";
                return false;
            }
            ulong registryLifecycle =
                NetworkIdentityRegistry.GetLastLifecycleRevision(
                    identity.NetId);
            if (registryLifecycle != identity.LifecycleRevision)
            {
                failure =
                    $"root.lifecycle_mismatch:identity="
                    + $"{identity.LifecycleRevision},registry="
                    + $"{registryLifecycle}";
                return false;
            }
            if (!TryGetRelativePath(
                    root.transform,
                    gameObject.transform,
                    out string path))
            {
                failure = "root.relative_path_ambiguous";
                return false;
            }
            string stableRootKey =
                DeterministicEntityRegistry.CreateStableKey(root);
            if (string.IsNullOrEmpty(stableRootKey))
            {
                failure = "root.stable_key_invalid";
                return false;
            }
            ownerKey =
                $"{unchecked((uint)identity.NetId):x8}:"
            + $"{identity.LifecycleRevision:x16}:"
            + $"{stableRootKey}|{path}";
            return true;
        }

        private static bool TryGetRelativePath(
            Transform root, Transform value, out string path)
        {
            path = string.Empty;
            if (root == null || value == null)
                return false;
            var segments = new List<string>();
            for (Transform current = value;
                 current != null && !ReferenceEquals(current, root);
                 current = current.parent)
            {
                if (current.parent == null)
                    return false;
                KPrefabID prefab =
                    current.gameObject.GetComponent<KPrefabID>();
                var siblings =
                    new List<KeyValuePair<string, string>>(
                        current.parent.childCount);
                for (int index = 0;
                     index < current.parent.childCount;
                     index++)
                {
                    Transform sibling = current.parent.GetChild(index);
                    KPrefabID siblingPrefab =
                        sibling.gameObject.GetComponent<KPrefabID>();
                    siblings.Add(new KeyValuePair<string, string>(
                        siblingPrefab?.PrefabTag.ToString()
                        ?? string.Empty,
                        sibling.gameObject.name));
                }
                if (!TrySelectUniqueChildPathSegment(
                        prefab?.PrefabTag.ToString() ?? string.Empty,
                        current.gameObject.name,
                        siblings,
                        out string segment))
                    return false;
                segments.Add(segment);
            }
            segments.Reverse();
            path = segments.Count == 0
                ? "."
                : string.Join("/", segments);
            return true;
        }

        internal static bool TryCanonicalChildPathSegment(
            string prefabTag,
            string childName,
            out string segment)
        {
            segment = string.Empty;
            if (string.IsNullOrEmpty(childName))
                return false;
            segment = $"tag={CanonicalTextToken(prefabTag)};"
                      + $"name={CanonicalTextToken(childName)}";
            return true;
        }

        internal static bool TrySelectUniqueChildPathSegment(
            string prefabTag,
            string childName,
            IEnumerable<KeyValuePair<string, string>> siblings,
            out string segment)
        {
            segment = string.Empty;
            if (siblings == null
                || !TryCanonicalChildPathSegment(
                    prefabTag, childName, out string candidate))
                return false;
            int matches = 0;
            foreach (KeyValuePair<string, string> sibling in siblings)
            {
                if (!TryCanonicalChildPathSegment(
                        sibling.Key,
                        sibling.Value,
                        out string siblingSegment)
                    || !string.Equals(
                        siblingSegment,
                        candidate,
                        StringComparison.Ordinal))
                    continue;
                matches++;
                if (matches > 1)
                    return false;
            }
            if (matches != 1)
                return false;
            segment = candidate;
            return true;
        }

        internal static bool TryCanonicalStateMachineIdentity(
            string stateMachineType,
            string serializationSuffix,
            out string identity)
        {
            identity = string.Empty;
            if (string.IsNullOrEmpty(stateMachineType))
                return false;
            identity = $"{CanonicalTextToken(stateMachineType)}|"
                       + CanonicalTextToken(
                           serializationSuffix ?? string.Empty);
            return true;
        }

        internal static bool TryCanonicalComponentIdentity(
            string componentType,
            int sameTypeOrdinal,
            out string identity)
        {
            identity = string.Empty;
            if (string.IsNullOrEmpty(componentType) || sameTypeOrdinal < 0)
                return false;
            identity =
                $"{CanonicalTextToken(componentType)}|"
                + $"{sameTypeOrdinal:D6}";
            return true;
        }

        internal static bool TryCanonicalStateMachineOwnerIdentity(
            string masterOwnerKey,
            string stateMachineType,
            string serializationSuffix,
            out string ownerIdentity)
        {
            ownerIdentity = string.Empty;
            if (string.IsNullOrEmpty(masterOwnerKey)
                || !TryCanonicalStateMachineIdentity(
                    stateMachineType,
                    serializationSuffix,
                    out string stateMachineIdentity))
                return false;
            ownerIdentity =
                $"{masterOwnerKey}|state-machine|{stateMachineIdentity}";
            return true;
        }

        private static string CanonicalTextToken(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            return $"{bytes.Length}:"
                   + Convert.ToBase64String(bytes);
        }

        private static string MakeBucketId(Type updaterType, UpdateRate rate)
            => $"{updaterType.Name} {rate}";

        internal static bool IsDeterministicUpdateRate(UpdateRate rate)
            => (int)rate >= (int)UpdateRate.SIM_EVERY_TICK
               && (int)rate <= (int)UpdateRate.SIM_4000ms;

        private static bool Fail(string stage, string details)
        {
            LastFailure =
                $"stage={stage};{details ?? string.Empty}";
            ProductionLog.LogError(
                "[DeterministicSimBucketPhase] Could not canonicalize "
                + "owned load-balanced registrations: " + LastFailure);
            return false;
        }

        private static bool FailRecoveryRequired(string caller)
        {
            if (LastFailure.StartsWith(
                    "stage=rebalance.recovery_required;",
                    StringComparison.Ordinal))
                return false;
            string previous = LastFailure;
            return Fail(
                "rebalance.recovery_required",
                $"caller={StructuredValue(caller)},"
                + "recoveryRequired=true,"
                + $"previousFailure={StructuredValue(previous)}");
        }

        private static string StructuredValue(string value)
            => (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace(";", "\\;")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("|", "\\|");

        private static string DescribeStateMachine(
            StateMachine.Instance instance)
            => instance == null
                ? "null"
                : $"{DescribeType(instance.GetType())}@"
                  + $"{DescribeGameObject(instance.gameObject)}";

        private static string DescribeComponent(Component component)
            => component == null
                ? "null"
                : $"{DescribeType(component.GetType())}@"
                  + $"{DescribeGameObject(component.gameObject)}";

        private static string DescribeGameObject(GameObject gameObject)
        {
            if (gameObject == null || gameObject.IsNullOrDestroyed())
                return "destroyed";
            SaveLoadRoot root =
                gameObject.GetComponentInParent<SaveLoadRoot>();
            NetworkIdentity identity =
                root?.gameObject.GetComponent<NetworkIdentity>();
            return $"name={gameObject.name},root={root?.gameObject.name ?? "none"},"
                   + $"netId={identity?.NetId ?? 0},"
                   + $"registered={identity != null && identity.NetId != 0
                      && NetworkIdentityRegistry.IsRegistered(
                          identity, identity.NetId)}";
        }

        private static string DescribeBucket(
            StateMachineUpdater.BaseUpdateBucket bucket)
            => bucket == null
                ? "null"
                : $"{DescribeType(bucket.GetType())}:"
                  + $"{bucket.name ?? string.Empty}:frame={bucket.frame}";

        private static string DescribeType(Type type)
            => type?.FullName ?? type?.Name ?? "null";

        private static ulong Mix(ulong hash, ulong value)
            => ((hash ^ value) * 1099511628211UL) is 0
                ? 1UL
                : (hash ^ value) * 1099511628211UL;

        private static ulong RotateLeft(ulong value, int count)
            => count == 0
                ? value
                : value << count | value >> 64 - count;
    }
}
