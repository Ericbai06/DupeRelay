using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Diagnostics;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
#if DEBUG
    internal sealed class SimBucketGroupDiagnostic
    {
        internal readonly int Index;
        internal readonly int SubTickCount;
        internal readonly int NextUpdateIndex;

        internal SimBucketGroupDiagnostic(
            int index, int subTickCount, int nextUpdateIndex)
        {
            Index = index;
            SubTickCount = subTickCount;
            NextUpdateIndex = nextUpdateIndex;
        }
    }

    internal sealed class SimBucketLayoutDiagnostic
    {
        internal readonly long Epoch;
        internal readonly long Tick;
        internal readonly ulong LayoutHash;
        internal readonly ulong DetailedLayoutHash;
        internal readonly bool MatchesOpinion;
        internal readonly ulong PhaseHash;
        internal readonly IReadOnlyList<SimBucketGroupDiagnostic> Groups;
        internal readonly LoadBalancedRegistrationDiagnostic Registrations;

        internal SimBucketLayoutDiagnostic(
            long epoch,
            long tick,
            ulong layoutHash,
            ulong detailedLayoutHash,
            ulong phaseHash,
            IReadOnlyList<SimBucketGroupDiagnostic> groups,
            LoadBalancedRegistrationDiagnostic registrations)
        {
            Epoch = epoch;
            Tick = tick;
            LayoutHash = layoutHash;
            DetailedLayoutHash = detailedLayoutHash;
            MatchesOpinion = layoutHash == detailedLayoutHash;
            PhaseHash = phaseHash;
            Groups = groups;
            Registrations = registrations;
        }
    }
