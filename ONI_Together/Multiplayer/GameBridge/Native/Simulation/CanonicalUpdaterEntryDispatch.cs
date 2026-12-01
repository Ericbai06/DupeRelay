using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Gives updater entries a stable execution order without changing their
    /// handles. KCompactedVector's data list is the bucket's iteration order;
    /// its swap-remove history therefore becomes simulation order unless the
    /// live data and both handle-index maps are moved together.
    /// </summary>
    internal static class CanonicalUpdaterEntryDispatch
    {
        private const int MaximumExecutionTraceRows = 4096;
        private const ulong TraceOffset = 14695981039346656037UL;
        private const ulong TracePrime = 1099511628211UL;

        private readonly struct EntryKey : IComparable<EntryKey>
        {
            private readonly int _instanceId;
            private readonly string _dataType;
            private readonly int _componentOrdinal;
            private readonly string _discriminator;

            internal int InstanceId => _instanceId;
            internal string DataType => _dataType;
            internal int ComponentOrdinal => _componentOrdinal;
            internal string Discriminator => _discriminator;

            internal EntryKey(int instanceId, string dataType, int componentOrdinal, string discriminator)
            {
                _instanceId = instanceId;
                _dataType = dataType;
                _componentOrdinal = componentOrdinal;
                _discriminator = discriminator;
            }

            public int CompareTo(EntryKey other)
            {
                int order = _instanceId.CompareTo(other._instanceId);
                if (order == 0) order = StringComparer.Ordinal.Compare(_dataType, other._dataType);
                if (order == 0) order = _componentOrdinal.CompareTo(other._componentOrdinal);
                return order == 0 ? StringComparer.Ordinal.Compare(_discriminator, other._discriminator) : order;
            }

            public override string ToString()
                => _instanceId + "/" + _dataType + "/component=" + _componentOrdinal
                    + (string.IsNullOrEmpty(_discriminator) ? string.Empty : "/" + _discriminator);
        }

        private readonly struct OrderedEntry : IComparable<OrderedEntry>
        {
            internal readonly int Index;
            internal readonly EntryKey Key;

            internal OrderedEntry(int index, EntryKey key)
            {
                Index = index;
                Key = key;
            }

            public int CompareTo(OrderedEntry other) => Key.CompareTo(other.Key);
        }

        private sealed class Accessors
        {
            internal readonly object Vector;
            internal readonly IList Data;
            internal readonly IList PendingRemovals;
            internal readonly IList DataHandleIndices;
            internal readonly IList HandleItems;
            internal readonly FieldInfo EntryData;
            internal readonly bool CanContainPreviewSimulation;
            internal readonly MethodInfo Free;

            internal Accessors(object bucket, Type updaterType)
            {
                FieldInfo entriesField = AccessTools.Field(updaterType, "entries")
                    ?? throw new MissingFieldException(updaterType.FullName, "entries");
                FieldInfo pendingField = AccessTools.Field(updaterType, "pendingRemovals")
                    ?? throw new MissingFieldException(updaterType.FullName, "pendingRemovals");
                Vector = entriesField.GetValue(bucket)
                    ?? throw new InvalidOperationException("Updater bucket entry vector is unavailable.");
                PendingRemovals = pendingField.GetValue(bucket) as IList
                    ?? throw new InvalidOperationException("Updater bucket pending-removal list is unavailable.");

                Type vectorType = Vector.GetType();
                MethodInfo getDataList = vectorType.GetMethod("GetDataList", Type.EmptyTypes)
                    ?? throw new MissingMethodException(vectorType.FullName, "GetDataList");
                Data = getDataList.Invoke(Vector, null) as IList
                    ?? throw new InvalidOperationException("Updater bucket data list is unavailable.");
                Free = vectorType.GetMethod("Free", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(HandleVector<int>.Handle) }, null)
                    ?? throw new MissingMethodException(vectorType.FullName, "Free");

                FieldInfo dataHandleIndices = AccessTools.Field(typeof(KCompactedVectorBase), "dataHandleIndices")
                    ?? throw new MissingFieldException(typeof(KCompactedVectorBase).FullName, "dataHandleIndices");
                FieldInfo handles = AccessTools.Field(typeof(KCompactedVectorBase), "handles")
                    ?? throw new MissingFieldException(typeof(KCompactedVectorBase).FullName, "handles");
                DataHandleIndices = dataHandleIndices.GetValue(Vector) as IList
                    ?? throw new InvalidOperationException("Updater bucket handle-index map is unavailable.");
                var handleVector = handles.GetValue(Vector) as HandleVector<int>
                    ?? throw new InvalidOperationException("Updater bucket handle vector is unavailable.");
                HandleItems = handleVector.Items;

                Type entryType = Data.GetType().GetGenericArguments()[0];
                EntryData = AccessTools.Field(entryType, "data")
                    ?? throw new MissingFieldException(entryType.FullName, "data");
                CanContainPreviewSimulation = EntryData.FieldType.IsAssignableFrom(typeof(Klei.AI.AmountInstance))
                    || EntryData.FieldType.IsAssignableFrom(typeof(MinionIdentity));
            }
        }

        private static readonly ConditionalWeakTable<StateMachineUpdater.BaseUpdateBucket, Accessors> AccessorCache
            = new ConditionalWeakTable<StateMachineUpdater.BaseUpdateBucket, Accessors>();
        private static readonly List<string> ExecutionTraceRows = new List<string>();
        private static bool ExecutionTraceEnabled;
        private static bool ExecutionTraceTruncated;

        internal static void BeginExecutionTrace()
        {
            ExecutionTraceRows.Clear();
            ExecutionTraceTruncated = false;
            ExecutionTraceEnabled = true;
        }

        internal static string[] FinishExecutionTrace(out bool truncated)
        {
            truncated = ExecutionTraceTruncated;
            ExecutionTraceEnabled = false;
            string[] rows = ExecutionTraceRows.ToArray();
            ExecutionTraceRows.Clear();
            return rows;
        }

        /// <summary>
        /// Drains pending removals using the game's normal vector operation,
        /// then sorts the remaining updater data and repairs both inverse
        /// handle maps. The game's own Update method still performs every
        /// callback, timer update and batch operation in its original form.
        /// </summary>
        internal static void Stabilize(StateMachineUpdater.BaseUpdateBucket bucket,
            StateMachineUpdater.BucketGroup group)
        {
            if (bucket == null) throw new ArgumentNullException(nameof(bucket));
            if (group == null) throw new ArgumentNullException(nameof(group));
            if (KMonoBehaviour.isLoadingScene) return;
            if (bucket.count == 0)
            {
                RecordExecutionTrace(bucket, group, bucket.count, "single");
                return;
            }

            Type updaterType = FindUpdaterType(bucket.GetType());
            if (updaterType == null)
            {
                // The base game has one concrete bucket implementation. A
                // mod-provided bucket with several mutable entries needs its
                // own stable identity contract before it can join lockstep.
                if (bucket.count > 1 && bucket.GetType().Assembly != typeof(StateMachineUpdater).Assembly)
                    throw new InvalidOperationException("Custom simulation bucket has no canonical entry-order contract: "
                        + bucket.GetType().FullName + " [" + bucket.name + "] count=" + bucket.count);
                RecordExecutionTrace(bucket, group, bucket.count, "unsupported");
                return;
            }

            Accessors accessors = GetAccessors(bucket, updaterType);
            // UpdateBucketWithUpdater.Update drains removals before it reads
            // Count and loops. Do the same first so its swap-removes cannot
            // undo the stable order between this guard and the real Update.
            DrainPendingRemovals(accessors);

            // The printing-pod character cards instantiate MinionSelectPreview
            // with KInstantiateUI. Its normal MinionModifiers activate amounts
            // and MinionIdentity registers SIM_1000ms, but this UI prefab never
            // receives a world InstanceID. Remove only
            // these positively identified previews from simulation through the
            // scheduler, so its object-to-handle registry stays coherent and
            // later UI cleanup can safely unregister again. Neither type has
            // render callbacks; other preview components keep their UI updates.
            // Both objects remain available for attribute and card queries.
            for (int index = 0; accessors.CanContainPreviewSimulation && index < accessors.Data.Count; index++)
            {
                object data = accessors.EntryData.GetValue(accessors.Data[index]);
                GameObject owner = data is Klei.AI.AmountInstance amount ? amount.gameObject
                    : data is MinionIdentity identity ? identity.gameObject : null;
                if (owner == null) continue;
                KPrefabID prefab = owner.GetComponent<KPrefabID>();
                if (prefab != null && prefab.PrefabTag == GameTags.MinionSelectPreview)
                    SimAndRenderScheduler.instance.Remove(data);
            }
            DrainPendingRemovals(accessors);

            int count = accessors.Data.Count;
            // Preserve the existing contract for native singleton managers,
            // which need no relative order and may have no prefab owner.
            // Amounts still require identity even when only one survives.
            if (count == 0 || count == 1
                && !(accessors.EntryData.GetValue(accessors.Data[0]) is Klei.AI.AmountInstance))
            {
                RecordExecutionTrace(bucket, group, count, "single-after-removal");
                return;
            }
            if (accessors.DataHandleIndices.Count != count)
                throw new InvalidOperationException("Updater data and handle-index counts disagree: " + bucket.name);

            var ordered = new OrderedEntry[count];
            for (int index = 0; index < count; index++)
            {
                object entry = accessors.Data[index];
                object data = accessors.EntryData.GetValue(entry);
                if (!TryGetKey(data, out EntryKey key))
                {
                    if (IsPresentationDiagnostic(bucket.name))
                    {
                        RecordExecutionTrace(bucket, group, count, "presentation-unresolved");
                        return;
                    }
                    throw new InvalidOperationException("Simulation updater entry has no stable prefab identity: "
                        + bucket.name + " index=" + index + " data=" + (data?.GetType().FullName ?? "null"));
                }
                ordered[index] = new OrderedEntry(index, key);
            }

            Array.Sort(ordered);
            for (int index = 1; index < ordered.Length; index++)
                if (ordered[index - 1].Key.CompareTo(ordered[index].Key) == 0)
                    throw new InvalidOperationException("Simulation updater entries have duplicate stable identity: "
                        + bucket.name + " key=" + ordered[index].Key);

            RecordExecutionTrace(bucket, group, count, Digest(ordered));

            bool alreadyOrdered = true;
            for (int index = 0; index < ordered.Length; index++)
                if (ordered[index].Index != index)
                {
                    alreadyOrdered = false;
                    break;
                }
            if (alreadyOrdered) return;

            var sortedEntries = new object[count];
            var sortedHandleIndices = new int[count];
            for (int index = 0; index < count; index++)
            {
                int oldIndex = ordered[index].Index;
                int handleIndex = (int)accessors.DataHandleIndices[oldIndex];
                if (handleIndex < 0 || handleIndex >= accessors.HandleItems.Count
                    || (int)accessors.HandleItems[handleIndex] != oldIndex)
                    throw new InvalidOperationException("Updater vector handle map is inconsistent: "
                        + bucket.name + " entry=" + oldIndex + " handle=" + handleIndex);
                sortedEntries[index] = accessors.Data[oldIndex];
                sortedHandleIndices[index] = handleIndex;
            }

            for (int index = 0; index < count; index++)
            {
                accessors.Data[index] = sortedEntries[index];
                accessors.DataHandleIndices[index] = sortedHandleIndices[index];
                accessors.HandleItems[sortedHandleIndices[index]] = index;
            }
        }

        private static void DrainPendingRemovals(Accessors accessors)
        {
            for (int index = 0; index < accessors.PendingRemovals.Count; index++)
                accessors.Free.Invoke(accessors.Vector, new[] { accessors.PendingRemovals[index] });
            accessors.PendingRemovals.Clear();
        }

        private static Type FindUpdaterType(Type bucketType)
        {
            for (Type current = bucketType; current != null; current = current.BaseType)
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(UpdateBucketWithUpdater<>))
                    return current;
            return null;
        }

        private static Accessors GetAccessors(object bucket, Type updaterType)
            => AccessorCache.GetValue((StateMachineUpdater.BaseUpdateBucket)bucket,
                _ => new Accessors(bucket, updaterType));

        private static string Digest(OrderedEntry[] ordered)
        {
            ulong digest = TraceOffset;
            for (int index = 0; index < ordered.Length; index++)
            {
                EntryKey key = ordered[index].Key;
                AppendDigest(ref digest, key.InstanceId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                AppendDigest(ref digest, key.DataType);

                // A component's position on its GameObject can vary between
                // independently loaded peers even when it is the sole entry
                // for that owner and type. It cannot affect callback order in
                // that case, so keep it out of this execution-order fingerprint.
                // When a bucket has two same-owner/same-type entries, the
                // secondary identity does decide their relative order and is
                // therefore part of the observed sequence.
                bool samePrimaryNeighbor = index > 0
                    && SamePrimaryIdentity(key, ordered[index - 1].Key)
                    || index + 1 < ordered.Length
                    && SamePrimaryIdentity(key, ordered[index + 1].Key);
                if (samePrimaryNeighbor)
                {
                    AppendDigest(ref digest, key.ComponentOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    AppendDigest(ref digest, key.Discriminator);
                }
            }
            return digest.ToString("x16");
        }

        private static bool SamePrimaryIdentity(EntryKey left, EntryKey right)
            => left.InstanceId == right.InstanceId
                && StringComparer.Ordinal.Equals(left.DataType, right.DataType);

        private static void AppendDigest(ref ulong digest, string value)
        {
            foreach (char character in value ?? string.Empty)
            {
                digest = (digest ^ (byte)character) * TracePrime;
                digest = (digest ^ (byte)(character >> 8)) * TracePrime;
            }
            digest = (digest ^ 0xff) * TracePrime;
        }

        private static void RecordExecutionTrace(StateMachineUpdater.BaseUpdateBucket bucket,
            StateMachineUpdater.BucketGroup group, int count, string entryDigest)
        {
            if (!ExecutionTraceEnabled) return;
            if (ExecutionTraceRows.Count >= MaximumExecutionTraceRows)
            {
                ExecutionTraceTruncated = true;
                return;
            }
            ExecutionTraceRows.Add(group.updateRate + "|cursor=" + group.nextUpdateIndex
                + "|frame=" + bucket.frame + "|" + bucket.name + "|"
                + bucket.GetType().FullName + "|count=" + count + "|entries=" + entryDigest);
        }

        private static bool TryGetKey(object data, out EntryKey key)
        {
            key = default;
            if (data == null) return false;

            GameObject owner = null;
            Component identityComponent = null;
            if (data is Component component)
            {
                owner = component.gameObject;
                identityComponent = component;
            }
            else if (data is StateMachine.Instance instance)
            {
                object master = instance.GetMaster();
                if (master is Component masterComponent)
                {
                    owner = masterComponent.gameObject;
                    identityComponent = masterComponent;
                }
                else if (master is IStateMachineTarget masterTarget)
                    owner = masterTarget.gameObject;
            }
            else if (data is IStateMachineTarget target)
                owner = target.gameObject;

            if (owner == null) return false;
            KPrefabID prefab = owner.GetComponent<KPrefabID>();
            if (prefab == null || prefab.InstanceID == KPrefabID.InvalidInstanceID
                || prefab.InstanceID == 0 || prefab.conflicted)
                return false;

            int componentOrdinal = -1;
            if (identityComponent != null)
            {
                Component[] components = owner.GetComponents<Component>();
                componentOrdinal = -1;
                for (int index = 0; index < components.Length; index++)
                    if (ReferenceEquals(components[index], identityComponent))
                    {
                        componentOrdinal = index;
                        break;
                    }
                if (componentOrdinal < 0)
                    throw new InvalidOperationException("Updater identity component is not attached to its prefab owner: "
                        + prefab.InstanceID + "/" + identityComponent.GetType().FullName);
            }

            key = new EntryKey(prefab.InstanceID, data.GetType().FullName ?? data.GetType().Name,
                componentOrdinal, StableModifierName(data));
            return true;
        }

        private static string StableModifierName(object data)
        {
            // AmountInstance is an IStateMachineTarget rather than a Unity
            // Component. A duplicant can own several of them in this one
            // bucket, distinguished by the immutable Amount.Name identifier.
            FieldInfo modifier = data.GetType().GetField("modifier",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object value = modifier?.GetValue(data);
            if (value == null) return string.Empty;
            const BindingFlags memberFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            PropertyInfo nameProperty = value.GetType().GetProperty("Name", memberFlags);
            if (nameProperty != null && nameProperty.PropertyType == typeof(string))
                return (string)nameProperty.GetValue(value, null) ?? string.Empty;
            FieldInfo nameField = value.GetType().GetField("Name", memberFlags);
            return nameField != null && nameField.FieldType == typeof(string)
                ? (string)nameField.GetValue(value) ?? string.Empty
                : string.Empty;
        }

        private static bool IsPresentationDiagnostic(string bucketName)
            => bucketName != null && bucketName.IndexOf("Diagnostic", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
