#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native;

namespace ONI_Together.DebugTools.AgentControl
{
    // Read original cached values only. GetData is observed after the native call; never invoked by diagnostics.
    internal static class AgentThermalWriterTrace
    {
        internal const int RowLimit = 16, ByteLimit = 16384;
        private static bool _enabled, _installed;
        private static long _observed, _dropped, _errors, _filtered, _nextId;
        private static int _bytes;
        private static string _installationError;
        private static HashSet<long> _targets = new HashSet<long>();
        private static JArray _rows = new JArray(), _failures = new JArray(), _sources = new JArray();
        private static readonly Dictionary<string, int> SourceIds = new Dictionary<string, int>();
        [ThreadStatic] private static Scope _active;
        internal sealed class Scope
        {
            internal Scope Previous;
            internal string Kind;
            internal HandleVector<int>.Handle Handle;
            internal PrimaryElement Primary;
            internal JObject Row;
            internal bool Recorded, Filtered;
        }

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(StructureTemperatureComponents), "OnActiveChanged", new[] { typeof(HandleVector<int>.Handle) }),
                    prefix: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(ActivePrefix)),
                    finalizer: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(WriterFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(StructureTemperatureComponents), "OnSetTemperature", new[] { typeof(PrimaryElement), typeof(float) }),
                    prefix: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(SetPrefix)),
                    finalizer: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(WriterFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(PrimaryElement), "OnSerializing", Type.EmptyTypes),
                    prefix: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(SerializePrefix)),
                    finalizer: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(WriterFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(KSplitCompactedVector<StructureTemperatureHeader, StructureTemperaturePayload>), "GetData",
                    new[] { typeof(HandleVector<int>.Handle), typeof(StructureTemperatureHeader).MakeByRefType(), typeof(StructureTemperaturePayload).MakeByRefType() }),
                    postfix: new HarmonyMethod(typeof(AgentThermalWriterTrace), nameof(DataPostfix)));
                _installed = true;
            }
            catch (Exception error) { _installationError = Describe(error); }
        }

        internal static long[] ValidateTargets(JToken value)
        {
            if (value == null) return Array.Empty<long>();
            if (!(value is JArray array) || array.Count > 16) throw new ArgumentException("thermalWriterNetIds must contain at most 16 distinct positive canonical NetIds.");
            var ids = new HashSet<long>();
            foreach (JToken item in array)
            {
                if (item.Type != JTokenType.Integer || !long.TryParse(item.ToString(), out long id) || id <= 0 || !ids.Add(id))
                    throw new ArgumentException("thermalWriterNetIds must contain distinct positive canonical NetIds.");
            }
            var result = new long[ids.Count]; ids.CopyTo(result); Array.Sort(result); return result;
        }
        internal static void SetTargets(long[] ids) => _targets = new HashSet<long>(ids);
        internal static void Reset(bool enabled) { _enabled = enabled; _active = null; _targets.Clear(); _nextId = 0; Clear(); }
        private static void Clear() { _rows = new JArray(); _failures = new JArray(); _sources = new JArray(); SourceIds.Clear(); _observed = _dropped = _errors = _filtered = 0; _bytes = 0; }
        internal static JObject CaptureAndReset()
        {
            var targets = new List<long>(_targets); targets.Sort();
            var result = new JObject { ["limit"] = RowLimit, ["byteLimit"] = ByteLimit, ["bytes"] = _bytes,
                ["observed"] = _observed, ["dropped"] = _dropped, ["filtered"] = _filtered, ["errorCount"] = _errors,
                ["installationError"] = _installationError, ["events"] = _rows, ["sources"] = _sources, ["errors"] = _failures,
                ["watchedNetIds"] = new JArray(targets),
                ["coverage"] = "original writer before/after cached fields; exact active GetData out copies only; no new GetData or Temperature query; missing original GetData is explicit" };
            Clear(); return result;
        }

        private static Scope Begin(string kind, PrimaryElement primary)
        {
            if (!_enabled) return null;
            var scope = new Scope { Previous = _active, Kind = kind, Primary = primary };
            _active = scope; _observed++;
            try
            {
                scope.Row = new JObject { ["writerInvocationId"] = ++_nextId, ["writer"] = kind };
                AgentElementChunkIdentity.Stamp(scope.Row);
                if (primary != null)
                {
                    scope.Filtered = primary.GetComponent<Building>() == null;
                    if (!scope.Filtered && _targets.Count != 0)
                    {
                        NativeIdentity identity = primary.GetComponent<NativeIdentity>();
                        object id = identity == null ? null : AgentElementChunkIdentity.Read(identity, typeof(NativeIdentity), "_netId", new JArray());
                        if (id is long netId && !_targets.Contains(netId)) scope.Filtered = true;
                    }
                    if (!scope.Filtered) ReadPrimary(scope, true);
                }
            }
            catch (Exception error) { Error(error); }
            return scope;
        }
        private static void ActivePrefix(HandleVector<int>.Handle __0, out Scope __state)
        { __state = Begin("OnActiveChanged", null); if (__state != null) __state.Handle = __0; }
        private static void SetPrefix(PrimaryElement __0, float __1, out Scope __state)
        {
            __state = Begin("OnSetTemperature", __0);
            try { if (__state?.Row != null) __state.Row["suppliedTemperature"] = Bits(__1); }
            catch (Exception error) { Error(error); }
        }
        private static void SerializePrefix(PrimaryElement __instance, out Scope __state)
            => __state = Begin("OnSerializing", __instance);

        // Native out arguments are passed by value to this observer; no ref assignment.
        private static void DataPostfix(KSplitCompactedVector<StructureTemperatureHeader, StructureTemperaturePayload> __instance,
            HandleVector<int>.Handle __0, StructureTemperatureHeader __1,
            StructureTemperaturePayload __2, bool __runOriginal)
        {
            Scope scope = _active;
            if (!_enabled || scope == null || scope.Kind == "OnSerializing" || scope.Filtered || !__runOriginal
                || !ReferenceEquals(__instance, GameComps.StructureTemperatures)) return;
            try
            {
                var unavailable = new JArray();
                var primary = AgentElementChunkIdentity.Read(__2, typeof(StructureTemperaturePayload), "primaryElementBacking", unavailable) as PrimaryElement;
                if (scope.Kind == "OnActiveChanged" && !__0.Equals(scope.Handle)) return;
                if (scope.Kind == "OnSetTemperature" && !ReferenceEquals(primary, scope.Primary)) return;
                if (scope.Row == null || scope.Row["originalGetDataObserved"] != null) return;
                scope.Primary = primary;
                scope.Row["originalGetDataObserved"] = true;
                scope.Row["headerBefore"] = new JObject { ["dirty"] = __1.dirty, ["isActiveBuilding"] = __1.isActiveBuilding,
                    ["simHandleLocal"] = __1.simHandle };
                scope.Row["payloadBefore"] = new JObject { ["enabled"] = __2.enabled, ["bypass"] = __2.bypass,
                    ["simHandleLocal"] = __2.simHandleCopy, ["pendingEnergyModifications"] = Bits(__2.pendingEnergyModifications) };
                ReadPrimary(scope, true);
                scope.Row["getDataUnavailable"] = unavailable;
            }
            catch (Exception error) { Error(error); }
        }
        private static void ReadPrimary(Scope scope, bool before)
        {
            if (scope.Row == null || scope.Filtered) return;
            var unavailable = new JArray();
            scope.Row[before ? "beforeCachedTemperature" : "afterCachedTemperature"] = scope.Primary == null ? JValue.CreateNull()
                : BitsObject(AgentElementChunkIdentity.Read(scope.Primary, typeof(PrimaryElement), "_Temperature", unavailable));
            if (before && scope.Primary != null)
                scope.Row["owner"] = AgentElementChunkIdentity.Identity(scope.Primary.gameObject, unavailable);
            scope.Row[before ? "beforeUnavailable" : "afterUnavailable"] = unavailable;
        }
        private static Exception WriterFinalizer(Exception __exception, Scope __state, bool __runOriginal)
        {
            if (__state == null) return __exception;
            try
            {
                if (!__state.Recorded) { __state.Recorded = true; if (__state.Row != null) __state.Row["originalRan"] = __runOriginal; ReadPrimary(__state, false); Record(__state, __exception); }
            }
            catch (Exception error) { _dropped++; Error(error); }
            finally { _active = __state.Previous; }
            return __exception;
        }
        private static void Record(Scope scope, Exception original)
        {
            if (scope.Filtered) { _filtered++; return; }
            if (scope.Row == null) { _dropped++; return; }
            JObject owner = scope.Row["owner"] as JObject;
            long? netId = owner?["nativeIdentity"]?.Value<long?>("netId");
            if (_targets.Count != 0 && netId.HasValue && !_targets.Contains(netId.Value)) { _filtered++; return; }
            scope.Row["watchStatus"] = _targets.Count == 0 ? "all_building_writers" : netId.HasValue ? "matched_canonical_net_id" : "owner_unavailable_not_a_confirmed_match";
            scope.Row["originalException"] = original == null ? JValue.CreateNull() : (JToken)Describe(original);
            scope.Row["originalGetDataObserved"] ??= false;
            var afterStamp = new JObject(); AgentElementChunkIdentity.Stamp(afterStamp); scope.Row["afterStamp"] = afterStamp;
            if (_rows.Count >= RowLimit) { _dropped++; return; }
            string source = new StackTrace(2, false).ToString(); bool truncated = source.Length > 2048;
            if (truncated) source = source.Substring(0, 2048);
            bool newSource = !SourceIds.TryGetValue(source, out int sourceId);
            if (newSource) sourceId = _sources.Count;
            scope.Row["sourceId"] = sourceId; scope.Row["sourceTruncated"] = truncated;
            int bytes = Encoding.UTF8.GetByteCount(scope.Row.ToString(Formatting.None))
                + (newSource ? Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(source)) : 0);
            if (_bytes + bytes > ByteLimit) { _dropped++; return; }
            if (newSource) { SourceIds.Add(source, sourceId); _sources.Add(source); }
            _bytes += bytes; _rows.Add(scope.Row);
        }
        private static JToken BitsObject(object value) => value is float temperature ? Bits(temperature) : JValue.CreateNull();
        private static JObject Bits(float value) => new JObject { ["float32Bits"] = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0).ToString("x8") };
        private static string Describe(Exception error) => error.GetType().Name + ": " + error.Message.Substring(0, Math.Min(error.Message.Length, 160));
        private static void Error(Exception error) { _errors++; if (_failures.Count < 8) _failures.Add(Describe(error)); }
    }
}
#endif
