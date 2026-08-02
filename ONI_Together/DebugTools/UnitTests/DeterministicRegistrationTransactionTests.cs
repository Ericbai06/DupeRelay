using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class DeterministicRegistrationTransactionTests
    {
        [UnitTest(
            name: "Registration rebalance commits in stable whole-class order",
            category: "Determinism")]
        public static UnitTestResult RebalanceCommitsInStableOrder()
        {
            var fixture = new TransactionFixture();
            try
            {
                bool committed =
                    DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("c", "a", "b"));
                string[] expected =
                {
                    "free-current:a",
                    "free-current:b",
                    "free-current:c",
                    "add-target:a",
                    "apply-target:a",
                    "add-target:b",
                    "apply-target:b",
                    "add-target:c",
                    "apply-target:c",
                };
                bool stableOrder = fixture.Trace.SequenceEqual(expected);
                bool exactCommit = fixture.IsCommitted();
                bool clean =
                    !DeterministicLoadBalancedRegistration.RecoveryRequired
                    && string.IsNullOrEmpty(
                        DeterministicLoadBalancedRegistration.LastFailure);

                return committed && stableOrder && exactCommit && clean
                    ? UnitTestResult.Pass(
                        "All originals are freed first, then target adds and handle commits follow canonical stable-key order")
                    : UnitTestResult.Fail(
                        $"Transaction commit drifted: committed={committed},"
                        + $"order={stableOrder},exact={exactCommit},"
                        + $"clean={clean},trace="
                        + $"{string.Join(",", fixture.Trace)},failure="
                        + DeterministicLoadBalancedRegistration.LastFailure);
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "Registration Free failure restores membership then requires recovery",
            category: "Determinism")]
        public static UnitTestResult FreeFailureRestoresOriginalRegistrations()
        {
            return ExpectRecoveredFailure(
                "free-current",
                "b",
                returnNull: false,
                expectedPhase: "free");
        }

        [UnitTest(
            name: "Registration Nth Add failure restores membership then requires recovery",
            category: "Determinism")]
        public static UnitTestResult NthAddFailureRestoresOriginalRegistrations()
        {
            return ExpectRecoveredFailure(
                "add-target",
                "b",
                returnNull: false,
                expectedPhase: "add");
        }

        [UnitTest(
            name: "Registration null handle restores membership then requires recovery",
            category: "Determinism")]
        public static UnitTestResult NullHandleRestoresOriginalRegistrations()
        {
            return ExpectRecoveredFailure(
                "add-target",
                "b",
                returnNull: true,
                expectedPhase: "add");
        }

        [UnitTest(
            name: "Registration ApplyHandle failure restores membership then requires recovery",
            category: "Determinism")]
        public static UnitTestResult ApplyHandleFailureRestoresOriginalRegistrations()
        {
            return ExpectRecoveredFailure(
                "apply-target",
                "b",
                returnNull: false,
                expectedPhase: "apply_handle");
        }

        [UnitTest(
            name: "Registration plan validation failure remains retryable",
            category: "Determinism")]
        public static UnitTestResult ValidationFailureDoesNotLatchRecovery()
        {
            var fixture = new TransactionFixture();
            try
            {
                bool validationRejected =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("a", "a"));
                bool retryable =
                    !DeterministicLoadBalancedRegistration.RecoveryRequired
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "stage=rebalance.test_input;",
                            StringComparison.Ordinal)
                    && fixture.Trace.Count == 0;
                bool retryCommitted =
                    DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("c", "a", "b"));

                return validationRejected && retryable && retryCommitted
                       && fixture.IsCommitted()
                    ? UnitTestResult.Pass(
                        "Stable-key validation fails before native mutation and a corrected plan can retry immediately")
                    : UnitTestResult.Fail(
                        $"Validation gate drifted: rejected="
                        + $"{validationRejected},retryable={retryable},"
                        + $"retryCommitted={retryCommitted},"
                        + $"committed={fixture.IsCommitted()},failure="
                        + DeterministicLoadBalancedRegistration.LastFailure);
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "Registration rollback failures latch explicit recovery-required state",
            category: "Determinism")]
        public static UnitTestResult RollbackFailureRequiresRecovery()
        {
            var rollbackFaults = new[]
            {
                (Injected: "free-target", Diagnostic: "free_target"),
                (Injected: "restore-current", Diagnostic: "restore_current"),
                (Injected: "apply-current", Diagnostic: "apply_current_handle"),
            };
            var observations = new List<string>();
            try
            {
                foreach ((string rollbackFault, string diagnostic)
                         in rollbackFaults)
                {
                    DeterministicLoadBalancedRegistration
                        .ResetRegistrationTransactionForTests();
                    var fixture = new TransactionFixture
                    {
                        FailurePhase = "apply-target",
                        FailureKey = "b",
                        RollbackFailurePhase = rollbackFault,
                        RollbackFailureKey =
                            rollbackFault == "free-target" ? "b" : "a",
                    };
                    bool result =
                        DeterministicLoadBalancedRegistration
                            .ExecuteRegistrationTransactionForTests(
                                fixture.Operations("c", "a", "b"));
                    string failure =
                        DeterministicLoadBalancedRegistration.LastFailure;
                    bool latched =
                        DeterministicLoadBalancedRegistration.RecoveryRequired
                        && failure.Contains(
                            "stage=rebalance.transaction;",
                            StringComparison.Ordinal)
                        && failure.Contains(
                            "rollbackSucceeded=false",
                            StringComparison.Ordinal)
                        && failure.Contains(
                            "recoveryRequired=true",
                            StringComparison.Ordinal)
                        && failure.Contains(
                            $"phase={diagnostic}",
                            StringComparison.Ordinal);
                    bool retryRejected =
                        !DeterministicLoadBalancedRegistration
                            .ExecuteRegistrationTransactionForTests(
                                fixture.Operations("a"));
                    bool retryIsRecoveryGate =
                        DeterministicLoadBalancedRegistration.LastFailure
                            .Contains(
                                "stage=rebalance.recovery_required;",
                                StringComparison.Ordinal);
                    observations.Add(
                        $"{rollbackFault}:result={result},latched={latched},"
                        + $"retry={retryRejected && retryIsRecoveryGate}");
                    if (result || !latched || !retryRejected
                        || !retryIsRecoveryGate)
                        return UnitTestResult.Fail(
                            "Rollback failure did not fail closed: "
                            + string.Join("|", observations));
                }

                return UnitTestResult.Pass(
                    "Rollback Free, restore Add, and restored-handle Apply failures all expose recoveryRequired and reject blind retry");
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "Registration recovery latch clears only after world cleanup",
            category: "Determinism")]
        public static UnitTestResult RecoveryLatchRequiresWorldCleanup()
        {
            try
            {
                var fixture = new TransactionFixture
                {
                    FailurePhase = "apply-target",
                    FailureKey = "b",
                    RollbackFailurePhase = "free-target",
                    RollbackFailureKey = "b",
                };
                bool failed =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("c", "a", "b"));
                bool initiallyLatched =
                    DeterministicLoadBalancedRegistration.RecoveryRequired;

                DeterministicLoadBalancedRegistration.Clear();
                bool normalClearPreserved =
                    DeterministicLoadBalancedRegistration.RecoveryRequired;
                bool retryRejected =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("a"));

                DeterministicLoadBalancedRegistration
                    .ClearRecoveryAfterWorldCleanup();
                bool worldCleanupCleared =
                    !DeterministicLoadBalancedRegistration.RecoveryRequired
                    && string.IsNullOrEmpty(
                        DeterministicLoadBalancedRegistration.LastFailure);

                return failed && initiallyLatched && normalClearPreserved
                       && retryRejected && worldCleanupCleared
                    ? UnitTestResult.Pass(
                        "Ordinary registration/session reset preserves the recovery latch; explicit completed-world cleanup alone clears it")
                    : UnitTestResult.Fail(
                        $"Recovery lifecycle drifted: failed={failed},"
                        + $"latched={initiallyLatched},"
                        + $"normalClear={normalClearPreserved},"
                        + $"retry={retryRejected},"
                        + $"worldCleanup={worldCleanupCleared}");
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "Cursor mutations validate first and roll back in stable order",
            category: "Determinism")]
        public static UnitTestResult CursorMutationsAreTransactional()
        {
            try
            {
                var values = new Dictionary<string, int>(
                    StringComparer.Ordinal)
                {
                    ["a"] = 0,
                    ["b"] = 0,
                    ["c"] = 0,
                };
                var trace = new List<string>();
                var operations = new[] { "c", "a", "b" }
                    .Select(key =>
                        new DeterministicLoadBalancedRegistration
                            .CursorMutationOperationForTests(
                                key,
                                () =>
                                {
                                    trace.Add($"apply:{key}");
                                    values[key] = 1;
                                    if (key == "b")
                                        throw new InjectedFailureException(
                                            "cursor apply b");
                                },
                                () =>
                                {
                                    trace.Add($"rollback:{key}");
                                    values[key] = 0;
                                }))
                    .ToArray();
                bool failed =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteCursorMutationTransactionForTests(operations);
                string[] expected =
                {
                    "apply:a",
                    "apply:b",
                    "rollback:b",
                    "rollback:a",
                };
                bool stable = trace.SequenceEqual(expected);
                bool restored = values.Values.All(value => value == 0);
                bool cleanLatch =
                    !DeterministicLoadBalancedRegistration.RecoveryRequired;
                bool structured =
                    DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "stage=cursor.test_transaction;",
                            StringComparison.Ordinal)
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "stableKey=b",
                            StringComparison.Ordinal)
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "rollbackSucceeded=true",
                            StringComparison.Ordinal);

                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
                values["a"] = 0;
                values["b"] = 0;
                trace.Clear();
                var rollbackFailure = new[]
                {
                    new DeterministicLoadBalancedRegistration
                        .CursorMutationOperationForTests(
                            "a",
                            () => values["a"] = 1,
                            () => throw new InjectedFailureException(
                                "cursor rollback a")),
                    new DeterministicLoadBalancedRegistration
                        .CursorMutationOperationForTests(
                            "b",
                            () =>
                            {
                                values["b"] = 1;
                                throw new InjectedFailureException(
                                    "cursor apply b");
                            },
                            () => values["b"] = 0),
                };
                bool rollbackFailed =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteCursorMutationTransactionForTests(
                            rollbackFailure);
                bool recoveryRequired =
                    DeterministicLoadBalancedRegistration.RecoveryRequired
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "rollbackSucceeded=false",
                            StringComparison.Ordinal)
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "recoveryRequired=true",
                            StringComparison.Ordinal);

                return failed && stable && restored && cleanLatch
                       && structured && rollbackFailed && recoveryRequired
                    ? UnitTestResult.Pass(
                        "Cursor apply order is canonical, apply faults restore every attempted mutation, and rollback faults latch recovery")
                    : UnitTestResult.Fail(
                        $"Cursor transaction drifted: failed={failed},"
                        + $"stable={stable},restored={restored},"
                        + $"clean={cleanLatch},structured={structured},"
                        + $"rollbackFailed={rollbackFailed},"
                        + $"recovery={recoveryRequired},trace="
                        + string.Join(",", trace));
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "Scheduler admission token survives native Add boundary",
            category: "Determinism")]
        public static UnitTestResult SchedulerAdmissionTokenRestoresCursor()
        {
            try
            {
                var values = new Dictionary<string, int>(
                    StringComparer.Ordinal)
                {
                    ["a"] = 0,
                    ["b"] = 0,
                    ["c"] = 0,
                };
                var trace = new List<string>();
                DeterministicLoadBalancedRegistration
                    .CursorMutationOperationForTests Operation(string key)
                    => new(
                        key,
                        () =>
                        {
                            trace.Add($"apply:{key}");
                            values[key] = 1;
                        },
                        () =>
                        {
                            trace.Add($"rollback:{key}");
                            values[key] = 0;
                        });
                bool prepared =
                    DeterministicLoadBalancedRegistration
                        .TryPrepareCursorAdmissionForTests(
                            new[]
                            {
                                Operation("c"),
                                Operation("a"),
                                Operation("b"),
                            },
                            out DeterministicLoadBalancedRegistration
                                .SchedulerAdmissionToken rollbackToken);
                bool staged =
                    prepared && values.Values.All(value => value == 1);
                bool rolledBack =
                    DeterministicLoadBalancedRegistration
                        .RollbackSchedulerAdmission(rollbackToken);
                string[] expected =
                {
                    "apply:a",
                    "apply:b",
                    "apply:c",
                    "rollback:c",
                    "rollback:b",
                    "rollback:a",
                };
                bool restored =
                    rolledBack
                    && values.Values.All(value => value == 0)
                    && trace.SequenceEqual(expected);

                trace.Clear();
                bool preparedCommit =
                    DeterministicLoadBalancedRegistration
                        .TryPrepareCursorAdmissionForTests(
                            new[] { Operation("b"), Operation("a") },
                            out DeterministicLoadBalancedRegistration
                                .SchedulerAdmissionToken commitToken);
                DeterministicLoadBalancedRegistration
                    .CommitSchedulerAdmission(commitToken);
                bool committedTokenCannotRollback =
                    DeterministicLoadBalancedRegistration
                        .RollbackSchedulerAdmission(commitToken)
                    && values["a"] == 1
                    && values["b"] == 1
                    && trace.SequenceEqual(
                        new[] { "apply:a", "apply:b" });

                return staged && restored && preparedCommit
                       && committedTokenCannotRollback
                    ? UnitTestResult.Pass(
                        "Prepared scheduler cursors remain rollback-capable until native Add commits, then the token becomes inert")
                    : UnitTestResult.Fail(
                        $"Scheduler admission token drifted: prepared="
                        + $"{prepared},staged={staged},rolledBack="
                        + $"{rolledBack},restored={restored},commit="
                        + $"{preparedCommit},inert="
                        + $"{committedTokenCannotRollback},trace="
                        + string.Join(",", trace));
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        [UnitTest(
            name: "State-machine admission token survives native Restore boundary",
            category: "Determinism")]
        public static UnitTestResult StateMachineAdmissionTokenRestoresCursor()
        {
            try
            {
                var values = new Dictionary<string, int>(
                    StringComparer.Ordinal)
                {
                    ["a"] = 0,
                    ["b"] = 0,
                };
                var trace = new List<string>();
                DeterministicLoadBalancedRegistration
                    .CursorMutationOperationForTests Operation(string key)
                    => new(
                        key,
                        () =>
                        {
                            trace.Add($"apply:{key}");
                            values[key] = 1;
                        },
                        () =>
                        {
                            trace.Add($"rollback:{key}");
                            values[key] = 0;
                        });

                bool prepared =
                    DeterministicLoadBalancedRegistration
                        .TryPrepareStateCursorAdmissionForTests(
                            new[] { Operation("b"), Operation("a") },
                            out DeterministicLoadBalancedRegistration
                                .StateMachineAdmissionToken rollbackToken);
                bool rolledBack =
                    DeterministicLoadBalancedRegistration
                        .RollbackStateMachineAdmission(rollbackToken);
                bool restored =
                    prepared && rolledBack
                    && values.Values.All(value => value == 0)
                    && trace.SequenceEqual(
                        new[]
                        {
                            "apply:a",
                            "apply:b",
                            "rollback:b",
                            "rollback:a",
                        });

                trace.Clear();
                bool preparedCommit =
                    DeterministicLoadBalancedRegistration
                        .TryPrepareStateCursorAdmissionForTests(
                            new[] { Operation("b"), Operation("a") },
                            out DeterministicLoadBalancedRegistration
                                .StateMachineAdmissionToken commitToken);
                DeterministicLoadBalancedRegistration
                    .CommitStateMachineAdmission(commitToken);
                bool committedTokenCannotRollback =
                    DeterministicLoadBalancedRegistration
                        .RollbackStateMachineAdmission(commitToken)
                    && values.Values.All(value => value == 1)
                    && trace.SequenceEqual(
                        new[] { "apply:a", "apply:b" });

                return restored && preparedCommit
                       && committedTokenCannotRollback
                    ? UnitTestResult.Pass(
                        "Prepared state-machine cursors remain rollback-capable until native Restore commits, then the token becomes inert")
                    : UnitTestResult.Fail(
                        $"State admission token drifted: prepared="
                        + $"{prepared},rolledBack={rolledBack},"
                        + $"restored={restored},commit={preparedCommit},"
                        + $"inert={committedTokenCannotRollback},trace="
                        + string.Join(",", trace));
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        private static UnitTestResult ExpectRecoveredFailure(
            string failurePhase,
            string failureKey,
            bool returnNull,
            string expectedPhase)
        {
            var fixture = new TransactionFixture
            {
                FailurePhase = failurePhase,
                FailureKey = failureKey,
                ReturnNull = returnNull,
            };
            try
            {
                bool result =
                    DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("c", "a", "b"));
                string failure =
                    DeterministicLoadBalancedRegistration.LastFailure;
                bool structured =
                    failure.Contains(
                        "stage=rebalance.transaction;",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        $"phase={expectedPhase};",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        "stableKey=b;",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        "rollbackSucceeded=true",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        "nativeMutationAttempted=true",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        "recoveryRequired=true",
                        StringComparison.Ordinal)
                    && failure.Contains(
                        "recoveryReason=native_registration_order_unproven",
                        StringComparison.Ordinal);
                bool restored = fixture.IsRestored();
                bool exactCount = fixture.NativeRegistrationCount == 3;
                bool stickyLatch =
                    DeterministicLoadBalancedRegistration.RecoveryRequired;
                bool retryRejected =
                    !DeterministicLoadBalancedRegistration
                        .ExecuteRegistrationTransactionForTests(
                            fixture.Operations("a"))
                    && DeterministicLoadBalancedRegistration.LastFailure
                        .Contains(
                            "stage=rebalance.recovery_required;",
                            StringComparison.Ordinal);

                return !result && structured && restored && exactCount
                       && stickyLatch && retryRejected
                    ? UnitTestResult.Pass(
                        $"{failurePhase} failure best-effort restored membership and handles, then latched world-cleanup recovery because compacted entry order is unprovable")
                    : UnitTestResult.Fail(
                        $"{failurePhase} rollback drifted: result={result},"
                        + $"structured={structured},restored={restored},"
                        + $"count={fixture.NativeRegistrationCount},"
                        + $"latch={stickyLatch},retry={retryRejected},"
                        + $"failure={failure},trace="
                        + string.Join(",", fixture.Trace));
            }
            finally
            {
                DeterministicLoadBalancedRegistration
                    .ResetRegistrationTransactionForTests();
            }
        }

        private sealed class TransactionFixture
        {
            private readonly Dictionary<string, NativeHandle> _native =
                new(StringComparer.Ordinal);
            private readonly Dictionary<string, NativeHandle> _external =
                new(StringComparer.Ordinal);
            private int _nextHandleId;

            internal string FailurePhase;
            internal string FailureKey;
            internal bool ReturnNull;
            internal string RollbackFailurePhase;
            internal string RollbackFailureKey;
            internal List<string> Trace { get; } = new();
            internal int NativeRegistrationCount => _native.Count;

            internal TransactionFixture()
            {
                foreach (string key in new[] { "a", "b", "c" })
                {
                    NativeHandle handle = Add(key, CurrentBucket(key));
                    _external.Add(key, handle);
                }
                Trace.Clear();
            }

            internal IEnumerable<
                    DeterministicLoadBalancedRegistration
                        .RegistrationTransactionOperationForTests>
                Operations(params string[] keys)
            {
                foreach (string key in keys)
                {
                    string captured = key;
                    NativeHandle original = _external[captured];
                    yield return new DeterministicLoadBalancedRegistration
                        .RegistrationTransactionOperationForTests(
                            captured,
                            () =>
                            {
                                ThrowIfPrimary("free-current", captured);
                                Free(
                                    captured,
                                    original,
                                    "free-current");
                            },
                            () =>
                            {
                                if (ReturnNull
                                    && IsPrimary("add-target", captured))
                                {
                                    Trace.Add($"add-target-null:{captured}");
                                    return null;
                                }
                                ThrowIfPrimary("add-target", captured);
                                return AddWithTrace(
                                    captured,
                                    TargetBucket(captured),
                                    "add-target");
                            },
                            handle =>
                            {
                                ThrowIfPrimary("apply-target", captured);
                                Apply(
                                    captured,
                                    (NativeHandle)handle,
                                    "apply-target");
                            },
                            handle =>
                            {
                                ThrowIfRollback("free-target", captured);
                                Free(
                                    captured,
                                    (NativeHandle)handle,
                                    "free-target");
                            },
                            () =>
                            {
                                ThrowIfRollback(
                                    "restore-current", captured);
                                return AddWithTrace(
                                    captured,
                                    CurrentBucket(captured),
                                    "restore-current");
                            },
                            handle =>
                            {
                                ThrowIfRollback(
                                    "apply-current", captured);
                                Apply(
                                    captured,
                                    (NativeHandle)handle,
                                    "apply-current");
                            });
                }
            }

            internal bool IsRestored()
                => HasExactBuckets(CurrentBucket);

            internal bool IsCommitted()
                => HasExactBuckets(TargetBucket);

            private bool HasExactBuckets(Func<string, string> expectedBucket)
            {
                if (_native.Count != 3 || _external.Count != 3)
                    return false;
                foreach (string key in new[] { "a", "b", "c" })
                {
                    if (!_native.TryGetValue(
                            key, out NativeHandle native)
                        || !_external.TryGetValue(
                            key, out NativeHandle external)
                        || !ReferenceEquals(native, external)
                        || !string.Equals(
                            native.Bucket,
                            expectedBucket(key),
                            StringComparison.Ordinal))
                        return false;
                }
                return true;
            }

            private NativeHandle AddWithTrace(
                string key,
                string bucket,
                string phase)
            {
                NativeHandle handle = Add(key, bucket);
                Trace.Add($"{phase}:{key}");
                return handle;
            }

            private NativeHandle Add(string key, string bucket)
            {
                if (_native.ContainsKey(key))
                    throw new InvalidOperationException(
                        $"duplicate registration {key}");
                var handle = new NativeHandle(
                    ++_nextHandleId, key, bucket);
                _native.Add(key, handle);
                return handle;
            }

            private void Free(
                string key,
                NativeHandle handle,
                string phase)
            {
                if (!_native.TryGetValue(key, out NativeHandle current)
                    || !ReferenceEquals(current, handle))
                    throw new InvalidOperationException(
                        $"invalid handle {key}:{handle?.Id ?? -1}");
                _native.Remove(key);
                Trace.Add($"{phase}:{key}");
            }

            private void Apply(
                string key,
                NativeHandle handle,
                string phase)
            {
                if (!_native.TryGetValue(key, out NativeHandle current)
                    || !ReferenceEquals(current, handle))
                    throw new InvalidOperationException(
                        $"cannot apply invalid handle {key}:{handle?.Id ?? -1}");
                _external[key] = handle;
                Trace.Add($"{phase}:{key}");
            }

            private bool IsPrimary(string phase, string key)
                => string.Equals(
                       FailurePhase, phase, StringComparison.Ordinal)
                   && string.Equals(
                       FailureKey, key, StringComparison.Ordinal);

            private void ThrowIfPrimary(string phase, string key)
            {
                if (IsPrimary(phase, key))
                    throw new InjectedFailureException(
                        $"primary {phase}:{key}");
            }

            private void ThrowIfRollback(string phase, string key)
            {
                if (string.Equals(
                        RollbackFailurePhase,
                        phase,
                        StringComparison.Ordinal)
                    && string.Equals(
                        RollbackFailureKey,
                        key,
                        StringComparison.Ordinal))
                    throw new InjectedFailureException(
                        $"rollback {phase}:{key}");
            }

            private static string CurrentBucket(string key)
                => $"current-{key}";

            private static string TargetBucket(string key)
                => $"target-{key}";
        }

        private sealed class NativeHandle
        {
            internal readonly int Id;
            internal readonly string Key;
            internal readonly string Bucket;

            internal NativeHandle(int id, string key, string bucket)
            {
                Id = id;
                Key = key;
                Bucket = bucket;
            }
        }

        private sealed class InjectedFailureException : Exception
        {
            internal InjectedFailureException(string message)
                : base(message)
            {
            }
        }
    }
}
