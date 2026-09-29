using System;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    internal static class CanonicalDissolvingInputs
    {
        private sealed class Entry
        {
            internal DissolvingElementDiseaseEmitter Emitter;
            internal KPrefabID Prefab;
            internal int Id;
            internal bool Removed;
        }
        private static readonly List<Entry> Entries = new();
        private static Entry[] _ordered = Array.Empty<Entry>();
        private static bool _dirty, _driving;
        private static float _dt;

        internal static void Register(DissolvingElementDiseaseEmitter emitter)
        {
            if (emitter == null || Entries.Exists(entry => ReferenceEquals(entry.Emitter, emitter))) return;
            KPrefabID prefab = emitter.GetComponent<KPrefabID>();
            // Prefab identity is already assigned before KMonoBehaviour.OnSpawn.
            if (prefab == null) throw new InvalidOperationException("Dissolving emitter lacks a prefab identity.");
            Entries.Add(new Entry { Emitter = emitter, Prefab = prefab, Id = prefab.InstanceID });
            _dirty = true;
        }

        internal static void Remove(DissolvingElementDiseaseEmitter emitter)
        {
            foreach (Entry entry in Entries)
                if (ReferenceEquals(entry.Emitter, emitter)) entry.Removed = true;
            if (Entries.RemoveAll(entry => entry.Removed) != 0) _dirty = true;
        }

        internal static bool AllowRenderUpdate() => !CanonicalSessionWindow.IsOpen;
        internal static float DeltaTime() => _driving ? _dt : Time.deltaTime;

        internal static void Drive(float dt, Action<DissolvingElementDiseaseEmitter> update)
        {
            if (_driving) throw new InvalidOperationException("Dissolving update is reentrant.");
            if (_dirty)
            {
                Entries.RemoveAll(entry => entry.Emitter == null);
                _ordered = Entries.ToArray();
                Array.Sort(_ordered, (left, right) => left.Id.CompareTo(right.Id));
                for (int i = 1; i < _ordered.Length; i++)
                    if (_ordered[i - 1].Id == _ordered[i].Id)
                        throw new InvalidOperationException("Dissolving emitters share a prefab identity.");
                _dirty = false;
            }
            _dt = dt;
            _driving = true;
            try
            {
                foreach (Entry entry in _ordered)
                {
                    if (entry.Removed) continue;
                    if (entry.Emitter == null) { _dirty = true; continue; }
                    if (!entry.Emitter.isActiveAndEnabled) continue;
                    if (entry.Prefab == null || entry.Prefab.InstanceID != entry.Id || entry.Prefab.conflicted
                        || !ReferenceEquals(KPrefabIDTracker.Get().GetInstance(entry.Id), entry.Prefab))
                        throw new InvalidOperationException("Dissolving emitter lost its stable identity.");
                    update(entry.Emitter);
                }
            }
            finally { _driving = false; _dt = 0f; }
        }

        internal static void ResetWorld()
        {
            Entries.Clear(); _ordered = Array.Empty<Entry>();
            _dirty = false; _driving = false; _dt = 0f;
        }
    }
}
