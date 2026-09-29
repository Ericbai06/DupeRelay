#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    internal static class AgentCellSampleWatch
    {
        private const int MaximumCells = 8;
        /// <summary>
        /// How many canonical ticks between samples, settable when arming.
        /// </summary>
        /// <remarks>
        /// Thirty is cheap enough to leave running for an hour, and it is what
        /// every sustained comparison so far used. It is also why the earliest
        /// evidence was useless for finding a first divergence: with the host
        /// holding until the joiner is live, the first shared sample landed at
        /// tick 90 and the cells already disagreed there.
        ///
        /// It cannot subdivide the seal, and that is measured, not assumed:
        /// this samples from a postfix on StateHashCollector.Collect, and the
        /// collector itself runs every thirty canonical ticks. Arming with
        /// intervalTicks 1 produced samples at 1, 30, 60, 90 and so on -- the
        /// same cadence, echoed back as 1. So the knob can only make sampling
        /// sparser, and the finest resolution any first-divergence search can
        /// have through this probe is thirty ticks. Finding the first diverging
        /// tick more precisely than that needs a different capture point, not a
        /// smaller number here.
        /// </remarks>
        private const int DefaultSampleIntervalTicks = 30;
        private const int MaximumSampleIntervalTicks = 600;
        private static int _sampleIntervalTicks = DefaultSampleIntervalTicks;
        private static readonly AgentCellSampleBuffer Samples = new();
        private static int[] _cells = Array.Empty<int>();
        private static bool _installed;
        private static string _error;

        internal static AgentControlResponse Configure(AgentControlRequest request, JObject args)
        {
            try
            {
                int[] selected = ParseCells(args);
                if (selected.Length > 0 && !_installed)
                {
                    var harmony = new Harmony("ONI_Together.DebugCellSamples");
                    harmony.Patch(
                        AccessTools.Method(typeof(StateHashCollector), nameof(StateHashCollector.Collect)),
                        postfix: new HarmonyMethod(typeof(AgentCellSampleWatch), nameof(Postfix)));
                    AgentNativeFrameTrace.Install(harmony);
                    AgentSolidWriteTrace.Install(harmony);
                    AgentThermalProbe.Install(harmony);
                    _installed = true;
                }
                _cells = selected;
                AgentNativeFrameTrace.Reset(_cells.Length > 0);
                AgentSolidWriteTrace.Reset(_cells.Length > 0);
                AgentThermalProbe.Reset(_cells);
                AgentBucketLayoutQuery.Reset();
                AgentGridCellCensus.Reset();
                _error = null;
                Samples.Clear();
                return AgentControlResponse.Ok(request.Id, request.Operation,
                    new JObject
                    {
                        ["cells"] = new JArray(_cells),
                        ["enabled"] = _cells.Length > 0,
                        ["intervalTicks"] = _sampleIntervalTicks,
                    });
            }
            catch (ArgumentException error)
            {
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable("invalid_arguments", error.Message));
            }
        }

        internal static int[] ParseCells(JObject args)
        {
            if (args == null
                || args.Properties().Any(p => p.Name != "cells" && p.Name != "intervalTicks")
                || args["cells"] is not JArray cells || cells.Count > MaximumCells)
                throw new ArgumentException("cells must be an array of at most 8 unique indices; empty disables sampling.");
            _sampleIntervalTicks = ParseInterval(args["intervalTicks"]);
            var selected = new HashSet<int>();
            foreach (JToken cell in cells)
            {
                if (cell.Type != JTokenType.Integer || !int.TryParse(cell.ToString(), out int index)
                    || index < 0 || !selected.Add(index))
                    throw new ArgumentException("cells must contain unique non-negative integer indices.");
            }
            return selected.OrderBy(cell => cell).ToArray();
        }

        /// <summary>
        /// The armed selection and the retained samples.
        /// </summary>
        /// <remarks>
        /// Deliberately without the retained bucket snapshots, which are read
        /// through the <c>bucket_snapshots</c> query instead. They are still
        /// recorded inside this same seal -- see
        /// <see cref="AgentBucketLayoutQuery.RecordCanonicalSnapshot"/> below --
        /// so nothing about their alignment changed; only the read did.
        ///
        /// What that split buys is a response whose size can be computed before
        /// a run rather than discovered during one. Everything left here is
        /// bounded by a declared constant: the ring capacity, the eight
        /// selectable cells, the sixteen grid bands, the five sim rates, the
        /// detailed-row budget. A snapshot is not -- it carries a line per
        /// bucket entry -- so while the two shared one response, no arithmetic
        /// over the constants could say whether the pair fit inside the control
        /// CLI's 1 MiB cap, and a live capture measured 1,439,773 bytes and was
        /// refused whole.
        /// </remarks>
        internal static AgentControlResponse Read(AgentControlRequest request)
            => AgentControlResponse.Ok(request.Id, request.Operation, new JObject
            {
                ["cells"] = new JArray(_cells), ["error"] = _error,
                ["count"] = Samples.Count, ["samples"] = Samples.Capture(),
                ["sessionStart"] = AgentNativeFrameTrace.CaptureSessionStart(),
            });

        private static void Postfix(StateHashSeal __result)
        {
            if (_cells.Length == 0) return;
            // Every tick, ahead of the sampling cadence below. The solid-write
            // trace keys its rows on the canonical tick, and a stamp taken only
            // on the seals this watch keeps would round every write down to the
            // last multiple of the sample interval -- which is the resolution
            // the trace exists to beat.
            AgentSolidWriteTrace.NoteCanonicalSeal(__result);
            if (_error != null || !ShouldCapture(__result)) return;
            try
            {
                // Filled by the grid walk below and handed to the census
                // afterwards. It rides the same walk rather than a second one,
                // and it is handed back through an argument rather than left in
                // a field for someone to read later: this probe runs inside the
                // canonical tick's critical path, and a field holding the last
                // capture is the shape that has cost this project five defects.
                var bandCells = new JArray();
                Samples.Record(new JObject
                {
                    ["canonicalGeneration"] = __result.CanonicalGeneration.Value,
                    ["tick"] = __result.Tick,
                    ["lastExecutedSequence"] = __result.LastExecutedSequence,
                    ["phase"] = __result.Phase.ToString(),
                    // The canonical tick of the last join point this peer
                    // executed, or 0. Without it the two peers' logs cannot be
                    // aligned on "the first paired seal after the join point",
                    // and the whole acceptance reading depends on that
                    // alignment: dwell has to come back exactly equal, and
                    // "equal" is only meaningful at the right seal. Keyed by
                    // generation inside the observation, so a mark from a
                    // previous session reads as 0 rather than as this one.
                    ["joinPointTick"] = CanonicalJoinPointObservation
                        .ExecutedTick(__result.CanonicalGeneration.Value),
                    ["nativeFrames"] = AgentNativeFrameTrace.Capture(),
                    // Taken here rather than from the bucket_layout query
                    // because the two peers claim a query at different
                    // instants, and transient state-machine populations move
                    // constantly: an unaligned read cannot tell a divergence
                    // from having looked a moment apart.
                    ["buckets"] = AgentBucketLayoutQuery.CaptureCanonicalSummary(),
                    // The schedule reading the per-rate `slotDigest` cannot
                    // give. A digest comparison can only say that two peers'
                    // bucket *name sets* differ, because a bucket's sub-tick is
                    // FNV-1a(name) % subTickCount and both inputs are equal on
                    // both peers by construction; this says whether this peer's
                    // buckets are on the sub-ticks that function names, which
                    // is absolute and covers names the other peer never made.
                    // One total across the five sim rates rather than five
                    // numbers, because every field here is paid once per
                    // retained sample; the per-rate split is on the
                    // `bucket_layout` query, which is on demand and unbounded.
                    ["slotMisplaced"] = AgentBucketLayoutQuery.CountMisplacedSlots(),
                    // Three discriminators for what is left of the divergence,
                    // all read at this same canonical point. Falling water
                    // writes mass, temperature and disease into cells from
                    // World.LateUpdate with Time.deltaTime, so a particle count
                    // says whether that path is even active here. Minion cells
                    // say whether the two colonies' duplicants are in the same
                    // places. Door state and its animation cursor say whether a
                    // traversal gate is being released at the same moment,
                    // since the door's open latch waits on an animation that
                    // LateUpdate advances in real time.
                    ["fallingWaterParticles"] = CaptureFallingWaterParticles(),
                    ["minionCells"] = CaptureMinionCells(),
                    ["navigators"] = CaptureNavigatorIdentities(),
                    // The whole live grid, banded. Five sampled cells can
                    // say the peers disagree; only this can say whether the
                    // disagreement is everywhere at once or started in one
                    // place.
                    ["grid"] = AgentGridDigestProbe.Capture(bandCells),
                    ["cells"] = new JArray(_cells.Select(CaptureCell)),
                });
                AgentBucketLayoutQuery.RecordCanonicalSnapshot(
                    __result.CanonicalGeneration.Value,
                    __result.Tick,
                    __result.Phase.ToString());
                // Recorded here, read through the `grid_cells` query. Sixteen
                // bands of eight named cells is about 5 KB a seal, and the
                // sample response above has about 30 KB of headroom in total
                // against a cap the CLI enforces by refusing the whole
                // response -- so these cannot ride it, and the split costs
                // nothing that matters because both are taken inside this one
                // seal.
                AgentGridCellCensus.Record(
                    __result.CanonicalGeneration.Value,
                    __result.Tick,
                    __result.Phase.ToString(),
                    bandCells);
                RespendDetailRowBudget(CanonicalJoinPointObservation
                    .ExecutedTick(__result.CanonicalGeneration.Value));
            }
            catch (Exception error)
            {
                _error = error.GetType().Name + ": " + error.Message;
            }
        }

        /// <summary>
        /// The sampling cadence, in canonical ticks.
        /// </summary>
        /// <remarks>
        /// Bounded on both ends. Zero or negative would sample nothing or
        /// divide by zero; an unbounded upper value would silently produce a
        /// capture that never fires, which reads exactly like a broken probe.
        /// </remarks>
        private static int ParseInterval(JToken value)
        {
            if (value == null) return DefaultSampleIntervalTicks;
            if (value.Type != JTokenType.Integer
                || !int.TryParse(value.ToString(), out int interval)
                || interval < 1 || interval > MaximumSampleIntervalTicks)
                throw new ArgumentException(
                    "intervalTicks must be an integer between 1 and "
                    + MaximumSampleIntervalTicks + ".");
            return interval;
        }

        internal static bool ShouldCapture(StateHashSeal seal)
            => seal != null && seal.Phase == StateHashSealPhase.PostExecution
                && seal.Tick % _sampleIntervalTicks == 0;

        private static JObject CaptureCell(int cell)
        {
            if (!Grid.IsValidCell(cell))
                throw new ArgumentException("A selected cell is outside the loaded grid: " + cell);
            GameObject building = Grid.Objects[cell, (int)ObjectLayer.Building];
            var captured = new JObject
            {
                ["cell"] = cell, ["worldId"] = Grid.WorldIdx[cell],
                // Both of the element's sources, from the one field that used
                // to carry one of them.
                //
                // It used to be `Grid.Element[cell]?.id`, and that was the only
                // reader of the managed mirror in the whole evidence chain --
                // every other reader here, the band digest, the solid write
                // trace and the world-grid snapshot port, reads the raw
                // `Grid.ElementIdx` buffer instead, and nothing cross-checked
                // the two. So an element mismatch reported on these rows had
                // two readings that could not be told apart: the two peers
                // really hold different elements, or one peer's mirror has
                // fallen behind its own sim buffer and the report is an
                // artefact of the instrument.
                //
                // Now the row separates them. The value is the shared id when
                // this peer's two sources agree -- which is what the field
                // always carried, so every earlier run still compares -- and
                // `simIdx!=mirrorIdx` when they do not, which is a statement
                // about this peer alone and needs no second peer to read.
                ["element"] = AgentGridDigestProbe.ElementSources(
                    Grid.ElementIdx[cell],
                    Grid.Element == null ? null : Grid.Element[cell]),
                ["mass"] = Grid.Mass[cell], ["temperature"] = Grid.Temperature[cell],
                ["solid"] = Grid.Solid[cell], ["foundation"] = Grid.Foundation[cell],
                ["building"] = building == null ? null : building.name,
                ["digPlaced"] = Grid.Objects[cell, (int)ObjectLayer.DigPlacer] != null,
            };
            Door door = building == null ? null : building.GetComponent<Door>();
            if (door != null)
            {
                captured["doorOpen"] = door.IsOpen();
                captured["doorControlState"] = door.CurrentState.ToString();
                KBatchedAnimController anim =
                    building.GetComponent<KBatchedAnimController>();
                // The open latch waits on this cursor, and LateUpdate advances
                // it with Time.deltaTime -- and stops advancing it while the
                // building is off the local camera. If it differs, the two
                // peers release a traversal at different canonical ticks.
                captured["doorAnimPercent"] =
                    anim == null ? null : (JToken)anim.GetPositionPercent();
            }
            return captured;
        }

        /// <summary>
        /// How many falling-water particles exist, or -1 when unreadable.
        /// </summary>
        /// <remarks>
        /// World.LateUpdate drives FallingWater.UpdateParticles(Time.deltaTime),
        /// and its AddToSim writes SimMessages.AddRemoveSubstance with mass,
        /// temperature and disease. That is a real-time-clocked write into the
        /// cells this probe samples. Zero on both peers rules the path out for
        /// a given run; anything else makes it the first suspect.
        /// </remarks>
        private static int CaptureFallingWaterParticles()
            => FallingWater.instance == null ? -1 : FallingWater.instance.physics.Count;

        /// <summary>
        /// Every live duplicant's cell, sorted, so two peers compare directly.
        /// </summary>
        /// <remarks>
        /// Sorted rather than kept in roster order: the roster is a per-process
        /// component list, and comparing it in order would report a difference
        /// whenever the two peers merely enumerate the same duplicants
        /// differently. What matters is the multiset of occupied cells.
        /// </remarks>
        /// <summary>
        /// Whether every navigating entity carries a stable, unique, agreeing
        /// identity -- the precondition for ordering path probes by it.
        /// </summary>
        /// <remarks>
        /// The navigation plan selects probe work by native priority and then
        /// by ascending NativeIdentity.NetId, and forbids substituting a Unity
        /// instance id, an object hash or a name. That only works if every
        /// participating Navigator actually has a NetId, if those ids are
        /// unique, and if the two peers agree on them. None of that is
        /// guaranteed: NativeIdentity erases an id its registry does not admit,
        /// and a fresh host starts with an empty registry, so a save's ids can
        /// be dropped and reissued.
        ///
        /// Enumerated through Components.Brains rather than a scene scan --
        /// every navigating entity is a duplicant or a critter and so carries a
        /// Brain, and the registry walk costs nothing next to a scan of a whole
        /// colony every thirty ticks.
        ///
        /// The ids are sorted, so two peers compare directly and a difference
        /// in registry enumeration order cannot masquerade as a difference in
        /// which entities are navigating.
        /// </remarks>
        private static JObject CaptureNavigatorIdentities()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // Every Navigator, not the prefab-id tracker: the native tracker
            // overwrites a duplicate mapping after a warning, so reading it
            // would hide exactly the collision this measurement is for. Not
            // Components.Brains either -- that misses RemoteWorker, SweepBot
            // and anything else that navigates without a brain.
            // Unsorted: Unity's sorted variant orders by its own instance id,
            // which is a per-process handle and exactly the thing this key
            // exists to avoid. The rows are sorted below on their own content.
            Navigator[] all = UnityEngine.Object.FindObjectsByType<Navigator>(
                UnityEngine.FindObjectsSortMode.None);
            var rows = new List<string>(all.Length);
            var ids = new List<int>(all.Length);
            int invalid = 0;
            int netIdBound = 0;
            foreach (Navigator navigator in all)
            {
                if (navigator == null) continue;
                int cell = Grid.PosToCell(navigator.transform.GetPosition());
                KPrefabID prefab = navigator.GetComponent<KPrefabID>();
                // The native sentinel is -1, and an unassigned field reads 0.
                // Neither names an entity, and NetId's positive-only rule is
                // not this key's rule -- do not copy it.
                int id = prefab == null ? KPrefabID.InvalidInstanceID : prefab.InstanceID;
                if (id == KPrefabID.InvalidInstanceID || id == 0) invalid++;
                else ids.Add(id);
                if (navigator.TryGetComponent(
                        out Multiplayer.GameBridge.Native.NativeIdentity identity)
                    && identity.NetId > 0)
                    netIdBound++;
                // Prefab, world and cell travel with the id so a swapped
                // binding is visible. Comparing id sets alone would call two
                // peers equal while each had attached the same numbers to
                // different objects.
                rows.Add(id + "|" + (prefab == null ? "?" : prefab.PrefabTag.ToString())
                    + "|" + (Grid.IsValidCell(cell) ? Grid.WorldIdx[cell] : (byte)255)
                    + "|" + cell + "|" + DescribeBehaviour(navigator));
            }
            rows.Sort(StringComparer.Ordinal);
            ids.Sort();
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            return new JObject
            {
                ["navigators"] = all.Length,
                ["invalidIds"] = invalid,
                ["duplicateIds"] = ids.Count - ids.Distinct().Count(),
                ["netIdBound"] = netIdBound,
                ["nextUniqueId"] = KPrefabID.NextUniqueID,
                ["digest"] = Digest(rows),
                ["microseconds"] =
                    elapsed * 1000000L / System.Diagnostics.Stopwatch.Frequency,
                ["rows"] = new JArray(rows),
            };
        }

        /// <summary>
        /// Why this navigator is where it is: what it chose to do, and whether
        /// it is on the move.
        /// </summary>
        /// <remarks>
        /// A cell alone says two peers disagree without saying at which step.
        /// These three separate the candidates in one reading. A different
        /// chore type means the two peers picked different work, which is the
        /// brain and reachability path. The same chore type with a different
        /// chore id means they picked the same kind of work in a different
        /// order, which is the allocator, not the choice. The same chore with a
        /// different cell means the choice agreed and the movement did not.
        /// Calories come along because the one per-process input already
        /// suspected on the critter path -- a wall-clock gate in
        /// CreatureCalorieMonitor -- would show here first, and because a
        /// critter that is hungry on one peer and not on the other will pick
        /// different work for a reason that has nothing to do with ordering.
        /// </remarks>
        private static string DescribeBehaviour(Navigator navigator)
        {
            string moving = navigator.IsMoving() ? "move" : "stop";
            string navType = navigator.CurrentNavType.ToString();
            Chore chore = navigator.TryGetComponent(out ChoreDriver driver)
                ? driver.GetCurrentChore() : null;
            string work = chore == null
                ? "none"
                : (chore.choreType == null ? chore.GetType().Name
                    : chore.choreType.Id) + "#" + chore.id;
            var calories = Db.Get().Amounts.Calories.Lookup(navigator.gameObject);
            return navType + "/" + moving + "|" + work + "|"
                + (calories == null ? "-" : calories.value.ToString("R"))
                + "|" + DescribeDwell(navigator);
        }

        /// <summary>
        /// How long this navigator's state machines have been where they are,
        /// on the canonical clock.
        /// </summary>
        /// <remarks>
        /// Here so that "the wall-clock substitution worked" is distinguishable
        /// from "it moved the problem". Without it the only per-navigator
        /// numbers are the chore and the calorie total, and the calorie column
        /// cannot answer the question: its residual is a constant that steps
        /// once at the join boundary and then holds -- seven Pacu all at
        /// +70.00 across three consecutive seals -- so no clock substitution
        /// can move it, and reading a flat calorie column as a verdict on this
        /// work would report a false negative. Dwell time is the quantity the
        /// substitution actually changes.
        ///
        /// Read through <see cref="CanonicalStateDwell.Observe"/> rather than
        /// through `smi.timeinstate`, because those two are no longer the same
        /// number: the transpiler rewrote the game's call sites and left the
        /// property itself alone, so asking the property here would report the
        /// wall-clock value the colony no longer uses. `Observe` rather than
        /// the game's own `TimeInState`, because that one is not a pure read --
        /// it would adopt and restamp records ahead of the game's next read,
        /// and only on whichever peer had sampling armed.
        ///
        /// The row carries how the dwell it reports was stamped, because "dwell
        /// still differs on 20 of 35 navigators" is not yet an attribution. A
        /// record stamped at state entry -- from the postfix on
        /// `StateMachine.BaseTransition.Register` -- holds the same canonical
        /// instant on both peers by construction, so its dwell must agree
        /// exactly. A record stamped lazily holds whenever something first
        /// asked, which need not be the same instant on both. Counting the two
        /// per navigator turns the next paired sample into an answer: if the
        /// navigators whose dwell differs are exactly the ones carrying lazy
        /// stamps, the residue is understood and bounded by one bucket period;
        /// if they are not, that hypothesis is dead and the reading says so.
        ///
        /// The counts cost nothing beyond the walk that was already happening.
        /// `Observe` hands the stamp back on the same table lookup that
        /// produced the dwell, so this adds one enum compare and one increment
        /// per state machine instance, and about six characters per census row.
        ///
        /// Cheap on purpose -- this probe already runs inside the canonical
        /// tick's critical path and an audit flagged its weight. One
        /// GetComponent, one pass over the object's own state machines, one
        /// float each, folded into a count and a sum. A sum because it is
        /// order-independent, so it cannot be moved by the order the controller
        /// happens to hold its instances in; the count travels with it so that
        /// two peers holding different *numbers* of state machines is
        /// distinguishable from two peers whose dwell times differ. Quantised
        /// to hundredths because the interesting difference is a bucket period,
        /// not a float ulp, and a full-precision sum would make every row
        /// differ for reasons nobody would chase.
        /// </remarks>
        private static string DescribeDwell(Navigator navigator)
        {
            if (!navigator.TryGetComponent(out StateMachineController controller))
                return "-";
            int machines = 0;
            int entered = 0;
            int lazy = 0;
            float dwell = 0f;
            foreach (StateMachine.Instance instance in controller)
            {
                if (instance == null) continue;
                machines++;
                dwell += CanonicalStateDwell.Observe(
                    instance, out CanonicalDwellStamp stamp);
                if (stamp == CanonicalDwellStamp.Entry) entered++;
                else if (stamp == CanonicalDwellStamp.Lazy) lazy++;
            }
            // `machines@dwell/<entry-stamped>e<lazily-stamped>l`. The two counts
            // do not have to add up to the machine count: an instance with no
            // record at all is neither, and the difference is that population.
            return machines + "@" + dwell.ToString("F2")
                + "/" + entered + "e" + lazy + "l";
        }

        /// <summary>
        /// How many retained samples keep the full per-navigator detail.
        /// </summary>
        /// <remarks>
        /// A digest on every seal says whether the two peers agree; the rows
        /// say which object disagrees, and only the earliest seals at or after
        /// the join point are worth keeping them for. Forty navigators of
        /// detail on all 128 retained samples would pass the 1 MiB
        /// control-response ceiling on its own.
        /// </remarks>
        private const int DetailedCaptureLimit = 8;

        /// <summary>
        /// Keeps the navigator rows on the earliest retained samples at or
        /// after the join point, and strips them from the rest.
        /// </summary>
        /// <remarks>
        /// It used to be `_detailedCaptures++ &lt; DetailedCaptureLimit`, and
        /// that is a per-process capture index deciding what is recorded at a
        /// canonical instant -- the same defect the retained bucket snapshots
        /// had, in the file next door, and the one this whole investigation has
        /// been about. Two peers do not reach their first eight seals at the
        /// same canonical ticks: a host that armed sampling before the join
        /// point spends the budget on seals the joiner never took, and the
        /// paired comparison of the dwell rows -- which is the acceptance
        /// reading -- then has rows on one side and `null` on the other.
        ///
        /// Ranked by the same canonical order the snapshot budget uses: the
        /// seals at or after the generation's join point, by ascending tick, and
        /// by ascending tick from the start of the generation until there is a
        /// join point. Re-spent on every sample, because the anchor moves when a
        /// join point lands and the samples worth the rows move with it, and
        /// because the ring evicts by age while this budget is spent by that
        /// order.
        ///
        /// What it cannot repair is a peer that armed sampling after the join
        /// point: it has no sample at the earliest post-join ticks, so its rows
        /// sit on its own earliest instead. That is not a budget defect -- there
        /// is no sample on that peer to compare -- and it is why both peers arm
        /// before the join point.
        ///
        /// Strips, never restores, and that is deliberate rather than
        /// overlooked. Once the eight samples that carried the rows have aged
        /// out of the ring -- about a minute of simulation at the default
        /// cadence -- no sample carries them again, because the rows were
        /// discarded with the samples that earned them. Both peers lose them at
        /// the same canonical tick, so the paired reading is never half
        /// present; and the reading these rows exist for is taken at the join
        /// point, which is precisely where they are kept.
        ///
        /// Costs one pass over the retained samples for each retained
        /// sample -- 128 by 128 long compares at the pinned ring capacity, once
        /// every thirty canonical ticks -- against a walk on the same seal that
        /// reflects over every bucket entry in the colony. It is not measurable
        /// beside that.
        /// </remarks>
        private static void RespendDetailRowBudget(long anchor)
        {
            foreach (JObject retained in Samples.Retained)
            {
                long tick = retained.Value<long>("tick");
                if (CanonicalSealDistance.RowRank(
                        anchor, tick, Samples.Retained) < DetailedCaptureLimit)
                    continue;
                if (retained["navigators"] is JObject census)
                    census["rows"] = null;
            }
        }

        private static string Digest(IReadOnlyList<string> rows)
        {
            ulong hash = 14695981039346656037UL;
            foreach (string row in rows)
            {
                foreach (char character in row)
                {
                    hash ^= character;
                    hash *= 1099511628211UL;
                }
                hash ^= (byte)'\n';
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16");
        }

        private static JArray CaptureMinionCells()
        {
            var cells = new List<int>();
            foreach (MinionIdentity minion in Components.LiveMinionIdentities.Items)
                if (minion != null)
                    cells.Add(Grid.PosToCell(minion.transform.GetPosition()));
            cells.Sort();
            return new JArray(cells);
        }
    }
}
#endif
