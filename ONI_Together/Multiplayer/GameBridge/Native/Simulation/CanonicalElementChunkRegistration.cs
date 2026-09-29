using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalElementChunkRegistration
    {
        private sealed class Pending
        {
            internal int Id, Ordinal, Cell, Callback;
            internal SimHashes Element;
            internal float Mass, Temperature, Surface, Thickness, Ground;
        }

        private static readonly List<Pending> Queue = new();
        private static readonly Dictionary<int, SimTemperatureTransfer> Owners = new();
        private static bool _flushing;

        internal static bool Prefix(int gameCell, SimHashes element, float mass,
            float temperature, float surface_area, float thickness,
            float ground_transfer_scale, int cb_handle)
        {
            if (_flushing || !CanonicalSessionWindow.IsOpen) return true;
            var handle = new HandleVector<Game.ComplexCallbackInfo<int>>.Handle { index = cb_handle };
            Game.ComplexCallbackInfo<int> callback = Game.Instance.simComponentCallbackManager.GetItem(handle);
            var owner = callback.callbackData as SimTemperatureTransfer;
            KPrefabID prefab = owner == null ? null : owner.GetComponent<KPrefabID>();
            if (prefab == null || prefab.InstanceID < 0 || prefab.conflicted
                || !ReferenceEquals(KPrefabIDTracker.Get().GetInstance(prefab.InstanceID), prefab))
                throw new InvalidOperationException("Thermal registration lacks a stable prefab identity.");
            if (LoadedPrefabIdentity.TryGetSavedId(prefab, out int savedId))
                LoadedPrefabIdentity.Validate(prefab, savedId);
            if (Owners.TryGetValue(prefab.InstanceID, out SimTemperatureTransfer previous)
                && !ReferenceEquals(previous, owner))
                throw new InvalidOperationException("Thermal registrations share a prefab identity.");
            Owners[prefab.InstanceID] = owner;
            Queue.Add(new Pending { Id = prefab.InstanceID, Ordinal = Queue.Count,
                Cell = gameCell, Element = element, Mass = mass, Temperature = temperature,
                Surface = surface_area, Thickness = thickness, Ground = ground_transfer_scale,
                Callback = cb_handle });
            return false;
        }

        internal static void Flush()
        {
            if (_flushing) throw new InvalidOperationException("Thermal registration flush is reentrant.");
            if (Queue.Count == 0) return;
            Queue.Sort((left, right) => left.Id != right.Id
                ? left.Id.CompareTo(right.Id) : left.Ordinal.CompareTo(right.Ordinal));
            _flushing = true;
            try
            {
                // The callback handle and every float retain the bytes captured
                // by SimRegister. No live temperature/mass is re-read here.
                foreach (Pending pending in Queue)
                    SimMessages.AddElementChunk(pending.Cell, pending.Element, pending.Mass,
                        pending.Temperature, pending.Surface, pending.Thickness, pending.Ground,
                        pending.Callback);
            }
            finally { ResetWorld(); }
        }

        internal static void ResetWorld()
        {
            Queue.Clear();
            Owners.Clear();
            _flushing = false;
        }
    }
}