#endif

    internal static class DeterministicSimBucketPhase
    {
        internal const int NativeSubTicksPerProtocolTick = 12;
        private static readonly FieldInfo SimBucketGroups =
            AccessTools.Field(typeof(StateMachineUpdater), "simBucketGroups");
        private static readonly FieldInfo NextUpdateIndex =
            AccessTools.Field(
                typeof(StateMachineUpdater.BucketGroup), "nextUpdateIndex");
        private static readonly FieldInfo NextBucketFrame =
            AccessTools.Field(
                typeof(StateMachineUpdater.BucketGroup), "nextBucketFrame");
        private static readonly FieldInfo BucketFrames =
            AccessTools.Field(
                typeof(StateMachineUpdater.BucketGroup), "bucketFrames");
        private const int RenderEveryTickRegistration = 1 << 0;
        private const int Render200MsRegistration = 1 << 1;
        private const int Render1000MsRegistration = 1 << 2;
        private const int SimEveryTickRegistration = 1 << 3;
        private const int Sim33MsRegistration = 1 << 4;
        private const int Sim200MsRegistration = 1 << 5;
        private const int Sim1000MsRegistration = 1 << 6;
        private const int Sim4000MsRegistration = 1 << 7;
        private static string _deterministicLifecycleRecoveryReason =
            string.Empty;
#if DEBUG
        private static Func<bool> _registrationCursorProviderForTests;
        private static Func<DeterministicRegistrationCommitment>
            _registrationCommitmentProviderForTests;
        private const int LayoutDiagnosticHistoryLimit = 64;
        private const int InitialDetailedOpinionBudget = 8;
        private const int MismatchPlanHistoryLimit = 128;
        private static readonly Dictionary<long, SimBucketLayoutDiagnostic>
            LayoutDiagnosticHistory = new();
        private static readonly Queue<long> LayoutDiagnosticOrder = new();
        private static SimBucketLayoutDiagnostic _lastLayoutDiagnostic;
        private static SimBucketLayoutDiagnostic _lastTerminalLayoutDiagnostic;
        private static long _diagnosticEpoch;
        private static long _lastDetailedTick = -1;
        private static ulong _lastCompactLayoutHash = 1;
        private static int _detailedOpinionBudget =
            InitialDetailedOpinionBudget;
#endif
        [ThreadStatic] private static long _cursorTick;
        [ThreadStatic] private static int _nextSubTickOrdinal;
        [ThreadStatic] private static bool _cursorInitialized;

        internal static int CanonicalBucketIndex(
            long tick, int subTickOrdinal, int count)
        {
            if (tick < 0 || subTickOrdinal < 0
                || subTickOrdinal >= NativeSubTicksPerProtocolTick
                || count <= 0)
                throw new ArgumentOutOfRangeException();
            long tickPhase = tick % count;
            return (int)(
                (tickPhase * (NativeSubTicksPerProtocolTick % count)
                 + subTickOrdinal) % count);
        }

        internal static int CanonicalRegistrationFrame(
            string bucketName, string bucketType, int ordinal, int count)
        {
            if (ordinal < 0)
                throw new ArgumentOutOfRangeException(nameof(ordinal));
            if (count <= 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            ulong domain = StableTextHash(bucketType);
            domain = Mix(domain, StableTextHash(bucketName));
            return (int)((domain + (ulong)ordinal) % (ulong)count);
        }

        internal static int NextSubTickOrdinal(long tick)
        {
            if (tick < 0)
                throw new ArgumentOutOfRangeException(nameof(tick));
            if (!_cursorInitialized || _cursorTick != tick)
            {
                _cursorTick = tick;
                _nextSubTickOrdinal = 0;
                _cursorInitialized = true;
            }
            if (_nextSubTickOrdinal >= NativeSubTicksPerProtocolTick)
                throw new InvalidOperationException(
                    $"Protocol tick {tick} advanced more than "
                    + $"{NativeSubTicksPerProtocolTick} native simulation sub-ticks");
            return _nextSubTickOrdinal++;
        }

        internal static bool Align(
            StateMachineUpdater updater, long tick, int subTickOrdinal)
        {
            if (updater == null || SimBucketGroups == null || NextUpdateIndex == null
                || SimBucketGroups.GetValue(updater) is not IEnumerable groups)
                return false;
            var validated = new List<StateMachineUpdater.BucketGroup>();
            foreach (object value in groups)
            {
                if (value is not StateMachineUpdater.BucketGroup group
                    || group.subTickCount <= 0)
                    return false;
                validated.Add(group);
            }
            if (validated.Count == 0)
                return false;
            foreach (StateMachineUpdater.BucketGroup group in validated)
            {
                NextUpdateIndex.SetValue(
                    group,
                    CanonicalBucketIndex(
                        tick, subTickOrdinal, group.subTickCount));
            }
            return true;
        }

        internal static bool AlignNewBucket(
            StateMachineUpdater.BucketGroup group,
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            if (group == null || bucket == null || NextBucketFrame == null
                || !TryGetBucketFrames(group, out IList frames)
                || frames.Count <= 0)
                return false;
            string name = bucket.name ?? string.Empty;
            string type = bucket.GetType().FullName ?? bucket.GetType().Name;
            int ordinal = 0;
            foreach (object frameValue in frames)
            {
                if (frameValue is not IEnumerable frame)
                    return false;
                foreach (object existingValue in frame)
                {
                    if (existingValue is StateMachineUpdater.BaseUpdateBucket existing
                        && string.Equals(
                            existing.name ?? string.Empty,
                            name,
                            StringComparison.Ordinal)
                        && string.Equals(
                            existing.GetType().FullName
                            ?? existing.GetType().Name,
                            type,
                            StringComparison.Ordinal))
                        ordinal++;
                }
            }
            NextBucketFrame.SetValue(
                group,
                CanonicalRegistrationFrame(name, type, ordinal, frames.Count));
            return true;
        }

        internal static bool RegisterStateMachineInstance(
            StateMachine.Instance instance)
            => DeterministicLoadBalancedRegistration
                .RegisterStateMachineInstance(instance);

        internal static void UnregisterStateMachineInstance(
            StateMachine.Instance instance)
            => DeterministicLoadBalancedRegistration
                .UnregisterStateMachineInstance(instance);

        internal static bool RebuildRegistrationCursors()
        {
            if (DeterministicLifecycleRecoveryRequired)
                return false;
#if DEBUG
            if (TryUseRegistrationCursorProviderForTests(out bool testResult))
                return testResult;
#endif
            return DeterministicLoadBalancedRegistration.Rebuild();
        }

        internal static bool CanonicalizeRegistrationCursors()
        {
            if (DeterministicLifecycleRecoveryRequired)
                return false;
#if DEBUG
            if (TryUseRegistrationCursorProviderForTests(out bool testResult))
                return testResult;
#endif
            return DeterministicLoadBalancedRegistration
                .CanonicalizeCursors();
        }

        internal static void ClearRegisteredStateMachines()
            => DeterministicLoadBalancedRegistration.Clear();

        internal static bool DeterministicLifecycleRecoveryRequired
            => !string.IsNullOrEmpty(
                   _deterministicLifecycleRecoveryReason)
               || DeterministicLoadBalancedRegistration.RecoveryRequired;

        internal static string DeterministicLifecycleRecoveryReason
        {
            get
            {
                string registrationReason =
                    DeterministicLoadBalancedRegistration.RecoveryRequired
                        ? DeterministicLoadBalancedRegistration.LastFailure
                        : string.Empty;
                if (string.IsNullOrEmpty(
                        _deterministicLifecycleRecoveryReason))
                    return string.IsNullOrEmpty(registrationReason)
                        ? "deterministic lifecycle recovery is required"
                        : registrationReason;
                return string.IsNullOrEmpty(registrationReason)
                    ? _deterministicLifecycleRecoveryReason
                    : _deterministicLifecycleRecoveryReason
                      + ";registration=" + registrationReason;
            }
        }

        internal static void RequireDeterministicLifecycleRecovery(
            string reason)
        {
            if (string.IsNullOrEmpty(
                    _deterministicLifecycleRecoveryReason))
                _deterministicLifecycleRecoveryReason =
                    string.IsNullOrWhiteSpace(reason)
                        ? "deterministic lifecycle admission failed"
                        : reason;
        }

        internal static void ClearDeterministicLifecycleRecovery()
            => _deterministicLifecycleRecoveryReason = string.Empty;

        // Compatibility aliases for existing diagnostics and tests.
        internal static bool StateMachineAdmissionRecoveryRequired
            => DeterministicLifecycleRecoveryRequired;

        internal static string StateMachineAdmissionRecoveryReason
            => DeterministicLifecycleRecoveryReason;

        internal static void RequireStateMachineAdmissionRecovery(
            string reason)
            => RequireDeterministicLifecycleRecovery(reason);

        internal static bool RollbackStateMachineLifecycle(
            StateMachineController controller,
            StateMachine.Instance instance,
            string failure)
        {
            UnregisterStateMachineInstance(instance);
            bool rollbackComplete = instance == null;
            if (instance != null)
            {
                try
                {
                    if (controller != null
                        && controller.HasStateMachineInstance(instance))
                        controller.RemoveStateMachineInstance(instance);
                    rollbackComplete =
                        controller != null
                        && !controller.HasStateMachineInstance(instance);
                }
                catch (Exception error)
                {
                    failure += ",rollback=" + error.GetType().FullName;
                }
            }
            RequireDeterministicLifecycleRecovery(
                failure + $",nativeRollback={rollbackComplete}");
            return rollbackComplete;
        }

        internal readonly struct SchedulerRegistrationSnapshot
        {
            internal readonly bool Valid;
            internal readonly int ImplementedMask;
            internal readonly int RegisteredMask;

            internal bool IsComplete
                => Valid && RegisteredMask == ImplementedMask;

            internal bool IsPartial
                => Valid && RegisteredMask != 0 && !IsComplete;

            internal SchedulerRegistrationSnapshot(
                bool valid,
                int implementedMask,
                int registeredMask)
            {
                Valid = valid;
                ImplementedMask = implementedMask;
                RegisteredMask = registeredMask;
            }
        }

        internal static SchedulerRegistrationSnapshot
            CaptureSchedulerRegistration(
                SimAndRenderScheduler scheduler,
                object updater)
        {
            if (scheduler == null || updater == null)
                return default;
            int implemented = 0;
            int registered = 0;
            if (updater is IRenderEveryTick renderEveryTick)
            {
                implemented |= RenderEveryTickRegistration;
                if (scheduler.renderEveryTick.Contains(renderEveryTick))
                    registered |= RenderEveryTickRegistration;
            }
            if (updater is IRender200ms render200Ms)
            {
                implemented |= Render200MsRegistration;
                if (scheduler.render200ms.Contains(render200Ms))
                    registered |= Render200MsRegistration;
            }
            if (updater is IRender1000ms render1000Ms)
            {
                implemented |= Render1000MsRegistration;
                if (scheduler.render1000ms.Contains(render1000Ms))
                    registered |= Render1000MsRegistration;
            }
            if (updater is ISimEveryTick simEveryTick)
            {
                implemented |= SimEveryTickRegistration;
                if (scheduler.simEveryTick.Contains(simEveryTick))
                    registered |= SimEveryTickRegistration;
            }
            if (updater is ISim33ms sim33Ms)
            {
                implemented |= Sim33MsRegistration;
                if (scheduler.sim33ms.Contains(sim33Ms))
                    registered |= Sim33MsRegistration;
            }
            if (updater is ISim200ms sim200Ms)
            {
                implemented |= Sim200MsRegistration;
                if (scheduler.sim200ms.Contains(sim200Ms))
                    registered |= Sim200MsRegistration;
            }
            if (updater is ISim1000ms sim1000Ms)
            {
                implemented |= Sim1000MsRegistration;
                if (scheduler.sim1000ms.Contains(sim1000Ms))
                    registered |= Sim1000MsRegistration;
            }
            if (updater is ISim4000ms sim4000Ms)
            {
                implemented |= Sim4000MsRegistration;
                if (scheduler.sim4000ms.Contains(sim4000Ms))
                    registered |= Sim4000MsRegistration;
            }
            return new SchedulerRegistrationSnapshot(
                true, implemented, registered);
        }

        internal static bool RollbackSchedulerLifecycle(
            SimAndRenderScheduler scheduler,
            object updater,
            bool nativeEntered,
            string failure)
        {
            bool rollbackComplete = !nativeEntered;
            if (nativeEntered)
            {
                try
                {
                    if (scheduler != null && updater != null)
                    {
                        scheduler.Remove(updater);
                        rollbackComplete = true;
                    }
                }
                catch (Exception error)
                {
                    failure += ",rollback=" + error.GetType().FullName;
                }
            }
            RequireDeterministicLifecycleRecovery(
                failure + $",nativeRollback={rollbackComplete}");
            return rollbackComplete;
        }

        internal static InvalidOperationException
            LifecycleWorldReloadRequired(Exception inner = null)
            => new InvalidOperationException(
                "Deterministic lifecycle admission failed after native "
                + "startup began; world reload is required: "
                + DeterministicLifecycleRecoveryReason,
                inner);

        internal static bool IsLifecycleWorldReloadRequired(Exception error)
            => error is InvalidOperationException
               && error.Message?.StartsWith(
                   "Deterministic lifecycle admission failed after "
                   + "native startup began; world reload is required:",
                   StringComparison.Ordinal) == true;

#if DEBUG
        internal static void SetRegistrationCursorProviderForTests(
            Func<bool> provider)
            => _registrationCursorProviderForTests =
                provider ?? throw new ArgumentNullException(nameof(provider));

        internal static void ResetTestOverrides()
        {
            _registrationCursorProviderForTests = null;
            _registrationCommitmentProviderForTests = null;
        }

        internal static void SetRegistrationCommitmentProviderForTests(
            Func<DeterministicRegistrationCommitment> provider)
            => _registrationCommitmentProviderForTests =
                provider ?? throw new ArgumentNullException(nameof(provider));

        private static bool TryUseRegistrationCursorProviderForTests(
            out bool result)
        {
            Func<bool> provider = _registrationCursorProviderForTests;
            if (provider == null)
            {
                result = false;
                return false;
            }
            result = provider();
            return true;
        }
#endif

        internal static bool TryCaptureCurrentRegistrationCommitment(
            out DeterministicRegistrationCommitment commitment)
        {
#if DEBUG
            if (TryUseRegistrationCommitmentProviderForTests(
                    out commitment))
                return commitment.IsValid;
#endif
            return DeterministicLoadBalancedRegistration
                .TryCaptureCurrentCommitment(out commitment);
        }

        internal static bool TryCaptureRegistrationCommitment(
            out DeterministicRegistrationCommitment commitment)
        {
#if DEBUG
            if (TryUseRegistrationCommitmentProviderForTests(
                    out commitment))
                return commitment.IsValid;
#endif
            return DeterministicLoadBalancedRegistration
                .TryCaptureCommitment(out commitment);
        }

#if DEBUG
        private static bool TryUseRegistrationCommitmentProviderForTests(
            out DeterministicRegistrationCommitment commitment)
        {
            Func<DeterministicRegistrationCommitment> provider =
                _registrationCommitmentProviderForTests;
            if (provider == null)
            {
                commitment = default;
                return false;
            }
            commitment = provider();
            return true;
        }
#endif

        internal static ulong CaptureLayoutHash()
        {
            if (DeterministicLifecycleRecoveryRequired)
                throw new InvalidOperationException(
                    "Deterministic lifecycle admission requires a "
                    + "world reload: "
                    + DeterministicLifecycleRecoveryReason);
            StateMachineUpdater updater = StateMachineUpdater.Instance;
            if (updater == null || SimBucketGroups == null
                || NextUpdateIndex == null
                || SimBucketGroups.GetValue(updater) is not IEnumerable groups)
                throw new InvalidOperationException(
                    "Deterministic simulation bucket layout is unavailable");
            ulong hash = 1469598103934665603UL;
            int groupIndex = 0;
            foreach (object groupValue in groups)
            {
                if (groupValue is not StateMachineUpdater.BucketGroup group
                    || !TryGetBucketFrames(group, out IList frames))
                    throw new InvalidOperationException(
                        "Deterministic simulation bucket group is unavailable");
                hash = Mix(hash, unchecked((uint)groupIndex++));
                hash = Mix(hash, unchecked((uint)frames.Count));
                int nextUpdateIndex = (int)NextUpdateIndex.GetValue(group);
                hash = Mix(hash, unchecked((uint)nextUpdateIndex));
            }
            if (!DeterministicLoadBalancedRegistration.TryCaptureHash(
                    out ulong cursorHash))
                throw new InvalidOperationException(
                    "Deterministic owner registration commitment is unavailable: "
                    + DeterministicLoadBalancedRegistration.LastFailure);
            hash = Mix(hash, cursorHash);
            ulong layoutHash = hash == 0 ? 1UL : hash;
#if DEBUG
            _lastCompactLayoutHash = layoutHash;
#endif
            return layoutHash;
        }

#if DEBUG
        internal static void RememberLastLayoutDiagnostic(long tick)
        {
            if (tick < 0
                || tick == _lastDetailedTick
                || _detailedOpinionBudget <= 0)
                return;
            if (!TryCaptureLayoutDiagnostic(
                    tick, _lastCompactLayoutHash, out SimBucketLayoutDiagnostic diagnostic))
                return;
            _detailedOpinionBudget--;
            StoreLayoutDiagnostic(diagnostic);
        }

        internal static void ForceRememberLayoutDiagnostic(long tick)
        {
            if (tick < 0)
                return;
            if (LayoutDiagnosticHistory.TryGetValue(
                    tick, out SimBucketLayoutDiagnostic retained))
            {
                _lastTerminalLayoutDiagnostic = retained;
                LogForcedLayoutDiagnostic(retained);
                return;
            }
            if (tick == _lastDetailedTick && _lastLayoutDiagnostic != null)
            {
                _lastTerminalLayoutDiagnostic = _lastLayoutDiagnostic;
                LogForcedLayoutDiagnostic(_lastLayoutDiagnostic);
                return;
            }
            if (TryCaptureLayoutDiagnostic(
                    tick, _lastCompactLayoutHash, out SimBucketLayoutDiagnostic diagnostic))
            {
                StoreLayoutDiagnostic(diagnostic);
                _lastTerminalLayoutDiagnostic = diagnostic;
                LogForcedLayoutDiagnostic(diagnostic);
            }
        }

        private static bool TryCaptureLayoutDiagnostic(
            long tick,
            ulong opinionLayoutHash,
            out SimBucketLayoutDiagnostic diagnostic)
        {
            diagnostic = null;
            if (_registrationCursorProviderForTests != null)
                return false;
            StateMachineUpdater updater = StateMachineUpdater.Instance;
            if (updater == null || SimBucketGroups == null
                || NextUpdateIndex == null
                || SimBucketGroups.GetValue(updater) is not IEnumerable groups)
                return false;
            ulong phaseHash = 1469598103934665603UL;
            int groupIndex = 0;
            var groupDiagnostics = new List<SimBucketGroupDiagnostic>();
            foreach (object groupValue in groups)
            {
                if (groupValue is not StateMachineUpdater.BucketGroup group
                    || !TryGetBucketFrames(group, out IList frames))
                    return false;
                phaseHash = Mix(
                    phaseHash, unchecked((uint)groupIndex++));
                phaseHash = Mix(
                    phaseHash, unchecked((uint)frames.Count));
                int nextUpdateIndex =
                    (int)NextUpdateIndex.GetValue(group);
                phaseHash = Mix(
                    phaseHash, unchecked((uint)nextUpdateIndex));
                groupDiagnostics.Add(new SimBucketGroupDiagnostic(
                    groupIndex - 1, frames.Count, nextUpdateIndex));
            }
            if (!DeterministicLoadBalancedRegistration.TryCaptureDiagnostic(
                    out LoadBalancedRegistrationDiagnostic registrations,
                    MismatchPlanHistoryLimit))
                return false;
            ulong detailedLayoutHash =
                Mix(phaseHash, registrations.CurrentHash);
            if (detailedLayoutHash == 0)
                detailedLayoutHash = 1;
            diagnostic = new SimBucketLayoutDiagnostic(
                _diagnosticEpoch,
                tick,
                opinionLayoutHash,
                detailedLayoutHash,
                phaseHash,
                groupDiagnostics,
                registrations);
            return true;
        }

        private static void StoreLayoutDiagnostic(
            SimBucketLayoutDiagnostic diagnostic)
        {
            long tick = diagnostic.Tick;
            if (!LayoutDiagnosticHistory.ContainsKey(tick))
            {
                LayoutDiagnosticOrder.Enqueue(tick);
                while (LayoutDiagnosticOrder.Count
                       > LayoutDiagnosticHistoryLimit)
                {
                    long expired = LayoutDiagnosticOrder.Dequeue();
                    LayoutDiagnosticHistory.Remove(expired);
                }
            }
            LayoutDiagnosticHistory[tick] = diagnostic;
            _lastLayoutDiagnostic = diagnostic;
            _lastDetailedTick = tick;
        }

        private static void LogForcedLayoutDiagnostic(
            SimBucketLayoutDiagnostic diagnostic)
        {
            string partitions = string.Join(
                ";",
                diagnostic.Registrations.Partitions
                    .Where(partition =>
                        string.Equals(
                            partition.Scope,
                            "domain",
                            StringComparison.Ordinal)
                        || partition.MismatchCount > 0
                        || partition.CurrentHash != partition.ExpectedHash)
                    .Select(partition =>
                        $"{partition.Scope}:{partition.Key}:"
                        + $"count={partition.Count}:"
                        + $"mismatch={partition.MismatchCount}:"
                        + $"current=0x{partition.CurrentHash:x16}:"
                        + $"expected=0x{partition.ExpectedHash:x16}"));
            string plans = string.Join(
                ";",
                diagnostic.Registrations.RetainedPlans
                    .Take(32)
                .Select(plan =>
                    $"{plan.Kind}:{plan.OwnerRoot}:{plan.Domain}:"
                    + $"{plan.StableKey}:"
                    + $"{plan.CurrentBucket}@{plan.CurrentFrame}->"
                    + $"{plan.ExpectedBucket}@{plan.ExpectedFrame}"));
            ProductionLog.LogError(
                "[SimBucketLayoutDiagnostic] "
                + $"epoch={diagnostic.Epoch},tick={diagnostic.Tick},"
                + $"opinion=0x{diagnostic.LayoutHash:x16},"
                + $"detailed=0x{diagnostic.DetailedLayoutHash:x16},"
                + $"matchesOpinion={diagnostic.MatchesOpinion},"
                + $"phase=0x{diagnostic.PhaseHash:x16},"
                + $"count={diagnostic.Registrations.Count},"
                + $"state={diagnostic.Registrations.StateCount},"
                + $"scheduler={diagnostic.Registrations.SchedulerCount},"
                + $"mismatch={diagnostic.Registrations.MismatchCount},"
                + $"current=0x{diagnostic.Registrations.CurrentHash:x16},"
                + $"expected=0x{diagnostic.Registrations.ExpectedHash:x16},"
                + $"partitions=[{partitions}],plans=[{plans}]",
                false);
        }

        internal static bool TryGetLayoutDiagnostic(
            long tick, out SimBucketLayoutDiagnostic diagnostic)
            => LayoutDiagnosticHistory.TryGetValue(tick, out diagnostic);

        internal static SimBucketLayoutDiagnostic CurrentLayoutDiagnostic
            => _lastLayoutDiagnostic;

        internal static SimBucketLayoutDiagnostic LastTerminalLayoutDiagnostic
            => _lastTerminalLayoutDiagnostic;

        internal static long DiagnosticEpoch => _diagnosticEpoch;
#endif

        internal static ulong StableTextHash(string value)
        {
            ulong hash = 1469598103934665603UL;
            foreach (char character in value ?? string.Empty)
            {
                hash = (hash ^ (byte)character) * 1099511628211UL;
                hash = (hash ^ (byte)(character >> 8)) * 1099511628211UL;
            }
            return hash == 0 ? 1UL : hash;
        }

        private static bool TryGetBucketFrames(
            StateMachineUpdater.BucketGroup group, out IList frames)
        {
            frames = BucketFrames?.GetValue(group) as IList;
            return frames != null;
        }

        private static ulong Mix(ulong hash, ulong value)
            => ((hash ^ value) * 1099511628211UL) is 0
                ? 1UL
                : (hash ^ value) * 1099511628211UL;

        internal static void Reset()
        {
            _cursorTick = 0;
            _nextSubTickOrdinal = 0;
            _cursorInitialized = false;
#if DEBUG
            _diagnosticEpoch++;
            if (_diagnosticEpoch <= 0)
                _diagnosticEpoch = 1;
            LayoutDiagnosticHistory.Clear();
            LayoutDiagnosticOrder.Clear();
            _lastLayoutDiagnostic = null;
            _lastDetailedTick = -1;
            _lastCompactLayoutHash = 1;
            _detailedOpinionBudget = InitialDetailedOpinionBudget;
#endif
        }

    }

    internal static class DeterministicSimBucketPhasePatch
    {
        internal static void OnNativeSimSubTickPrefix(StateMachineUpdater __instance)
        {
            if (!DeterministicSimulation.IsSimulating)
                return;
            long tick = DeterministicSimulation.CurrentTick;
            int subTickOrdinal =
                DeterministicSimBucketPhase.NextSubTickOrdinal(tick);
            if (!DeterministicSimBucketPhase.Align(
                    __instance, tick, subTickOrdinal))
                throw new InvalidOperationException(
                    $"Could not align deterministic simulation bucket phase: "
                    + $"tick={tick},subTick={subTickOrdinal}");
        }
    }

    [HarmonyPatch(
        typeof(StateMachineUpdater.BucketGroup),
        "AddBucket",
        typeof(StateMachineUpdater.BaseUpdateBucket))]
    internal static class DeterministicSimBucketRegistrationPatch
    {
        private static void Prefix(
            StateMachineUpdater.BucketGroup __instance,
            StateMachineUpdater.BaseUpdateBucket __0)
        {
            if (!DeterministicSimBucketPhase.AlignNewBucket(__instance, __0))
                throw new InvalidOperationException(
                    "Could not assign a canonical simulation bucket frame");
        }
    }

    [HarmonyPatch(
        typeof(StateMachineController),
        nameof(StateMachineController.AddStateMachineInstance),
        typeof(StateMachine.Instance))]
    internal static class DeterministicStateMachineRegistrationPatch
    {
        private sealed class AdmissionState
        {
            internal bool Active;
            internal bool RollbackAttempted;
        }

        private static void Prefix(out AdmissionState __state)
        {
            __state = new AdmissionState
            {
                Active = DeterministicSimulation.ControlsSimulation,
            };
            if (__state.Active && DeterministicSimBucketPhase
                .DeterministicLifecycleRecoveryRequired)
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired();
        }

        private static void Postfix(
            StateMachineController __instance,
            StateMachine.Instance __0,
            AdmissionState __state)
        {
            if (__state?.Active != true)
                return;
            if (__instance != null
                && __0 != null
                && __instance.HasStateMachineInstance(__0)
                && DeterministicSimBucketPhase
                    .RegisterStateMachineInstance(__0))
                return;
            __state.RollbackAttempted = true;
            DeterministicSimBucketPhase.RollbackStateMachineLifecycle(
                __instance,
                __0,
                __instance == null
                || __0 == null
                || !__instance.HasStateMachineInstance(__0)
                    ? "state-machine controller Add did not register instance"
                    : "state-machine deterministic registration returned false");
            throw DeterministicSimBucketPhase
                .LifecycleWorldReloadRequired();
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(
            Exception __exception,
            StateMachineController __instance,
            StateMachine.Instance __0,
            AdmissionState __state)
        {
            if (__exception == null || __state?.Active != true)
                return __exception;
            if (!__state.RollbackAttempted)
                DeterministicSimBucketPhase.RollbackStateMachineLifecycle(
                    __instance,
                    __0,
                    "state-machine controller Add or postfix threw");
            return DeterministicSimBucketPhase
                .IsLifecycleWorldReloadRequired(__exception)
                ? __exception
                : DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired(__exception);
        }
    }

    [HarmonyPatch(
        typeof(StateMachineController),
        nameof(StateMachineController.Restore),
        typeof(StateMachine.Instance))]
    internal static class DeterministicStateMachineRestoreRegistrationPatch
    {
        private sealed class AdmissionState
        {
            internal bool Active;
            internal bool Prepared;
            internal bool RollbackAttempted;
            internal DeterministicLoadBalancedRegistration
                .StateMachineAdmissionToken Token;
        }

        private static void Prefix(
            StateMachine.Instance __0,
            StateMachineController __instance,
            out AdmissionState __state)
        {
            __state = new AdmissionState
            {
                Active = DeterministicSimulation.ControlsSimulation,
            };
            if (!__state.Active)
                return;
            if (DeterministicSimBucketPhase
                .DeterministicLifecycleRecoveryRequired)
            {
                RollbackAdmission(
                    __instance,
                    __0,
                    __state,
                    "a prior state-machine admission requires world "
                    + "cleanup");
                throw WorldReloadRequired();
            }
            try
            {
                if (__0 != null
                    && DeterministicLoadBalancedRegistration
                        .PrepareStateMachineStart(
                            __0,
                            out __state.Token))
                {
                    __state.Prepared = true;
                    return;
                }
            }
            catch (Exception error)
            {
                RollbackAdmission(
                    __instance,
                    __0,
                    __state,
                    "state-machine owner admission threw");
                throw WorldReloadRequired(error);
            }
            RollbackAdmission(
                __instance,
                __0,
                __state,
                "state-machine owner admission failed: "
                + DeterministicLoadBalancedRegistration.LastFailure);
            throw WorldReloadRequired();
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(
            Exception __exception,
            bool __runOriginal,
            bool __result,
            StateMachine.Instance __0,
            StateMachineController __instance,
            AdmissionState __state)
        {
            if (__state?.Active != true)
                return __exception;
            if (__exception == null
                && __state.Prepared
                && __runOriginal
                && __result)
            {
                DeterministicLoadBalancedRegistration
                    .CommitStateMachineAdmission(__state.Token);
                return null;
            }
            if (!__state.RollbackAttempted)
                RollbackAdmission(
                    __instance,
                    __0,
                    __state,
                    __exception != null
                        ? "state-machine restore or postfix threw"
                        : !__runOriginal
                            ? "state-machine restore was skipped by another "
                              + "prefix"
                            : "state-machine restore returned false");
            if (__exception == null)
                return WorldReloadRequired();
            return DeterministicSimBucketPhase
                .IsLifecycleWorldReloadRequired(__exception)
                ? __exception
                : DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired(__exception);
        }

        private static bool RollbackAdmission(
            StateMachineController controller,
            StateMachine.Instance instance,
            AdmissionState state,
            string failure)
        {
            state.RollbackAttempted = true;
            bool nativeRollback = DeterministicSimBucketPhase
                .RollbackStateMachineLifecycle(
                    controller, instance, failure);
            bool cursorRollback =
                DeterministicLoadBalancedRegistration
                    .RollbackStateMachineAdmission(state.Token);
            return nativeRollback && cursorRollback;
        }

        private static InvalidOperationException WorldReloadRequired(
            Exception inner = null)
            => DeterministicSimBucketPhase
                .LifecycleWorldReloadRequired(inner);
    }

    [HarmonyPatch(
        typeof(SimAndRenderScheduler),
        "Add",
        typeof(object),
        typeof(bool))]
    internal static class DeterministicSchedulerRegistrationPatch
    {
        private sealed class AdmissionState
        {
            internal bool Active;
            internal bool Prepared;
            internal bool AdmissionSatisfiedBeforeCall;
            internal bool RollbackAttempted;
            internal DeterministicSimBucketPhase
                .SchedulerRegistrationSnapshot Before;
            internal DeterministicLoadBalancedRegistration
                .SchedulerAdmissionToken Token;
        }

        private static void Prefix(
            SimAndRenderScheduler __instance,
            object __0,
            bool __1,
            out AdmissionState __state)
        {
            __state = new AdmissionState
            {
                Active = DeterministicSimulation.ControlsSimulation,
            };
            if (!__state.Active)
                return;
            if (DeterministicSimBucketPhase
                .DeterministicLifecycleRecoveryRequired)
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired();
            try
            {
                __state.Before = DeterministicSimBucketPhase
                    .CaptureSchedulerRegistration(__instance, __0);
            }
            catch (Exception error)
            {
                __state.RollbackAttempted = true;
                DeterministicSimBucketPhase
                    .RequireDeterministicLifecycleRecovery(
                        "scheduler registration preflight observation "
                        + $"failed: {error.GetType().FullName}");
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired(error);
            }
            if (__state.Before.IsPartial)
            {
                __state.RollbackAttempted = true;
                DeterministicSimBucketPhase
                    .RequireDeterministicLifecycleRecovery(
                        "scheduler updater was partially registered before "
                        + "deterministic admission");
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired();
            }
            if (__state.Before.IsComplete
                && __state.Before.ImplementedMask != 0)
            {
                // Native UpdaterManager<T>.Add is explicitly idempotent:
                // every manager schedules only when Contains(updater) is
                // false. Keep the original call visible to other patches,
                // but do not advance deterministic cursors a second time.
                __state.AdmissionSatisfiedBeforeCall = true;
                return;
            }
            try
            {
                if (DeterministicLoadBalancedRegistration
                    .PrepareSchedulerAdd(
                        __0,
                        __1,
                        out __state.Token))
                {
                    __state.Prepared = true;
                    return;
                }
                RollbackAdmission(
                    __instance,
                    __0,
                    __state,
                    false,
                    "scheduler owner admission failed: "
                    + DeterministicLoadBalancedRegistration.LastFailure);
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired();
            }
            catch (Exception error)
            {
                if (!__state.RollbackAttempted)
                    RollbackAdmission(
                        __instance,
                        __0,
                        __state,
                        false,
                        "scheduler owner admission threw");
                if (DeterministicSimBucketPhase
                    .IsLifecycleWorldReloadRequired(error))
                    throw;
                throw DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired(error);
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(
            Exception __exception,
            bool __runOriginal,
            SimAndRenderScheduler __instance,
            object __0,
            AdmissionState __state)
        {
            if (__state?.Active != true)
                return __exception;
            if (!__state.Prepared
                && !__state.AdmissionSatisfiedBeforeCall)
                return __exception;
            DeterministicSimBucketPhase.SchedulerRegistrationSnapshot after;
            try
            {
                after = DeterministicSimBucketPhase
                    .CaptureSchedulerRegistration(__instance, __0);
            }
            catch (Exception error)
            {
                if (!__state.RollbackAttempted)
                    RollbackAdmission(
                        __instance,
                        __0,
                        __state,
                        false,
                        "scheduler registration final observation failed: "
                        + error.GetType().FullName);
                Exception boundaryError = __exception ?? error;
                return DeterministicSimBucketPhase
                    .IsLifecycleWorldReloadRequired(boundaryError)
                    ? boundaryError
                    : DeterministicSimBucketPhase
                        .LifecycleWorldReloadRequired(boundaryError);
            }
            if (__state.AdmissionSatisfiedBeforeCall)
            {
                if (after.IsComplete)
                    return __exception;
                if (!__state.RollbackAttempted)
                    RollbackAdmission(
                        __instance,
                        __0,
                        __state,
                        false,
                        "idempotent scheduler Add lost a preexisting native "
                        + "registration");
                return __exception == null
                    ? DeterministicSimBucketPhase
                        .LifecycleWorldReloadRequired()
                    : DeterministicSimBucketPhase
                        .IsLifecycleWorldReloadRequired(__exception)
                        ? __exception
                        : DeterministicSimBucketPhase
                            .LifecycleWorldReloadRequired(__exception);
            }
            if (__exception == null
                && __runOriginal
                && after.IsComplete)
            {
                DeterministicLoadBalancedRegistration
                    .CommitSchedulerAdmission(__state.Token);
                return null;
            }
            if (!__state.RollbackAttempted)
                RollbackAdmission(
                    __instance,
                    __0,
                    __state,
                    __runOriginal,
                    __exception != null
                        ? "scheduler Add or postfix threw"
                        : !__runOriginal
                            ? "scheduler Add was skipped by another prefix"
                            : "scheduler Add returned without complete native "
                              + "registration");
            if (__exception == null)
                return DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired();
            return DeterministicSimBucketPhase
                .IsLifecycleWorldReloadRequired(__exception)
                ? __exception
                : DeterministicSimBucketPhase
                    .LifecycleWorldReloadRequired(__exception);
        }

        private static bool RollbackAdmission(
            SimAndRenderScheduler scheduler,
            object updater,
            AdmissionState state,
            bool originalMayHaveRun,
            string failure)
        {
            state.RollbackAttempted = true;
            bool nativeRollback;
            try
            {
                DeterministicSimBucketPhase.SchedulerRegistrationSnapshot
                    after = DeterministicSimBucketPhase
                        .CaptureSchedulerRegistration(scheduler, updater);
                bool nativeEntered =
                    originalMayHaveRun
                    && state.Before.Valid
                    && state.Before.RegisteredMask == 0
                    && after.Valid
                    && after.RegisteredMask != 0;
                nativeRollback =
                    DeterministicSimBucketPhase.RollbackSchedulerLifecycle(
                        scheduler,
                        updater,
                        nativeEntered,
                        failure);
            }
            catch (Exception error)
            {
                nativeRollback = false;
                DeterministicSimBucketPhase
                    .RequireDeterministicLifecycleRecovery(
                        failure + ",nativeObservation="
                        + error.GetType().FullName);
            }
            bool cursorRollback =
                DeterministicLoadBalancedRegistration
                    .RollbackSchedulerAdmission(state.Token);
            return nativeRollback && cursorRollback;
        }
    }

    [HarmonyPatch(
        typeof(StateMachineController),
        nameof(StateMachineController.RemoveStateMachineInstance),
        typeof(StateMachine.Instance))]
    internal static class DeterministicStateMachineUnregistrationPatch
    {
        private static void Postfix(
            StateMachineController __instance,
            StateMachine.Instance __0)
        {
            if (__instance == null
                || !__instance.HasStateMachineInstance(__0))
                DeterministicSimBucketPhase
                    .UnregisterStateMachineInstance(__0);
        }
    }

    [HarmonyPatch(typeof(Game), "OnCleanUp")]
    internal static class DeterministicStateMachineRegistrationCleanupPatch
    {
        private static void Postfix()
        {
            DeterministicSimBucketPhase.ClearRegisteredStateMachines();
            DeterministicLoadBalancedRegistration
                .ClearRecoveryAfterWorldCleanup();
            DeterministicSimBucketPhase
                .ClearDeterministicLifecycleRecovery();
        }
    }
}
