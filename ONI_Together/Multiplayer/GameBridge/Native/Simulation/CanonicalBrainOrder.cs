using System.Collections.Generic;
using ONI_Together.Diagnostics;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Puts each brain group's subjects into an order both peers can agree on,
    /// so the game's own brain pass becomes canonical without being rewritten.
    /// </summary>
    /// <remarks>
    /// A brain pass is where a chore is chosen, and a chore is what moves a
    /// duplicant or a critter. The game's pass draws its subjects from three
    /// per-process quantities: `brains`, ordered by this process's spawn order;
    /// `nextUpdateBrain`, a round-robin index into that list; and
    /// `priorityBrains`, a FIFO holding whatever order six unsynchronised
    /// enqueue sites produced. Moving the pass onto the canonical clock -- done
    /// first -- made the *number* of passes per canonical tick agree without
    /// making the *subjects* agree, and was measured not to reduce divergence.
    ///
    /// Nothing here reimplements the pass. Sorting the list and rebuilding the
    /// queue is enough to make the game's own selection canonical: the cursor
    /// is an index into a now-canonical list, the queue drains in a now-
    /// canonical order, and `usePriorityBrain` already flips once per canonical
    /// pass. `CreatureBrainGroup.PostRenderEveryTick`, which walks a five-brain
    /// window from the same cursor to dirty nav-grid cells, becomes canonical
    /// for free rather than needing a second copy of the same reasoning.
    ///
    /// It matters most for critters. Duplicants reach path probing through
    /// AsyncPathProber, which the canonical batch owns; critters never do --
    /// they carry no `executePathProbeTaskAsync` and probe synchronously from
    /// `CreatureBrain.onPreUpdate` inside this very pass, so for a critter this
    /// order *is* the probe order. The measured residue agrees: across the
    /// tick-aligned snapshots the populations that disagreed were led by
    /// HappinessMonitor, Navigator, SegmentedCreature, DrowningStates,
    /// CritterEmoteMonitor, CreatureCalorieMonitor, WarmBlooded and
    /// ScaleGrowthMonitor -- critter state machines almost throughout.
    ///
    /// The key is `KPrefabID.InstanceID`, the same one the path batch uses and
    /// validated on two machines in the same run: serialized with the save,
    /// allocator cursor saved and restored, and not Unity's `GetInstanceID()`.
    /// </remarks>
    internal static class CanonicalBrainOrder
    {
        private static int _unorderableReports;

        internal static void Reset() => _unorderableReports = 0;

        /// <summary>
        /// Orders every group of the live scheduler, immediately before its
        /// pass runs.
        /// </summary>
        internal static void ApplyToAllGroups()
        {
            BrainScheduler scheduler = Game.BrainScheduler;
            if (scheduler == null) return;
            List<BrainScheduler.BrainGroup> groups = scheduler.debugGetBrainGroups();
            if (groups == null) return;
            for (int index = 0; index < groups.Count; index++) Apply(groups[index]);
        }

        /// <summary>
        /// Sorts one group's roster and priority queue by the stable id.
        /// </summary>
        /// <remarks>
        /// All or nothing per group. Ordering only the members that have an id
        /// would leave the two peers running different subsets, which is a
        /// quieter version of the defect this removes; a group with an
        /// unidentifiable member is left in the game's own order and reported,
        /// so there is one clearly-stated behaviour rather than two.
        /// </remarks>
        private static void Apply(BrainScheduler.BrainGroup group)
        {
            if (group?.brains == null || group.brains.Count == 0) return;
            foreach (Brain brain in group.brains)
                if (!TryReadInstanceId(brain, out _))
                {
                    Report(brain);
                    return;
                }
            group.brains.Sort(CompareById);
            if (group.priorityBrains == null || group.priorityBrains.Count == 0)
                return;
            // Rebuilt rather than sorted in place: the group holds this as a
            // Queue, and RemoveBrain replaces the whole instance anyway, so a
            // fresh one in canonical order is the shape the group already
            // expects.
            var ordered = new List<Brain>(group.priorityBrains);
            ordered.Sort(CompareById);
            var canonical = new Queue<Brain>(ordered.Count);
            foreach (Brain brain in ordered) canonical.Enqueue(brain);
            group.priorityBrains = canonical;
        }

        private static int CompareById(Brain left, Brain right)
        {
            TryReadInstanceId(left, out int leftId);
            TryReadInstanceId(right, out int rightId);
            return leftId.CompareTo(rightId);
        }

        /// <summary>
        /// The stable ordering key, or false when this brain has none.
        /// </summary>
        /// <remarks>
        /// The native invalid value is -1 and an unassigned field reads 0.
        /// Neither names an entity, and a brain carrying one is never ordered
        /// by something this process invented -- its whole group stands down
        /// instead.
        /// </remarks>
        private static bool TryReadInstanceId(Brain brain, out int instanceId)
        {
            instanceId = brain != null && brain.TryGetComponent(out KPrefabID prefab)
                ? prefab.InstanceID
                : KPrefabID.InvalidInstanceID;
            return instanceId != KPrefabID.InvalidInstanceID && instanceId != 0;
        }

        private static void Report(Brain brain)
        {
            if (_unorderableReports >= 8) return;
            _unorderableReports++;
            // Reading .name off a destroyed Unity object throws, and the one
            // brain this line exists to describe is the likeliest to be gone.
            string described;
            try { described = brain == null ? "(null)" : brain.name; }
            catch { described = "(unreadable)"; }
            ProductionLog.LogWarning(
                "[canonical-brains] brain '" + described
                + "' has no usable KPrefabID.InstanceID, so its whole group kept"
                + " the game's own order this pass.");
        }
    }
}
