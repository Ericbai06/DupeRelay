using System;
using System.Collections.Generic;
using ONI_Together.Diagnostics;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Runs ONI's path probing as a bounded, ordered, synchronous batch inside
    /// one canonical simulation sub-step.
    /// </summary>
    /// <remarks>
    /// The game schedules probing from `Game.Update`, once per rendered frame,
    /// through `AsyncPathProber.Manager.TickFrame`. That carries three separate
    /// per-process quantities into a chain that decides what duplicants do:
    ///
    /// - it picks candidates by enumerating a `Dictionary&lt;Navigator,int&gt;` keyed
    ///   on reference hashes, so the input order is a property of this
    ///   process's insertion and removal history;
    /// - it then sorts with `List.Sort`, an unstable introsort, under a
    ///   comparator that only compares the staleness counter -- and ties are
    ///   the norm, since every navigator starts at 10000 and they all advance
    ///   together;
    /// - it takes its answers from `finishedWork`, filled by a worker thread
    ///   whenever it happens to finish, and advances `activeSerialNo` once per
    ///   rendered frame.
    ///
    /// Reachability decides which chores a duplicant can see, chores decide
    /// where it walks, and walking decides which cells get breathed in, dug and
    /// built. Moving the brain pass alone onto the canonical clock was measured
    /// not to help, which is what this addresses instead.
    ///
    /// The replacement keeps every piece of native computation -- work-order
    /// construction, `WorkOrder.Execute`, `Navigator.TakeResult`, both pools --
    /// and owns only the selection and the timing. It never calls the original
    /// `TickFrame`: doing that to advance the serial or collect results would
    /// bump the serial again, re-age every candidate and re-queue work.
    ///
    /// Determinism does not require the dictionary to enumerate in a stable
    /// order. It requires the comparison to be *total*, so the input order
    /// cannot survive it: staleness descending, then `KPrefabID.InstanceID`
    /// ascending. That id was validated on two machines before this was written
    /// -- 39 navigators, no invalid values, no duplicates, identical id sets
    /// with matching prefab tag and world on both peers.
    /// </remarks>
    internal static class CanonicalPathProbeScheduler
    {
        /// <summary>
        /// Work orders per canonical sub-step.
        /// </summary>
        /// <remarks>
        /// The native budget is <c>AsyncPathProber.kMaxProbersPerFrame</c>, and
        /// this keeps that number while changing its unit from a rendered frame
        /// to a simulation sub-step. At normal speed that is 240 probes per
        /// simulated second. It is a deliberate scheduling change and is not
        /// equivalent to vanilla at any particular frame rate.
        /// </remarks>
        private const int BudgetPerSubStep = AsyncPathProber.kMaxProbersPerFrame;

        /// <summary>
        /// The staleness value the game uses to mark an order in flight.
        /// </summary>
        private const int InFlight = -1;

        private static PathFinder.PotentialList _potentials;
        private static PathFinder.PotentialScratchPad _scratch;
        private static readonly List<Candidate> Candidates = new();
        private static int _unorderableReports;

        /// <summary>
        /// A navigator that may be probed this sub-step, with the two values
        /// that order it.
        /// </summary>
        private readonly struct Candidate
        {
            internal Navigator Navigator { get; }
            internal int Staleness { get; }
            internal int InstanceId { get; }

            internal Candidate(Navigator navigator, int staleness, int instanceId)
            {
                Navigator = navigator;
                Staleness = staleness;
                InstanceId = instanceId;
            }
        }

        /// <summary>
        /// Forgets the per-session scratch state.
        /// </summary>
        /// <remarks>
        /// The pooled potential list and scratch pad are sized from
        /// `Pathfinding.Instance.MaxLinksPerCell()`, which belongs to the world
        /// that produced them, so a new world must not inherit them.
        /// </remarks>
        internal static void Reset()
        {
            _potentials = null;
            _scratch = null;
            Candidates.Clear();
            _unorderableReports = 0;
        }

        /// <summary>
        /// One canonical batch: age the candidates, pick at most four in a
        /// total order, compute them here, and commit them in that same order.
        /// </summary>
        /// <remarks>
        /// An exception is deliberately not caught here. It leaves through
        /// `Game.SimEveryTick`, which the mod patches with a finalizer that
        /// aborts the canonical tick lease -- so a batch that cannot complete
        /// becomes a reported session failure rather than two peers quietly
        /// running different colonies. Swallowing it would turn a desync into
        /// a silent one, which is the failure mode the simulation adapter's own
        /// lease cleanup exists to prevent.
        /// </remarks>
        internal static void RunSubStep()
        {
            AsyncPathProber.Manager manager = AsyncPathProber.Instance;
            if (manager == null || Pathfinding.Instance == null) return;
            lock (manager)
            {
                // Anything the render path or a previous session left behind is
                // finished and released before this batch starts, so the two
                // peers begin from the same empty queues. Clearing alone would
                // strand the ability clones these orders own.
                DrainForeignWork(manager);
                AdvanceSerial(manager);
                CollectAndAge(manager);
                Candidates.Sort(Compare);
                int issued = 0;
                for (int index = 0; index < Candidates.Count
                    && issued < BudgetPerSubStep; index++)
                {
                    if (Probe(manager, Candidates[index].Navigator)) issued++;
                }
                Candidates.Clear();
            }
        }

        /// <summary>
        /// Staleness descending, then instance id ascending.
        /// </summary>
        /// <remarks>
        /// Total by construction: the ids were measured unique within a peer,
        /// and candidates without a usable id never reach here. A comparison
        /// that left ties would hand the outcome back to the unstable sort and
        /// therefore to the dictionary's enumeration order, which is the defect
        /// this exists to remove.
        /// </remarks>
        private static int Compare(Candidate left, Candidate right)
        {
            int byStaleness = right.Staleness.CompareTo(left.Staleness);
            return byStaleness != 0
                ? byStaleness
                : left.InstanceId.CompareTo(right.InstanceId);
        }

        private static void CollectAndAge(AsyncPathProber.Manager manager)
        {
            Candidates.Clear();
            // Read into a list first: the ageing below writes back into the
            // same dictionary, and mutating it while enumerating would throw.
            var entries = new List<KeyValuePair<Navigator, int>>(manager.navigators);
            foreach (KeyValuePair<Navigator, int> entry in entries)
            {
                if (entry.Value == InFlight) continue;
                manager.navigators[entry.Key] = entry.Value + 1;
                if (entry.Key == null) continue;
                if (!TryReadInstanceId(entry.Key, out int instanceId))
                {
                    ReportUnorderable(entry.Key);
                    continue;
                }
                Candidates.Add(new Candidate(entry.Key, entry.Value, instanceId));
            }
        }

        /// <summary>
        /// The stable ordering key, or false when this navigator has none.
        /// </summary>
        /// <remarks>
        /// `KPrefabID.InstanceID` is serialized with the save -- the field
        /// carries `[Serialize]` -- so two peers loading one snapshot hold the
        /// same numbers for every entity that came out of it. It is not Unity's
        /// `GetInstanceID()`, which is a per-process handle.
        ///
        /// `CanonicalPrefabAllocator` separately restores the live allocator
        /// after Game.LoadSettings reads this save's frontier. The original
        /// game only updated preferences at that point, leaving the live cursor
        /// on the value read before loading. Ordering remains responsible only
        /// for the identities it is handed, not for assigning them.
        ///
        /// The native invalid value is -1 and an unassigned
        /// field reads 0; neither names an entity, and a navigator carrying one
        /// is left out of the batch rather than ordered by something this
        /// process invented.
        /// </remarks>
        private static bool TryReadInstanceId(Navigator navigator, out int instanceId)
        {
            instanceId = navigator.TryGetComponent(out KPrefabID prefab)
                ? prefab.InstanceID
                : KPrefabID.InvalidInstanceID;
            return instanceId != KPrefabID.InvalidInstanceID && instanceId != 0;
        }

        /// <summary>
        /// Says so when a navigator cannot be ordered, instead of guessing.
        /// </summary>
        /// <remarks>
        /// Bounded because the condition, if it happens at all, happens every
        /// sub-step for the same object and would otherwise be the whole log.
        /// Measured absent on both peers before this shipped -- 39 navigators,
        /// zero invalid ids -- so a line here is news.
        /// </remarks>
        private static void ReportUnorderable(Navigator navigator)
        {
            if (_unorderableReports >= 8) return;
            _unorderableReports++;
            // Reading .name off a destroyed Unity object throws, and the one
            // navigator this line exists to describe is the likeliest to be
            // destroyed.
            string described;
            try { described = navigator.name; }
            catch { described = "(unreadable)"; }
            ProductionLog.LogWarning(
                "[canonical-pathing] navigator '" + described
                + "' has no usable KPrefabID.InstanceID and is excluded from the"
                + " canonical probe batch; it will not be path-probed.");
        }

        /// <summary>
        /// Builds, computes and commits one order, or reports it was not
        /// issuable.
        /// </summary>
        /// <remarks>
        /// The release contract is the fragile part and follows the game's own
        /// order exactly. `TakeResult` adopts `result.pathGrid` and swaps
        /// `result.reachableCells` for the navigator's previous occupancy list,
        /// so the grid released is the one `TakeResult` hands back and the list
        /// released is the swapped-in one. Releasing before the swap would put
        /// the navigator's live list into the pool. The grid pool is built with
        /// `collectionCheck: false` and no release action, so a double release
        /// is accepted silently and produces two pool entries aliasing one
        /// grid; there is no second chance to notice that.
        /// </remarks>
        private static bool Probe(AsyncPathProber.Manager manager, Navigator navigator)
        {
            AsyncPathProber.WorkOrder order = manager.makeWorkOrder(navigator);
            if (!Grid.IsValidCell(order.originCell))
            {
                order.abilities.RecycleClone();
                return false;
            }
            var result = new AsyncPathProber.WorkResult
            {
                navigator = navigator,
                pathGrid = manager.gridPool[order.gridClassification].Get(),
                newlyReachableCells = manager.indexListPool.Get(),
                noLongerReachableCells = manager.indexListPool.Get(),
                reachableCells = manager.indexListPool.Get(),
            };
            manager.navigators[navigator] = InFlight;
            try
            {
                order.Execute(RequirePotentials(), RequireScratch(), ref result);
            }
            catch
            {
                // The order still owns its ability clone if Execute did not get
                // far enough to transfer it, and the result owns three pooled
                // lists and a grid either way.
                order.abilities?.RecycleClone();
                ReleaseResult(manager, result, result.pathGrid);
                manager.navigators[navigator] = 0;
                throw;
            }
            PathGrid replaced = navigator.TakeResult(ref result);
            manager.navigators[navigator] = 0;
            ReleaseResult(manager, result, replaced);
            return true;
        }

        private static void ReleaseResult(
            AsyncPathProber.Manager manager,
            AsyncPathProber.WorkResult result,
            PathGrid grid)
        {
            // Indexed defensively only on this path: grids the batch acquired
            // always have their classification present, but a result drained
            // from the async path carries a grid this pool may never have been
            // asked for, and a miss here would throw at the top of every
            // sub-step rather than release one grid to the collector.
            if (grid != null
                && manager.gridPool.TryGetValue(
                    grid.AllocatedClassification,
                    out UnityEngine.Pool.ObjectPool<PathGrid> pool))
                pool.Release(grid);
            manager.indexListPool.Release(result.reachableCells);
            manager.indexListPool.Release(result.newlyReachableCells);
            manager.indexListPool.Release(result.noLongerReachableCells);
            result.abilitiesInstance?.RecycleClone();
        }

        /// <summary>
        /// Finishes and releases anything the async path left behind.
        /// </summary>
        /// <remarks>
        /// Results are committed rather than dropped, because the navigator's
        /// occupancy deltas were computed against its current list and dropping
        /// them would leave the global reachability counts permanently wrong.
        /// Queued orders never ran, so they only owe their ability clone --
        /// which the game itself forgets on one path, permanently draining the
        /// minion ability pool.
        /// </remarks>
        private static void DrainForeignWork(AsyncPathProber.Manager manager)
        {
            for (int index = 0; index < manager.finishedWork.Count; index++)
            {
                AsyncPathProber.WorkResult result = manager.finishedWork[index];
                PathGrid grid = result.pathGrid;
                if (result.navigator != null
                    && manager.navigators.ContainsKey(result.navigator))
                {
                    grid = result.navigator.TakeResult(ref result);
                    manager.navigators[result.navigator] = 0;
                }
                ReleaseResult(manager, result, grid);
            }
            manager.finishedWork.Clear();
            for (int index = 0; index < manager.workQueue.Count; index++)
                manager.workQueue[index].abilities?.RecycleClone();
            manager.workQueue.Clear();
        }

        /// <summary>
        /// Advances the probe serial once per canonical sub-step.
        /// </summary>
        /// <remarks>
        /// The game advances it once per rendered frame, which makes it a
        /// framerate reading. Zero is `PathProber.InvalidSerialNo`, so a wrap
        /// skips it exactly as the game's own increment does.
        /// </remarks>
        private static void AdvanceSerial(AsyncPathProber.Manager manager)
        {
            manager.activeSerialNo++;
            if (manager.activeSerialNo == 0) manager.activeSerialNo++;
        }

        private static PathFinder.PotentialList RequirePotentials()
            => _potentials ??= new PathFinder.PotentialList();

        private static PathFinder.PotentialScratchPad RequireScratch()
            => _scratch ??= new PathFinder.PotentialScratchPad(
                Pathfinding.Instance.MaxLinksPerCell());
    }
}
