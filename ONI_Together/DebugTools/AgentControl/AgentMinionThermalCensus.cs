#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Klei.AI;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    // Explicit field allowlist. No reflected getters, setters or custom iterators.
    internal static class AgentMinionThermalCensus
    {
        private const int MaximumRows = 128;
        private const int MaximumAttributeRows = 1024;
        private static readonly Dictionary<Type, Dictionary<string, FieldInfo>> Fields = new();

        internal static JObject Capture(MinionIdentity minion, JArray unavailable)
            => CaptureCached(minion.GetComponent<Modifiers>(), minion.GetComponent<Effects>(),
                minion.GetComponent<StateMachineController>(),
                minion.GetComponent<CreatureSimTemperatureTransfer>(), unavailable);

        internal static JObject CaptureCached(object modifiers, object effects,
            object controller, object thermal, JArray unavailable)
        {
            IList effectRows = List(Read(effects, "effects", unavailable), "Effects.effects", unavailable);
            JArray attributes = CaptureAttributes(modifiers, effectRows, unavailable, out JObject attributeTable);
            return new JObject
            {
                ["attributes"] = attributes, ["attributeTable"] = attributeTable,
                ["coldAir"] = CaptureColdAir(effectRows, unavailable),
                ["coldImmunity"] = CaptureMachine(controller, "ColdImmunityMonitor+Instance", "coldCountdown", unavailable),
                ["externalTemperature"] = CaptureMachine(controller, "ExternalTemperatureMonitor+Instance", "_ColdResistanceDurationRemaining", unavailable),
                ["creatureThermal"] = CaptureThermal(thermal, unavailable),
            };
        }

        internal static JObject CaptureClocks(JArray unavailable)
            => new JObject
            {
                ["canonicalClock"] = Float(CanonicalWallClock.Now),
                ["unityTime"] = Float(Time.time), ["unityDeltaTime"] = Float(Time.deltaTime),
                ["gameCycle"] = Scalar(Read(GameClock.Instance, "cycle", unavailable)),
                ["gameSecondsInCycle"] = Scalar(Read(GameClock.Instance, "timeSinceStartOfCycle", unavailable)),
                ["qualification"] = "Use GameClock fields for elapsed game time; tick numbering/native plan delta are distinct axes, not a conversion to game seconds.",
            };

        private static JArray CaptureAttributes(object modifiers, IList effects, JArray unavailable,
            out JObject observation)
        {
            var rows = new JArray();
            object attributes = Read(modifiers, "attributes", unavailable);
            object rawTable = Read(attributes, "AttributeTable", unavailable);
            IList table = List(rawTable, "Attributes.AttributeTable", unavailable, MaximumAttributeRows);
            observation = new JObject
            {
                ["available"] = table != null, ["limit"] = MaximumAttributeRows,
                ["nativeType"] = rawTable?.GetType().FullName,
                ["nativeCount"] = NativeContainer(rawTable) && rawTable is IList rawList
                    ? new JValue(rawList.Count) : JValue.CreateNull(),
                ["selectedIds"] = new JArray("Athletics", "MovementSpeed", "ThermalConductivityBarrier"),
            };
            if (table == null) return rows;
            foreach (object instance in table)
            {
                object attribute = Read(instance, "Attribute", unavailable);
                string id = Read(attribute, "Id", unavailable) as string;
                if (id != "Athletics" && id != "MovementSpeed" && id != "ThermalConductivityBarrier") continue;
                object arrayRef = Read(instance, "Modifiers", unavailable);
                Array entries = Read(arrayRef, "elements", unavailable) as Array;
                object rawCount = Read(arrayRef, "sizeImpl", unavailable);
                var values = new JArray();
                object rawBaseValue = Read(attribute, "BaseValue", unavailable);
                float total = rawBaseValue is float baseValue ? baseValue : float.NaN;
                float multiplier = 0;
                bool complete = rawBaseValue is float && entries != null && rawCount is int count && count >= 0 && count <= entries.Length && count <= MaximumRows;
                int length = complete ? (int)rawCount : 0;
                if (!complete) unavailable.Add("AttributeInstance.Modifiers shape/count unavailable: " + id);
                for (int index = 0; index < length; index++)
                {
                    object modifier = entries.GetValue(index);
                    object rawValue = Read(modifier, "<Value>k__BackingField", unavailable);
                    object rawMultiply = Read(modifier, "<IsMultiplier>k__BackingField", unavailable);
                    object rawUiOnly = Read(modifier, "<UIOnly>k__BackingField", unavailable);
                    values.Add(new JObject
                    {
                        ["value"] = Scalar(rawValue), ["isMultiplier"] = Scalar(rawMultiply),
                        ["uiOnly"] = Scalar(rawUiOnly),
                        ["description"] = Scalar(Read(modifier, "Description", unavailable)),
                        ["descriptionCallback"] = Callback(Read(modifier, "DescriptionCB", unavailable)),
                        ["nameCallback"] = Callback(Read(modifier, "NameCB", unavailable)),
                        ["effectSources"] = FindEffectSources(modifier, effects, unavailable),
                    });
                    if (rawValue is float value && rawMultiply is bool multiply && rawUiOnly is bool uiOnly)
                    {
                        if (!uiOnly) { if (multiply) multiplier += value; else total += value; }
                    }
                    else complete = false;
                }
                if (multiplier != 0f) total += Math.Abs(total) * multiplier;
                rows.Add(new JObject
                {
                    ["id"] = id, ["baseValue"] = Scalar(Read(attribute, "BaseValue", unavailable)),
                    ["modifiers"] = values, ["complete"] = complete,
                    ["projectedTotal"] = complete ? Float(total) : JValue.CreateNull(),
                    ["projection"] = "744825 GetTotalValue formula from copied fields; UIOnly excluded; no game getter invoked",
                });
            }
            return rows;
        }

        private static JArray FindEffectSources(object modifier, IList effects, JArray unavailable)
        {
            var sources = new JArray();
            if (effects == null) return sources;
            foreach (object instance in effects)
            {
                object effect = Read(instance, "effect", unavailable);
                IList self = List(Read(effect, "SelfModifiers", unavailable), "Effect.SelfModifiers", unavailable);
                if (self == null) continue;
                foreach (object entry in self)
                    if (ReferenceEquals(entry, modifier)) { sources.Add(Scalar(Read(effect, "Id", unavailable))); break; }
            }
            return sources;
        }

        private static JObject CaptureColdAir(IList effects, JArray unavailable)
        {
            var matches = new JArray();
            if (effects != null)
                foreach (object instance in effects)
                    if (Read(Read(instance, "effect", unavailable), "Id", unavailable) as string == "ColdAir")
                        matches.Add(new JObject
                        {
                            ["shouldSave"] = Scalar(Read(instance, "shouldSave", unavailable)),
                            ["timeRemaining"] = Scalar(Read(instance, "timeRemaining", unavailable)),
                        });
            return new JObject { ["available"] = effects != null, ["exists"] = effects == null ? JValue.CreateNull() : new JValue(matches.Count > 0), ["instances"] = matches };
        }

        private static JObject CaptureMachine(object controller, string typeName,
            string parameterName, JArray unavailable)
        {
            IList machines = List(Read(controller, "stateMachines", unavailable), "StateMachineController.stateMachines", unavailable);
            object found = null;
            if (machines != null)
                foreach (object machine in machines)
                    if (machine != null && machine.GetType().FullName == typeName) { found = machine; break; }
            if (found == null) { unavailable.Add(typeName + " cached instance absent"); return new JObject { ["available"] = false }; }
            Array stack = Read(found, "stateStack", unavailable) as Array;
            object rawSize = Read(found, "stackSize", unavailable);
            object state = stack != null && rawSize is int size && size > 0 && size <= stack.Length
                ? Read(stack.GetValue(size - 1), "state", unavailable) : null;
            Array contexts = Read(found, "parameterContexts", unavailable) as Array;
            JToken parameterValue = JValue.CreateNull();
            bool parameterFound = false;
            if (contexts != null)
                foreach (object context in contexts)
                    if (Read(Read(context, "parameter", unavailable), "name", unavailable) as string == parameterName)
                    { parameterValue = Scalar(Read(context, "value", unavailable)); parameterFound = true; break; }
            if (!parameterFound) unavailable.Add(typeName + ".parameterContexts." + parameterName);
            var row = new JObject
            {
                ["available"] = state != null,
                ["state"] = Scalar(Read(state, "longName", unavailable)),
                ["stateEnterTime"] = Local(Scalar(Read(found, "stateEnterTime", unavailable))),
                ["parameterName"] = parameterName, ["parameterValue"] = parameterValue,
            };
            if (found is StateMachine.Instance smi)
            {
                row["canonicalDwell"] = Float(CanonicalStateDwell.Observe(smi, out CanonicalDwellStamp stamp));
                row["canonicalDwellStamp"] = stamp.ToString();
            }
            else unavailable.Add(typeName + " cannot observe canonical dwell");
            return row;
        }

        private static JObject CaptureThermal(object thermal, JArray unavailable)
        {
            if (thermal == null) { unavailable.Add("CreatureSimTemperatureTransfer absent"); return new JObject { ["available"] = false }; }
            object average = Read(thermal, "average_kilowatts_exchanged", unavailable);
            object ring = Read(average, "samples", unavailable);
            object list = Read(ring, "data", unavailable);
            IList entries = List(Read(list, "data", unavailable), "RunningWeightedAverage ring data", unavailable);
            var samples = new JArray();
            if (entries != null)
                foreach (object entry in entries)
                    samples.Add(new JObject { ["time"] = Scalar(Read(entry, "time", unavailable)), ["value"] = Scalar(Read(entry, "value", unavailable)) });
            return new JObject
            {
                ["available"] = entries != null,
                ["simHandle"] = Local(Scalar(Read(thermal, "simHandle", unavailable))),
                ["deltaKJ"] = Scalar(Read(thermal, "deltaKJ", unavailable)),
                ["thickness"] = Scalar(Read(thermal, "thickness", unavailable)),
                ["surfaceArea"] = Scalar(Read(thermal, "surfaceArea", unavailable)),
                ["groundTransferScale"] = Scalar(Read(thermal, "groundTransferScale", unavailable)),
                ["lastTemperatureRecordTime"] = Scalar(Read(thermal, "lastTemperatureRecordTime", unavailable)),
                ["averageRing"] = new JObject
                {
                    ["index"] = Scalar(Read(ring, "index", unavailable)), ["samples"] = samples,
                    ["min"] = Scalar(Read(average, "min", unavailable)),
                    ["max"] = Scalar(Read(average, "max", unavailable)),
                    ["ignoreZero"] = Scalar(Read(average, "ignoreZero", unavailable)),
                },
                ["reliabilityInputs"] = new JObject
                {
                    ["canonicalClock"] = Float(CanonicalWallClock.Now), ["unityTime"] = Float(Time.time),
                    ["maximumLastRecordAgeSeconds"] = 2, ["sampleWindowSeconds"] = 4, ["minimumSampleCountExclusive"] = 5,
                    ["qualification"] = "Raw ring and stamps copied; no average/reliability/history queries. Interpret stamps in the actual patched clock domain.",
                },
            };
        }

        private static bool NativeContainer(object value)
        {
            Type type = value?.GetType();
            return value is Array || type != null && type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(List<>);
        }

        private static IList List(object value, string name, JArray unavailable, int maximum = MaximumRows)
        {
            if (NativeContainer(value) && value is IList list)
            {
                if (list.Count <= maximum) return list;
                unavailable.Add(name + " count=" + list.Count + " exceeds " + maximum);
                return null;
            }
            unavailable.Add(name + " absent or unsupported container: " + (value?.GetType().FullName ?? "null"));
            return null;
        }

        private static object Read(object owner, string name, JArray unavailable)
        {
            if (owner == null) { unavailable.Add(name + " owner absent"); return null; }
            Type type = owner.GetType();
            if (!Fields.TryGetValue(type, out var cache)) Fields[type] = cache = new Dictionary<string, FieldInfo>();
            if (!cache.TryGetValue(name, out FieldInfo field))
            {
                for (Type current = type; current != null && field == null; current = current.BaseType)
                    field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                cache[name] = field;
            }
            if (field != null) return field.GetValue(owner);
            unavailable.Add(type.FullName + "." + name);
            return null;
        }

        private static JObject Float(float value) => new JObject
        {
            ["value"] = float.IsNaN(value) ? new JValue("NaN") : float.IsInfinity(value)
                ? new JValue(value > 0 ? "Infinity" : "-Infinity") : new JValue(value),
            ["rawBits"] = "0x" + BitConverter.ToInt32(BitConverter.GetBytes(value), 0).ToString("x8"),
        };

        private static JToken Scalar(object value) => value == null ? JValue.CreateNull()
            : value is float number ? Float(number)
            : value is string || value is int || value is bool ? new JValue(value)
            : new JObject { ["unavailable"] = "non-scalar field", ["type"] = value.GetType().FullName };
        private static JToken Callback(object value) => value is Delegate callback
            ? new JValue(callback.Method.DeclaringType?.FullName + "." + callback.Method.Name) : JValue.CreateNull();
        private static JObject Local(JToken value) => new JObject { ["value"] = value, ["crossPeerComparable"] = false };
    }
}
#endif
