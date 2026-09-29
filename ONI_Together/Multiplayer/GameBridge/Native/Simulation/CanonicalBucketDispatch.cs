using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Provides stable dispatch views of a frame's bucket references and updater
    /// entries. Registration slots and handle identities remain intact while
    /// each live vector is put in prefab-identity order before the original loop.
    /// </summary>
    internal static class CanonicalBucketDispatch
    {
        private sealed class BucketKey : IComparable<BucketKey>
        {
            internal readonly string Name;
            private readonly string _bucketType;
            private readonly string _owner;
            private readonly string _state;
            private readonly int _kind;
            private readonly int _action;
            private readonly int _sibling;

            internal BucketKey(StateMachineUpdater.BaseUpdateBucket bucket, int kind,
                string owner, string state, int action, int sibling)
            {
                Name = bucket.name;
                _bucketType = bucket.GetType().FullName;
                _kind = kind;
                _owner = owner;
                _state = state;
                _action = action;
                _sibling = sibling;
                if (string.IsNullOrEmpty(Name) || string.IsNullOrEmpty(_bucketType)
                    || string.IsNullOrEmpty(_owner) || (kind == 1 && string.IsNullOrEmpty(state)))
                    throw new InvalidOperationException("A simulation bucket has no stable factory identity.");
            }

            public int CompareTo(BucketKey other)
            {
                int order = StringComparer.Ordinal.Compare(Name, other.Name);
                if (order == 0) order = StringComparer.Ordinal.Compare(_bucketType, other._bucketType);
                if (order == 0) order = _kind.CompareTo(other._kind);
                if (order == 0) order = StringComparer.Ordinal.Compare(_owner, other._owner);
                if (order == 0) order = StringComparer.Ordinal.Compare(_state, other._state);
                if (order == 0) order = _action.CompareTo(other._action);
                return order == 0 ? _sibling.CompareTo(other._sibling) : order;
            }

            public override string ToString()
                => Name + " [" + _bucketType + "; owner=" + _owner + "; state="
                    + _state + "; action=" + _action + "; sibling=" + _sibling + "]";
        }

        private sealed class FrameView
        {
            internal readonly StateMachineUpdater.BaseUpdateBucket[] Registered;
            internal readonly List<StateMachineUpdater.BaseUpdateBucket> Ordered;

            internal FrameView(List<StateMachineUpdater.BaseUpdateBucket> registered,
                List<StateMachineUpdater.BaseUpdateBucket> ordered)
            {
                Registered = registered.ToArray();
                Ordered = ordered;
            }

            internal bool Matches(List<StateMachineUpdater.BaseUpdateBucket> registered)
            {
                if (Registered.Length != registered.Count) return false;
                for (int i = 0; i < Registered.Length; i++)
                    if (!ReferenceEquals(Registered[i], registered[i])) return false;
                return true;
            }
        }

        private sealed class GroupViews
        {
            internal readonly Dictionary<List<StateMachineUpdater.BaseUpdateBucket>, FrameView> Frames = new();
            internal Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> Keys;
            internal long RetirementRevision = -1;
        }

        private sealed class FactoryOrigin
        {
            internal readonly BucketKey Key;
            internal readonly WeakReference<object> Owner;
            internal readonly bool IsDefinition;
            internal bool Retired;

            internal FactoryOrigin(BucketKey key, object owner, bool isDefinition)
            {
                Key = key;
                Owner = new WeakReference<object>(owner);
                IsDefinition = isDefinition;
            }
        }

        private static readonly ConditionalWeakTable<StateMachineUpdater.BucketGroup, GroupViews> Views = new();
        private static readonly ConditionalWeakTable<StateMachineUpdater.BaseUpdateBucket, FactoryOrigin> FactoryOrigins = new();
        private static readonly Queue<string> RetirementErrors = new();
        // Invalidation only: this local revision never participates in identity
        // or ordering. Clear/Reset can change ownership without adding a bucket.
        private static long RetirementRevision;
        private static readonly FieldInfo StateManagerInstance = RequireField(typeof(Singleton<StateMachineManager>), "_instance");
        private static readonly FieldInfo StateMachines = RequireField(typeof(StateMachineManager), "stateMachines");
        private static readonly FieldInfo SchedulerInstance = RequireField(typeof(SimAndRenderScheduler), "_instance");
        private static readonly FieldInfo SchedulerBuckets = RequireField(typeof(SimAndRenderScheduler), "bucketTable");

        // The list comes first because it is already on the evaluation stack at
        // the game's frame-list getter. Only ldarg.0 and this call are inserted.
        internal static List<StateMachineUpdater.BaseUpdateBucket> CreateView(
            List<StateMachineUpdater.BaseUpdateBucket> registered,
            StateMachineUpdater.BucketGroup group)
        {
            if (!CanonicalSessionWindow.IsOpen || !IsSimulation(group.updateRate)) return registered;
            RequireCompleteRetirementObservation();
            if (registered == null) throw new ArgumentNullException(nameof(registered));
            GroupViews cache = Views.GetValue(group, _ => new GroupViews());
            if (cache.RetirementRevision != RetirementRevision)
            {
                cache.Frames.Clear();
                cache.Keys = null;
                cache.RetirementRevision = RetirementRevision;
            }
            if (cache.Frames.TryGetValue(registered, out FrameView old) && old.Matches(registered))
                return old.Ordered;
            if (cache.Keys == null || HasUnknownBucket(registered, cache.Keys))
                cache.Keys = ReadFactoryOrigins();
            // Include empty buckets: an earlier callback may populate one before
            // its turn. New bucket references appended during this pass wait for
            // the next view, just as the original entry-time Count requires.
            var ordered = new List<StateMachineUpdater.BaseUpdateBucket>(registered);
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in ordered)
                if (bucket == null || !cache.Keys.ContainsKey(bucket))
                {
                    if (bucket != null && FactoryOrigins.TryGetValue(bucket, out FactoryOrigin origin))
                        AddOrigin(cache.Keys, bucket, origin.Key);
                    else
                        throw new InvalidOperationException("Simulation bucket has no registered factory origin: " + bucket?.name
                            + (RetirementErrors.Count == 0 ? string.Empty : "; retirement-capture errors: " + string.Join(" | ", RetirementErrors)));
                }
            ordered.Sort((left, right) =>
            {
                int order = cache.Keys[left].CompareTo(cache.Keys[right]);
                return order != 0 ? order : IsRetired(left).CompareTo(IsRetired(right));
            });
            for (int i = 1; i < ordered.Count; i++)
                if (cache.Keys[ordered[i - 1]].CompareTo(cache.Keys[ordered[i]]) == 0
                    && !IsRetired(ordered[i - 1]) && !IsRetired(ordered[i]))
                    throw new InvalidOperationException("Duplicate simulation bucket identity: " + cache.Keys[ordered[i]]
                        + "; first=" + DescribeOrigin(ordered[i - 1]) + "; second=" + DescribeOrigin(ordered[i]));
            cache.Frames[registered] = new FrameView(registered, ordered);
            return ordered;
        }

        // Called after the original live-count branch, immediately before its
        // virtual Update. Earlier callbacks may fill an initially empty bucket.
        // Retired equal-key references may tie only because none may execute in
        // a canonical world; a surviving old SMI is an explicit lifecycle error.
        internal static void BeforeBucketUpdate(StateMachineUpdater.BaseUpdateBucket bucket,
            StateMachineUpdater.BucketGroup group)
        {
            if (!CanonicalSessionWindow.IsOpen || !IsSimulation(group.updateRate)) return;
            RequireCompleteRetirementObservation();
            if (IsRetired(bucket))
                throw new InvalidOperationException("Retired simulation bucket cannot execute in the canonical world: "
                    + DescribeOrigin(bucket));
            CanonicalUpdaterEntryDispatch.Stabilize(bucket, group);
        }

        private static bool IsRetired(StateMachineUpdater.BaseUpdateBucket bucket)
            => FactoryOrigins.TryGetValue(bucket, out FactoryOrigin origin) && origin.Retired;

        private static void RequireCompleteRetirementObservation()
        {
            if (RetirementErrors.Count != 0)
                throw new InvalidOperationException("Simulation bucket lifecycle has incomplete retirement-capture: "
                    + string.Join(" | ", RetirementErrors));
        }

        private static bool IsSimulation(UpdateRate rate)
            => rate == UpdateRate.SIM_EVERY_TICK || rate == UpdateRate.SIM_33ms
                || rate == UpdateRate.SIM_200ms || rate == UpdateRate.SIM_1000ms
                || rate == UpdateRate.SIM_4000ms;

        private static bool HasUnknownBucket(List<StateMachineUpdater.BaseUpdateBucket> buckets,
            Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> keys)
        {
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in buckets)
                if (bucket == null || !keys.ContainsKey(bucket)) return true;
            return false;
        }

        private static Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> ReadFactoryOrigins()
        {
            var result = new Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey>();
            // Read the existing singleton fields: accessing a lazy singleton
            // getter here could create game state just to identify a bucket.
            if (SchedulerInstance.GetValue(null) is SimAndRenderScheduler scheduler)
                CollectScheduler(scheduler, result);
            if (StateManagerInstance.GetValue(null) is StateMachineManager manager)
                CollectDefinitions(manager, result);
            return result;
        }

        internal static void RecordCurrentOrigins()
            => CaptureBeforeRetirement("existing registries", () => ReadFactoryOrigins());

        // Both registries can retire before the bucket graph. Capture their
        // completed ownership before the original Clear/Reset discards it.
        internal static void BeforeDefinitionRegistryClear(StateMachineManager manager)
            => CaptureBeforeRetirement("StateMachineManager.Clear", () => CollectDefinitions(manager, null, true));

        internal static void BeforeSchedulerReset(SimAndRenderScheduler scheduler)
            => CaptureBeforeRetirement("SimAndRenderScheduler.Reset", () => CollectScheduler(scheduler, null, true));

        private static void CaptureBeforeRetirement(string source, System.Action capture)
        {
            try { capture(); }
            catch (Exception error)
            {
                // Observation must never cancel ordinary game/UI cleanup. A
                // missing origin is rejected if canonical dispatch later needs
                // it, with this bounded failure context instead of a local key.
                if (RetirementErrors.Count == 8) RetirementErrors.Dequeue();
                string message = source + ": " + error.GetType().Name + ": " + error.Message;
                RetirementErrors.Enqueue(message.Length > 2048 ? message.Substring(0, 2048) : message);
            }
        }

        private static void CollectScheduler(SimAndRenderScheduler scheduler,
            Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> keys, bool retiring = false)
        {
            var table = SchedulerBuckets.GetValue(scheduler) as IDictionary
                ?? throw new InvalidOperationException("Scheduler bucket table is unavailable.");
            foreach (DictionaryEntry registration in table)
            {
                string name = registration.Key as string;
                object entry = registration.Value;
                var siblings = RequireField(entry.GetType(), "buckets").GetValue(entry)
                    as StateMachineUpdater.BaseUpdateBucket[]
                    ?? throw new InvalidOperationException("Scheduler bucket family is unavailable.");
                for (int index = 0; index < siblings.Length; index++)
                {
                    StateMachineUpdater.BaseUpdateBucket bucket = siblings[index];
                    if (bucket == null || !string.Equals(bucket.name, name, StringComparison.Ordinal))
                        throw new InvalidOperationException("Scheduler bucket family identity changed.");
                    var key = new BucketKey(bucket, 0, name, string.Empty, -1, index);
                    RecordOrigin(bucket, key, scheduler, false, retiring);
                    if (keys != null) AddOrigin(keys, bucket, key);
                }
            }
        }

        private static void CollectDefinitions(StateMachineManager manager,
            Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> keys, bool retiring = false)
        {
            var machines = StateMachines.GetValue(manager) as IDictionary
                ?? throw new InvalidOperationException("State-machine definition table is unavailable.");
            foreach (DictionaryEntry definition in machines)
            {
                var machine = definition.Value as StateMachine
                    ?? throw new InvalidOperationException("A registered state-machine definition is unavailable.");
                if (!(definition.Key is Type type) || type != machine.GetType())
                    throw new InvalidOperationException("State-machine definition identity changed.");
                CollectDefinition(machine, keys, retiring);
            }
        }

        private static void CollectDefinition(StateMachine machine,
            Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> keys, bool retiring)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            foreach (string name in machine.GetStateNames())
            {
                StateMachine.BaseState state = machine.GetState(name);
                if (state == null || state.updateActions == null) continue;
                for (int action = 0; action < state.updateActions.Count; action++)
                {
                    StateMachineUpdater.BaseUpdateBucket[] siblings = state.updateActions[action].buckets;
                    if (siblings == null) throw new InvalidOperationException("State update bucket family is unavailable.");
                    for (int index = 0; index < siblings.Length; index++)
                    {
                        StateMachineUpdater.BaseUpdateBucket bucket = siblings[index];
                        if (bucket == null) throw new InvalidOperationException("State update bucket registration is incomplete.");
                        var key = new BucketKey(bucket, 1, machine.GetType().FullName, state.name, action, index);
                        RecordOrigin(bucket, key, machine, true, retiring);
                        if (keys != null) AddOrigin(keys, bucket, key);
                    }
                }
            }
        }

        private static void RecordOrigin(StateMachineUpdater.BaseUpdateBucket bucket, BucketKey key, object owner, bool isDefinition, bool retiring)
        {
            if (FactoryOrigins.TryGetValue(bucket, out FactoryOrigin previous))
            {
                if (previous.Key.CompareTo(key) != 0 || previous.IsDefinition != isDefinition
                    || !previous.Owner.TryGetTarget(out object oldOwner) || !ReferenceEquals(oldOwner, owner))
                    throw new InvalidOperationException("A bucket changed its completed factory origin: " + previous.Key + " / " + key);
            }
            else
            {
                previous = new FactoryOrigin(key, owner, isDefinition);
                FactoryOrigins.Add(bucket, previous);
            }
            if (retiring && !previous.Retired)
            {
                previous.Retired = true;
                RetirementRevision++;
            }
        }

        private static string DescribeOrigin(StateMachineUpdater.BaseUpdateBucket bucket)
        {
            string description = "type=" + bucket.GetType().FullName + ", count=" + bucket.count;
            if (!FactoryOrigins.TryGetValue(bucket, out FactoryOrigin origin)) return description + ", origin=unknown";
            description += ", lifecycle=" + (origin.Retired ? "retired" : "current") + ", origin=" + origin.Key;
            if (!origin.Owner.TryGetTarget(out object owner)) return description + ", registry=removed, owner=collected";
            bool current;
            if (origin.IsDefinition)
            {
                object manager = StateManagerInstance.GetValue(null);
                var definitions = manager == null ? null : StateMachines.GetValue(manager) as IDictionary;
                current = definitions != null && ReferenceEquals(definitions[owner.GetType()], owner);
            }
            else current = ReferenceEquals(SchedulerInstance.GetValue(null), owner);
            // Local identity is diagnostic only and is never used by CompareTo.
            return description + ", registry=" + (current ? "current" : "removed")
                + ", ownerLocalIdentity=" + RuntimeHelpers.GetHashCode(owner);
        }

        private static void AddOrigin(Dictionary<StateMachineUpdater.BaseUpdateBucket, BucketKey> keys,
            StateMachineUpdater.BaseUpdateBucket bucket, BucketKey key)
        {
            if (keys.TryGetValue(bucket, out BucketKey previous) && previous.CompareTo(key) != 0)
                throw new InvalidOperationException("A bucket has conflicting factory origins: " + previous + " / " + key);
            keys[bucket] = key;
        }

        private static FieldInfo RequireField(Type type, string name)
            => AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name);
    }
}
