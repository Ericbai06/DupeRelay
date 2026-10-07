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
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    internal static class AgentNavigationDecisionTrace
    {
        internal const int DecisionLimit = 16, OffsetLimit = 64, ByteLimit = 32768;
        private static bool _enabled, _installed;
        private static long _invocation, _observed, _dropped, _errors, _queryDropped;
        private static long _validateObserved, _validateDropped;
        private static JObject _counts = new JObject();
        private static int _bytes;
        private static JArray _rows = new JArray(), _sources = new JArray(), _failures = new JArray();
        private static readonly Dictionary<string, int> Sources = new Dictionary<string, int>(StringComparer.Ordinal);
        private static string _installationError;
        [ThreadStatic] private static Decision _active;
        [ThreadStatic] private static Decision _last;
        internal sealed class Decision
        {
            internal Decision Previous;
            internal Navigator Navigator;
            internal JObject Row;
            internal HashSet<int> Cells = new HashSet<int>();
            internal int ReachDepth;
            internal long QueryOrdinal;
            internal JArray Queries = new JArray();
            internal int? Result;
        }
        internal sealed class ReachState { internal Decision Decision; internal int Depth; }
        internal sealed class Reservation { internal JObject Row; }
        internal sealed class Validation { internal JObject Row; }

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(NavTactic), nameof(NavTactic.GetCellPreferences), new[] { typeof(int), typeof(CellOffset[]), typeof(Navigator) }),
                    prefix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(PreferencePrefix)),
                    postfix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(PreferencePostfix)),
                    finalizer: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(PreferenceFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(Navigator), "SetReservedCell", new[] { typeof(int) }),
                    prefix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReservationPrefix)),
                    postfix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReservationPostfix)),
                    finalizer: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReservationFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(Navigator), nameof(Navigator.GetNavigationCost), new[] { typeof(int) }),
                    postfix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(CostPostfix)));
                harmony.Patch(AccessTools.Method(typeof(Navigator), nameof(Navigator.CanReach), new[] { typeof(int) }),
                    prefix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReachPrefix)),
                    postfix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReachPostfix)),
                    finalizer: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ReachFinalizer)));
                harmony.Patch(AccessTools.Method(typeof(Navigator), "ValidatePath", new[] { typeof(PathFinder.Path).MakeByRefType(), typeof(bool).MakeByRefType() }),
                    prefix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ValidatePrefix)),
                    postfix: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ValidatePostfix)),
                    finalizer: new HarmonyMethod(typeof(AgentNavigationDecisionTrace), nameof(ValidateFinalizer)));
                _installed = true;
            }
            catch (Exception error) { _installationError = Error(error); }
        }
        internal static void Reset(bool enabled)
        { _enabled = enabled; _active = _last = null; _invocation = 0; Clear(); }
        private static void Clear()
        { _rows = new JArray(); _sources = new JArray(); _failures = new JArray(); _counts = new JObject(); Sources.Clear(); _bytes = 0; _observed = _dropped = _errors = _queryDropped = _validateObserved = _validateDropped = 0; }
        internal static JObject CaptureAndReset()
        {
            var row = new JObject { ["observed"] = _observed, ["dropped"] = _dropped, ["queryDropped"] = _queryDropped,
                ["errorCount"] = _errors, ["errors"] = _failures, ["bytes"] = _bytes, ["byteLimit"] = ByteLimit,
                ["decisionLimit"] = DecisionLimit, ["offsetLimit"] = OffsetLimit, ["installationError"] = _installationError,
                ["validateObserved"] = _validateObserved, ["validateDropped"] = _validateDropped, ["validateLimit"] = 32,
                ["methodCounts"] = _counts,
                ["events"] = _rows, ["sources"] = _sources,
                ["qualification"] = "original parameters and materialized returns only; absent reach call is not false; no path query recomputed" };
            Clear(); _last = null; return row;
        }
        private static void PreferencePrefix(NavTactic __instance, int root, CellOffset[] offsets, Navigator navigator, out Decision __state)
        {
            __state = null;
            if (!_enabled) return;
            _last = null;
            var state = new Decision { Previous = _active, Navigator = navigator };
            _active = __state = state;
            try
            {
                Count("GetCellPreferences");
                if (++_observed > DecisionLimit || _bytes >= ByteLimit) { _dropped++; return; }
                var unavailable = new JArray(); var candidates = new JArray();
                for (int i = 0; offsets != null && i < Math.Min(offsets.Length, OffsetLimit); i++)
                {
                    int cell = root + offsets[i].x + offsets[i].y * Grid.WidthInCells;
                    state.Cells.Add(cell);
                    candidates.Add(new JObject { ["index"] = i, ["x"] = offsets[i].x, ["y"] = offsets[i].y,
                        ["cell"] = cell, ["occupancy"] = Occupancy(cell, unavailable),
                        ["reachability"] = "notObservedUnlessOriginalCanReachReturned", ["weightedScore"] = "original_local_not_observed" });
                }
                var weights = new JObject();
                foreach (string field in new[] { "_overlapPenalty", "_preferredRange", "_rangePenalty", "_pathCostPenalty", "_pathXCostPenalty", "_preferredX", "_pathYCostPenalty", "_preferredY" })
                    weights[field] = Token(AgentElementChunkIdentity.Read(__instance, typeof(NavTactic), field, unavailable));
                state.Row = new JObject { ["kind"] = "preference", ["invocationId"] = ++_invocation,
                    ["rootArgument"] = root, ["offsetLength"] = offsets == null ? JValue.CreateNull() : new JValue(offsets.Length),
                    ["offsetsTruncated"] = offsets != null && offsets.Length > OffsetLimit, ["candidates"] = candidates,
                    ["tacticType"] = __instance?.GetType().FullName, ["weights"] = weights,
                    ["navigatorBefore"] = Snapshot(navigator, unavailable), ["queries"] = state.Queries, ["unavailable"] = unavailable };
                if (state.Previous?.Row != null) state.Row["parentInvocationId"] = state.Previous.Row["invocationId"].DeepClone();
                AgentElementChunkIdentity.Stamp(state.Row); Source(state.Row);
            }
            catch (Exception error) { state.Row = null; Failure(error); }
        }
        private static void PreferencePostfix(int __result, Decision __state)
        {
            if (__state?.Row == null) return;
            try { __state.Result = __result; __state.Row["chosenCell"] = __result; _last = __state;
                __state.Row["navigatorAfter"] = Snapshot(__state.Navigator, (JArray)__state.Row["unavailable"]); Add(__state.Row); }
            catch (Exception error) { Failure(error); }
        }
        private static Exception PreferenceFinalizer(Exception __exception, Decision __state)
        {
            if (__state != null)
            {
                try { if (__exception != null && __state.Row != null) { __state.Row["originalException"] = Error(__exception); Add(__state.Row); } }
                catch (Exception error) { Failure(error); }
                finally { _active = __state.Previous; }
            }
            return __exception;
        }
        private static bool Matches(Navigator navigator, int cell)
            => _active?.Row != null && ReferenceEquals(_active.Navigator, navigator) && _active.Cells.Contains(cell);
        private static void CostPostfix(Navigator __instance, int cell, int __result)
        { try { if (Matches(__instance, cell)) { Count("GetNavigationCostScoped"); Query("cost", cell, new JValue(__result)); } } catch (Exception error) { Failure(error); } }
        private static void ReachPrefix(Navigator __instance, int cell, out ReachState __state)
        {
            __state = null;
            try { if (Matches(__instance, cell)) { __state = new ReachState { Decision = _active, Depth = _active.ReachDepth }; _active.ReachDepth++; } }
            catch (Exception error) { Failure(error); }
        }
        private static void ReachPostfix(Navigator __instance, int cell, bool __result, ReachState __state)
        { try { if (__state != null && Matches(__instance, cell)) { Count("CanReachScoped"); Query("reach", cell, new JValue(__result)); } } catch (Exception error) { Failure(error); } }
        private static Exception ReachFinalizer(Exception __exception, ReachState __state)
        { if (__state != null) __state.Decision.ReachDepth = __state.Depth; return __exception; }
        private static void Query(string kind, int cell, JToken result)
        {
            if (_active.Queries.Count >= OffsetLimit * 3) { _queryDropped++; return; }
            _active.Queries.Add(new JObject { ["ordinal"] = ++_active.QueryOrdinal, ["kind"] = kind,
                ["cell"] = cell, ["result"] = result, ["nestedReach"] = _active.ReachDepth > 0 });
        }
        private static void ReservationPrefix(Navigator __instance, int cell, out Reservation __state)
        {
            __state = null; if (!_enabled) return;
            Decision pending = _last; _last = null;
            try
            {
                Count("SetReservedCell");
                if (++_observed > DecisionLimit || _bytes >= ByteLimit) { _dropped++; return; }
                var unavailable = new JArray();
                var row = new JObject { ["kind"] = "reservation", ["cellArgument"] = cell,
                    ["navigatorBefore"] = Snapshot(__instance, unavailable), ["newCellOccupancyBefore"] = Occupancy(cell, unavailable), ["unavailable"] = unavailable };
                AgentElementChunkIdentity.Stamp(row); Source(row);
                bool linked = pending != null && ReferenceEquals(pending.Navigator, __instance) && pending.Result == cell
                    && JToken.DeepEquals(pending.Row["generation"], row["generation"]) && JToken.DeepEquals(pending.Row["tick"], row["tick"])
                    && JToken.DeepEquals(pending.Row["window"], row["window"]);
                row["preferenceInvocationId"] = linked ? pending.Row["invocationId"].DeepClone() : JValue.CreateNull();
                __state = new Reservation { Row = row };
            }
            catch (Exception error) { Failure(error); }
        }
        private static void ReservationPostfix(Navigator __instance, int cell, Reservation __state)
        {
            if (__state == null) return;
            try { var errors = (JArray)__state.Row["unavailable"]; __state.Row["navigatorAfter"] = Snapshot(__instance, errors);
                __state.Row["newCellOccupancyAfter"] = Occupancy(cell, errors); Add(__state.Row); }
            catch (Exception error) { Failure(error); }
        }
        private static Exception ReservationFinalizer(Exception __exception, Reservation __state)
        {
            if (__state != null && __exception != null)
            { try { __state.Row["originalException"] = Error(__exception); Add(__state.Row); } catch (Exception error) { Failure(error); } }
            return __exception;
        }
        private static JObject Snapshot(Navigator navigator, JArray unavailable)
        {
            if (navigator == null) return new JObject { ["status"] = "unavailable" };
            object Field(string name) => AgentElementChunkIdentity.Read(navigator, typeof(Navigator), name, unavailable);
            object target = Field("<target>k__BackingField");
            var offsets = Field("<targetOffsets>k__BackingField") as CellOffset[];
            var copiedOffsets = new JArray();
            for (int i = 0; offsets != null && i < Math.Min(offsets.Length, OffsetLimit); i++)
                copiedOffsets.Add(new JObject { ["index"] = i, ["x"] = offsets[i].x, ["y"] = offsets[i].y });
            object tactic = Field("tactic");
            var weights = new JObject();
            if (tactic != null)
                foreach (string name in new[] { "_overlapPenalty", "_preferredRange", "_rangePenalty", "_pathCostPenalty", "_pathXCostPenalty", "_preferredX", "_pathYCostPenalty", "_preferredY" })
                    weights[name] = Token(AgentElementChunkIdentity.Read(tactic, typeof(NavTactic), name, unavailable));
            var row = new JObject { ["actor"] = AgentElementChunkIdentity.Identity(navigator.gameObject, unavailable),
                ["cachedCell"] = Token(Field("cachedCell")), ["reservedCell"] = Token(Field("reservedCell")),
                ["navType"] = Token(Field("CurrentNavType")), ["target"] = target is KMonoBehaviour component ? AgentElementChunkIdentity.Identity(component.gameObject, unavailable) : JValue.CreateNull(),
                ["targetOffsetsLength"] = offsets == null ? JValue.CreateNull() : new JValue(offsets.Length),
                ["targetOffsetsTruncated"] = offsets != null && offsets.Length > OffsetLimit, ["targetOffsets"] = copiedOffsets,
                ["tacticType"] = tactic?.GetType().FullName, ["tacticWeights"] = weights,
                ["cachedPath"] = Field("path") is PathFinder.Path cached ? PathSnapshot(cached) : JValue.CreateNull(),
                ["recoveryCache"] = RecoveryCache(navigator, target, unavailable) };
            if (row["reservedCell"] is JValue value && value.Type == JTokenType.Integer) row["reservedOccupancy"] = Occupancy((int)value, unavailable);
            return row;
        }
        private static JObject RecoveryCache(Navigator navigator, object target, JArray unavailable)
        {
            object Read(object value, string name) => value == null ? null
                : AgentElementChunkIdentity.Read(value, value.GetType(), name, unavailable);
            object controller = navigator.gameObject.GetComponent<StateMachineController>();
            var machines = Read(controller, "stateMachines") as IList;
            var rows = new JArray();
            for (int index = 0; machines != null && index < Math.Min(machines.Count, 64); index++)
            {
                object machine = machines[index];
                string type = machine?.GetType().FullName;
                if (type != "BreathMonitor+Instance" && type != "RecoverBreathChore+StatesInstance") continue;
                var parameters = new JObject();
                var contexts = Read(machine, "parameterContexts") as Array;
                for (int i = 0; contexts != null && i < Math.Min(contexts.Length, 64); i++)
                {
                    object context = contexts.GetValue(i);
                    string name = Read(Read(context, "parameter"), "name") as string;
                    if (name != "recoverBreathCell" && name != "recoverBreathStation" && name != "locator" && name != "recoverer") continue;
                    object value = Read(context, "value");
                    GameObject gameObject = value as GameObject ?? (value as KMonoBehaviour)?.gameObject;
                    parameters[name] = new JObject { ["scalar"] = value is int cell ? new JValue(cell) : JValue.CreateNull(),
                        ["valueType"] = value?.GetType().FullName,
                        ["object"] = gameObject == null ? JValue.CreateNull() : Identity(gameObject),
                        ["sameNavigatorTargetReference"] = value != null && target != null && (ReferenceEquals(value, target)
                            || gameObject != null && target is KMonoBehaviour component && ReferenceEquals(gameObject, component.gameObject)) };
                }
                object ownerNavigator = Read(machine, "navigator");
                rows.Add(new JObject { ["type"] = type, ["sameNavigatorReference"] = ReferenceEquals(ownerNavigator, navigator),
                    ["parameters"] = parameters, ["parameterContextsLength"] = contexts == null ? JValue.CreateNull() : new JValue(contexts.Length),
                    ["parameterContextsTruncated"] = contexts != null && contexts.Length > 64 });
            }
            return new JObject { ["status"] = machines == null ? "cached_controller_unavailable" : "copied_cached_instances",
                ["machinesCount"] = machines == null ? JValue.CreateNull() : new JValue(machines.Count),
                ["machinesTruncated"] = machines != null && machines.Count > 64, ["instances"] = rows,
                ["qualification"] = "existing controller fields only; absent chore instance does not prove absent owner; no parameter getter or SafetyQuery invoked" };
            JObject Identity(GameObject gameObject) => AgentElementChunkIdentity.Identity(gameObject, unavailable);
        }

        private static JToken Occupancy(int cell, JArray unavailable)
        {
            var instance = NavigationReservations.Instance;
            var counts = instance == null ? null : AgentElementChunkIdentity.Read(instance, typeof(NavigationReservations), "cellOccupancyDensity", unavailable) as IDictionary;
            if (counts == null) return JValue.CreateNull();
            return counts.Contains(cell) ? Token(counts[cell]) : new JValue(0);
        }
        private static JObject PathSnapshot(PathFinder.Path path)
        {
            var nodes = new JArray();
            for (int i = 0; path.nodes != null && i < Math.Min(path.nodes.Count, 4); i++)
                nodes.Add(new JObject { ["index"] = i, ["cell"] = path.nodes[i].cell,
                    ["navType"] = path.nodes[i].navType.ToString(), ["transitionId"] = path.nodes[i].transitionId });
            return new JObject { ["cost"] = path.cost, ["nodeCount"] = path.nodes == null ? JValue.CreateNull() : new JValue(path.nodes.Count),
                ["nodesTruncated"] = path.nodes != null && path.nodes.Count > 4, ["nodes"] = nodes };
        }
        private static void ValidatePrefix(Navigator __instance, PathFinder.Path path, out Validation __state)
        {
            __state = null; if (!_enabled) return;
            try
            {
                Count("ValidatePath");
                if (++_validateObserved > 32 || _bytes >= ByteLimit) { _validateDropped++; return; }
                var unavailable = new JArray();
                var row = new JObject { ["kind"] = "validation", ["navigatorBefore"] = Snapshot(__instance, unavailable),
                    ["pathBefore"] = PathSnapshot(path), ["unavailable"] = unavailable };
                AgentElementChunkIdentity.Stamp(row); Source(row); __state = new Validation { Row = row };
            }
            catch (Exception error) { Failure(error); }
        }
        private static void ValidatePostfix(Navigator __instance, PathFinder.Path path, bool atNextNode, bool __result, Validation __state)
        {
            if (__state == null) return;
            try { __state.Row["originalResult"] = __result; __state.Row["atNextNode"] = atNextNode; __state.Row["pathAfter"] = PathSnapshot(path);
                __state.Row["navigatorAfter"] = Snapshot(__instance, (JArray)__state.Row["unavailable"]); Add(__state.Row); }
            catch (Exception error) { Failure(error); }
        }
        private static Exception ValidateFinalizer(Exception __exception, Validation __state)
        {
            if (__state != null && __exception != null)
            { try { __state.Row["originalException"] = Error(__exception); Add(__state.Row); } catch (Exception error) { Failure(error); } }
            return __exception;
        }
        private static void Source(JObject row)
        {
            string source = new StackTrace(3, false).ToString(); bool truncated = source.Length > 2048;
            if (truncated) source = source.Substring(0, 2048);
            if (!Sources.TryGetValue(source, out int id))
            {
                int bytes = Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(source)) + 1;
                if (_bytes + bytes > ByteLimit) { row["sourceId"] = -1; row["sourceTruncated"] = true; return; }
                id = _sources.Count; _sources.Add(source); Sources[source] = id; _bytes += bytes;
            }
            row["sourceId"] = id; row["sourceTruncated"] = truncated;
        }
        private static void Add(JObject row)
        {
            int bytes = Encoding.UTF8.GetByteCount(row.ToString(Formatting.None)) + 1;
            if (_bytes + bytes > ByteLimit) { _dropped++; return; }
            _bytes += bytes; _rows.Add(row);
        }
        private static JToken Token(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value);
        private static void Count(string name) => _counts[name] = ((long?)_counts[name] ?? 0) + 1;
        private static string Error(Exception error) { string text = error.GetType().Name + ": " + error.Message; return text.Length <= 160 ? text : text.Substring(0, 160); }
        private static void Failure(Exception error) { _errors++; if (_failures.Count < 8) _failures.Add(Error(error)); }
    }
}
#endif
