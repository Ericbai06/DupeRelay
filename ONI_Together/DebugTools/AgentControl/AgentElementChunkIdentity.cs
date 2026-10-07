#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    // Reads exact native fields. No thermal getter, mutation, identity allocation or map scan.
    internal static class AgentElementChunkIdentity
    {
        internal const int ChangeLimit = 32, ChangeByteLimit = 16384;
        internal const int TargetLimit = 32, PumpByteLimit = 65536;
        private static readonly Dictionary<int, SimTemperatureTransfer> Tracked = new Dictionary<int, SimTemperatureTransfer>();
        private static readonly List<int> TrackedOrder = new List<int>();
        private static long _trackingOverflow, _pumpDropped;
        private static int _pumpBytes;
        private static JArray _pumps = new JArray();
        private static bool _enabled, _installed, _executing;
        private static long _generation, _tick = -1, _observed, _dropped;
        private static long _observationSequence;
        private static int _bytes;
        private static JArray _changes = new JArray();
        private static JArray _errors = new JArray();
        private static long _errorCount;
        private static string _installationError;

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(CellChangeMonitor), nameof(CellChangeMonitor.MarkDirty), new[] { typeof(Transform) }),
                    prefix: new HarmonyMethod(typeof(AgentElementChunkIdentity), nameof(DirtyPrefix)),
                    postfix: new HarmonyMethod(typeof(AgentElementChunkIdentity), nameof(DirtyPostfix)));
                _installed = true;
            }
            catch (Exception error) { _installationError = error.GetType().Name + ": " + error.Message; }
        }

        internal static void Reset(bool enabled)
        { _enabled = enabled; _executing = false; _generation = 0; _tick = -1; _observationSequence = 0; Tracked.Clear(); TrackedOrder.Clear(); _trackingOverflow = 0; Clear(); }
        internal static void BeginTick(long generation, long tick)
        { _generation = generation; _tick = tick; _executing = true; }
        private static void Clear() { _changes = new JArray(); _errors = new JArray(); _pumps = new JArray(); _pumpBytes = 0; _pumpDropped = 0; _errorCount = 0; _observed = _dropped = 0; _bytes = 0; }
        internal static JObject CaptureAndReset()
        {
            var result = new JObject { ["observed"] = _observed, ["dropped"] = _dropped,
                ["limit"] = ChangeLimit, ["byteLimit"] = ChangeByteLimit, ["bytes"] = _bytes,
                ["installationError"] = _installationError, ["errorCount"] = _errorCount, ["errors"] = _errors, ["events"] = _changes,
                ["trackedTargets"] = Tracked.Count, ["targetLimit"] = TargetLimit, ["trackingOverflow"] = _trackingOverflow,
                ["trackedEvictions"] = _trackingOverflow, ["trackingPolicy"] = "latest 32 objects observed through exact map/dirty callbacks; no map enumeration",
                ["pumpByteLimit"] = PumpByteLimit, ["pumpBytes"] = _pumpBytes, ["pumpDroppedTargets"] = _pumpDropped, ["pumps"] = _pumps };
            Clear(); _executing = false; return result;
        }

        internal static JObject Capture(int handle)
        {
            var unavailable = new JArray();
            try
            {
                var map = Read(null, typeof(SimTemperatureTransfer), "handleInstanceMap", unavailable) as IDictionary;
                if (map == null || !map.Contains(handle))
                    return new JObject { ["status"] = "unmapped", ["rawHandle"] = handle, ["unavailable"] = unavailable };
                var transfer = map[handle] as SimTemperatureTransfer;
                if (transfer == null || transfer.gameObject == null)
                    return new JObject { ["status"] = "destroyed_or_invalid", ["rawHandle"] = handle, ["unavailable"] = unavailable };
                Track(transfer);
                JObject result = CaptureTarget(transfer, unavailable);
                result["rawHandle"] = handle;
                result["mapHandleMatchesComponent"] = Read(transfer, transfer.GetType(), "simHandle", unavailable) is int live && live == handle;
                if (!(bool)result["mapHandleMatchesComponent"]) result["status"] = "map_component_handle_mismatch";
                result["unavailable"] = unavailable;
                return result;
            }
            catch (Exception error) { return Failure(error); }
        }

        private static JObject CaptureTarget(SimTemperatureTransfer transfer, JArray unavailable)
        {
            Transform transform = transfer.transform;
            var parents = new JArray(); Transform parent = transform.parent;
            for (int depth = 0; parent != null && depth < 4; depth++, parent = parent.parent)
                parents.Add(Identity(parent.gameObject, unavailable));
            var pickup = transfer.GetComponent<Pickupable>();
            int unavailableBeforeStorage = unavailable.Count;
            object storage = pickup == null ? null : Read(pickup, typeof(Pickupable), "<storage>k__BackingField", unavailable);
            var result = new JObject { ["status"] = "mapped_component_view",
                ["object"] = Identity(transfer.gameObject, unavailable),
                ["parents"] = parents, ["parentsTruncated"] = parent != null,
                ["pickupablePresent"] = pickup != null,
                ["storageOwner"] = storage is Storage owner && owner != null ? Identity(owner.gameObject, unavailable) : JValue.CreateNull(),
                ["storageStatus"] = pickup == null ? "no_pickupable" : unavailable.Count > unavailableBeforeStorage ? "field_unavailable" : storage == null ? "none" : "field_read",
                ["cellChange"] = CellChange(transform, unavailable) };
            return result;
        }

        private static void Track(SimTemperatureTransfer transfer)
        {
            if (!_enabled || transfer == null) return;
            int id = transfer.transform.GetInstanceID();
            if (!Tracked.ContainsKey(id) && Tracked.Count >= TargetLimit)
            { Tracked.Remove(TrackedOrder[0]); TrackedOrder.RemoveAt(0); _trackingOverflow++; }
            TrackedOrder.Remove(id); TrackedOrder.Add(id);
            Tracked[id] = transfer;
        }

        // Called at the actual reverse-call seam: reverse patches bypass ordinary Harmony hooks.
        internal static void ObservePump(string phase)
        {
            if (!_enabled) return;
            try
            {
                var targets = new JArray();
                var row = new JObject { ["phase"] = phase, ["targets"] = targets };
                Stamp(row);
                int rowBytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None));
                if (_pumpBytes + rowBytes > PumpByteLimit) { _pumpDropped += Tracked.Count; return; }
                _pumpBytes += rowBytes;
                for (int targetIndex = TrackedOrder.Count - 1; targetIndex >= 0; targetIndex--)
                {
                    SimTemperatureTransfer transfer = Tracked[TrackedOrder[targetIndex]];
                    JObject target;
                    try
                    {
                        var unavailable = new JArray();
                        target = transfer == null ? new JObject { ["status"] = "destroyed_or_null" } : CaptureTarget(transfer, unavailable);
                        target["rawHandle"] = transfer == null ? JValue.CreateNull() : Scalar(Read(transfer, transfer.GetType(), "simHandle", unavailable));
                        target["unavailable"] = unavailable;
                    }
                    catch (Exception error) { RecordFailure(error); target = Failure(error); }
                    int bytes = Encoding.UTF8.GetByteCount(target.ToString(Formatting.None)) + 1;
                    if (_pumpBytes + bytes > PumpByteLimit) { _pumpDropped++; continue; }
                    _pumpBytes += bytes; targets.Add(target);
                }
                _pumps.Add(row);
            }
            catch (Exception error) { RecordFailure(error); }
        }

        internal static JObject Identity(GameObject target, JArray unavailable)
        {
            if (target == null) return new JObject { ["status"] = "destroyed_or_null" };
            Transform transform = target.transform;
            Vector3 position = transform.position;
            int cell = Grid.PosToCell(position);
            KPrefabID prefab = target.GetComponent<KPrefabID>();
            var view = target.GetComponent<NativeIdentity>();
            bool saved = LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId);
            return new JObject { ["status"] = "copied_component_fields", ["localTransformId"] = transform.GetInstanceID(),
                ["localInstanceId"] = prefab == null ? JValue.CreateNull() : new JValue(prefab.InstanceID),
                ["savedInstanceId"] = saved ? new JValue(savedId) : JValue.CreateNull(), ["savedIdentityObserved"] = saved,
                ["prefabTag"] = prefab == null ? null : prefab.PrefabTag.ToString(),
                ["prefabConflicted"] = prefab == null ? JValue.CreateNull() : Scalar(Read(prefab, typeof(KPrefabID), "<conflicted>k__BackingField", unavailable)),
                ["prefabPendingDestruction"] = prefab == null ? JValue.CreateNull() : Scalar(Read(prefab, typeof(KPrefabID), "<pendingDestruction>k__BackingField", unavailable)),
                ["gridCell"] = cell, ["world"] = Grid.IsValidCell(cell) ? new JValue(Grid.WorldIdx[cell]) : JValue.CreateNull(),
                ["position"] = Position(position), ["localPosition"] = Position(transform.localPosition),
                ["nativeIdentity"] = view == null ? JValue.CreateNull() : new JObject {
                    ["netId"] = Scalar(Read(view, typeof(NativeIdentity), "_netId", unavailable)),
                    ["revision"] = Scalar(Read(view, typeof(NativeIdentity), "_lifecycleRevision", unavailable)),
                    ["family"] = Scalar(Read(view, typeof(NativeIdentity), "_family", unavailable)),
                    ["qualification"] = "serialized component view; registry binding not queried" } };
        }

        private static JObject CellChange(Transform transform, JArray unavailable)
        {
            CellChangeMonitor monitor = Singleton<CellChangeMonitor>.Instance;
            if (monitor == null) return new JObject { ["status"] = "monitor_unavailable" };
            int id = transform.GetInstanceID();
            object width = Read(monitor, typeof(CellChangeMonitor), "gridWidth", unavailable);
            var entries = Read(monitor, typeof(CellChangeMonitor), "cellChangedHandlers", unavailable) as IDictionary;
            object entry = entries != null && entries.Contains(id) ? entries[id] : null;
            Vector3 position = transform.position;
            var result = new JObject { ["status"] = entry == null ? "entry_unavailable" : "copied_entry_fields",
                ["lastCell"] = entry == null ? JValue.CreateNull() : Scalar(Read(entry, entry.GetType(), "lastCell", unavailable)),
                ["monitorGridWidth"] = Scalar(width),
                ["monitorCell"] = width is int w ? new JValue((int)(position.y + 0.05f) * w + (int)position.x) : JValue.CreateNull(),
                ["gridCell"] = Grid.PosToCell(position) };
            foreach (string name in new[] { "pendingDirtyTransforms", "dirtyTransforms", "movingTransforms", "previouslyMovingTransforms" })
            {
                object hybrid = Read(monitor, typeof(CellChangeMonitor), name, unavailable);
                var dict = hybrid == null ? null : Read(hybrid, hybrid.GetType(), "dict", unavailable) as IDictionary;
                result[name] = dict == null ? JValue.CreateNull() : new JValue(dict.Contains(id));
            }
            return result;
        }

        private static void DirtyPrefix(Transform transform, out bool __state)
        {
            __state = false;
            if (!_enabled) return;
            try { __state = transform != null && transform.GetComponent<SimTemperatureTransfer>() != null;
                if (__state) { Track(transform.GetComponent<SimTemperatureTransfer>()); RecordDirty(transform, "before"); } }
            catch (Exception error) { RecordFailure(error); }
        }
        private static void DirtyPostfix(Transform transform, bool __state)
        { if (__state) { try { RecordDirty(transform, "after"); } catch (Exception error) { RecordFailure(error); } } }
        private static void RecordFailure(Exception error)
        {
            _errorCount++;
            if (_errors.Count < 8)
            {
                string message = error.GetType().Name + ": " + error.Message;
                _errors.Add(message.Length <= 160 ? message : message.Substring(0, 160));
            }
        }
        private static void RecordDirty(Transform transform, string phase)
        {
            _observed++;
            if (_changes.Count >= ChangeLimit || _bytes >= ChangeByteLimit) { _dropped++; return; }
            JObject row;
            try
            {
                var unavailable = new JArray();
                row = CaptureTarget(transform.GetComponent<SimTemperatureTransfer>(), unavailable);
                row["unavailable"] = unavailable;
                string source = new StackTrace(3, false).ToString();
                row["source"] = source.Length <= 2048 ? source : source.Substring(0, 2048);
                row["sourceTruncated"] = source.Length > 2048;
            }
            catch (Exception error) { RecordFailure(error); row = Failure(error); }
            Stamp(row); row["phase"] = phase;
            int bytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None));
            if (_bytes + bytes > ChangeByteLimit) { _dropped++; return; }
            _bytes += bytes; _changes.Add(row);
        }
        internal static void Stamp(JObject row)
        {
            row["generation"] = _generation; row["tick"] = _tick;
            row["window"] = _executing ? "execution" : "outsideExecution";
            row["coordinateStatus"] = _executing ? "active_execution_coordinate" : "last_known_coordinate_not_execution";
            row["unityFrame"] = Time.frameCount; row["unityTimeBits"] = Bits(Time.time);
            row["observedStopwatchStamp"] = Stopwatch.GetTimestamp();
            row["observationOrdinal"] = ++_observationSequence;
            row["nativeSimEveryTickStamp"] = ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyBootstrap.NativeSimEveryTickStamp;
            var clockUnavailable = new JArray();
            row["gameClock"] = GameClock.Instance == null ? JValue.CreateNull() : new JObject {
                ["cycle"] = Scalar(Read(GameClock.Instance, typeof(GameClock), "cycle", clockUnavailable)),
                ["timeSinceStartOfCycle"] = Scalar(Read(GameClock.Instance, typeof(GameClock), "timeSinceStartOfCycle", clockUnavailable)),
                ["unavailable"] = clockUnavailable };
        }
        internal static object Read(object owner, Type type, string name, JArray unavailable)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(owner);
            }
            unavailable.Add(type.FullName + "." + name + " field unavailable"); return null;
        }
        private static JObject Failure(Exception error) => new JObject { ["status"] = "error", ["error"] = error.GetType().Name + ": " + error.Message };
        private static JToken Scalar(object value) => value == null ? JValue.CreateNull()
            : value is float single ? new JObject { ["float32Bits"] = Bits(single) } : JToken.FromObject(value);
        private static JArray Position(Vector3 value) => new JArray(Bits(value.x), Bits(value.y), Bits(value.z));
        private static string Bits(float value) => BitConverter.ToUInt32(BitConverter.GetBytes(value), 0).ToString("x8");
    }
}
#endif
