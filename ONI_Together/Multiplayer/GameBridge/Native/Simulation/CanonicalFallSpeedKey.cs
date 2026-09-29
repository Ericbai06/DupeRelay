using ONI_Together.Diagnostics;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The per-entity number `GravityComponents.FixedUpdate` scales terminal
    /// velocity in liquid by, taken from the entity instead of from Unity's
    /// per-process object table.
    /// </summary>
    /// <remarks>
    /// The game writes
    /// `(float)(gravityComponent.transform.GetInstanceID() % 1000) / 1000f *
    /// 0.25f` and uses the result twice: once to widen `maxVelocityInLiquid`
    /// by up to a quarter, and once as the floor the velocity is lerped toward.
    /// The intent is per-entity jitter so a pile of falling debris does not
    /// descend as one rigid block, and the only per-entity number in reach was
    /// Unity's instance id -- which Unity hands out in this process's object
    /// creation order. A host that simulated its way to a colony and a joiner
    /// that loaded the same colony directly created their objects in different
    /// orders, so the same chunk of ore sinks at a different speed on each, and
    /// `transform.SetPosition` at the end of the same loop writes that
    /// disagreement into the world.
    ///
    /// Only the value was wrong. The timing was already canonical: this loop is
    /// `IComponentManager.FixedUpdate`, reached from `KComponents.Sim33ms`,
    /// which is a sim rate rather than a rendered frame.
    ///
    /// Deliberately not behind <see cref="CanonicalSessionWindow"/>. No clock is
    /// involved, so there is nothing here that a session should switch on: the
    /// replacement is a per-entity constant either way, and gating it would mean
    /// debris already in flight changed speed at the instant a host opened a
    /// session. Single player keeps the same behaviour the game intended --
    /// a stable jitter in [0, 0.25) that differs between entities -- drawn from
    /// a number that also survives a save.
    ///
    /// The key is `KPrefabID.InstanceID`, the same one
    /// <see cref="CanonicalBrainOrder"/> and
    /// <see cref="CanonicalPathProbeScheduler"/> already use: serialized
    /// with the save, allocator cursor saved and restored through
    /// `KPrefabID.NextUniqueID`, and assigned by `Util.KInstantiate` to every
    /// entity it spawns.
    /// </remarks>
    internal static class CanonicalFallSpeedKey
    {
        private static int _unkeyedReports;

        internal static void Reset() => _unkeyedReports = 0;

        /// <summary>
        /// The entity's own id, or -- when it has none -- the very number the
        /// game would have used, reported rather than replaced by something
        /// this process invented.
        /// </summary>
        /// <remarks>
        /// Standing down to the game's own key rather than to a constant, for
        /// the reason <see cref="CanonicalBrainOrder"/> stands down to the
        /// game's own order: a substitute key would make every unkeyed entity
        /// fall at the same speed, which is a quieter version of the defect
        /// this removes and would be invisible in the log.
        /// </remarks>
        internal static int Read(Transform transform)
        {
            // Unity's equality, not a null check: a transform whose GameObject
            // is already destroyed compares equal to null and would throw out
            // of TryGetComponent.
            if (transform == null) return 0;
            if (transform.TryGetComponent(out KPrefabID prefab)
                && prefab.InstanceID != KPrefabID.InvalidInstanceID
                && prefab.InstanceID != 0)
                return prefab.InstanceID;
            Report(transform);
            return transform.GetInstanceID();
        }

        /// <summary>
        /// Says so when a falling entity carries no id, bounded and reset per
        /// world.
        /// </summary>
        /// <remarks>
        /// Bounded because a single eruption drops hundreds of debris objects
        /// through this loop in one tick and an unbounded report would be the
        /// whole log. Reset on world spawn for the same reason the probe batch
        /// and bucket placement are: the next world is a fresh reading.
        /// </remarks>
        private static void Report(Transform transform)
        {
            if (_unkeyedReports >= 8) return;
            _unkeyedReports++;
            string described;
            try { described = transform == null ? "(null)" : transform.name; }
            catch { described = "(unreadable)"; }
            ProductionLog.LogWarning(
                "[canonical-fall] '" + described + "' has no usable"
                + " KPrefabID.InstanceID, so its liquid fall speed kept this"
                + " process's own Unity instance id.");
        }
    }
}
