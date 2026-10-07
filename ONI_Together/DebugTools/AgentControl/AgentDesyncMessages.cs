#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    // Observes managed call entry, not native acceptance or a native grid writer.
    internal static class AgentDesyncMessages
    {
        internal const int EventLimit = 128;
        internal const int ByteLimit = 65536;
        internal const int SourceLimit = 64;
        internal const int CompactLimit = 128, CompactByteLimit = 65536;
        private static JArray _compact = new JArray(), _compactMethods = new JArray();
        private static Dictionary<string, int> _compactMethodIds = new Dictionary<string, int>(StringComparer.Ordinal);
        private static int _compactBytes;
        private static long _compactDropped, _compactErrors;
        private static readonly object Gate = new object();
        private static readonly HashSet<string> Targets = new HashSet<string>(new[]
        {
            "ModifyCell", "ModifyMass", "ModifyEnergy", "ConsumeMass", "EmitMass",
            "AddRemoveSubstance", "ReplaceElement", "ReplaceAndDisplaceElement", "Dig",
            "AddElementChunk", "MoveElementChunk", "SetElementChunkData", "RemoveElementChunk",
            "ModifyElementChunkEnergy", "ModifyElementChunkTemperatureAdjuster",
            "AddElementConsumer", "SetElementConsumerData", "RemoveElementConsumer",
            "AddElementEmitter", "ModifyElementEmitter", "RemoveElementEmitter",
            "AddBuildingHeatExchange", "ModifyBuildingHeatExchange", "RemoveBuildingHeatExchange",
            "ModifyBuildingEnergy", "RegisterBuildingToBuildingHeatExchange",
            "AddBuildingToBuildingHeatExchange", "RemoveBuildingInContactFromBuildingToBuildingHeatExchange",
            "RemoveBuildingToBuildingHeatExchange", "ModifyDiseaseOnCell", "ConsumeDisease",
            "AddDiseaseEmitter", "ModifyDiseaseEmitter", "RemoveDiseaseEmitter",
            "SetInsulation", "SetStrength", "SetCellProperties", "ClearCellProperties",
            "ModifyRadiationOnCell", "ModifyRadiationParams", "ModifyCellWorldZone", "SetBackwallData"
        }, StringComparer.Ordinal);
        private static readonly Dictionary<MethodBase, ParameterInfo[]> Parameters = new Dictionary<MethodBase, ParameterInfo[]>();
        private static readonly JArray Installed = new JArray();
        private static readonly JArray InstallErrors = new JArray();
        private static readonly JArray Unsupported = new JArray();
        private static JObject _methodCounts = new JObject(), _cellCounts = new JObject();
        private static ulong _sequenceHash = 14695981039346656037UL;
        private static long _cellCountsDropped;
        private static JArray _events = new JArray(), _sources = new JArray(), _errors = new JArray();
        private static Dictionary<string, int> _sourceIds = new Dictionary<string, int>(StringComparer.Ordinal);
        private static bool _enabled, _executing;
        private static long _generation, _tick = -1, _ordinal, _dropped, _sourceDropped, _errorCount;
        private static int _bytes;

        internal static void Install(Harmony harmony)
        {
            AgentElementChunkIdentity.Install(harmony);
            AgentNavigationDecisionTrace.Install(harmony);
            AgentThermalSubmissionTrace.Install(harmony);
            AgentThermalWriterTrace.Install(harmony);
            foreach (MethodInfo method in typeof(SimMessages).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(method => Targets.Contains(method.Name)).OrderBy(Signature, StringComparer.Ordinal))
            {
                try
                {
                    if (!CanObserve(method)) throw new InvalidOperationException("no safe managed method body");
                    if (Parameters.ContainsKey(method)) continue;
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(AgentDesyncMessages), nameof(ObservePrefix)));
                    Parameters[method] = method.GetParameters();
                    Installed.Add(Signature(method));
                }
                catch (Exception error) { if (InstallErrors.Count < 64) InstallErrors.Add(Signature(method) + ": " + error.GetType().Name); }
            }
            foreach (string missing in Targets.Where(name => !typeof(SimMessages).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Any(method => method.Name == name)).OrderBy(name => name))
                if (Unsupported.Count < 64 && !Unsupported.Any(item => (string)item == missing)) Unsupported.Add(missing);
        }

        internal static bool CanObserve(MethodInfo method) => method.IsStatic && !method.ContainsGenericParameters
            && !method.DeclaringType.ContainsGenericParameters && !method.IsAbstract
            && (method.Attributes & MethodAttributes.PinvokeImpl) == 0
            && (method.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Native | MethodImplAttributes.Runtime)) == 0
            && method.GetMethodBody() != null
            && !method.GetParameters().Any(parameter => parameter.ParameterType.IsPointer || parameter.ParameterType.IsByRef);

        internal static void Reset(bool enabled)
        {
            lock (Gate)
            {
                _enabled = enabled;
                _executing = false;
                _generation = 0;
                _tick = -1;
                ClearBatch();
                AgentElementChunkIdentity.Reset(enabled);
                AgentNavigationDecisionTrace.Reset(enabled);
                AgentThermalSubmissionTrace.Reset(enabled);
                AgentThermalWriterTrace.Reset(enabled);
            }
        }

        internal static void BeginTick(long generation, long tick)
        {
            lock (Gate)
            {
                // Preserve input between execution windows; each row keeps its own coordinate.
                _generation = generation;
                _tick = tick;
                _executing = true;
                AgentElementChunkIdentity.BeginTick(generation, tick);
            }
        }

        internal static JObject CaptureAndReset()
        {
            lock (Gate)
            {
                var result = new JObject
                {
                    ["enabled"] = _enabled,
                    ["coverage"] = "observed managed submission entry; not native writer or proof of acceptance; wrappers and funnels both appear",
                    ["limitations"] = "native-internal writes, unlisted methods, object graphs and caller instance identity are not observed; no native-frame consumption attribution",
                    ["installedMethods"] = Installed.DeepClone(), ["installationErrors"] = InstallErrors.DeepClone(),
                    ["unsupportedCoverage"] = Unsupported.DeepClone(),
                    ["methodCounts"] = _methodCounts, ["cellCounts"] = _cellCounts,
                    ["cellCountsDropped"] = _cellCountsDropped,
                    ["inputProjectionSequenceHash"] = _sequenceHash.ToString("x16", CultureInfo.InvariantCulture),
                    ["sequenceHashCoverage"] = "FNV1a64 ordered method+phase+scalar/public-field argument projection for all observed calls, including dropped rows; excludes local handles, sources and uninspected object contents; equality is not proof",
                    ["eventLimit"] = EventLimit, ["byteLimit"] = ByteLimit,
                    ["sourceLimit"] = SourceLimit, ["encodedEventAndSourceBytes"] = _bytes,
                    ["observedCount"] = _ordinal, ["dropped"] = _dropped,
                    ["sourceDropped"] = _sourceDropped, ["errorCount"] = _errorCount,
                    ["events"] = _events, ["sources"] = _sources, ["errors"] = _errors
                };
                result["compactInputs"] = new JObject { ["limit"] = CompactLimit, ["byteLimit"] = CompactByteLimit,
                    ["bytes"] = _compactBytes, ["observed"] = _ordinal, ["dropped"] = _compactDropped, ["errorCount"] = _compactErrors,
                    ["unencoded"] = _ordinal - _compact.Count - _compactDropped,
                    ["coverage"] = "original managed entry ordinal and encoded arguments; independent of source/object row budget; local handles remain explicitly noncomparable",
                    ["methods"] = _compactMethods, ["events"] = _compact };
                result["thermalSubmitContexts"] = AgentThermalSubmissionTrace.CaptureAndReset();
                result["thermalWriters"] = AgentThermalWriterTrace.CaptureAndReset();
                result["elementChunkChanges"] = AgentElementChunkIdentity.CaptureAndReset();
                result["navigationDecisions"] = AgentNavigationDecisionTrace.CaptureAndReset();
                ClearBatch();
                _executing = false;
                return result;
            }
        }

        private static void ClearBatch()
        {
            _events = new JArray(); _sources = new JArray(); _errors = new JArray();
            _compact = new JArray(); _compactMethods = new JArray();
            _compactMethodIds = new Dictionary<string, int>(StringComparer.Ordinal);
            _compactBytes = 0; _compactDropped = _compactErrors = 0;
            _sourceIds = new Dictionary<string, int>(StringComparer.Ordinal);
            _ordinal = _dropped = _sourceDropped = _errorCount = 0;
            _bytes = 0;
            _methodCounts = new JObject(); _cellCounts = new JObject();
            _cellCountsDropped = 0; _sequenceHash = 14695981039346656037UL;
        }

        private static void ObservePrefix(MethodBase __originalMethod, object[] __args)
        {
            if (!_enabled) return;
            try
            {
                lock (Gate)
                {
                    long ordinal = ++_ordinal;
                    string methodSignature = Signature(__originalMethod);
                    _methodCounts[methodSignature] = ((long?)_methodCounts[methodSignature] ?? 0) + 1;
                    if (!Parameters.TryGetValue(__originalMethod, out ParameterInfo[] parameters))
                        parameters = __originalMethod.GetParameters();
                    var args = new JObject();
                    var cells = new JArray();
                    for (int index = 0; index < parameters.Length; index++)
                    {
                        string name = parameters[index].Name ?? ("arg" + index);
                        object value = index < __args.Length ? __args[index] : null;
                        args[name] = Encode(value, name, 0);
                        if ((name == "gameCell" || name == "game_cell" || name == "cell") && value is int cell)
                            {
                            cells.Add(cell);
                            string key = cell.ToString(CultureInfo.InvariantCulture);
                            if (_cellCounts[key] != null || _cellCounts.Count < 256)
                                _cellCounts[key] = ((long?)_cellCounts[key] ?? 0) + 1;
                            else _cellCountsDropped++;
                        }
                    }
                    HashProjection(methodSignature, args);
                    RecordCompact(methodSignature, ordinal, args);
                    if (_events.Count >= EventLimit || _bytes >= ByteLimit) { _dropped++; return; }
                    var row = new JObject
                    {
                        ["generation"] = _generation, ["tick"] = _tick,
                        ["phase"] = _executing ? "execution" : "outsideExecution",
                        ["ordinal"] = ordinal, ["method"] = methodSignature,
                        ["cells"] = cells, ["stablePrefabId"] = JValue.CreateNull(),
                        ["identityStatus"] = "unknown: static submission does not expose caller instance",
                        ["args"] = args
                    };
                    if ((__originalMethod.Name == "MoveElementChunk" || __originalMethod.Name == "SetElementChunkData"
                        || __originalMethod.Name == "ModifyElementChunkEnergy" || __originalMethod.Name == "RemoveElementChunk")
                        && __args.Length > 0 && __args[0] is int chunkHandle)
                        row["objectBinding"] = AgentElementChunkIdentity.Capture(chunkHandle);
                    string source = CaptureSource();
                    bool known = _sourceIds.TryGetValue(source, out int sourceId);
                    int sourceBytes = known ? 0 : Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(source));
                    bool canAddSource = known || (_sources.Count < SourceLimit && _bytes + sourceBytes < ByteLimit);
                    if (!canAddSource) { sourceId = -1; _sourceDropped++; sourceBytes = 0; }
                    else if (!known) sourceId = _sources.Count;
                    row["sourceId"] = sourceId;
                    int rowBytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None));
                    if (_bytes + rowBytes + sourceBytes > ByteLimit) { _dropped++; return; }
                    if (canAddSource && !known) { _sourceIds.Add(source, sourceId); _sources.Add(source); }
                    _bytes += rowBytes + sourceBytes;
                    _events.Add(row);
                }
            }
            catch (Exception error)
            {
                lock (Gate)
                {
                    _errorCount++;
                    if (_errors.Count < 8) _errors.Add(error.GetType().Name + ": " + Clip(error.Message, 160));
                }
            }
        }

        private static void RecordCompact(string method, long ordinal, JObject args)
        {
            try
            {
                if (_compact.Count >= CompactLimit) { _compactDropped++; return; }
                bool known = _compactMethodIds.TryGetValue(method, out int methodId);
                if (!known) methodId = _compactMethods.Count;
                var row = new JObject { ["generation"] = _generation, ["tick"] = _tick,
                    ["phase"] = _executing ? "execution" : "outsideExecution", ["ordinal"] = ordinal,
                    ["methodId"] = methodId, ["args"] = args.DeepClone(),
                    ["thermalContextId"] = AgentThermalSubmissionTrace.ActiveContextId };
                int bytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None))
                    + (known ? 0 : Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(method)));
                if (_compactBytes + bytes > CompactByteLimit) { _compactDropped++; return; }
                if (!known) { _compactMethodIds.Add(method, methodId); _compactMethods.Add(method); }
                _compactBytes += bytes; _compact.Add(row);
            }
            catch { _compactErrors++; _compactDropped++; }
        }

        private static JToken Encode(object value, string name, int depth)
        {
            if (value == null) return JValue.CreateNull();
            Type type = value.GetType();
            bool local = name.IndexOf("handle", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("handler", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("callback", StringComparison.OrdinalIgnoreCase) >= 0
                || name.StartsWith("on_", StringComparison.Ordinal);
            JToken token;
            if (value is float single) token = new JObject { ["float32Bits"] = BitConverter.ToUInt32(BitConverter.GetBytes(single), 0).ToString("x8", CultureInfo.InvariantCulture) };
            else if (value is double number) token = new JObject { ["float64Bits"] = BitConverter.ToUInt64(BitConverter.GetBytes(number), 0).ToString("x16", CultureInfo.InvariantCulture) };
            else if (type.IsEnum) token = new JObject { ["enumType"] = type.FullName, ["value"] = Convert.ToString(value, CultureInfo.InvariantCulture), ["numeric"] = Convert.ToString(Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) };
            else if (value is IntPtr || value is UIntPtr) return new JObject { ["unavailable"] = "process-local pointer", ["crossPeerComparable"] = false };
            else if (type.IsPrimitive || value is decimal) token = new JValue(value);
            else if (value is string text) token = new JValue(Clip(text, 128));
            else if (type.IsValueType && depth < 1)
            {
                var fields = new JObject();
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public).Take(12))
                    fields[field.Name] = Encode(field.GetValue(value), field.Name, depth + 1);
                token = new JObject { ["type"] = type.FullName, ["publicFields"] = fields, ["coverage"] = "up to 12 public fields, depth 1" };
            }
            else token = new JObject { ["type"] = type.FullName, ["unavailable"] = "object payload not inspected" };
            return local ? new JObject { ["value"] = token, ["crossPeerComparable"] = false, ["identity"] = "process-local handle or callback; not stable entity id" } : token;
        }

        private static void HashProjection(string method, JObject args)
        {
            var comparable = new JObject();
            foreach (var argument in args.Properties())
                if (!(argument.Value is JObject value && (bool?)value["crossPeerComparable"] == false))
                    comparable[argument.Name] = argument.Value.DeepClone();
            string text = method + "|" + (_executing ? "execution" : "outsideExecution") + "|" + comparable.ToString(Formatting.None) + "\n";
            foreach (byte value in Encoding.UTF8.GetBytes(text))
                _sequenceHash = unchecked((_sequenceHash ^ value) * 1099511628211UL);
        }

        private static string CaptureSource()
        {
            var source = new StringBuilder();
            var trace = new StackTrace(2, false);
            for (int index = 0; index < trace.FrameCount && index < 12; index++)
            {
                MethodBase method = trace.GetFrame(index)?.GetMethod();
                if (method == null || method.DeclaringType == typeof(AgentDesyncMessages)) continue;
                if (source.Length > 0) source.Append(" <- ");
                source.Append(method.DeclaringType?.FullName).Append('.').Append(method.Name);
                if (source.Length >= 2048) break;
            }
            return Clip(source.ToString(), 2048);
        }

        private static string Signature(MethodBase method) => method.DeclaringType?.FullName + "." + method.Name
            + "(" + string.Join(",", method.GetParameters().Select(parameter => parameter.ParameterType.FullName)) + ")";
        private static string Clip(string value, int limit) => value != null && value.Length > limit ? value.Substring(0, limit) : value;
    }
}
#endif
