#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using ONI_Together.Multiplayer.GameBridge.Native;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    // Temporary observation of the shared work -> chore -> movement boundary.
    // Reads fields, never drives a worker, animation, scheduler or state machine.
    internal static class AgentWorkTransitionTrace
    {
        private const int MaxEvents = 125000;
        private const long MaxBytes = 128L * 1024 * 1024;
        private static readonly object Gate = new();
        private static readonly Dictionary<string, FieldInfo> Fields = new();
        private static readonly FieldInfo Runtime = AccessTools.Field(typeof(NativeHarmonyBootstrap), "_runtime");
        private static StreamWriter _writer;
        private static bool _installed;
        private static long _bytes;
        private static int _events;
        private static int _errors;
        private static bool _capped;

        internal static void Install(Harmony harmony, string log)
        {
            if (_installed) return;
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            if (string.IsNullOrEmpty(log)) throw new ArgumentException("Trace output path is required.", nameof(log));
            RequireFields(typeof(StandardChoreBase), "<id>k__BackingField", "<driver>k__BackingField", "<target>k__BackingField");
            RequireFields(typeof(StandardWorker), "state", "startWorkInfo", "successFullyCompleted", "workPendingCompletionTime", "smi");
            RequireFields(typeof(Workable), "workTimeRemaining", "workTime");
            RequireFields(typeof(Diggable), "isDigComplete", "digTypeFlags", "cached_cell");
            RequireFields(typeof(Navigator), "reservedCell", "cachedCell", "CurrentNavType");
            RequireFields(typeof(KAnimControllerBase), "stopped", "elapsedTime", "mode", "curAnim", "curAnimFrameIdx", "playSpeed", "eventManagerHandle");
            // The caller owns the filename; append preserves any prior evidence.
            _writer = new StreamWriter(new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            _writer.AutoFlush = true;
            Patch(harmony, typeof(StandardWorker), "Work", new[] { typeof(float) }, nameof(WorkerResult));
            Patch(harmony, typeof(StandardWorker), "StartWork", new[] { typeof(WorkerBase.StartWorkInfo) });
            Patch(harmony, typeof(StandardWorker), "StopWork", Type.EmptyTypes);
            Patch(harmony, typeof(StandardWorker), "CompleteWork", Type.EmptyTypes);
            Patch(harmony, typeof(StandardWorker), "StartPlayingPostAnim", Type.EmptyTypes);
            Patch(harmony, typeof(StandardWorker), "OnChoreInterrupt", new[] { typeof(object) });
            Patch(harmony, typeof(Workable), "WorkTick", new[] { typeof(WorkerBase), typeof(float) }, nameof(WorkableResult));
            Patch(harmony, typeof(StandardChoreBase), "End", new[] { typeof(string) });
            Patch(harmony, typeof(Diggable), "OnSolidChanged", new[] { typeof(object) });
            Patch(harmony, typeof(KBatchedAnimController), "TriggerStop", Type.EmptyTypes);
            Patch(harmony, typeof(Navigator), "AdvancePath", new[] { typeof(bool) });
            _installed = true;
            Write(new Dictionary<string, object> {
                ["event"] = "installed", ["maxEvents"] = MaxEvents, ["maxBytes"] = MaxBytes,
                ["coverage"] = "shared work dispatch, chore end, solid-change callback, minion animation stop and path advance; raw fields; no native-consumption attribution"
            });
        }

        private static void Patch(Harmony harmony, Type type, string method, Type[] arguments, string postfix = nameof(After))
        {
            MethodInfo target = AccessTools.DeclaredMethod(type, method, arguments)
                ?? throw new MissingMethodException(type.FullName, method);
            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(AgentWorkTransitionTrace), nameof(Before)),
                postfix: new HarmonyMethod(typeof(AgentWorkTransitionTrace), postfix));
        }

        private static void RequireFields(Type type, params string[] names)
        {
            foreach (string name in names)
                if (AccessTools.Field(type, name) == null)
                    throw new MissingFieldException(type.FullName, name);
        }

        private static void Before(object __instance, MethodBase __originalMethod, object[] __args, out bool __state)
        {
            __state = Interested(__instance);
            if (__state) Record(__instance, __originalMethod, __args, "before", null);
        }

        private static void After(object __instance, MethodBase __originalMethod, object[] __args, bool __state)
        {
            if (__state) Record(__instance, __originalMethod, __args, "after", null);
        }

        private static void WorkerResult(object __instance, MethodBase __originalMethod, object[] __args, bool __state, WorkerBase.WorkResult __result)
        {
            if (__state) Record(__instance, __originalMethod, __args, "after", __result.ToString());
        }

        private static void WorkableResult(object __instance, MethodBase __originalMethod, object[] __args, bool __state, bool __result)
        {
            if (__state) Record(__instance, __originalMethod, __args, "after", __result);
        }

        private static bool Interested(object instance)
        {
            // This investigation compares simulation work shared by peers.
            // Single-player scene loading can emit tens of thousands of
            // Diggable callbacks before a canonical session starts and would
            // otherwise consume the bounded trace before the first paired tick.
            if (_writer == null || _capped) return false;
            // A solid-change callback can be delivered between canonical
            // leases. Keep the active dig target's callback even there: its
            // cached Solid/Damage state determines when the next WorkTick
            // reports completion, and omitting it hides a one-tick cause.
            if (instance is Diggable activeDig && activeDig.worker != null)
                return true;
            if (!CanonicalSessionWindow.IsOpen) return false;
            try
            {
                // All workables and workers share the same probe. Animation and
                // navigation are limited to actual workers, excluding critter FX.
                if (instance is Workable || instance is StandardWorker || instance is StandardChoreBase) return true;
                return instance is Component component && component.GetComponent<StandardWorker>() != null;
            }
            catch { _errors++; return false; }
        }

        private static void Record(object instance, MethodBase method, object[] args, string phase, object result)
        {
            try
            {
                var row = new Dictionary<string, object> {
                    ["event"] = method.DeclaringType.FullName + "." + method.Name,
                    ["phase"] = phase, ["result"] = result, ["observationErrors"] = _errors,
                    ["unityFrame"] = Time.frameCount, ["unityTime"] = Time.time
                };
                object runtime = Runtime.GetValue(null);
                var simulation = runtime == null ? null : (NativeSimulationLoopAdapter)
                    AccessTools.Property(runtime.GetType(), "Simulation").GetValue(runtime);
                var lease = simulation?.ActiveCanonicalLease;
                row["generation"] = lease?.CanonicalGeneration.Value ?? 0;
                row["tick"] = lease?.Tick ?? -1;
                row["subTick"] = simulation == null ? -1 : simulation.NativeState.CurrentSimSubTick;
                row["canonical"] = lease != null;
                StandardWorker worker = instance as StandardWorker;
                Workable workable = instance as Workable;
                if (worker == null && workable != null)
                    worker = workable.worker as StandardWorker;
                if (instance is Component component)
                {
                    row["instanceId"] = Id(component);
                    if (worker == null) worker = component.GetComponent<StandardWorker>();
                }
                if (instance is StandardChoreBase chore)
                {
                    row["choreIdLocal"] = Read(chore, "<id>k__BackingField");
                    row["choreType"] = chore.GetType().FullName;
                    var driver = Read(chore, "<driver>k__BackingField") as ChoreDriver;
                    row["choreDriverId"] = driver == null ? -1 : Id(driver);
                    if (driver != null) worker = driver.GetComponent<StandardWorker>();
                    object target = Read(chore, "<target>k__BackingField");
                    row["choreTargetType"] = target?.GetType().FullName;
                    row["choreTargetId"] = target is Component targetComponent ? Id(targetComponent) : -1;
                    row["choreTargetIdentityUnavailable"] = target != null && !(target is Component);
                    workable = target as Workable;
                }
                foreach (object arg in args)
                {
                    if (arg is float dt) row["dtBits"] = Bits(dt);
                    else if (arg is string reason) row["reason"] = reason;
                    else if (arg is WorkerBase w && worker == null) worker = w as StandardWorker;
                    else if (arg is WorkerBase.StartWorkInfo info) workable = info.workable;
                }
                if (worker != null)
                {
                    row["workerId"] = Id(worker);
                    row["workerState"] = Read(worker, "state")?.ToString();
                    row["successFullyCompleted"] = Read(worker, "successFullyCompleted");
                    row["pendingCompletionTime"] = Read(worker, "workPendingCompletionTime");
                    if (CanonicalWorkCompletionClock.TryGetDomain(worker, out bool canonicalClock))
                    {
                        row["completionClock"] = canonicalClock ? "game" : "unity";
                        if (canonicalClock) row["completionClockNow"] = CanonicalWallClock.Now;
                    }
                    row["workerSmiPresent"] = Read(worker, "smi") != null;
                    if (workable == null)
                        workable = (Read(worker, "startWorkInfo") as WorkerBase.StartWorkInfo)?.workable;
                    var controller = worker.GetComponent<KBatchedAnimController>();
                    if (controller != null)
                    {
                        row["animStopped"] = Read(controller, "stopped");
                        row["animElapsed"] = Read(controller, "elapsedTime");
                        row["animMode"] = Read(controller, "mode")?.ToString();
                        row["animName"] = Read(Read(controller, "curAnim"), "name")?.ToString();
                        row["animFrame"] = Read(controller, "curAnimFrameIdx");
                        row["animSpeed"] = Read(controller, "playSpeed");
                        row["animEventHandleLocal"] = Read(controller, "eventManagerHandle")?.ToString();
                    }
                    var navigator = worker.GetComponent<Navigator>();
                    if (navigator != null)
                    {
                        row["reservedCell"] = Read(navigator, "reservedCell");
                        row["cachedCell"] = Read(navigator, "cachedCell");
                        row["navType"] = Read(navigator, "CurrentNavType")?.ToString();
                    }
                }
                if (workable != null)
                {
                    row["workableId"] = Id(workable);
                    row["workableType"] = workable.GetType().FullName;
                    row["workRemainingBits"] = FloatField(workable, "workTimeRemaining");
                    row["workTimeBits"] = FloatField(workable, "workTime");
                    if (workable is Diggable)
                    {
                        row["digComplete"] = Read(workable, "isDigComplete");
                        row["digFlags"] = Read(workable, "digTypeFlags");
                        row["digCell"] = Read(workable, "cached_cell");
                        if (row["digCell"] is int cell && Grid.IsValidCell(cell))
                        {
                            row["gridSolid"] = Grid.Solid[cell];
                            row["gridDamageBits"] = Bits(Grid.Damage[cell]);
                            row["gridElement"] = Grid.Element[cell].id.ToString();
                            row["gridMassBits"] = Bits(Grid.Mass[cell]);
                            row["gridFoundation"] = Grid.Foundation[cell];
                            row["gridProperties"] = Grid.Properties[cell];
                        }
                    }
                }
                // The call path on transitions distinguishes canonical work,
                // animation callbacks, preemption and a Unity coroutine resume.
                if (phase == "before" && method.Name != "Work" && method.Name != "WorkTick")
                    row["source"] = Source();
                Write(row);
            }
            catch { _errors++; }
        }

        private static object Read(object instance, string name)
        {
            if (instance == null) return null;
            string key = instance.GetType().FullName + "/" + name;
            if (!Fields.TryGetValue(key, out FieldInfo field))
                Fields[key] = field = AccessTools.Field(instance.GetType(), name);
            return field?.GetValue(instance);
        }

        private static string FloatField(object instance, string name)
            => Read(instance, name) is float value ? Bits(value) : null;
        private static string Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0).ToString("x8");
        private static int Id(Component component)
        {
            var prefab = component.GetComponent<KPrefabID>();
            return prefab == null ? -1 : prefab.InstanceID;
        }

        private static string Source()
        {
            var frames = new StackTrace(3, false).GetFrames();
            var names = new List<string>();
            if (frames != null)
                for (int i = 0; i < frames.Length && i < 12; i++)
                {
                    MethodBase method = frames[i].GetMethod();
                    names.Add(method.DeclaringType?.FullName + "." + method.Name);
                }
            return string.Join(" <- ", names);
        }

        internal static void RecordObservation(Dictionary<string, object> row)
        {
            if (_writer == null || !CanonicalSessionWindow.IsOpen) return;
            try
            {
                object runtime = Runtime.GetValue(null);
                var simulation = runtime == null ? null : (NativeSimulationLoopAdapter)
                    AccessTools.Property(runtime.GetType(), "Simulation").GetValue(runtime);
                var lease = simulation?.ActiveCanonicalLease;
                row["generation"] = lease?.CanonicalGeneration.Value ?? 0;
                row["tick"] = lease?.Tick ?? -1;
                row["subTick"] = simulation == null ? -1 : simulation.NativeState.CurrentSimSubTick;
                row["canonical"] = lease != null;
                row["unityFrame"] = Time.frameCount;
                Write(row);
            }
            catch { _errors++; }
        }

        private static void Write(Dictionary<string, object> row)
        {
            lock (Gate)
            {
                if (_writer == null || _capped) return;
                row["ordinal"] = _events++;
                string line = JsonConvert.SerializeObject(row);
                _bytes += Encoding.UTF8.GetByteCount(line) + 1;
                _writer.WriteLine(line);
                if (_events >= MaxEvents || _bytes >= MaxBytes)
                {
                    _capped = true;
                    // PLib registers assembly.GetTypes()[0] for localization.
                    // An anonymous type becomes a namespace-less first type,
                    // causing Localization.AddAssembly to reject its null key.
                    _writer.WriteLine(JsonConvert.SerializeObject(new Dictionary<string, object> {
                        ["event"] = "trace-cap-reached", ["events"] = _events, ["bytes"] = _bytes
                    }));
                }
            }
        }
    }
}
#endif
