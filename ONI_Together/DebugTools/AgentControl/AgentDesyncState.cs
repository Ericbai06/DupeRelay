#if DEBUG
using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    // Explicit, read-only field census. Never invoke arbitrary component getters,
    // Timer methods, task selection, or state-machine transitions while observing.
    internal static class AgentDesyncState
    {
        private const int MaximumMinions = 64;
        private static readonly Dictionary<Type, Dictionary<string, FieldInfo>> Fields = new();

        internal static JObject Capture()
        {
            var minions = new JArray();
            var errors = new JArray();
            bool truncated = false;
            int total = 0, missingIdentity = 0;
            JObject buckets;
            try { buckets = AgentBucketLayoutQuery.CaptureForDesync(); }
            catch (Exception error)
            {
                buckets = new JObject { ["available"] = false, ["errors"] = new JArray(error.GetType().Name), ["truncated"] = false };
            }
            foreach (MinionIdentity minion in Components.LiveMinionIdentities.Items)
            {
                total++;
                if (total > MaximumMinions) { truncated = true; continue; }
                if (minion == null) { errors.Add("null minion registry entry"); continue; }
                var row = new JObject();
                var missingFields = new JArray();
                try
                {
                    var prefab = minion.GetComponent<KPrefabID>();
                    int? id = prefab == null || prefab.InstanceID == 0 || prefab.InstanceID == KPrefabID.InvalidInstanceID
                        ? (int?)null : prefab.InstanceID;
                    if (id == null) missingIdentity++;
                    row["instanceId"] = id;
                    Vector3 position = minion.transform.position;
                    row["cell"] = Grid.PosToCell(position);
                    row["position"] = new JArray(position.x, position.y, position.z);
                    var breather = minion.GetComponent<OxygenBreather>();
                    if (breather == null) row["breathing"] = null;
                    else
                    {
                        var breathing = new JObject
                        {
                            ["hasAir"] = Scalar(Read(breather, "hasAir", missingFields)),
                            ["accumulatedCO2"] = Scalar(Read(breather, "accumulatedCO2", missingFields)),
                        };
                        object timer = Read(breather, "hasAirTimer", missingFields);
                        if (timer != null)
                            breathing["timer"] = new JObject
                            {
                                ["isStarted"] = Scalar(Read(timer, "isStarted", missingFields)),
                                ["startTime"] = Scalar(Read(timer, "startTime", missingFields)),
                                ["clockDomain"] = "Unity Time.time; raw timestamps are process-local observations, not standalone desync evidence",
                            };
                        row["breathing"] = breathing;
                    }
                    var navigator = minion.GetComponent<Navigator>();
                    row["navigator"] = navigator == null ? null : new JObject
                    {
                        ["navType"] = Scalar(Read(navigator, "CurrentNavType", missingFields)),
                        ["reservedCell"] = Scalar(Read(navigator, "reservedCell", missingFields)),
                        ["cachedCell"] = Scalar(Read(navigator, "cachedCell", missingFields)),
                    };
                }
                catch (Exception error) { row["error"] = error.GetType().Name; }
                row["unavailableFields"] = missingFields;
                minions.Add(row);
            }
            return new JObject
            {
                ["bucketOrder"] = buckets, ["minions"] = minions,
                ["errors"] = errors, ["truncated"] = truncated || buckets.Value<bool?>("truncated") == true,
                ["coverage"] = new JObject
                {
                    ["minionLimit"] = MaximumMinions, ["minionRegistryCount"] = total,
                    ["minionsWithoutStableIdentity"] = missingIdentity,
                    ["minionIdentity"] = "KPrefabID.InstanceID; null explicitly means unavailable",
                    ["allGameComponentState"] = false, ["currentChore"] = false,
                    ["fieldReadPolicy"] = "cached instance fields only; absent fields reported per minion; no component state-machine getters",
                    ["timerInterpretation"] = "compare isStarted/hasAir with aligned behavior; raw startTime and Unity clock differences alone do not prove a cause",
                },
            };
        }

        private static object Read(object owner, string name, JArray unavailable)
        {
            Type type = owner.GetType();
            if (!Fields.TryGetValue(type, out var cache)) Fields[type] = cache = new Dictionary<string, FieldInfo>();
            if (!cache.TryGetValue(name, out FieldInfo field))
            {
                for (Type current = type; current != null && field == null; current = current.BaseType)
                    field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                cache[name] = field;
            }
            if (field != null) return field.GetValue(owner);
            unavailable.Add(type.Name + "." + name);
            return null;
        }

        private static JToken Scalar(object value) => value == null ? JValue.CreateNull()
            : value.GetType().IsEnum ? new JValue(value.ToString()) : JToken.FromObject(value);
    }
}
#endif
