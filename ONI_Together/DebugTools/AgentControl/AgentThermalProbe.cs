#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>Sealed inputs of registered heat-exchange objects affecting watched cells.</summary>
    internal static class AgentThermalProbe
    {
        internal const int MaximumObjects = 64;
        internal const int MaximumSnapshotBytes = 24576; // 24 KiB, including occupants.
        private const int MaximumOrdinals = 16384;
        private const int MaximumOccupants = 64;
        private static readonly FieldInfo InstanceMap = AccessTools.Field(
            typeof(SimTemperatureTransfer), "handleInstanceMap");
        private static readonly Dictionary<int, long> ReceiveOrdinals = new();
        private static HashSet<int> _cells = new();
        private static long _received;
        private static int _ordinalsDropped;
        private static IntPtr _readback;
        private static int _readbackCount;
        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SimTemperatureTransfer), "OnSimRegistered",
                    new[] { typeof(int) }),
                postfix: new HarmonyMethod(typeof(AgentThermalProbe), nameof(RegisteredPostfix)));
            harmony.Patch(AccessTools.Method(typeof(SimTemperatureTransfer), nameof(SimTemperatureTransfer.ClearInstanceMap)),
                postfix: new HarmonyMethod(typeof(AgentThermalProbe), nameof(ClearRegistrations)));
            harmony.Patch(AccessTools.Method(typeof(Sim), nameof(Sim.HandleMessage),
                    new[] { typeof(SimMessageHashes), typeof(int), typeof(byte[]) }),
                postfix: new HarmonyMethod(typeof(AgentThermalProbe), nameof(ReadbackPostfix)));
        }

        internal static void Reset(int[] cells)
        {
            _cells = new HashSet<int>(cells ?? Array.Empty<int>());
            ClearRegistrations();
        }

        private static void ClearRegistrations()
        {
            ReceiveOrdinals.Clear();
            _received = 0;
            _ordinalsDropped = 0;
            _readback = IntPtr.Zero;
            _readbackCount = 0;
        }

        private static void RegisteredPostfix(SimTemperatureTransfer __instance, int handle)
        {
            if (_cells.Count == 0 || __instance == null || __instance.SimHandle != handle
                || !Sim.IsValidHandle(handle)) return;
            long ordinal = ++_received;
            if (ReceiveOrdinals.Count < MaximumOrdinals || ReceiveOrdinals.ContainsKey(handle))
                ReceiveOrdinals[handle] = ordinal;
            else _ordinalsDropped++;
        }

        private unsafe static void ReadbackPostfix(SimMessageHashes sim_msg_id, IntPtr __result)
        {
            if (_cells.Count == 0 || sim_msg_id != SimMessageHashes.PrepareGameData
                || __result == IntPtr.Zero) return;
            // This is the game readback returned by FrameSync, not gSimData's
            // worker buffer. Save its length as well as its pointer so the seal
            // can check the handle before indexing Game.simData.elementChunks.
            Sim.GameDataUpdate* data = (Sim.GameDataUpdate*) __result;
            _readback = (IntPtr)data->elementChunkInfos;
            _readbackCount = data->numElementChunkInfos;
        }

        internal static bool AffectsCell(int cell, int below, ISet<int> watched)
            => watched.Contains(cell) || watched.Contains(below);

        internal static JObject Capture()
        {
            var rows = new List<JObject>();
            int errors = 0;
            string error = null;
            try
            {
                if (_cells.Count > 0)
                {
                    if (InstanceMap == null || !(InstanceMap.GetValue(null)
                        is Dictionary<int, SimTemperatureTransfer> instances))
                        throw new InvalidOperationException("registered thermal object map unavailable");
                    foreach (var pair in instances)
                    {
                        SimTemperatureTransfer transfer = pair.Value;
                        if (transfer == null) continue;
                        try
                        {
                            Vector3 position = transfer.transform.GetPosition();
                            int cell = Grid.PosToCell(position);
                            if (!Grid.IsValidCell(cell)
                                || !AffectsCell(cell, Grid.CellBelow(cell), _cells)) continue;
                            rows.Add(CaptureObject(transfer, cell, position));
                        }
                        catch (Exception itemError)
                        {
                            errors++;
                            error ??= itemError.GetType().Name;
                        }
                    }
                }
            }
            catch (Exception captureError) { error = captureError.Message; }
            JObject result = BoundRows(rows);
            result["watchedCells"] = new JArray(_cells.OrderBy(cell => cell));
            result["errors"] = errors;
            result["error"] = error;
            result["receiveOrdinalsDropped"] = _ordinalsDropped;
            result["ordinalMeaning"] = "registration callback reception since world reset; not current native dense order";
            CaptureOccupants(result);
            TrimSnapshot(result);
            return result;
        }

        private static void CaptureOccupants(JObject result)
        {
            var occupants = new JArray();
            int matched = 0;
            try
            {
                foreach (int cell in _cells.OrderBy(value => value))
                {
                    if (!Grid.IsValidCell(cell)) continue;
                    for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
                    {
                        GameObject item = Grid.Objects[cell, layer];
                        if (item == null) continue;
                        matched++;
                        if (occupants.Count >= MaximumOccupants) continue;
                        KPrefabID prefab = item.GetComponent<KPrefabID>();
                        string name = prefab == null ? "?" : prefab.PrefabTag.ToString();
                        if (name.Length > 96) name = name.Substring(0, 96);
                        occupants.Add(new JObject
                        {
                            ["cell"] = cell, ["layer"] = layer,
                            ["prefab"] = name,
                            ["id"] = prefab == null ? KPrefabID.InvalidInstanceID : prefab.InstanceID,
                        });
                    }
                }
            }
            catch (Exception error) { result["occupantError"] = error.GetType().Name; }
            result["cellOccupants"] = occupants;
            result["occupantsMatched"] = matched;
            result["occupantsDropped"] = matched - occupants.Count;
        }

        private unsafe static JObject CaptureObject(SimTemperatureTransfer transfer, int cell, Vector3 position)
        {
            PrimaryElement primary = transfer.pe;
            if (primary == null) throw new InvalidOperationException("missing PrimaryElement");
            KPrefabID prefab = transfer.GetComponent<KPrefabID>();
            string name = prefab == null ? "?" : prefab.PrefabTag.ToString();
            if (name.Length > 96) name = name.Substring(0, 96);
            int handle = transfer.SimHandle;
            int index = Sim.GetHandleIndex(handle);
            bool available = Sim.IsValidHandle(handle) && index >= 0 && index < _readbackCount
                && _readback != IntPtr.Zero && Game.Instance != null
                && (IntPtr)Game.Instance.simData.elementChunks == _readback;
            var row = new JObject
            {
                ["cell"] = cell,
                ["id"] = prefab == null ? KPrefabID.InvalidInstanceID : prefab.InstanceID,
                ["prefab"] = name,
                ["position"] = new JArray(position.x, position.y, position.z),
                ["simHandle"] = handle,
                ["receiveOrdinal"] = ReceiveOrdinals.TryGetValue(handle, out long ordinal) ? (JToken)ordinal : JValue.CreateNull(),
                ["element"] = primary.ElementID.ToString(),
                ["enabled"] = transfer.enabled,
                ["readbackAvailable"] = available,
            };
            AddFloat(row, "massKg", primary.Mass);
            AddFloat(row, "internalTemperatureK", primary.InternalTemperature);
            AddFloat(row, "surfaceArea", transfer.SurfaceArea);
            AddFloat(row, "thickness", transfer.Thickness);
            AddFloat(row, "groundTransferScale", transfer.GroundTransferScale);
            // Do not invoke PrimaryElement.Temperature: its STT callback also
            // writes deltaKJ, and a diagnostic does not need that side effect.
            if (available) AddFloat(row, "readbackTemperatureK",
                Game.Instance.simData.elementChunks[index].temperature);
            return row;
        }

        private static void AddFloat(JObject row, string name, float value)
        {
            row[name] = value;
            row[name + "Bits"] = BitConverter.SingleToInt32Bits(value);
        }

        internal static JObject BoundRows(IEnumerable<JObject> source)
        {
            // Physical values order the budget. Neither callback arrival nor
            // native handle decides which objects survive a truncated report.
            var ordered = source.OrderBy(row => (int)row["cell"])
                .ThenBy(row => (string)row["prefab"], StringComparer.Ordinal)
                .ThenBy(row => row["position"].ToString(Formatting.None), StringComparer.Ordinal)
                .ThenBy(row => (int)row["massKgBits"])
                .ThenBy(row => (int)row["internalTemperatureKBits"])
                .ThenBy(row => (int?)row["surfaceAreaBits"])
                .ThenBy(row => (int?)row["thicknessBits"])
                .ThenBy(row => (int?)row["groundTransferScaleBits"])
                .ThenBy(row => (int?)row["readbackTemperatureKBits"]).ToList();
            var rows = new JArray(ordered.Take(MaximumObjects));
            var result = new JObject
            {
                ["matched"] = ordered.Count,
                ["dropped"] = ordered.Count - rows.Count,
                ["objects"] = rows,
            };
            // Reserve metadata space added by Capture after this pure limiter.
            while (rows.Count > 0 && Encoding.UTF8.GetByteCount(result.ToString(Formatting.None))
                > MaximumSnapshotBytes - 1024)
            {
                rows.RemoveAt(rows.Count - 1);
                result["dropped"] = ordered.Count - rows.Count;
            }
            return result;
        }

        internal static void TrimSnapshot(JObject result)
        {
            JArray occupants = (JArray)result["cellOccupants"];
            JArray objects = (JArray)result["objects"];
            while (Encoding.UTF8.GetByteCount(result.ToString(Formatting.None)) > MaximumSnapshotBytes)
            {
                if (occupants.Count > 0)
                {
                    occupants.RemoveAt(occupants.Count - 1);
                    result["occupantsDropped"] = (int)result["occupantsMatched"] - occupants.Count;
                }
                else if (objects.Count > 0)
                {
                    objects.RemoveAt(objects.Count - 1);
                    result["dropped"] = (int)result["matched"] - objects.Count;
                }
                else break;
            }
        }
    }
}
#endif
