#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>
    /// Reports which sim updater buckets exist, where they sit in their
    /// group's frame ring, and how many entries each holds.
    /// </summary>
    /// <remarks>
    /// The scheduler-offset repair removed the per-process first-step discount
    /// and with it the clock and sunlight divergence, but cell mass and
    /// temperature still differ at equal canonical ticks. This answers the two
    /// questions left standing.
    ///
    /// Placement: BucketGroup.AddBucket assigns `bucket.frame = nextBucketFrame`
    /// and rotates, so a bucket's frame counts how many buckets this process
    /// registered into that group before it. A bucket at a different frame on
    /// the two peers is dispatched on a different sub-tick.
    ///
    /// Population: an entry count is how many live instances that updater has.
    /// Two peers holding different numbers of Sublimates, Navigators or crop
    /// plants are not running the same colony, whatever the seals agree on.
    ///
    /// The <c>bucket_layout</c> query answers both, but it answers them at
    /// whatever instant the request happens to be claimed, and the two peers
    /// claim their requests at different instants. Transient state-machine
    /// populations move constantly, so an unaligned read cannot separate a real
    /// divergence from having looked a moment apart. Everything the canonical
    /// path records here is therefore taken inside the same PostExecution seal
    /// the cell sampler uses, keyed by tick, so the two peers are compared at
    /// the same simulation point or not at all.
    ///
    /// Read-only by construction: it walks the live lists and copies scalars.
    /// </remarks>
    internal static class AgentBucketLayoutQuery
    {
        private static readonly UpdateRate[] SimRates =
        {
            UpdateRate.SIM_EVERY_TICK, UpdateRate.SIM_33ms,
            UpdateRate.SIM_200ms, UpdateRate.SIM_1000ms, UpdateRate.SIM_4000ms,
        };

        /// <summary>
        /// How many canonical seals keep their full per-name population.
        /// </summary>
        /// <remarks>
        /// The per-seal digest is what runs for the length of a session; the
        /// full lists are only needed to name what differs once a digest says
        /// something does, and the earliest seals are the ones worth naming
        /// because they are closest to the load. Eight of them cost a few tens
        /// of kilobytes against a 1 MiB control-response ceiling that this
        /// probe has already been pushed through once.
        /// </remarks>
        private const int CanonicalSnapshotLimit = 8;

        private static JArray _canonicalSnapshots = new();

        internal static void Reset()
        {
            _canonicalSnapshots = new JArray();
            CachedStableIdentities = new ConditionalWeakTable<object, EntryIdentity>();
            ScreenBuckets.Clear();
            StateBucketKeys.Clear();
        }

        internal static AgentControlResponse Execute(AgentControlRequest request)
        {
            if (StateMachineUpdater.Instance == null)
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.RetryableError("runtime_unavailable",
                        "The sim bucket graph is not available without a loaded world."));
            try
            {
                return AgentControlResponse.Ok(request.Id, request.Operation,
                    new JObject { ["groups"] = new JArray(SimRates.Select(CaptureGroup)) });
            }
            catch (Exception error)
            {
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable("bucket_layout_unreadable",
                        error.GetType().Name + ": " + error.Message));
            }
        }

        /// <summary>
        /// Per-rate entry count and population digest, small enough to ride on
        /// every canonical seal.
        /// </summary>
        internal static JArray CaptureCanonicalSummary()
        {
            var summary = new JArray();
            foreach (UpdateRate rate in SimRates)
            {
                IReadOnlyList<string> population = Population(rate);
                IReadOnlyList<string> slots = Slots(rate);
                summary.Add(new JObject
                {
                    ["rate"] = rate.ToString(),
                    ["names"] = population.Count,
                    ["entries"] = EntryCount(rate),
                    ["digest"] = Digest(population),
                    // The bucket axis itself, as one comparable value. The
                    // population digest above answers "do the two peers hold
                    // the same colony"; this answers "is the same updater
                    // dispatched on the same sub-tick on both", which is a
                    // different question and the one the slot repair is for.
                    ["buckets"] = slots.Count,
                    // Read this as a population reading, not as a schedule
                    // one, and read `slotMisplaced` for the schedule. A
                    // bucket's slot is `FNV-1a(name) % subTickCount` -- see
                    // CanonicalBucketAxis.SlotFor -- and every group's
                    // subTickCount is a literal in
                    // StateMachineUpdater.Initialize (1, 2, 12, 60, 240), so
                    // the `@frame` on every row is a pure function of the row's
                    // own name and cannot differ between two peers holding the
                    // same name. What is left is the name set, and a bucket is
                    // never removed once made: StateMachineUpdater has no
                    // remove-bucket path at all, only BaseUpdateBucket.Remove
                    // for an entry. So this digest is a *first-touch record
                    // since world load* -- "which updater types and which state
                    // machines has this process instantiated at least once" --
                    // and it differs whenever the two peers have touched a
                    // different set, including when one of them opened a UI
                    // panel the other did not. `screens` on the retained
                    // snapshots names that part so a difference can be split
                    // rather than guessed at.
                    ["slotDigest"] = Digest(slots),
                    // The order *inside* each bucket, which the slot digest
                    // says nothing about. A bucket's entry list is a
                    // KCompactedVector whose Free is a swap-remove, so its
                    // order is a function of that bucket's whole add/remove
                    // history: a host that simulated into the colony and a
                    // peer that loaded it hold the same entries in different
                    // positions, and every updater in one bucket that touches
                    // shared state in the same sub-tick -- a SimMessages
                    // append, a Storage merge, a draw from the reseeded shared
                    // stream -- resolves in that order. Collapsing to one
                    // bucket per name did not create this; it concentrated it,
                    // because every entity of a name now shares one list.
                    //
                    // Bucket-to-bucket order is recorded separately in the
                    // retained snapshot's dispatchOrder/dispatchDigest.
                    ["ordinalDigest"] = Digest(Ordinals(rate)),
                });
            }
            return summary;
        }

        // Reconstructs the current dispatch view, retaining registration slots
        // separately. Entry data is never sorted or drained by this observation.
        internal static JObject CaptureForDesync()
        {
            const int maxBytes = 131072, maxBuckets = 4096, maxEntries = 4096;
            var rows = new JArray();
            var errors = new JArray();
            int bytes = 0, retainedBytes = 0, visited = 0, entriesRead = 0, missingIds = 0;
            bool truncated = false;
            if (StateMachineUpdater.Instance == null)
                return new JObject { ["available"] = false, ["coverage"] = "no loaded updater", ["errors"] = errors, ["truncated"] = false };
            foreach (UpdateRate rate in SimRates)
            {
                if (truncated) break;
                try
                {
                    var group = StateMachineUpdater.Instance.bucketGroups[(int)rate];
                    IList frames = group.bucketFrames;
                    for (int frame = 0; frame < frames.Count && !truncated; frame++)
                    {
                        int dispatch = 0, viewIndex = 0;
                        var registered = (List<StateMachineUpdater.BaseUpdateBucket>)frames[frame];
                        foreach (StateMachineUpdater.BaseUpdateBucket bucket in CanonicalBucketDispatch.CreateView(registered, group))
                        {
                            if (++visited > maxBuckets) { truncated = true; break; }
                            int viewOrdinal = viewIndex++;
                            if (bucket == null)
                            {
                                errors.Add(new JObject { ["rate"] = rate.ToString(), ["frame"] = frame,
                                    ["viewOrdinal"] = viewOrdinal, ["type"] = "null bucket" });
                                continue;
                            }
                            if (bucket.count == 0) continue;
                            int ordinal = dispatch++;
                            var ids = new JArray();
                            var row = new JObject { ["rate"] = rate.ToString(), ["frame"] = frame,
                                ["dispatchOrdinal"] = ordinal, ["bucket"] = bucket.name,
                                ["registeredOrdinal"] = registered.IndexOf(bucket), ["viewOrdinal"] = viewOrdinal,
                                ["count"] = bucket.count, ["nextUpdateIndex"] = group.nextUpdateIndex,
                                ["entries"] = ids };
                            try
                            {
                                row["bucket"] = SlotRow(bucket) + StateBucketOrigin(bucket);
                                OrdinalReader reader = ResolveOrdinalReader(bucket.GetType());
                                object vector = reader?.Entries.GetValue(bucket);
                                if (vector == null || reader.DataList.Invoke(vector, null) is not IList entries)
                                    row["error"] = "entry storage unavailable";
                                else
                                {
                                    var identities = new List<EntryIdentity>();
                                    foreach (object entry in entries)
                                    {
                                        if (entriesRead >= maxEntries) { truncated = true; break; }
                                        identities.Add(IdentityOf(
                                            entry == null ? null : reader.EntryData.GetValue(entry)));
                                        entriesRead++;
                                    }
                                    IReadOnlyList<string> comparableIds = ResolveEntryIdentities(
                                        identities, out int unresolved);
                                    missingIds += unresolved;
                                    foreach (string id in comparableIds)
                                    {
                                        int cost = System.Text.Encoding.UTF8.GetByteCount(id) + 4;
                                        if (bytes + cost > maxBytes) { truncated = true; break; }
                                        bytes += cost; ids.Add(id);
                                    }
                                }
                            }
                            catch (Exception error)
                            {
                                row["error"] = error.GetType().Name + ": " + error.Message;
                                row["errorMethod"] = error.TargetSite?.ToString();
                            }
                            // Count complete serialized rows as well as the incremental entry guard.
                            int rowBytes = System.Text.Encoding.UTF8.GetByteCount(row.ToString(Newtonsoft.Json.Formatting.None));
                            int priorBytes = retainedBytes;
                            if (priorBytes + rowBytes > maxBytes) { truncated = true; break; }
                            rows.Add(row);
                            retainedBytes = bytes = priorBytes + rowBytes;
                            if (truncated) break;
                        }
                    }
                }
                catch (Exception error) { errors.Add(new JObject { ["rate"] = rate.ToString(), ["type"] = error.GetType().Name }); }
            }
            return new JObject { ["available"] = true, ["coverage"] = "current canonical dispatch-view snapshot, not callback history; dispatchOrdinal counts occupied buckets, registeredOrdinal retains original layout slot; raw entries before pending-removal drain; numeric identity is KPrefabID.InstanceID; per-world diagnostics use worldID plus diagnostic type; a type-only key is comparable only when unique inside its bucket; repeated type-only and null entries are unresolved",
                ["buckets"] = rows, ["truncated"] = truncated, ["errors"] = errors,
                ["entriesWithoutStableIdentity"] = missingIds, ["visitedBuckets"] = visited,
                ["maxDetailBytes"] = maxBytes, ["maxVisitedBuckets"] = maxBuckets, ["maxEntries"] = maxEntries };
        }

        /// <summary>
        /// Keeps the full per-name population of the earliest canonical seals,
        /// so a digest mismatch can be turned into names without a second run.
        /// </summary>
        internal static void RecordCanonicalSnapshot(
            long canonicalGeneration, long tick, string phase)
        {
            // Every budget below is spent in one canonical order -- the
            // seals at or after the join point, by ascending tick -- and none
            // of them in the order this process happened to reach them in.
            // Both budgets used to be spent the second way, one of them
            // silently: the retention budget was re-keyed and the row payloads
            // inside each snapshot were not, so `withSlots` was decided once,
            // at capture, from a rank taken against whatever this process had
            // already retained, and nothing ever revisited it. A host that
            // armed sampling a few seals before the join point had spent its
            // two slot-row seals and its one ordinal-row seal before the joiner
            // took any, and every paired reading of those rows was empty on the
            // host and full on the client -- 0 host-only against 96, 210 and 28
            // client-only, at every rate, at every paired tick. A payload
            // present on one side only is worth nothing.
            long anchor = CanonicalJoinPointObservation.ExecutedTick(
                canonicalGeneration);
            // A retained set that spans two generations cannot be ranked: the
            // distance below is a coordinate inside one generation, and two
            // generations' ticks are not on one axis. The sample ring already
            // clears on a generation change; this is the same rule.
            DropForeignGenerations(canonicalGeneration);
            // Once there is an anchor, the seals before it go. They are not
            // comparable to anything -- the joiner was not running this world
            // then -- and holding them would spend the budget the join point is
            // the anchor for, which is the reading this whole mechanism exists
            // to produce.
            DropSealsBeforeAnchor(anchor);
            int rank = SealsRankedBefore(anchor, tick);
            if (rank >= CanonicalSnapshotLimit) return;
            // Only the earliest post-anchor seals carry rows at all: a rate
            // holds thousands of buckets for a few hundred entries, and keeping
            // every one of them on every snapshot overruns the control response
            // on its own -- which has happened here before, and reads as a
            // broken probe rather than an oversized one. Which seals those are
            // is re-decided over the whole retained set on every capture, in
            // RespendRowBudget; this only avoids paying to build rows that pass
            // would immediately take away.
            bool withPlacements = rank < CanonicalPlacementLimit;
            bool withSlots = rank < CanonicalSlotRowLimit;
            bool withOrdinals = rank < CanonicalOrdinalRowLimit;
            var rates = new JObject();
            var placements = new JObject();
            var slots = new JObject();
            var screens = new JObject();
            var ordinals = new JObject();
            var dispatchOrder = new JObject();
            var dispatchDigest = new JObject();
            foreach (UpdateRate rate in SimRates)
            {
                rates[rate.ToString()] = new JArray(Population(rate));
                IReadOnlyList<string> dispatch = DispatchOrder(rate);
                dispatchDigest[rate.ToString()] = Digest(dispatch);
                if (withOrdinals)
                    dispatchOrder[rate.ToString()] = dispatch.Count <= MaximumSlotRows
                        ? new JArray(dispatch) : null;
                // The rows the slotDigest is taken over. They carry no
                // counts and they include buckets holding nothing, because an
                // empty bucket's slot is what its first entity will inherit --
                // but read them as a bucket *name set*, not as a schedule.
                // The schedule is `slotMisplaced`: a bucket's sub-tick is
                // FNV-1a(name) % subTickCount, so the `@frame` on a row is a
                // pure function of the row's own name and two peers holding the
                // same name cannot disagree about it.
                if (withSlots)
                {
                    IReadOnlyList<string> rows = Slots(rate);
                    slots[rate.ToString()] = rows.Count <= MaximumSlotRows
                        ? new JArray(rows)
                        : null;
                    // Which of those rows belong to a UI screen, in the same
                    // key format, so a set difference can be split into "the
                    // two peers have opened different panels" and "the two
                    // peers have instantiated different simulation types"
                    // without a second run. Carried beside the rows rather than
                    // subtracted from them, because a probe that silently drops
                    // rows it has classified is a probe nobody can audit, and
                    // this project has already been misled four times by an
                    // instrument that did not measure what it appeared to.
                    screens[rate.ToString()] =
                        new JArray(PresentationRows(rate));
                }
                // The rows the ordinalDigest is taken over, bounded the same
                // way and for the same reason: a digest on every seal says
                // whether the two peers agree, and only the earliest seals --
                // the ones closest to the load that formed the order -- are
                // worth keeping the rows for.
                if (withOrdinals)
                {
                    IReadOnlyList<string> rows = Ordinals(rate);
                    ordinals[rate.ToString()] = rows.Count <= MaximumOrdinalRows
                        ? new JArray(rows)
                        : null;
                }
                // Aligned, unlike the query's copy. Two peers holding the same
                // instance in different slots of the same ring dispatch it on
                // different sub-ticks for the rest of the session, and the
                // populations this snapshot already carried cannot see that:
                // they aggregate the slots away. The unaligned query shows
                // placements differing, but the two peers claim it at different
                // instants, so it cannot tell that from having looked a moment
                // apart. This can.
                if (withPlacements)
                    placements[rate.ToString()] =
                        new JArray(Placements(rate, occupiedOnly: true));
            }
            Retain(new JObject
            {
                ["canonicalGeneration"] = canonicalGeneration,
                ["tick"] = tick,
                ["phase"] = phase,
                // So a reader can tell which seals the budget was spent on and
                // why, without having to know the anchor rule.
                ["anchorTick"] = anchor,
                ["anchorDistance"] = Distance(anchor, tick),
                ["rates"] = rates,
                ["placements"] = withPlacements ? placements : null,
                ["slots"] = withSlots ? slots : null,
                ["screens"] = withSlots ? screens : null,
                ["ordinals"] = withOrdinals ? ordinals : null,
                ["dispatchOrder"] = withOrdinals ? dispatchOrder : null,
                ["dispatchDigest"] = dispatchDigest,
                ["ordinalSchema"] = "state-action-buckets/v2; raw entries before pending-removal drain",
            }, anchor);
        }

        /// <summary>
        /// Takes one built seal into the retained set and re-spends both
        /// budgets over it.
        /// </summary>
        /// <remarks>
        /// Separated from the walk above so it can be extracted and run: it is
        /// arithmetic over ticks and JSON with no game type anywhere in it, and
        /// the headless suite drives it with two peers' arming histories rather
        /// than re-implementing the ranking a second time to assert against.
        /// </remarks>
        private static void Retain(JObject snapshot, long anchor)
        {
            _canonicalSnapshots.Add(snapshot);
            EvictBeyondBudget(anchor);
            RespendRowBudget(anchor);
        }

        /// <summary>
        /// Drops retained seals that belong to another canonical generation.
        /// </summary>
        private static void DropForeignGenerations(long canonicalGeneration)
        {
            for (int index = _canonicalSnapshots.Count - 1; index >= 0; index--)
                if ((long)_canonicalSnapshots[index]["canonicalGeneration"]
                    != canonicalGeneration)
                    _canonicalSnapshots[index].Remove();
        }

        /// <summary>
        /// Drops retained seals from before the anchor.
        /// </summary>
        private static void DropSealsBeforeAnchor(long anchor)
        {
            if (anchor <= 0) return;
            for (int index = _canonicalSnapshots.Count - 1; index >= 0; index--)
                if ((long)_canonicalSnapshots[index]["tick"] < anchor)
                    _canonicalSnapshots[index].Remove();
        }

        /// <summary>
        /// Re-spends the row budgets over the retained seals, in the canonical
        /// order: the seals at or after the anchor, by ascending tick.
        /// </summary>
        /// <remarks>
        /// The retention budget was already re-spent on every capture --
        /// <see cref="EvictBeyondBudget"/> -- and the row budgets were not, and
        /// that difference was the whole defect. `withSlots` was decided once,
        /// at capture, from a rank taken against whatever this process happened
        /// to have retained by then; nothing ever revisited it. So the rows
        /// went to the first seals each process reached rather than to the
        /// first seals at or after the anchor, and the two peers do not reach
        /// ones: a host that armed sampling a few seals before the join point
        /// had spent its two slot-row seals and its one ordinal-row seal before
        /// the joiner took any, and every paired comparison of those rows came
        /// back empty on the host and full on the client -- 0 host-only against
        /// 96, 210 and 28 client-only, at every rate, at every paired tick.
        /// A payload present on one side only is worth nothing.
        ///
        /// After this, the seals carrying rows are exactly the earliest ones
        /// at or after the anchor, which is a function of the anchor and of the
        /// canonical ticks this peer sealed on, and of nothing this process
        /// did. The anchor is now the same number on both peers -- the host
        /// marks the join point in CanonicalCutCoordinator.OnTickCompleted, at
        /// the tick it completes it, the same canonical tick the client marks
        /// it at -- so both peers carry rows for the same seals.
        ///
        /// Forward-only, and that is the one thing it does not fix: a seal
        /// captured before the anchor existed cannot gain rows it did not pay
        /// for, only lose rows it no longer deserves. That costs nothing here,
        /// because a seal from before the join point has no counterpart on the
        /// joiner and <see cref="DropSealsBeforeAnchor"/> discards it outright.
        ///
        /// Also restamps `anchorTick`/`anchorDistance`, which were stamped at
        /// capture and went stale the moment the anchor moved -- and
        /// <see cref="TrimToResponseBudget"/> drops by exactly that field.
        /// </remarks>
        private static void RespendRowBudget(long anchor)
        {
            foreach (JToken retained in _canonicalSnapshots)
            {
                retained["anchorTick"] = anchor;
                retained["anchorDistance"] =
                    Distance(anchor, (long)retained["tick"]);
            }
            foreach (JToken retained in _canonicalSnapshots)
            {
                int rank = SealsRankedBefore(
                    anchor, (long)retained["tick"]);
                if (rank >= CanonicalPlacementLimit)
                    retained["placements"] = null;
                if (rank >= CanonicalSlotRowLimit)
                {
                    retained["slots"] = null;
                    retained["screens"] = null;
                }
                if (rank >= CanonicalOrdinalRowLimit)
                {
                    retained["ordinals"] = null;
                    retained["dispatchOrder"] = null;
                }
            }
        }

        /// <summary>
        /// How far a seal is from the coordinate the budget is anchored on.
        /// </summary>
        /// <remarks>
        /// Delegated rather than written here, because the per-navigator census
        /// rows are spent by the same rule and two copies of a ranking rule are
        /// two rules. See <see cref="CanonicalSealDistance"/>.
        /// </remarks>
        private static long Distance(long anchor, long tick)
            => CanonicalSealDistance.Of(anchor, tick);

        /// <summary>
        /// Where this seal sits in the canonical order the budgets are spent
        /// in: the seals at or after the anchor, by ascending tick.
        /// </summary>
        private static int SealsRankedBefore(long anchor, long tick)
            => CanonicalSealDistance.RowRank(
                anchor, tick, _canonicalSnapshots);

        /// <summary>
        /// Drops the farthest seals once the anchor has moved past them.
        /// </summary>
        /// <remarks>
        /// Without this the budget is still spent first-come: a join point
        /// arriving after eight seals had already been kept would find no room
        /// for the seals it is the anchor for, which is the one reading the
        /// whole mechanism exists to produce.
        /// </remarks>
        private static void EvictBeyondBudget(long anchor)
        {
            while (_canonicalSnapshots.Count > CanonicalSnapshotLimit)
            {
                JToken farthest = null;
                long worst = long.MinValue;
                foreach (JToken retained in _canonicalSnapshots)
                {
                    long distance = Distance(anchor, (long)retained["tick"]);
                    if (distance <= worst) continue;
                    worst = distance;
                    farthest = retained;
                }
                if (farthest == null) return;
                farthest.Remove();
            }
        }

        private const int CanonicalPlacementLimit = 4;

        /// <summary>
        /// How many canonical seals carry the full slot row set.
        /// </summary>
        /// <remarks>
        /// Fewer than the placement limit because these rows cover every
        /// bucket rather than only the occupied ones, and the digest on every
        /// seal is what actually decides agreement -- the rows only name which
        /// bucket differs once it says something does. The axis is also fixed
        /// for as long as a world is loaded apart from updaters first created
        /// mid-session, so the earliest seals are the informative ones.
        /// </remarks>
        private const int CanonicalSlotRowLimit = 2;

        /// <summary>
        /// The row count past which a rate reports its digest and no rows.
        /// </summary>
        /// <remarks>
        /// The control response has a 1 MiB ceiling and this probe has been
        /// pushed through it before. A rate holding more buckets than this
        /// means the one-bucket-per-name collapse is not installed, which the
        /// digest and the `buckets` count in the summary already say -- so the
        /// rows are dropped rather than allowed to overrun the response and
        /// read as a broken probe.
        /// </remarks>
        private const int MaximumSlotRows = 4000;

        internal static JArray CaptureCanonicalSnapshots()
            => (JArray)_canonicalSnapshots.DeepClone();

        /// <summary>
        /// How many bytes of retained snapshot the control response will carry.
        /// </summary>
        /// <remarks>
        /// The control CLI refuses a response above 1 MiB outright, so a
        /// response that overruns costs the whole reading rather than costing
        /// the part that overran. Unlike every other surface here, this one
        /// cannot be projected from its declared constants: a snapshot carries
        /// a line per updater name, a line per bucket and a line per bucket
        /// *entry*, and MaximumSlotRows / MaximumOrdinalRows are sanity guards
        /// against an uncollapsed bucket graph rather than expected sizes -- at
        /// their declared values one snapshot alone would be megabytes.
        ///
        /// So this budget is enforced at read time instead, where serialising
        /// to measure costs nothing that the canonical tick pays for, and the
        /// count of what it dropped travels with the answer. 768 KiB against
        /// the 1 MiB cap leaves the envelope and the JSON escaping room to be
        /// wrong without the response being refused.
        /// </remarks>
        internal const int SnapshotResponseBudgetBytes = 768 * 1024;

        /// <summary>
        /// The retained canonical snapshots, as their own control response.
        /// </summary>
        /// <remarks>
        /// These used to ride the <c>cell_samples</c> response, and that is
        /// what made that response unprojectable: the sample ring is bounded by
        /// declared constants and these are not, so no arithmetic over the
        /// constants could say whether the pair fit. Separated, each response
        /// answers for its own size -- the ring against a projection pinned in
        /// the headless suite, these against the budget below -- and a snapshot
        /// set that overruns no longer costs the acceptance reading, which is
        /// taken from the samples.
        ///
        /// Read this beside <c>cell_samples</c>, not instead of it. Both are
        /// recorded inside the same <c>StateHashCollector.Collect</c> seal, so
        /// splitting the *read* changes nothing about their alignment: the
        /// instant a request happens to be claimed was never what aligned them.
        /// </remarks>
        internal static AgentControlResponse ReadCanonicalSnapshots(
            AgentControlRequest request)
        {
            JArray snapshots = CaptureCanonicalSnapshots();
            int dropped = TrimToResponseBudget(snapshots);
            return AgentControlResponse.Ok(request.Id, request.Operation,
                new JObject
                {
                    ["count"] = snapshots.Count,
                    // Never silent. A reader that sees fewer snapshots than the
                    // limit has to be able to tell "the seals were never taken"
                    // from "they were taken and would not fit".
                    ["dropped"] = dropped,
                    ["budgetBytes"] = SnapshotResponseBudgetBytes,
                    ["snapshots"] = snapshots,
                });
        }

        /// <summary>
        /// Drops the snapshots farthest from their anchor until the rest fit.
        /// </summary>
        /// <remarks>
        /// Farthest first, for the same reason the retention budget is spent
        /// nearest-first: the seal at the join point is the one the acceptance
        /// reading is taken at, and it is the one both peers can name. Measured
        /// in UTF-8 bytes because that is what the CLI counts, and recomputed
        /// after each drop because the rows are wildly uneven -- one rate's
        /// ordinal rows can outweigh every other part of the response.
        /// </remarks>
        private static int TrimToResponseBudget(JArray snapshots)
        {
            int dropped = 0;
            while (snapshots.Count > 0
                   && System.Text.Encoding.UTF8.GetByteCount(
                       snapshots.ToString(Newtonsoft.Json.Formatting.None))
                   > SnapshotResponseBudgetBytes)
            {
                JToken farthest = null;
                long worst = long.MinValue;
                foreach (JToken retained in snapshots)
                {
                    long distance = (long)retained["anchorDistance"];
                    if (distance <= worst) continue;
                    worst = distance;
                    farthest = retained;
                }
                if (farthest == null) return dropped;
                farthest.Remove();
                dropped++;
            }
            return dropped;
        }

        /// <summary>
        /// Live instances per updater name, aggregated across the group's
        /// frames and sorted, with empty names dropped.
        /// </summary>
        /// <remarks>
        /// Aggregated by name rather than by bucket because a load-balanced
        /// name owns one bucket per frame: reporting each separately buries the
        /// population that matters under hundreds of empty rows, and it is the
        /// population, not the split, that says whether the two peers hold the
        /// same colony. The split is still available from the query.
        /// </remarks>
        private static IReadOnlyList<string> Population(UpdateRate rate)
        {
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in Buckets(rate))
            {
                string key = bucket.name + "|" + OwnerOf(bucket);
                totals.TryGetValue(key, out int running);
                totals[key] = running + bucket.count;
            }
            List<string> lines = totals
                .Where(pair => pair.Value > 0)
                .Select(pair => pair.Key + "=" + pair.Value)
                .ToList();
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>
        /// The updater type a bucket dispatches to, or "?" when unreadable.
        /// </summary>
        /// <remarks>
        /// Bucket names collide, and aggregating on the name alone merges
        /// unrelated owners into one number that cannot be attributed. The
        /// worst case measured is Transition(root.satisfied), which about ten
        /// different monitors register under the same name; four more --
        /// Transition(root.entombed), (root.happy), (root.neutral) and
        /// GoTo(root.normal.stopped) -- collide two ways each.
        ///
        /// GameStateMachine.InternalUpdate allocates one
        /// UpdateBucketWithUpdater&lt;SMI&gt; per state per update action, so the
        /// generic argument names the state machine instance type and splits
        /// them apart. For plain updaters the argument is the ISim*ms
        /// interface, which adds nothing but costs nothing either.
        /// </remarks>
        private static string OwnerOf(StateMachineUpdater.BaseUpdateBucket bucket)
        {
            Type[] arguments = bucket.GetType().GetGenericArguments();
            return arguments.Length == 0 ? "?" : arguments[0].FullName;
        }

        private static int EntryCount(UpdateRate rate)
            => Buckets(rate).Sum(bucket => bucket.count);

        private static IEnumerable<StateMachineUpdater.BaseUpdateBucket> Buckets(
            UpdateRate rate)
        {
            var group = StateMachineUpdater.Instance.bucketGroups[(int)rate];
            foreach (IEnumerable frame in (IList)group.bucketFrames)
                foreach (StateMachineUpdater.BaseUpdateBucket bucket in frame)
                    yield return bucket;
        }

        /// <summary>
        /// Which slot of its group's ring each bucket sits in, and how many
        /// entries it holds there.
        /// </summary>
        /// <remarks>
        /// BucketGroup.AddBucket writes `bucket.frame = nextBucketFrame` and
        /// rotates, so a bucket's slot records how many buckets this process
        /// registered into the group before it. Two peers that registered in a
        /// different order put the same updater on a different sub-tick.
        ///
        /// bucket.frame is what dispatch uses and the enclosing index only
        /// cross-checks it; a bucket that had been moved would report one and
        /// be dispatched on the other, so both are recorded when they disagree.
        /// </remarks>
        private static IReadOnlyList<string> Placements(
            UpdateRate rate, bool occupiedOnly)
        {
            IList frames =
                StateMachineUpdater.Instance.bucketGroups[(int)rate].bucketFrames;
            var placements = new List<string>();
            for (int frame = 0; frame < frames.Count; frame++)
                foreach (StateMachineUpdater.BaseUpdateBucket bucket
                         in (IEnumerable)frames[frame])
                {
                    if (occupiedOnly && bucket.count == 0) continue;
                    placements.Add(bucket.name + "@" + bucket.frame
                        + (bucket.frame == frame ? "" : "!listed" + frame)
                        + "=" + bucket.count);
                }
            placements.Sort(StringComparer.Ordinal);
            return placements;
        }

        /// <summary>
        /// Which sub-tick each bucket is dispatched on, keyed by what the
        /// bucket is rather than by how many entries it currently holds.
        /// </summary>
        /// <remarks>
        /// Deliberately not <see cref="Placements"/> with the counts removed.
        /// That walk drops empty buckets, and an empty bucket's slot is
        /// exactly as much a part of the schedule as a full one -- it is the
        /// slot the next entity of that name will be dispatched on. It also
        /// keys on the name alone, and bucket names collide: about ten
        /// different monitors register Transition(root.satisfied), so a
        /// name-only row set can be identical on two peers that placed those
        /// ten differently. The owning updater type separates them, the same
        /// way <see cref="Population"/> already does.
        ///
        /// No entry counts, on purpose. Counts move with the colony, so a row
        /// set carrying them answers two questions at once and cannot say
        /// which of them failed. This one says only: is the same updater on
        /// the same sub-tick on both peers.
        /// </remarks>
        private static IReadOnlyList<string> Slots(UpdateRate rate)
        {
            var rows = new List<string>();
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in Buckets(rate))
                rows.Add(SlotRow(bucket));
            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        /// <summary>
        /// One bucket's row: what it is, who dispatches it, and on which
        /// sub-tick.
        /// </summary>
        /// <remarks>
        /// One writer for three readers -- the slot rows, the presentation
        /// rows and the ordinal keys -- because those three are only
        /// comparable to each other if they are the same string. They were
        /// three copies of one expression, and a copy that drifts turns a set
        /// subtraction into a set union with extra steps.
        /// </remarks>
        private static string SlotRow(StateMachineUpdater.BaseUpdateBucket bucket)
            => bucket.name + "|" + OwnerOf(bucket) + "@" + bucket.frame;

        /// <summary>
        /// The slot rows whose updater is a UI screen.
        /// </summary>
        /// <remarks>
        /// This exists because <c>slotDigest</c> was read as a schedule reading
        /// and is not one. The slot on every row is <c>FNV-1a(name) %
        /// subTickCount</c> and both inputs are the same on both peers, so the
        /// only thing a differing digest can be reporting is a differing bucket
        /// *name set* -- and screens are in that set: <c>KMonoBehaviour.Spawn</c>
        /// registers every ISim* implementor with
        /// <c>SimAndRenderScheduler.instance.Add</c>, the bucket is named
        /// <c>"{type} {rate}"</c>, and <c>AllDiagnosticsScreen</c>,
        /// <c>AllResourcesScreen</c> (both <c>ISim4000ms, ISim1000ms</c>) and
        /// <c>ColonyDiagnosticScreen</c> (<c>ISim1000ms</c>) are screens that
        /// implement them. Nothing ever removes the bucket, so opening a panel
        /// once moves that peer's digest for the rest of the world load. A
        /// digest that reports a difference for an open panel is a false alarm.
        ///
        /// Classified from the bucket's own first entry rather than from its
        /// name, because the name is a string the game built and a name-shaped
        /// rule would be a guess: the entry is the registered object itself,
        /// and <c>data is KScreen</c> is a fact about it. A bucket with no
        /// entries is not classified and is not listed -- an unregistered
        /// screen is a screen the game destroyed, which is rare, and claiming
        /// it either way would be inventing the answer. The row is listed, not
        /// subtracted, so the reader can see what was classified and check it.
        /// </remarks>
        private static IReadOnlyList<string> PresentationRows(UpdateRate rate)
        {
            var rows = new List<string>();
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in Buckets(rate))
                if (IsScreenBucket(bucket))
                    rows.Add(SlotRow(bucket));
            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        /// <summary>
        /// Memoised per bucket name, and cleared when the watch is armed.
        /// </summary>
        private static readonly Dictionary<string, bool> ScreenBuckets =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        private static bool IsScreenBucket(
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            if (ScreenBuckets.TryGetValue(bucket.name, out bool cached))
                return cached;
            try
            {
                OrdinalReader reader = ResolveOrdinalReader(bucket.GetType());
                object vector = reader?.Entries.GetValue(bucket);
                if (vector == null) return false;
                if (reader.DataList.Invoke(vector, null) is not IList entries
                    || entries.Count == 0 || entries[0] == null)
                    return false;
                bool screen =
                    IsPresentation(reader.EntryData.GetValue(entries[0]));
                // Only a decided answer is memoised. An empty bucket answers
                // "not listed", and that must not become "not a screen" for the
                // rest of the session.
                ScreenBuckets[bucket.name] = screen;
                return screen;
            }
            catch (Exception)
            {
                // One unreadable bucket costs its own row, never the seal.
                return false;
            }
        }

        /// <summary>
        /// Whether a registered updater is part of the UI rather than the
        /// colony.
        /// </summary>
        /// <remarks>
        /// Two facts, no judgement. The object is a <c>KScreen</c>, which is
        /// what every ONI panel derives from; or its type is declared inside
        /// one, which is what <c>ColonyDiagnosticScreen.DiagnosticRow</c> is --
        /// a private nested <c>ISim4000ms</c> that exists only once that screen
        /// has built its rows, and one of the names the first paired reading
        /// listed.
        ///
        /// Deliberately not wider. <c>ColonyDiagnostic</c> and its subclasses --
        /// BatteryDiagnostic, BedDiagnostic, BreathabilityDiagnostic -- serve
        /// the same panel and are neither, and that is the right answer:
        /// <c>ColonyDiagnosticUtility.CreateWorldDiagnostics</c> constructs them
        /// per world and each registers itself in its own constructor, so both
        /// peers hold them whether a panel was ever opened or not. Calling them
        /// presentation would subtract rows that are not a false alarm, and
        /// this classification exists to stop false alarms, not to make them
        /// quieter.
        /// </remarks>
        private static bool IsPresentation(object data)
        {
            if (data == null) return false;
            Type type = data.GetType();
            return typeof(KScreen).IsAssignableFrom(type)
                || (type.DeclaringType != null
                    && typeof(KScreen).IsAssignableFrom(type.DeclaringType));
        }

        /// <summary>
        /// How many sim buckets are not on the sub-tick their name hashes to.
        /// </summary>
        /// <remarks>
        /// The reading <c>slotDigest</c> was being asked for and could not
        /// give. Comparing two peers' digests can only report that their name
        /// sets differ; this reports whether *this* peer's schedule is the
        /// canonical one, which is an absolute fact rather than a comparison,
        /// and it covers names the other peer does not have at all. Zero on
        /// both peers is the whole of "the same updater is dispatched on the
        /// same sub-tick on both", because
        /// <see cref="CanonicalBucketAxis.SlotFor"/> is a pure function of the
        /// name and the group's subTickCount, and subTickCount is a literal in
        /// StateMachineUpdater.Initialize (1, 2, 12, 60, 240) that no peer can
        /// hold differently.
        ///
        /// Costs one pass over the sim buckets -- about 500 on the rig -- with
        /// one FNV-1a over each bucket name (roughly 30 characters) and one int
        /// compare, so about 15,000 character steps per seal. The ordinal walk
        /// on the same seal reflects over every bucket *entry*, tens of
        /// thousands of them; this is inside its noise.
        /// </remarks>
        internal static int CountMisplacedSlots()
        {
            int misplaced = 0;
            foreach (UpdateRate rate in SimRates)
                misplaced += MisplacedSlots(rate);
            return misplaced;
        }

        private static int MisplacedSlots(UpdateRate rate)
        {
            int subTicks =
                StateMachineUpdater.Instance.bucketGroups[(int)rate].subTickCount;
            int misplaced = 0;
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in Buckets(rate))
                if (bucket.frame
                    != CanonicalBucketAxis.SlotFor(bucket.name, subTicks))
                    misplaced++;
            return misplaced;
        }

        /// <summary>
        /// How many canonical seals carry the full intra-bucket ordinal rows.
        /// </summary>
        /// <remarks>
        /// One, not two. These rows carry a line per <em>entry</em> rather than
        /// a line per bucket, so a single rate's worth is thousands of lines
        /// against a 1 MiB control-response ceiling this probe has already been
        /// pushed through once. The digest on every seal is what decides
        /// agreement; the rows only name which entry moved, and the seal
        /// closest to the load is the informative one.
        /// </remarks>
        private const int CanonicalOrdinalRowLimit = 1;

        /// <summary>
        /// The row count past which a rate reports its ordinal digest and no
        /// rows.
        /// </summary>
        private const int MaximumOrdinalRows = 6000;

        private static readonly Dictionary<Type, OrdinalReader> OrdinalReaders =
            new Dictionary<Type, OrdinalReader>();
        private static readonly Dictionary<StateMachineUpdater.BaseUpdateBucket, string> StateBucketKeys = new();
        private static ConditionalWeakTable<object, EntryIdentity> CachedStableIdentities = new();

        /// <summary>
        /// Reflection resolved once per bucket type rather than per entry.
        /// </summary>
        /// <remarks>
        /// This walk runs inside the canonical tick's critical path, on every
        /// seal, over every entry of every bucket. Resolving the field and
        /// method per entry would put it well past the weight an audit already
        /// flagged this probe for.
        /// </remarks>
        private sealed class OrdinalReader
        {
            internal System.Reflection.FieldInfo Entries { get; }
            internal System.Reflection.MethodInfo DataList { get; }
            internal System.Reflection.FieldInfo EntryData { get; }

            internal OrdinalReader(
                System.Reflection.FieldInfo entries,
                System.Reflection.MethodInfo dataList,
                System.Reflection.FieldInfo entryData)
            {
                Entries = entries;
                DataList = dataList;
                EntryData = entryData;
            }
        }

        private enum EntryIdentityKind
        {
            Stable,
            TypeFallback,
            Unavailable,
        }

        private sealed class EntryIdentity
        {
            internal string Value { get; }
            internal EntryIdentityKind Kind { get; }
            internal string RuntimeType { get; }

            internal EntryIdentity(string value, EntryIdentityKind kind, string runtimeType = null)
            {
                Value = value;
                Kind = kind;
                RuntimeType = runtimeType;
            }
        }

        /// <summary>
        /// Every bucket's entries, in the index order the updater walks them.
        /// </summary>
        /// <remarks>
        /// UpdateBucketWithUpdater&lt;T&gt;.Update iterates
        /// entries.GetDataList() by index, and that list is
        /// KCompactedVector&lt;T&gt;.data, whose Allocate appends and whose Free
        /// is a swap-remove. So this is the surviving per-process quantity
        /// after the bucket axis was made canonical, and it is the one shared
        /// bytes at a join point are supposed to close.
        ///
        /// Keyed by KPrefabID.InstanceID where the entry reaches one, because
        /// that id is [Serialize]d and therefore the same number on both peers;
        /// by runtime type name otherwise, which at least separates a
        /// population change from a reordering. Colliding slot keys need the
        /// declaring state/action identity: Fresh and Stale both register a
        /// bucket named Rot. Sorting only that equal key made two unchanged
        /// entry blocks exchange places in the report. DispatchOrder separately
        /// preserves the actual bucket-list order; these rows preserve each
        /// bucket's raw entries, before its next pending-removal drain.
        /// </remarks>
        private static IReadOnlyList<string> Ordinals(UpdateRate rate)
        {
            var live = Buckets(rate).ToList();
            var keys = OrdinalBucketKeys(live);
            var buckets = new List<KeyValuePair<string, List<string>>>();
            foreach (StateMachineUpdater.BaseUpdateBucket bucket in live)
            {
                buckets.Add(new KeyValuePair<string, List<string>>(
                    keys[bucket], ReadOrdinals(bucket)));
            }
            return OrderOrdinalRows(buckets);
        }

        internal static IReadOnlyList<string> OrderOrdinalRows(
            IEnumerable<KeyValuePair<string, List<string>>> buckets)
        {
            var rows = new List<string>();
            foreach (var bucket in buckets.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ThenBy(pair => string.Join("\n", pair.Value), StringComparer.Ordinal))
                for (int index = 0; index < bucket.Value.Count; index++)
                    rows.Add(bucket.Key + "#" + index + "=" + bucket.Value[index]);
            return rows;
        }

        private static Dictionary<StateMachineUpdater.BaseUpdateBucket, string> OrdinalBucketKeys(
            IReadOnlyList<StateMachineUpdater.BaseUpdateBucket> buckets)
        {
            var result = new Dictionary<StateMachineUpdater.BaseUpdateBucket, string>();
            // Empty sibling buckets can differ across peers. An identity must
            // not change merely because a sibling appears in this observation.
            foreach (var bucket in buckets)
                result[bucket] = SlotRow(bucket) + StateBucketOrigin(bucket);
            return result;
        }

        private static string StateBucketOrigin(StateMachineUpdater.BaseUpdateBucket bucket)
        {
            if (StateBucketKeys.TryGetValue(bucket, out string cached)) return cached;
            try
            {
                OrdinalReader reader = ResolveOrdinalReader(bucket.GetType());
                object vector = reader?.Entries.GetValue(bucket);
                if (vector != null && reader.DataList.Invoke(vector, null) is IList entries)
                    foreach (object entry in entries)
                        if (entry != null && reader.EntryData.GetValue(entry) is StateMachine.Instance instance)
                        {
                            string origin = FindStateBucketOrigin(instance.GetStateMachine(), bucket);
                            if (origin == null) continue;
                            StateBucketKeys[bucket] = origin;
                            return origin;
                        }
            }
            catch (Exception error) { return "|state=!" + error.GetType().Name; }
            // Explicitly incomplete identity, never a fabricated process index.
            // Equal-key blocks still compare by their intact contents above.
            return "|state=unresolved";
        }

        internal static string FindStateBucketOrigin(StateMachine machine,
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            if (machine == null) return null;
            foreach (string name in machine.GetStateNames())
            {
                StateMachine.BaseState state = machine.GetState(name);
                if (state?.updateActions == null) continue;
                for (int action = 0; action < state.updateActions.Count; action++)
                {
                    var siblings = state.updateActions[action].buckets;
                    if (siblings == null) continue;
                    for (int index = 0; index < siblings.Length; index++)
                        if (ReferenceEquals(siblings[index], bucket))
                            return "|state=" + state.name + "/action=" + action + "/bucket=" + index;
                }
            }
            return null;
        }

        private static IReadOnlyList<string> DispatchOrder(UpdateRate rate)
        {
            var keys = OrdinalBucketKeys(Buckets(rate).ToList());
            var group = StateMachineUpdater.Instance.bucketGroups[(int)rate];
            IList frames = group.bucketFrames;
            var dispatch = new List<KeyValuePair<int, string>>();
            for (int frame = 0; frame < frames.Count; frame++)
                foreach (StateMachineUpdater.BaseUpdateBucket bucket in CanonicalBucketDispatch.CreateView(
                    (List<StateMachineUpdater.BaseUpdateBucket>)frames[frame], group))
                    if (bucket.count != 0)
                        dispatch.Add(new KeyValuePair<int, string>(frame, keys[bucket]));
            return FormatDispatchOrder(dispatch);
        }

        internal static IReadOnlyList<string> FormatDispatchOrder(IEnumerable<KeyValuePair<int, string>> dispatch)
        {
            var rows = new List<string>();
            int previousFrame = -1;
            int ordinal = 0;
            foreach (var bucket in dispatch)
            {
                if (bucket.Key != previousFrame) { previousFrame = bucket.Key; ordinal = 0; }
                rows.Add(bucket.Key + ":" + ordinal++ + "=" + bucket.Value);
            }
            return rows;
        }

        private static List<string> ReadOrdinals(
            StateMachineUpdater.BaseUpdateBucket bucket)
        {
            var identities = new List<string>();
            try
            {
                OrdinalReader reader = ResolveOrdinalReader(bucket.GetType());
                if (reader == null) return identities;
                object vector = reader.Entries.GetValue(bucket);
                if (vector == null) return identities;
                if (reader.DataList.Invoke(vector, null) is not IList entries)
                    return identities;
                var candidates = new List<EntryIdentity>(entries.Count);
                foreach (object entry in entries)
                    candidates.Add(IdentityOf(
                        entry == null ? null : reader.EntryData.GetValue(entry)));
                identities.AddRange(ResolveEntryIdentities(candidates, out _));
            }
            catch (Exception error)
            {
                // One unreadable bucket must not cost the whole seal its
                // reading, and it must not be silent either.
                identities.Add("!" + error.GetType().Name);
            }
            return identities;
        }

        private static OrdinalReader ResolveOrdinalReader(Type bucketType)
        {
            if (OrdinalReaders.TryGetValue(bucketType, out OrdinalReader cached))
                return cached;
            OrdinalReader reader = null;
            System.Reflection.FieldInfo entries = bucketType.GetField(
                "entries",
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic);
            if (entries != null)
            {
                System.Reflection.MethodInfo dataList =
                    entries.FieldType.GetMethod("GetDataList");
                Type entryType = entries.FieldType.IsGenericType
                    ? entries.FieldType.GetGenericArguments()[0]
                    : null;
                System.Reflection.FieldInfo data = entryType?.GetField("data");
                if (dataList != null && data != null)
                    reader = new OrdinalReader(entries, dataList, data);
            }
            OrdinalReaders[bucketType] = reader;
            return reader;
        }

        private static EntryIdentity IdentityOf(object data)
        {
            if (data == null)
                return new EntryIdentity("unknown:null", EntryIdentityKind.Unavailable);
            Type dataType = data.GetType();
            string runtimeType = dataType.FullName ?? dataType.Name;
            if (CachedStableIdentities.TryGetValue(data, out EntryIdentity cached))
                return cached;

            try
            {
                // Colony diagnostics are data objects, one per world. The world ID
                // and diagnostic type form their portable identity even though
                // they are not GameObjects and have no KPrefabID.
                if (data is ColonyDiagnostic diagnostic)
                    return RememberStableIdentity(data,
                        "diagnostic:" + diagnostic.worldID + ":" + runtimeType,
                        runtimeType);

                // The diagnostics UI schedules its row wrappers too. Rows are
                // unique by the world they describe and the diagnostic class they
                // display; Unity UI object names and instance IDs are process-local.
                if (data is ColonyDiagnosticScreen.DiagnosticRow row && row.diagnostic != null)
                    return RememberStableIdentity(data,
                        "diagnostic-row:" + row.worldID + ":" + row.diagnostic.GetType().FullName,
                        runtimeType);

                UnityEngine.GameObject owner = data switch
                {
                    UnityEngine.Component component => component.gameObject,
                    StateMachine.Instance instance =>
                        instance.GetMaster()?.gameObject,
                    IStateMachineTarget target => target.gameObject,
                    _ => null,
                };
                if (owner != null
                    && owner.TryGetComponent(out KPrefabID prefab)
                    && prefab.InstanceID != KPrefabID.InvalidInstanceID
                    && prefab.InstanceID != 0)
                    return RememberStableIdentity(data, prefab.InstanceID.ToString(), runtimeType);
            }
            catch (Exception error)
            {
                // Destroyed Unity objects can remain in a compacted bucket until
                // its next pending-removal drain. Reuse a cached ID when one was
                // read before destruction; otherwise preserve the per-entry gap
                // instead of discarding every other entry in this bucket.
                return new EntryIdentity(
                    "unknown:identity:" + runtimeType + ":" + error.GetType().Name,
                    EntryIdentityKind.Unavailable, runtimeType);
            }

            // Some simulation buckets contain a singleton service or manager,
            // not a colony entity. Its runtime type is a stable bucket-local
            // key when there is exactly one such entry in that bucket. The
            // caller marks repeated type-only entries unresolved rather than
            // pretending the list position is an entity ID.
            return new EntryIdentity("type:" + runtimeType,
                EntryIdentityKind.TypeFallback, runtimeType);
        }

        private static EntryIdentity RememberStableIdentity(
            object data, string value, string runtimeType)
        {
            var identity = new EntryIdentity(value, EntryIdentityKind.Stable, runtimeType);
            try { CachedStableIdentities.Add(data, identity); }
            catch (ArgumentException)
            {
                // If an observation raced with the first read, keep the first
                // confirmed identity for this object reference.
                if (CachedStableIdentities.TryGetValue(data, out EntryIdentity existing))
                    return existing;
                throw;
            }
            return identity;
        }

        private static IReadOnlyList<string> ResolveEntryIdentities(
            IReadOnlyList<EntryIdentity> candidates, out int unresolvedCount)
        {
            var typeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (EntryIdentity candidate in candidates)
            {
                if (candidate.RuntimeType == null) continue;
                typeCounts.TryGetValue(candidate.RuntimeType, out int count);
                // Type-only keys are safe only when that runtime type occupies
                // exactly one entry in this bucket, including entries that got
                // an explicit entity or diagnostic key.
                typeCounts[candidate.RuntimeType] = count + 1;
            }

            unresolvedCount = 0;
            var identities = new List<string>(candidates.Count);
            foreach (EntryIdentity candidate in candidates)
            {
                if (candidate.Kind == EntryIdentityKind.Unavailable
                    || candidate.Kind == EntryIdentityKind.TypeFallback
                    && typeCounts[candidate.RuntimeType] > 1)
                {
                    unresolvedCount++;
                    identities.Add(candidate.Kind == EntryIdentityKind.Unavailable
                        ? candidate.Value
                        : "unknown:" + candidate.Value);
                    continue;
                }
                identities.Add(candidate.Value);
            }
            return identities;
        }

        private static JObject CaptureGroup(UpdateRate rate)
        {
            var group = StateMachineUpdater.Instance.bucketGroups[(int)rate];
            IList frames = group.bucketFrames;
            IReadOnlyList<string> placements = Placements(rate, occupiedOnly: false);
            IReadOnlyList<string> population = Population(rate);
            IReadOnlyList<string> dispatch = DispatchOrder(rate);
            return new JObject
            {
                ["rate"] = rate.ToString(),
                ["frameCount"] = frames.Count,
                ["nextUpdateIndex"] = group.nextUpdateIndex,
                ["nextBucketFrame"] = group.nextBucketFrame,
                ["accumulatedTime"] = group.accumulatedTime,
                ["bucketCount"] = placements.Count,
                ["entryCount"] = EntryCount(rate),
                // Per rate here because this query is on demand and unbounded;
                // the canonical seal carries one total across the five rates,
                // which is what a per-seal budget can afford.
                ["subTickCount"] = group.subTickCount,
                ["slotMisplaced"] = MisplacedSlots(rate),
                ["digest"] = Digest(population),
                ["population"] = new JArray(population),
                ["placements"] = new JArray(placements),
                ["dispatchOrder"] = new JArray(dispatch),
                ["dispatchDigest"] = Digest(dispatch),
            };
        }

        /// <summary>
        /// FNV-1a over the ordered population lines.
        /// </summary>
        /// <remarks>
        /// Not a security digest and not the session's state hash: this only
        /// has to make "the two peers hold the same updater populations" a
        /// single comparable value that is cheap enough to take on every seal.
        /// </remarks>
        private static string Digest(IReadOnlyList<string> population)
        {
            ulong hash = 14695981039346656037UL;
            foreach (string line in population)
            {
                foreach (char character in line)
                {
                    hash ^= character;
                    hash *= 1099511628211UL;
                }
                hash ^= '\n';
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16");
        }
    }
}
#endif
