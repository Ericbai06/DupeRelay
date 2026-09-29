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

        /// <summary>
        /// Empties the registry for a mid-session reload without moving the
        /// entity-id frontier.
        /// </summary>
        /// <remarks>
        /// The entries go, because the reload is about to hand every one of
        /// them back and an entry the registry kept would be a duplicate the
        /// snapshot authority refuses. The frontier stays, because unlike at
        /// session start the allocator's high-water mark is not stale history:
        /// this session's journal already refers to those ids, and re-deriving
        /// the frontier by adoption from the reloaded world would set it to the
        /// highest id the *save* carries -- which is behind any id allocated
        /// after the save was cut. The next entity would then be handed a
        /// number the running session already means something else by.
        ///
        /// The reload's own restore is what refills this: the port's
        /// PrepareBeforeNativeLoad decodes the artifact's registry over the
        /// empty one before the load, and every entry the world hands back
        /// re-binds against it.
        /// </remarks>
        public void ResetBeforeHostJoinPointReload()
        {
            LifecycleRegistrySnapshot previous = _lifecycles.CaptureSnapshot();
            _lifecycles.Reset(previous.Allocator);
            ProductionLog.Log(
                "[join-point] released " + previous.Entries.Count
                + " entity lifecycle entr"
                + (previous.Entries.Count == 1 ? "y" : "ies")
                + " for the mid-session reload, keeping the id frontier this"
                + " session's journal already refers to.");
        }
    }
}
