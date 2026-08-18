using System;
using ONI_Together.Diagnostics;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Integration.Runtime
{
    /// <summary>
    /// Empties the process-lived lifecycle registry so the host's next world
    /// load is the only thing that fills it.
    /// </summary>
    internal sealed class ProductionHostLifecycleRegistryOrigin
        : IHostLifecycleRegistryOriginPort
    {
        private readonly LifecycleRegistry _lifecycles;

        internal ProductionHostLifecycleRegistryOrigin(LifecycleRegistry lifecycles)
            => _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));

        public void ResetBeforeHostWorldLoad()
        {
            LifecycleRegistrySnapshot previous = _lifecycles.CaptureSnapshot();
            // Back to one. The frontier is re-derived by adoption: every id the
            // loaded world hands back moves it past that id, so it ends where
            // the colony left it. Carrying the old frontier instead would keep
            // the previous session's high-water mark in a registry that no
            // longer holds any of the entries that justified it.
            _lifecycles.Reset(new EntityIdAllocatorSnapshot(
                EntityIdAllocatorSnapshot.CurrentSchemaVersion, 1));
            if (previous.Entries.Count == 0) return;
            ProductionLog.Log(
                "[host] released " + previous.Entries.Count
                + " entity lifecycle entr"
                + (previous.Entries.Count == 1 ? "y" : "ies")
                + " from the previous session; this host's registry is derived"
                + " from the world it is about to load.");
        }
    }
}
