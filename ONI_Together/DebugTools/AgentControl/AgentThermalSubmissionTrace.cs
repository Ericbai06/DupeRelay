#if DEBUG
using System;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    // Exact original payload scope. No temperature/cache getter, map scan or simulation query.
    internal static class AgentThermalSubmissionTrace
    {
        internal const int RowLimit = 16, ByteLimit = 16384;
        private static bool _enabled, _installed;
        private static long _nextId, _observed, _dropped, _errors;
        private static int _bytes;
        private static string _installationError;
        private static JArray _rows = new JArray(), _failures = new JArray();
        [ThreadStatic] private static Scope _active;
        internal sealed class Scope { internal Scope Previous; internal long? Id; }
        internal static long? ActiveContextId => _active?.Id;
        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(StructureTemperatureComponents), "UpdateSimState", new[] { typeof(StructureTemperaturePayload).MakeByRefType() }),
                    prefix: new HarmonyMethod(typeof(AgentThermalSubmissionTrace), nameof(Prefix)),
                    finalizer: new HarmonyMethod(typeof(AgentThermalSubmissionTrace), nameof(Finalizer)));
                _installed = true;
            }
            catch (Exception error) { _installationError = error.GetType().Name + ": " + error.Message; }
        }
        internal static void Reset(bool enabled)
        { _enabled = enabled; _active = null; _nextId = 0; Clear(); }
        private static void Clear()
        { _rows = new JArray(); _failures = new JArray(); _observed = _dropped = _errors = 0; _bytes = 0; }
        internal static JObject CaptureAndReset()
        {
            var result = new JObject { ["limit"] = RowLimit, ["byteLimit"] = ByteLimit, ["bytes"] = _bytes,
                ["observed"] = _observed, ["dropped"] = _dropped, ["errorCount"] = _errors,
                ["installationError"] = _installationError, ["events"] = _rows, ["errors"] = _failures,
                ["coverage"] = "exact original UpdateSimState payload copied at entry; linked submissions only while that original invocation is active; static ExhaustHeat owner is not observed" };
            Clear(); return result;
        }
        // Harmony copies the original ref struct by value; never write the native ref argument.
        private static void Prefix(StructureTemperaturePayload payload, out Scope __state)
        {
            __state = null;
            if (!_enabled) return;
            var scope = new Scope { Previous = _active };
            __state = scope; _active = scope; _observed++;
            try
            {
                if (_rows.Count >= RowLimit) { _dropped++; return; }
                long id = ++_nextId;
                var unavailable = new JArray();
                var row = new JObject { ["contextId"] = id, ["source"] = "StructureTemperatureComponents.UpdateSimState(ref StructureTemperaturePayload)",
                    ["rawSimHandle"] = payload.simHandleCopy, ["enabled"] = payload.enabled, ["bypass"] = payload.bypass,
                    ["overrideExtents"] = payload.overrideExtents, ["overriddenExtents"] = Fields(payload.overriddenExtents),
                    ["pendingEnergyModifications"] = Bits(payload.pendingEnergyModifications), ["maxTemperature"] = Bits(payload.maxTemperature),
                    ["isActiveStatusItemSet"] = payload.isActiveStatusItemSet,
                    ["owner"] = payload.building == null ? JValue.CreateNull() : AgentElementChunkIdentity.Identity(payload.building.gameObject, unavailable) };
                object primary = AgentElementChunkIdentity.Read(payload, typeof(StructureTemperaturePayload), "primaryElementBacking", unavailable);
                row["primaryCachedTemperature"] = primary == null ? JValue.CreateNull() : Scalar(AgentElementChunkIdentity.Read(primary, typeof(PrimaryElement), "_Temperature", unavailable));
                row["primaryElementId"] = primary == null ? JValue.CreateNull() : Scalar(AgentElementChunkIdentity.Read(primary, typeof(PrimaryElement), "ElementID", unavailable));
                row["unavailable"] = unavailable;
                AgentElementChunkIdentity.Stamp(row);
                int bytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None));
                if (_bytes + bytes > ByteLimit) { _dropped++; return; }
                _bytes += bytes; _rows.Add(row); scope.Id = id;
            }
            catch (Exception error) { _dropped++; RecordError(error); }
        }
        private static Exception Finalizer(Exception __exception, Scope __state)
        {
            if (__state != null) _active = __state.Previous;
            return __exception;
        }
        private static void RecordError(Exception error)
        { _errors++; if (_failures.Count < 8) _failures.Add(error.GetType().Name + ": " + error.Message.Substring(0, Math.Min(error.Message.Length, 160))); }
        private static JObject Fields(Extents extents) => new JObject { ["x"] = extents.x, ["y"] = extents.y, ["width"] = extents.width, ["height"] = extents.height };
        private static JObject Bits(float value) => new JObject { ["float32Bits"] = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0).ToString("x8") };
        private static JToken Scalar(object value) => value == null ? JValue.CreateNull() : value is float single ? Bits(single) : JToken.FromObject(value);
    }
}
#endif
