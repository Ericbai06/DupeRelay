using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using KSerialization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    // Save fresh native values to the artifact, then restore live caches after
    // field serialization. A canonical snapshot protects every live primary;
    // ordinary local saves retain the admitted-building boundary.
    internal static class NativeSerializationTemperatureCachePatch
    {
        [ThreadStatic] private static int _snapshotDepth;
        private static readonly FieldInfo Units = AccessTools.Field(typeof(PrimaryElement), "_units");
        private static readonly FieldInfo DiseaseId = AccessTools.Field(typeof(PrimaryElement), "diseaseID");
        private static readonly FieldInfo DiseaseCount = AccessTools.Field(typeof(PrimaryElement), "diseaseCount");
        internal sealed class CacheState
        {
            internal PrimaryElement Primary;
            internal float Temperature;
            internal object Units;
            internal object DiseaseId;
            internal object DiseaseCount;
            internal SimTemperatureTransfer Transfer;
            internal float DeltaKJ;
        }
        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            harmony.Patch(catalog.Get("primary-element.serialize-data"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeSerializationTemperatureCachePatch), nameof(Prefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(NativeSerializationTemperatureCachePatch), nameof(Finalizer))));
        }
        internal static void Prefix(object obj, out CacheState __state)
        {
            __state = null;
            if (!CanonicalSessionWindow.IsOpen || NativeWorldReloadWindow.IsOpen
                || NativeHarmonyBootstrap.TerminalWorldBlocksSimulation() || obj is not PrimaryElement primary
                || primary == null || (_snapshotDepth == 0 && primary.GetComponent<Building>() == null)
                || primary.GetComponent<EntityPreview>() != null) return;
            if (_snapshotDepth == 0)
            {
                if (!NativeWorldProposalTargetCapture.IsInstalled) return;
                if (!NativeWorldProposalTargetCapture.TryCapture(primary.gameObject, CommandScope.Building, out _)) return;
            }
            if (Units == null || DiseaseId == null || DiseaseCount == null)
                throw new MissingFieldException("PrimaryElement serialization cache ABI is unavailable.");
            // Sanitization of excessive mass invokes callbacks and can enqueue
            // native heat-capacity changes. Reject before those writes rather
            // than trying to undo events by restoring a managed field.
            if (_snapshotDepth != 0 && primary.Mass > PrimaryElement.MAX_MASS)
                throw new InvalidOperationException("Snapshot capture cannot sanitize an invalid live mass.");
            SimTemperatureTransfer transfer = primary.sttOptimizationHook;
            __state = new CacheState {
                Primary = primary, Temperature = primary.InternalTemperature,
                Units = Units.GetValue(primary), DiseaseId = DiseaseId.GetValue(primary),
                DiseaseCount = DiseaseCount.GetValue(primary), Transfer = transfer,
                DeltaKJ = transfer == null ? 0f : transfer.deltaKJ
            };
        }
        internal static Exception Finalizer(Exception __exception, CacheState __state)
        {
            // InternalTemperature is the native raw field setter. It does not
            // query Sim, mark a header dirty, or submit another temperature.
            if (__state != null && __state.Primary != null)
            {
                __state.Primary.InternalTemperature = __state.Temperature;
                Units.SetValue(__state.Primary, __state.Units);
                DiseaseId.SetValue(__state.Primary, __state.DiseaseId);
                DiseaseCount.SetValue(__state.Primary, __state.DiseaseCount);
                if (__state.Transfer != null) __state.Transfer.deltaKJ = __state.DeltaKJ;
            }
            return __exception;
        }
        internal static IDisposable EnterSnapshotCapture() => new SnapshotScope();
        private sealed class SnapshotScope : IDisposable
        {
            private readonly int _previous;
            private bool _disposed;
            internal SnapshotScope() { _previous = _snapshotDepth; _snapshotDepth = checked(_snapshotDepth + 1); }
            public void Dispose() { if (_disposed) return; _disposed = true; _snapshotDepth = _previous; }
        }
    }
}
