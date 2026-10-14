using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Read-only thermal census. Local native handles locate readback rows but never identify entities.</summary>
    internal sealed class NativeThermalObjectObservation : IReadOnlyStateHashContributor
    {
        private static readonly HashSet<PrimaryElement> Live = new();
        private static readonly FieldInfo DeltaKJ = AccessTools.Field(typeof(SimTemperatureTransfer), "deltaKJ");
        private static IntPtr _readback;
        private static int _readbackCount;
        public string ContributorId => "native.thermal-objects/v1";

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (DeltaKJ == null || DeltaKJ.FieldType != typeof(float))
                throw new MissingFieldException("SimTemperatureTransfer.deltaKJ");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PrimaryElement), "OnSpawn"),
                postfix: new HarmonyMethod(typeof(NativeThermalObjectObservation), nameof(Spawned)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PrimaryElement), "OnCleanUp"),
                prefix: new HarmonyMethod(typeof(NativeThermalObjectObservation), nameof(Removed)));
            harmony.Patch(AccessTools.Method(typeof(Sim), nameof(Sim.HandleMessage),
                    new[] { typeof(SimMessageHashes), typeof(int), typeof(byte[]) }),
                postfix: new HarmonyMethod(typeof(NativeThermalObjectObservation), nameof(Readback)));
            harmony.Patch(AccessTools.Method(typeof(SimTemperatureTransfer), nameof(SimTemperatureTransfer.ClearInstanceMap)),
                postfix: new HarmonyMethod(typeof(NativeThermalObjectObservation), nameof(Reset)));
        }

        private static void Spawned(PrimaryElement __instance) => Live.Add(__instance);
        private static void Removed(PrimaryElement __instance) => Live.Remove(__instance);
        private static void Reset()
        {
            Live.Clear();
            _readback = IntPtr.Zero;
            _readbackCount = 0;
        }

        private unsafe static void Readback(SimMessageHashes sim_msg_id, IntPtr __result)
        {
            if (sim_msg_id != SimMessageHashes.PrepareGameData || __result == IntPtr.Zero) return;
            Sim.GameDataUpdate* data = (Sim.GameDataUpdate*)__result;
            _readback = (IntPtr)data->elementChunkInfos;
            _readbackCount = data->numElementChunkInfos;
        }

        public ImmutablePayload CaptureCanonicalState()
        {
            // Observation failures must not terminate a simulation tick. Encode degraded coverage explicitly;
            // raw Capture still throws so diagnostic consumers cannot mistake failed reads for a valid census.
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(1);
            try
            {
                NativeThermalCensus census = Capture();
                byte[] digest = census.Digest();
                writer.Write(true); writer.Write(string.Empty);
                writer.Write(census.Rows.Count + census.UnkeyedCount);
                writer.Write(census.UnkeyedCount);
                writer.Write(digest);
            }
            catch (Exception error)
            {
                writer.Write(false); writer.Write(error.GetType().Name + ": " + error.Message);
                writer.Write(Live.Count(primary => primary != null));
                writer.Write(-1); // Unkeyed coverage cannot be established after a failed read.
            }
            writer.Flush();
            return new ImmutablePayload(bytes.ToArray());
        }

        internal unsafe static NativeThermalCensus Capture()
        {
            var rows = new List<NativeThermalRow>();
            int unkeyed = 0;
            foreach (PrimaryElement primary in Live)
            {
                if (primary == null) continue;
                NativeIdentity identity = primary.GetComponent<NativeIdentity>();
                if (identity == null || identity.NetId <= 0 || identity.LifecycleRevision <= 0)
                { unkeyed++; continue; }
                SimTemperatureTransfer transfer = primary.GetComponent<SimTemperatureTransfer>();
                bool registered = transfer != null && Sim.IsValidHandle(transfer.SimHandle);
                float readbackTemperature = 0f, readbackDelta = 0f;
                if (registered)
                {
                    int index = Sim.GetHandleIndex(transfer.SimHandle);
                    if (Game.Instance == null || _readback == IntPtr.Zero || index < 0 || index >= _readbackCount
                        || (IntPtr)Game.Instance.simData.elementChunks != _readback)
                        throw new InvalidOperationException("Thermal readback is unavailable or stale for NetId " + identity.NetId);
                    readbackTemperature = Game.Instance.simData.elementChunks[index].temperature;
                    readbackDelta = Game.Instance.simData.elementChunks[index].deltaKJ;
                }
                rows.Add(new NativeThermalRow(identity.NetId, identity.LifecycleRevision,
                    (int)primary.ElementID, primary.Mass, primary.InternalTemperature,
                    transfer != null, registered, transfer != null && transfer.enabled,
                    transfer == null ? 0f : transfer.SurfaceArea,
                    transfer == null ? 0f : transfer.Thickness,
                    transfer == null ? 0f : transfer.GroundTransferScale,
                    transfer == null ? 0f : (float)DeltaKJ.GetValue(transfer), readbackTemperature, readbackDelta));
            }
            return new NativeThermalCensus(rows, unkeyed);
        }
    }

    internal sealed class NativeThermalRow
    {
        internal readonly long NetId, Revision;
        private readonly int _element;
        private readonly float[] _values;
        private readonly bool _hasTransfer, _registered, _enabled;
        internal NativeThermalRow(long netId, long revision, int element, float mass, float temperature,
            bool hasTransfer, bool registered, bool enabled, float area, float thickness,
            float groundScale, float deltaKJ, float readbackTemperature, float readbackDelta)
        {
            if (netId <= 0 || revision <= 0) throw new ArgumentOutOfRangeException(nameof(netId));
            NetId = netId; Revision = revision; _element = element;
            _hasTransfer = hasTransfer; _registered = registered; _enabled = enabled;
            _values = new[] { mass, temperature, area, thickness, groundScale, deltaKJ, readbackTemperature, readbackDelta };
        }
        internal void Write(BinaryWriter writer)
        {
            writer.Write(NetId); writer.Write(Revision); writer.Write(_element);
            writer.Write(_hasTransfer); writer.Write(_registered); writer.Write(_enabled);
            foreach (float value in _values) writer.Write(value);
        }
    }

    internal sealed class NativeThermalCensus
    {
        internal readonly IReadOnlyList<NativeThermalRow> Rows;
        internal readonly int UnkeyedCount;
        internal NativeThermalCensus(IEnumerable<NativeThermalRow> rows, int unkeyedCount)
        {
            if (unkeyedCount < 0) throw new ArgumentOutOfRangeException(nameof(unkeyedCount));
            NativeThermalRow[] ordered = rows.OrderBy(row => row.NetId).ToArray();
            if (ordered.GroupBy(row => row.NetId).Any(group => group.Count() != 1))
                throw new InvalidOperationException("Thermal census contains duplicate NetIds.");
            Rows = ordered; UnkeyedCount = unkeyedCount;
        }
        internal byte[] Digest()
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(1); writer.Write(UnkeyedCount); writer.Write(Rows.Count);
            foreach (NativeThermalRow row in Rows) row.Write(writer);
            writer.Flush();
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes.ToArray());
        }

        internal IReadOnlyDictionary<long, ImmutablePayload> EntityDigests()
        {
            var digests = new SortedDictionary<long, ImmutablePayload>();
            using var sha = SHA256.Create();
            foreach (NativeThermalRow row in Rows)
            {
                using var bytes = new MemoryStream();
                using var writer = new BinaryWriter(bytes);
                writer.Write(1);
                row.Write(writer);
                writer.Flush();
                digests.Add(row.NetId, new ImmutablePayload(sha.ComputeHash(bytes.ToArray())));
            }
            return digests;
        }

        // OnSetTemperature writes cached temperature, queues SetElementChunkData and updates readback.temperature.
        // It does not restore deltaKJ, worker energy accumulators or structure-temperature handles. A matching
        // managed/readback digest after that setter is therefore insufficient evidence for partial recovery.
        internal const bool SupportsVerifiedNativeCorrection = false;
        internal static string CorrectionFallbackReason =>
            "Full snapshot required: native thermal worker state and structure handles have not been validated for exact boundary restore.";
    }
}
