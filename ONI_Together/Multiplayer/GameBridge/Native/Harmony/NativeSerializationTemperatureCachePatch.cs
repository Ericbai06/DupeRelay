using System;
using System.IO;
using HarmonyLib;
using KSerialization;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    // A local save may refresh the serialized temperature without changing live
    // canonical building inputs. Restore only after the native field writes.
    internal static class NativeSerializationTemperatureCachePatch
    {
        [ThreadStatic] private static int _snapshotDepth;
        internal sealed class CacheState
        {
            internal PrimaryElement Primary;
            internal float Temperature;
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
            if (_snapshotDepth != 0 || !CanonicalSessionWindow.IsOpen || NativeWorldReloadWindow.IsOpen
                || NativeHarmonyBootstrap.TerminalWorldBlocksSimulation() || obj is not PrimaryElement primary
                || primary == null || primary.GetComponent<Building>() == null
                || primary.GetComponent<EntityPreview>() != null) return;
            if (!NativeWorldProposalTargetCapture.IsInstalled) return;
            if (!NativeWorldProposalTargetCapture.TryCapture(primary.gameObject, CommandScope.Building, out _)) return;
            __state = new CacheState { Primary = primary, Temperature = primary.InternalTemperature };
        }
        internal static Exception Finalizer(Exception __exception, CacheState __state)
        {
            // InternalTemperature is the native raw field setter. It does not
            // query Sim, mark a header dirty, or submit another temperature.
            if (__state != null && __state.Primary != null)
                __state.Primary.InternalTemperature = __state.Temperature;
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
