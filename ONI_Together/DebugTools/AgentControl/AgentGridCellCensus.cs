#if DEBUG
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>
    /// Per-band movable-mass totals and the cells that carry the most of it,
    /// recorded inside the canonical seal and read on demand.
    /// </summary>
    /// <remarks>
    /// The grid residue is down to one item and it is localised to a band:
    /// band 12 of 16 differs by a flat 102.20 kg, median over 37 paired seals,
    /// with 1.3 kg of drift across all of them and the band's occupied-cell
    /// count equal on both peers. A constant offset over the same set of
    /// occupied cells is either a handful of cells differing by a lot or every
    /// cell differing by a little, and those are different defects with
    /// different repairs -- but a band total reads identically in both cases,
    /// so the band instrument cannot go further than it already has.
    ///
    /// A single peer cannot diff; it can only report. So this reports enough
    /// per band for an offline diff of two peers' reports to name the cells:
    /// the band's movable mass and how many cells hold it, how many of those
    /// are heavy enough to be liquid rather than gas, and the eight heaviest
    /// named individually with element, mass and temperature. Rows that differ
    /// by kilograms name the cells outright; rows equal to the last milligram
    /// with a fluid mass that still differs say the difference is spread below
    /// the eight heaviest, which is the other answer and is equally decisive.
    ///
    /// Read through its own query rather than on the cell samples, and that is
    /// arithmetic rather than taste. The sample response is projected from its
    /// declared constants against the control CLI's 1 MiB cap and currently
    /// stands at 887,250 bytes with a 128 KiB reserve, leaving about 30 KB;
    /// every field there is paid 128 times over, and sixteen bands of eight
    /// rows is about 5 KB a seal. It does not fit there at any row width, and
    /// the CLI refuses an oversized response whole -- which would cost the
    /// acceptance reading, not just this.
    ///
    /// Recorded inside the same <c>StateHashCollector.Collect</c> seal as
    /// everything else, so splitting the read changes nothing about alignment:
    /// the instant a request happens to be claimed was never what aligned them.
    /// </remarks>
    internal static class AgentGridCellCensus
    {
        /// <summary>
        /// How many canonical seals keep a census at all.
        /// </summary>
        /// <remarks>
        /// Thirty-two, because the reading this is for is that band 12's offset
        /// is *flat*: one seal would show the offset and could not show that it
        /// does not move, and the flatness is what rules out a body of fluid
        /// still settling. Thirty-two seals at the default cadence is sixteen
        /// minutes of simulation, which is longer than the run that produced
        /// the 37-sample reading.
        /// </remarks>
        private const int CanonicalCensusLimit = 32;

        /// <summary>
        /// How many of those keep the named rows as well as the totals.
        /// </summary>
        /// <remarks>
        /// Fewer, because the rows are the bulk of the payload and the totals
        /// are what is worth having over a span. Four is enough to tell a row
        /// set that is constant from one that drifts, which is the only thing
        /// more than one seal of rows buys.
        /// </remarks>
        private const int CensusRowLimit = 4;

        /// <summary>
        /// How many bytes of census the control response will carry.
        /// </summary>
        /// <remarks>
        /// Bounded by declared constants -- sixteen bands, eight rows, a fixed
        /// row width -- so unlike the retained bucket snapshots this one *is*
        /// projectable, and the headless suite projects it. The budget is here
        /// anyway, for the same reason the snapshots have one: the CLI refuses
        /// an oversized response whole, and a projection is a claim about the
        /// code while this is a measurement of the bytes. If the two ever
        /// disagree the reader gets a shorter answer with a count of what was
        /// dropped, rather than no answer at all.
        /// </remarks>
        // The full projection includes 32 seals of independent scalar digests.
        // 960 KiB keeps all declared payloads and leaves 64 KiB for wire framing.
        internal const int CensusResponseBudgetBytes = 960 * 1024;

        private static JArray _retained = new();

        internal static void Reset()
        {
            _retained = new JArray();
        }

        /// <summary>
        /// Takes one seal's per-band census into the retained set.
        /// </summary>
        /// <remarks>
        /// Every budget here is spent in one canonical order: the seals at or
        /// after the generation's join point, by ascending tick, and by
        /// ascending tick from the start of the generation until there is a
        /// join point. Never in the order this process happened to reach them
        /// in. That defect has been found three times in this probe -- the
        /// retained bucket snapshots, the per-navigator census rows, and the
        /// snapshots' own row payloads -- and each time it emptied one peer's
        /// payload while filling the other's, because a host that armed
        /// sampling before the join point spends the budget on seals the joiner
        /// never took. A payload present on one side only is worth nothing.
        /// </remarks>
        internal static void Record(
            long canonicalGeneration, long tick, string phase, JArray bands)
        {
            long anchor = CanonicalJoinPointObservation.ExecutedTick(
                canonicalGeneration);
            // A retained set that spans two generations cannot be ranked: the
            // rank is a coordinate inside one generation, and two generations'
            // ticks are not on one axis.
            DropForeignGenerations(canonicalGeneration);
            // Once there is an anchor, the seals before it go. The joiner was
            // not running this world then, so they are comparable to nothing,
            // and holding them would spend the budget the join point is the
            // anchor for.
            DropSealsBeforeAnchor(anchor);
            if (Rank(anchor, tick) >= CanonicalCensusLimit) return;
            _retained.Add(new JObject
            {
                ["canonicalGeneration"] = canonicalGeneration,
                ["tick"] = tick,
                ["phase"] = phase,
                // So a reader can tell which seals the budget was spent on and
                // why, without having to know the anchor rule.
                ["anchorTick"] = anchor,
                ["anchorDistance"] = CanonicalSealDistance.Of(anchor, tick),
                ["bands"] = bands,
                ["thermalObjects"] = Rank(anchor, tick) < CensusRowLimit
                    ? AgentThermalProbe.Capture() : null,
            });
            EvictBeyondBudget(anchor);
            RespendRowBudget(anchor);
        }

        /// <summary>
        /// Where a seal sits in the canonical order the budgets are spent in.
        /// </summary>
        /// <remarks>
        /// Delegated, because two copies of a ranking rule are two rules and
        /// the whole point of the rule is that both peers apply the same one.
        /// </remarks>
        private static int Rank(long anchor, long tick)
            => CanonicalSealDistance.RowRank(anchor, tick, _retained);

        private static void DropForeignGenerations(long canonicalGeneration)
        {
            for (int index = _retained.Count - 1; index >= 0; index--)
                if ((long)_retained[index]["canonicalGeneration"]
                    != canonicalGeneration)
                    _retained[index].Remove();
        }

        private static void DropSealsBeforeAnchor(long anchor)
        {
            if (anchor <= 0) return;
            for (int index = _retained.Count - 1; index >= 0; index--)
                if ((long)_retained[index]["tick"] < anchor)
                    _retained[index].Remove();
        }

        /// <summary>
        /// Drops the seals farthest from the anchor once it has moved.
        /// </summary>
        /// <remarks>
        /// Without this the retention budget is spent first-come: a join point
        /// arriving after the set is full would find no room for the seals it
        /// is the anchor for, which are the ones the reading is taken at.
        /// </remarks>
        private static void EvictBeyondBudget(long anchor)
        {
            while (_retained.Count > CanonicalCensusLimit)
            {
                JToken farthest = null;
                long worst = long.MinValue;
                foreach (JToken retained in _retained)
                {
                    long distance = CanonicalSealDistance.Of(
                        anchor, (long)retained["tick"]);
                    if (distance <= worst) continue;
                    worst = distance;
                    farthest = retained;
                }
                if (farthest == null) return;
                farthest.Remove();
            }
        }

        /// <summary>
        /// Re-decides which retained seals keep their named rows.
        /// </summary>
        /// <remarks>
        /// Re-spent on every capture rather than decided once at capture, and
        /// that difference is the entire defect this file is written to avoid.
        /// The anchor moves when a join point lands, and the seals worth the
        /// rows move with it; a budget decided at capture stays spent on
        /// whatever this process reached first.
        ///
        /// Strips, never restores: a seal's rows were discarded with the pass
        /// that took them away, so a seal cannot regain rows it has already
        /// lost. Both peers strip at the same canonical tick, so the paired
        /// reading is never half present.
        ///
        /// Also restamps anchorTick and anchorDistance, which were stamped at
        /// capture and go stale the moment the anchor moves -- and the read
        /// budget drops by exactly that field.
        /// </remarks>
        private static void RespendRowBudget(long anchor)
        {
            foreach (JToken retained in _retained)
            {
                retained["anchorTick"] = anchor;
                retained["anchorDistance"] = CanonicalSealDistance.Of(
                    anchor, (long)retained["tick"]);
            }
            foreach (JToken retained in _retained)
            {
                if (Rank(anchor, (long)retained["tick"]) < CensusRowLimit)
                    continue;
                ((JObject)retained).Remove("thermalObjects");
                if (retained["bands"] is not JArray bands) continue;
                foreach (JToken band in bands)
                {
                    band["top"] = null;
                    ((JObject)band).Remove("elementCells");
                    ((JObject)band).Remove("temperatureCells");
                    ((JObject)band).Remove("elementTable");
                }
            }
        }

        /// <summary>
        /// The retained per-band censuses, as their own control response, plus
        /// one band's live solid cells when the reader asks for a band.
        /// </summary>
        /// <remarks>
        /// Three instruments in one response, answering three questions that
        /// only make sense together.
        ///
        /// The seals say a band's solid mass stepped once and stayed stepped.
        /// The dump says which of that band's solid cells now hold something
        /// different -- and it is the one part taken live rather than inside a
        /// seal, because solid cells change only on a discrete event, and the
        /// dump carries the band's own totals so a reader can check them
        /// against the newest seal's before trusting the rows. The write trace
        /// says which game-originated writes reached solid mass and when, so a
        /// row present on one peer and absent on the other names the event.
        ///
        /// The band is a read-time selector rather than a fixed set, because
        /// all sixteen bands' solid cells would be about nine hundred kilobytes
        /// before the retained seals and write trace are added. That exceeds
        /// the response budget, and the CLI refuses an oversized response whole.
        /// </remarks>
        internal static AgentControlResponse Read(
            AgentControlRequest request, JObject args)
        {
            if (args?["temperatureBand"] != null)
                return ReadTemperatures(request, args);
            if (args?["elementBand"] != null)
                return ReadElements(request, args);
            int band;
            try
            {
                band = ParseBand(args);
            }
            catch (System.ArgumentException error)
            {
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable(
                        "invalid_selector", error.Message));
            }
            JObject dump = band < 0
                ? null
                : AgentGridDigestProbe.CaptureBandSolidDump(band);
            JObject writes = AgentSolidWriteTrace.Capture();
            var seals = (JArray)_retained.DeepClone();
            foreach (JToken seal in seals)
                foreach (JObject retainedBand in (JArray)seal["bands"])
                {
                    retainedBand.Remove("elementCells");
                    retainedBand.Remove("temperatureCells");
                    retainedBand.Remove("elementTable");
                }
            // The two payloads the reader asked for are priced against the
            // budget before the seals are, and the seals are what gives way.
            // A response trimmed the other way would answer a question about
            // one band by dropping the band series that says whether the step
            // is flat.
            int dropped = TrimToResponseBudget(
                seals, Bytes(dump) + Bytes(writes));
            return AgentControlResponse.Ok(request.Id, request.Operation,
                new JObject
                {
                    ["count"] = seals.Count,
                    // Never silent. A reader seeing fewer seals than the limit
                    // has to be able to tell "they were never taken" from "they
                    // were taken and would not fit".
                    ["dropped"] = dropped,
                    ["budgetBytes"] = CensusResponseBudgetBytes,
                    ["solidDump"] = dump,
                    ["solidWrites"] = writes,
                    ["seals"] = seals,
                });
        }

        /// <summary>
        /// Exact element indices captured in the canonical seal; never a live
        /// grid read. Offset i maps to firstCell+i, x=cell%width, y=cell/width.
        /// The validity mask records Grid.IsValidCell with no WorldIdx filter.
        /// Compare only matching seal coordinates, dimensions, validity masks
        /// and table digests. Dropped slots or seals prevent full-band claims.
        /// </summary>
        private static AgentControlResponse ReadElements(
            AgentControlRequest request, JObject args)
        {
            if (args.Count != 1 || args["elementBand"].Type != JTokenType.Integer
                || !int.TryParse(args["elementBand"].ToString(), out int band)
                || band < 0 || band >= AgentGridDigestProbe.Bands)
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable("invalid_selector",
                        "elementBand must be the only selector, an integer from 0 to 15."));
            var seals = new JArray();
            var tables = new JObject();
            int unavailable = 0;
            foreach (JToken retained in _retained)
            {
                JToken payload = retained["bands"][band]["elementCells"];
                if (payload == null || payload.Type == JTokenType.Null)
                { unavailable++; continue; }
                string digest = (string)payload["elementTableDigest"];
                JToken table = retained["bands"][0]["elementTable"];
                if (tables[digest] == null && table != null)
                    tables[digest] = table.DeepClone();
                seals.Add(new JObject
                {
                    ["canonicalGeneration"] = retained["canonicalGeneration"].DeepClone(),
                    ["tick"] = retained["tick"].DeepClone(),
                    ["phase"] = retained["phase"].DeepClone(),
                    ["anchorTick"] = retained["anchorTick"].DeepClone(),
                    ["anchorDistance"] = retained["anchorDistance"].DeepClone(),
                    ["elements"] = payload.DeepClone(),
                });
            }
            int reserved = Bytes(tables) + 4096;
            if (reserved > CensusResponseBudgetBytes)
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable("element_table_budget",
                        "Sealed element tables exceed the response budget."));
            int dropped = TrimToResponseBudget(seals, reserved);
            return AgentControlResponse.Ok(request.Id, request.Operation,
                new JObject
                {
                    ["schema"] = "sealed-element-band/v1",
                    ["elementBand"] = band,
                    ["count"] = seals.Count,
                    ["retentionLimit"] = CensusRowLimit,
                    ["elementTables"] = tables,
                    ["unavailableSeals"] = unavailable,
                    ["dropped"] = dropped,
                    ["budgetBytes"] = CensusResponseBudgetBytes,
                    ["mapping"] = "cell=firstCell+offset; x=cell%width; y=cell/width",
                    ["validity"] = "sealed valid cells; all worlds; bit offset%8 in byte offset/8",
                    ["seals"] = seals,
                });
        }

        // Same sealed coordinates and validity mask as elements, returned alone
        // because four bands of 32-bit values consume most of this budget.
        private static AgentControlResponse ReadTemperatures(
            AgentControlRequest request, JObject args)
        {
            if (args.Count != 1 || args["temperatureBand"].Type != JTokenType.Integer
                || !int.TryParse(args["temperatureBand"].ToString(), out int band)
                || band < 0 || band >= AgentGridDigestProbe.Bands)
                return AgentControlResponse.Fail(request.Id, request.Operation,
                    AgentControlError.NonRetryable("invalid_selector",
                        "temperatureBand must be the only selector, an integer from 0 to 15."));
            var seals = new JArray();
            int unavailable = 0;
            foreach (JToken retained in _retained)
            {
                JToken payload = retained["bands"][band]["temperatureCells"];
                if (payload == null || payload.Type == JTokenType.Null)
                { unavailable++; continue; }
                seals.Add(new JObject
                {
                    ["canonicalGeneration"] = retained["canonicalGeneration"].DeepClone(),
                    ["tick"] = retained["tick"].DeepClone(),
                    ["phase"] = retained["phase"].DeepClone(),
                    ["anchorTick"] = retained["anchorTick"].DeepClone(),
                    ["anchorDistance"] = retained["anchorDistance"].DeepClone(),
                    ["temperature"] = payload.DeepClone(),
                });
            }
            int dropped = TrimToResponseBudget(seals, 4096);
            return AgentControlResponse.Ok(request.Id, request.Operation,
                new JObject
                {
                    ["schema"] = "sealed-temperature-band/v1",
                    ["temperatureBand"] = band,
                    ["count"] = seals.Count,
                    ["retentionLimit"] = CensusRowLimit,
                    ["unavailableSeals"] = unavailable,
                    ["dropped"] = dropped,
                    ["budgetBytes"] = CensusResponseBudgetBytes,
                    ["mapping"] = "cell=firstCell+offset; x=cell%width; y=cell/width",
                    ["validity"] = "Grid.IsValidCell; all worlds; bit offset%8 in byte offset/8",
                    ["seals"] = seals,
                });
        }

        /// <summary>
        /// The band whose solid cells to dump, or -1 for none.
        /// </summary>
        /// <remarks>
        /// Exact-field validation rather than "ignore what you do not know",
        /// so a misspelled selector is refused rather than silently answered
        /// with the whole-grid default -- which on this query would look like
        /// a successful reading of the wrong thing.
        /// </remarks>
        private static int ParseBand(JObject args)
        {
            if (args == null || !args.HasValues) return -1;
            foreach (JProperty property in args.Properties())
                if (property.Name != "band")
                    throw new System.ArgumentException(
                        "grid_cells accepts only an optional band selector.");
            JToken value = args["band"];
            if (value == null || value.Type != JTokenType.Integer
                || !int.TryParse(value.ToString(), out int band)
                || band < 0 || band >= AgentGridDigestProbe.Bands)
                throw new System.ArgumentException(
                    "band must be an integer from 0 to "
                    + (AgentGridDigestProbe.Bands - 1) + ".");
            return band;
        }

        private static int Bytes(JToken payload)
            => payload == null
                ? 0
                : System.Text.Encoding.UTF8.GetByteCount(
                    payload.ToString(Newtonsoft.Json.Formatting.None));

        /// <summary>
        /// Drops the seals farthest from their anchor until the rest fit.
        /// </summary>
        /// <remarks>
        /// Farthest first, for the same reason the retention budget is spent
        /// nearest-first: the seal at the join point is the one both peers can
        /// name. Measured in UTF-8 bytes because that is what the CLI counts,
        /// and recomputed after each drop.
        /// </remarks>
        private static int TrimToResponseBudget(JArray seals, int reserved)
        {
            int dropped = 0;
            while (seals.Count > 0
                   && System.Text.Encoding.UTF8.GetByteCount(
                       seals.ToString(Newtonsoft.Json.Formatting.None)) + reserved
                   > CensusResponseBudgetBytes)
            {
                JToken farthest = null;
                long worst = long.MinValue;
                foreach (JToken retained in seals)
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
    }
}
#endif
