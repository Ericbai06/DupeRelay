#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>
    /// Every game-originated write that can change a cell's solid mass, keyed
    /// by canonical tick and cell so two peers' streams can be diffed.
    /// </summary>
    /// <remarks>
    /// The census says a band's solid mass stepped by 74.2 kg once and never
    /// moved again; the solid dump says which cell now holds something
    /// different. Neither can say what wrote it, and those are different
    /// questions with different repairs: a cell that one peer dug and the
    /// other did not is a command-replication defect, and a cell both peers
    /// wrote with different arguments is a per-process input reaching the
    /// write.
    ///
    /// Two ingress points, both verified against the decompiled U59
    /// Assembly-CSharp:
    ///
    /// <c>SimMessages.ModifyCell</c> is the single funnel for every managed
    /// write of a cell's contents. <c>AddRemoveSubstance</c> (both overloads),
    /// <c>ReplaceElement</c>, <c>ReplaceAndDisplaceElement</c> and
    /// <c>ModifyMass</c> all reduce to it and add nothing but an element
    /// lookup and a default temperature. Watching the funnel cannot miss a
    /// wrapper; watching the five wrappers instead would cost five ingress
    /// points and still miss anything that calls the funnel directly.
    ///
    /// <c>SimMessages.Dig</c> is the one message that removes a solid cell
    /// without naming a replacement element, so it does not pass through
    /// <c>ModifyCell</c> at all. Its callers are the dig-completion path and
    /// <c>WorldDamage.DestroyCell</c>.
    ///
    /// What is deliberately given up: the caller's own name. Every wrapper
    /// takes a <c>CellEventLogger</c> event that names it -- and every wrapper
    /// drops that argument before calling <c>ModifyCell</c>, so the funnel
    /// cannot see it. Coverage was chosen over attribution: a row present on
    /// one peer and absent on the other already isolates the event by tick,
    /// cell, element and mass, while a write that no ingress point saw is
    /// unrecoverable.
    ///
    /// Both targets are static, non-generic methods on a static, non-generic
    /// class. That is not a coincidence: Mono shares one native body across a
    /// generic method's reference-type instantiations, so patching one fires
    /// the prefix for all of them with mismatched arguments, and this project
    /// has already lost a rig run to exactly that.
    /// </remarks>
    internal static class AgentSolidWriteTrace
    {
        /// <summary>
        /// How many rows the trace keeps for one canonical generation.
        /// </summary>
        /// <remarks>
        /// A thousand and twenty-four, which at the rig's cadence is far more
        /// solid writes than a colony makes in the thousand ticks the reading
        /// spans -- a dig is one row, a built tile is one row. The bound
        /// exists because an unbounded observation is a defect in this
        /// repository whatever its expected volume, and because the payload
        /// is priced against the census response budget: at sixty bytes a row
        /// this is 61,440 bytes, which with the band solid dump fits in the
        /// half of that budget the retained seals do not claim.
        /// </remarks>
        internal const int RetainedRowLimit = 1024;

        /// <summary>
        /// How many rows any single canonical tick may contribute.
        /// </summary>
        /// <remarks>
        /// The second bound, and the one that matters for a burst: a meteor
        /// shower or a mass melt can write hundreds of solid cells in a tick,
        /// and without this one tick could spend the whole retained budget and
        /// hide the step. Sixty-four is well above a duplicant's dig rate and
        /// well below a burst.
        ///
        /// Saturation is counted and reported, never silent -- a truncated
        /// tick and a quiet tick lead to opposite conclusions.
        ///
        /// It stayed at sixty-four when the burst record was added, and that
        /// is the point of having a second record: the cap is what made the
        /// burst visible in the first place, by counting the 930 rows it
        /// refused instead of letting one tick fill the retained set.
        /// </remarks>
        internal const int RowsPerTickLimit = 64;

        /// <summary>
        /// How many rows of the single busiest tick are kept beside the
        /// per-tick-capped stream.
        /// </summary>
        /// <remarks>
        /// The counters said the host refused 930 further solid writes on one
        /// tick and the client refused none. That is the whole finding, and it
        /// names no cell: a count says a burst happened, and the rows say what
        /// wrote it -- whether the cells are a contiguous run, a rectangle, a
        /// scatter, one element or many.
        ///
        /// Raising <see cref="RowsPerTickLimit"/> instead would buy the same
        /// rows at a thousand times the price, because that cap is paid on
        /// every retained tick and this one is paid once. Two hundred and
        /// fifty-six is a quarter of the observed burst, which is far more
        /// than a spatial pattern needs, and it is priced at 256 x 60 =
        /// 15,360 bytes against the <c>grid_cells</c> response budget of
        /// 786,432.
        ///
        /// Paid twice, because there are two records: the busiest tick at or
        /// after the anchor, which the two peers can pair, and the busiest tick
        /// of the whole generation, which they cannot. With both, the band
        /// solid dump and this whole trace claim 390,249 of the 393,216 bytes
        /// that budget's read-time half allows, leaving 2,967 -- and
        /// <c>GridCellCensusRegressionTests</c> does that arithmetic from these
        /// constants rather than from this prose, so a further field has to be
        /// bought out of that 2,967 or out of a row limit. The whole response
        /// projects at 507,443 of 786,432, up from 491,798.
        ///
        /// Truncation is reported, for the same reason saturation is: a burst
        /// record holding 256 rows of 256 writes and one holding 256 rows of
        /// 994 lead to opposite conclusions about whether the rows are the
        /// whole event.
        /// </remarks>
        internal const int BurstRowLimit = 256;

        /// <summary>
        /// How many distinct element indices the legend will name.
        /// </summary>
        /// <remarks>
        /// The rows carry an element index, and an index is not a name: the
        /// reading that produced this said "element 29", which on this
        /// installation is Slime and on a base-game installation is
        /// Polypropylene. <c>ElementLoader.elements</c> is sorted by phase and
        /// then by element hash after every yaml and every mod has been read,
        /// so the index is a property of the loaded element set rather than of
        /// the element, and a reader cannot resolve one without the same
        /// installation in front of them.
        ///
        /// Named beside the rows rather than inside them because the same
        /// handful of elements repeat: a legend costs one entry per distinct
        /// element, while a name in the row costs 24 bytes on each of 1,024
        /// retained rows and 256 burst rows, which is 30 KB against 2 KB.
        ///
        /// Sixty-four, which is far more distinct solid elements than a
        /// colony writes in a reading, and refusals are counted.
        /// </remarks>
        internal const int ElementLegendLimit = 64;

        /// <summary>
        /// How many characters of an element id the legend will carry.
        /// </summary>
        /// <remarks>
        /// The longest id in the installed element yaml is
        /// <c>LiquidCarbonDioxide</c> at nineteen characters, and a mod can
        /// declare a longer one. Clamping here rather than hoping is what
        /// makes the response projection a bound instead of an expectation:
        /// the budget arithmetic multiplies this constant, so an unclamped
        /// name would be a payload the projection does not cover.
        /// </remarks>
        internal const int ElementNameLimit = 23;

        private static bool _enabled;
        private static string _error;
        private static long _canonicalGeneration;
        private static long _sealedTick = -1L;
        private static int _rowsThisTick;
        private static long _saturatedTicks;
        private static long _saturatedTick = -1L;
        private static long _saturatedRows;
        private static long _unstamped;
        private static long _dropped;
        private static List<SolidWrite> _rows = new List<SolidWrite>();
        private static long _burstTick = -1L;
        private static long _burstCount;
        private static List<string> _burstRows = new List<string>();
        private static long _peakTick = -1L;
        private static long _peakCount;
        private static List<string> _peakRows = new List<string>();
        private static long _tickRowsTick = -1L;
        private static List<string> _tickRows = new List<string>();
        private static long _firstSealedTick = -1L;
        private static long _gridLiveTick = -1L;
        private static SortedDictionary<int, string> _elements
            = new SortedDictionary<int, string>();
        private static long _elementsDropped;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(
                AccessTools.Method(typeof(SimMessages), nameof(SimMessages.ModifyCell),
                    new[]
                    {
                        typeof(int), typeof(ushort), typeof(float), typeof(float),
                        typeof(byte), typeof(int), typeof(SimMessages.ReplaceType),
                        typeof(bool), typeof(int),
                    }),
                prefix: new HarmonyMethod(
                    typeof(AgentSolidWriteTrace), nameof(ModifyCellPrefix)));
            harmony.Patch(
                AccessTools.Method(typeof(SimMessages), nameof(SimMessages.Dig),
                    new[] { typeof(int), typeof(int), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(
                    typeof(AgentSolidWriteTrace), nameof(DigPrefix)));
        }

        internal static void Reset(bool enabled)
        {
            _enabled = enabled;
            _error = null;
            _canonicalGeneration = 0L;
            _sealedTick = -1L;
            _rowsThisTick = 0;
            _saturatedTicks = 0L;
            _saturatedTick = -1L;
            _saturatedRows = 0L;
            _unstamped = 0L;
            _dropped = 0L;
            _firstSealedTick = -1L;
            _gridLiveTick = -1L;
            _rows = new List<SolidWrite>();
            _elements = new SortedDictionary<int, string>();
            _elementsDropped = 0L;
            ForgetBurst();
        }

        /// <summary>
        /// Takes the canonical tick a write will be stamped with.
        /// </summary>
        /// <remarks>
        /// Post-execution seals only, and that is what makes the stamp mean the
        /// same thing on both peers. A client seals once per tick, after it has
        /// applied that tick; a host seals post-execution once per tick as
        /// well, and pre-execution once at genesis. Taking the stamp from any
        /// seal would give the host a pre-execution stamp the client never has
        /// and put the two peers a tick apart for the whole run.
        ///
        /// So a row's tick reads as "the last canonical tick this peer had
        /// sealed when the write was submitted" -- the same rule on both sides,
        /// which is all a diff needs.
        ///
        /// Called on every tick rather than on the sampling cadence: a stamp
        /// taken only on the seals the watch keeps would round every write down
        /// to the last multiple of thirty and throw away the resolution this
        /// exists for.
        /// </remarks>
        internal static void NoteCanonicalSeal(StateHashSeal seal)
        {
            if (!_enabled || seal == null
                || seal.Phase != StateHashSealPhase.PostExecution) return;
            long generation = seal.CanonicalGeneration.Value;
            // A retained set spanning two generations cannot be ranked: the
            // rank is a coordinate inside one generation, and two generations'
            // ticks are not on one axis. The same rule the census applies.
            if (generation != _canonicalGeneration)
            {
                _canonicalGeneration = generation;
                _rows = new List<SolidWrite>();
                _dropped = 0L;
                _saturatedTicks = 0L;
                _saturatedTick = -1L;
                _saturatedRows = 0L;
                _unstamped = 0L;
                _firstSealedTick = -1L;
                _gridLiveTick = -1L;
                _elements = new SortedDictionary<int, string>();
                _elementsDropped = 0L;
                ForgetBurst();
            }
            _sealedTick = seal.Tick;
            _rowsThisTick = 0;
            // The two coordinates that separate "this peer had no world here"
            // from "this peer had a world here and wrote nothing", which are
            // opposite readings of the same empty row set and which the trace
            // could not tell apart. A burst on one peer at a tick the other
            // peer never ran is the probe watching one running peer and one
            // loading peer; a burst on one peer at a tick the other peer ran
            // with a live grid is a divergence.
            //
            // The earliest canonical tick this peer stamped in this generation.
            // A joiner never runs the ticks before its join point at all, so a
            // tick below this one was not observed rather than observed quiet.
            if (_firstSealedTick < 0L) _firstSealedTick = seal.Tick;
            // And the earliest of those at which this peer had cells to write
            // into. Grid.CellCount is the same liveness test the grid probe
            // uses, read here once a tick rather than walked; it is a static
            // int, so it cannot throw on a peer that has no world, which
            // matters because this runs ahead of the sampling cadence and
            // outside the postfix's try.
            if (_gridLiveTick < 0L && Grid.CellCount > 0) _gridLiveTick = seal.Tick;
        }

        /// <summary>
        /// The retained rows, for the <c>grid_cells</c> response.
        /// </summary>
        internal static JObject Capture()
        {
            var rows = new JArray();
            foreach (SolidWrite write in _rows) rows.Add(write.Text);
            var elements = new JObject();
            foreach (KeyValuePair<int, string> named in _elements)
                elements[named.Key.ToString(CultureInfo.InvariantCulture)]
                    = named.Value;
            // Read once and handed to both burst records, so the anchor this
            // response reports and the anchor those records were judged
            // comparable against cannot be two different numbers.
            long anchor = CanonicalJoinPointObservation.ExecutedTick(
                _canonicalGeneration);
            return new JObject
            {
                ["enabled"] = _enabled,
                ["error"] = _error,
                ["canonicalGeneration"] = _canonicalGeneration,
                ["anchorTick"] = anchor,
                ["sealedTick"] = _sealedTick,
                ["rowLimit"] = RetainedRowLimit,
                ["perTickLimit"] = RowsPerTickLimit,
                // Four ways a write can fail to reach the rows, each counted
                // separately because each means something different: dropped
                // is the retained budget being re-spent nearer the anchor,
                // saturatedRows is one tick writing more than its share,
                // saturatedTicks is how many ticks did that, and unstamped is
                // writes that happened before this peer had sealed a tick and
                // therefore have no canonical coordinate to be diffed on.
                ["dropped"] = _dropped,
                ["saturatedTicks"] = _saturatedTicks,
                // Which tick, not just how many. A count sends a reader
                // through a thousand ticks of seals; the number names one seal
                // to read, and it costs a field.
                ["saturatedTick"] = _saturatedTick,
                ["saturatedRows"] = _saturatedRows,
                ["unstamped"] = _unstamped,
                // The earliest canonical tick this peer stamped in this
                // generation, and the earliest of those at which it had a grid.
                // Together they say what an absent row means on this peer: a
                // tick below firstSealedTick was never run here, a tick below
                // gridLiveTick was run with no cells to write into, and a tick
                // at or above both with no rows is a peer that had a world and
                // wrote nothing. Without them an empty row set is all three at
                // once, which is how a 930-write burst on one peer and none on
                // the other stayed unexplained.
                ["firstSealedTick"] = _firstSealedTick,
                ["gridLiveTick"] = _gridLiveTick,
                // The element index is a coordinate in this installation's
                // loaded element set, not a name, and the two peers of a diff
                // are the only readers who have that set in front of them.
                ["elements"] = elements,
                ["elementsDropped"] = _elementsDropped,
                ["count"] = rows.Count,
                ["rows"] = rows,
                // Two records, two questions, two keys. Only the first can be
                // paired across peers; the second is the one that carries a
                // pre-anchor event, which the first is required to discard.
                ["burstSinceAnchor"] = CaptureBurst("atOrAfterAnchor", anchor,
                    _burstTick, _burstCount, _burstRows),
                ["burstWholeGeneration"] = CaptureBurst("wholeGeneration", anchor,
                    _peakTick, _peakCount, _peakRows),
            };
        }

        /// <summary>
        /// One busiest-tick record, over the window its scope names.
        /// </summary>
        /// <remarks>
        /// A separate, bounded record rather than a wider per-tick cap. The
        /// cap is what made the burst visible -- it counted 930 refused rows
        /// on one host tick and none on the client -- and raising it would
        /// spend that width on every retained tick to buy rows for one.
        ///
        /// Kept for the busiest tick rather than the first saturated one,
        /// because two ticks can saturate and only one of them is the event:
        /// sixty-five writes and a thousand writes are both "saturated" and
        /// they are not the same finding.
        ///
        /// Written twice, over two windows, because the anchor rule and the
        /// question the record exists for pull in opposite directions. The
        /// anchor rule is right and stays: two peers can only pair ticks at or
        /// after the join point, so a record that ranked pre-anchor ticks would
        /// name a tick the other peer never ran. But the one burst this
        /// instrument has ever measured -- 930 writes on the host at tick 120,
        /// with the join point at 136 -- was pre-anchor, and the rule discarded
        /// it and reported tick 510 with two writes instead: correct, and empty
        /// of the finding.
        ///
        /// So the window is a parameter and both are reported. The scope names
        /// the window inside the record, so a record quoted on its own still
        /// says which it is, and <c>comparable</c> says outright whether the
        /// tick it names is one the other peer can be asked about. A reader
        /// diffing two peers uses the first; a reader asking what happened on
        /// this peer uses the second and checks <c>firstSealedTick</c> and
        /// <c>gridLiveTick</c> on the other peer before calling it asymmetric.
        /// </remarks>
        internal static JObject CaptureBurst(
            string scope, long anchor, long tick, long count, List<string> kept)
        {
            var rows = new JArray();
            foreach (string row in kept) rows.Add(row);
            return new JObject
            {
                // Which window this record ranked over, carried in the record
                // rather than only in the key that holds it.
                ["scope"] = scope,
                ["tick"] = tick,
                ["count"] = count,
                ["rowLimit"] = BurstRowLimit,
                // Never silent, for the reason saturation is never silent: a
                // record holding every row of its tick and one holding a
                // quarter of them lead to opposite conclusions about whether
                // the rows are the whole event.
                ["truncated"] = count > rows.Count,
                // Whether the tick named here is one the two peers can pair at
                // all. It needs an anchor -- without a join point there is no
                // coordinate both peers share -- and it needs the tick to be at
                // or after it, because a joiner was not running this world
                // before its join point and has no seal there to answer with.
                // False is not a fault: a false record is where the pre-anchor
                // event shows up, and saying so is what stops a reader treating
                // "930 here, 0 there" as a divergence.
                ["comparable"] = anchor > 0L && tick >= anchor,
                ["rows"] = rows,
            };
        }

        /// <summary>
        /// The funnel every managed cell-content write reduces to.
        /// </summary>
        /// <remarks>
        /// Parameter names match the target exactly, which is how Harmony
        /// binds them; the ones this does not read are simply not declared.
        /// </remarks>
        private static void ModifyCellPrefix(
            int gameCell, ushort elementIdx, float temperature, float mass,
            SimMessages.ReplaceType replace_type)
        {
            if (!_enabled) return;
            try
            {
                // The volume bound, and it is a filter on meaning rather than a
                // quota: falling water writes a liquid element into a non-solid
                // cell thousands of times a tick and fails both halves, while
                // nothing that changes solid mass can fail both. A cell that is
                // solid now is one whose solid mass this write can take away; an
                // element that is solid is one whose mass this write can add.
                if (!IsSolidWrite(gameCell, elementIdx)) return;
                NoteElement(elementIdx);
                Record(gameCell, elementIdx, mass, temperature,
                    1 + (int)replace_type);
            }
            catch (Exception error) { Note(error); }
        }

        /// <summary>
        /// The one message that removes a solid cell without naming what
        /// replaces it, so it never passes through the funnel above.
        /// </summary>
        private static void DigPrefix(int gameCell)
        {
            if (!_enabled) return;
            try
            {
                if (!Grid.IsValidCell(gameCell) || !Grid.Solid[gameCell]) return;
                // The cell as it stands before the message: what the dig is
                // about to take away, which is the quantity a band total loses.
                NoteElement(Grid.ElementIdx[gameCell]);
                Record(gameCell, Grid.ElementIdx[gameCell],
                    Grid.Mass[gameCell], Grid.Temperature[gameCell], 0);
            }
            catch (Exception error) { Note(error); }
        }

        private static bool IsSolidWrite(int gameCell, ushort elementIdx)
        {
            if (!Grid.IsValidCell(gameCell)) return false;
            if (Grid.Solid[gameCell]) return true;
            if (ElementLoader.elements == null
                || elementIdx >= ElementLoader.elements.Count) return false;
            return ElementLoader.elements[elementIdx].IsSolid;
        }

        /// <summary>
        /// Resolves one element index against the loaded element set.
        /// </summary>
        /// <remarks>
        /// <c>SimMessages.ModifyCell</c> indexes <c>ElementLoader.elements</c>
        /// with this argument directly -- its first statement is
        /// <c>ElementLoader.elements[elementIdx]</c> -- so this is the same
        /// index space, read out of the game rather than assumed.
        ///
        /// Silent on anything it cannot resolve: an index the loaded set does
        /// not carry is a row without a name, not a failure, and the row
        /// itself already carries the index.
        /// </remarks>
        private static void NoteElement(int elementIdx)
        {
            if (_elements.ContainsKey(elementIdx)) return;
            if (ElementLoader.elements == null || elementIdx < 0
                || elementIdx >= ElementLoader.elements.Count) return;
            Element element = ElementLoader.elements[elementIdx];
            // FinaliseElementsTable skips a null entry rather than removing
            // it, so the table can carry one and the index is still in range.
            if (element == null) return;
            if (_elements.Count >= ElementLegendLimit) { _elementsDropped++; return; }
            string name = element.id.ToString();
            if (name.Length > ElementNameLimit)
                name = name.Substring(0, ElementNameLimit);
            _elements[elementIdx] = name;
        }

        /// <summary>
        /// Admits one write, spending both bounds.
        /// </summary>
        /// <remarks>
        /// <c>tick:cell:element:milligrams:millikelvin:operation</c>. Integers
        /// throughout, for the same reason the census rows are: no culture
        /// decides a separator, and a diff subtracts rather than parses.
        /// Operation is 0 for a dig and 1, 2 or 3 for the funnel's None,
        /// Replace and ReplaceAndDisplace, which is as close to naming the
        /// caller as the funnel can get.
        ///
        /// The row is built before the per-tick cap is consulted, because the
        /// burst record is kept from the rows the cap refuses -- that is the
        /// only thing it is for.
        /// </remarks>
        private static void Record(
            int cell, int elementIdx, float mass, float temperature, int operation)
        {
            if (_sealedTick < 0L) { _unstamped++; return; }
            long anchor = CanonicalJoinPointObservation.ExecutedTick(
                _canonicalGeneration);
            string row = Row(cell, elementIdx, mass, temperature, operation);
            NoteBurstRow(anchor, row);
            if (_rowsThisTick >= RowsPerTickLimit)
            {
                if (_rowsThisTick == RowsPerTickLimit)
                {
                    _saturatedTicks++;
                    // The first tick to saturate, never the last: a reader
                    // sent to one seal wants the one that started it, and a
                    // field that keeps overwriting itself names whichever
                    // tick happened to be last before the read.
                    if (_saturatedTick < 0L) _saturatedTick = _sealedTick;
                }
                _rowsThisTick++;
                _saturatedRows++;
                return;
            }
            _rowsThisTick++;
            DropRowsBeforeAnchor(anchor);
            _rows.Add(new SolidWrite(_sealedTick, row));
            EvictBeyondBudget(anchor);
        }

        /// <summary>
        /// One row, in the format both peers' streams are diffed in.
        /// </summary>
        private static string Row(
            int cell, int elementIdx, float mass, float temperature, int operation)
            => _sealedTick + ":" + cell + ":" + elementIdx
               + ":" + Milli(mass) + ":" + Milli(temperature)
               + ":" + operation;

        /// <summary>
        /// Keeps the current tick's rows, and both busiest ticks' with them.
        /// </summary>
        /// <remarks>
        /// One list per tick and one aliasing rule. The tick now running fills
        /// <c>_tickRows</c>; the moment it leads a record, that record takes
        /// the same list, so every further row of that tick lands in every
        /// record that holds it at no cost. A new tick allocates a fresh list
        /// rather than clearing one, which is what stops a record from being
        /// emptied by the tick that follows the burst -- and it is also what
        /// lets the two records alias different ticks' lists at the same time.
        ///
        /// The count is the tick's true total and the rows are the first
        /// <see cref="BurstRowLimit"/> of it, so a truncated record still
        /// reports how much it is missing.
        ///
        /// The whole-generation record is decided first and unconditionally:
        /// it is the one the anchor may not touch, which is the whole reason it
        /// exists. The anchored record then applies the retention rule -- a
        /// record from before the anchor is dropped when the anchor lands,
        /// exactly as the retained rows before it are -- so the two peers rank
        /// the same window and a paired comparison compares one window.
        ///
        /// Ties keep the incumbent in both, or every later tick of the same
        /// size would take the record over and the reading would name whichever
        /// equal tick happened to run last.
        /// </remarks>
        private static void NoteBurstRow(long anchor, string row)
        {
            if (_tickRowsTick != _sealedTick)
            {
                _tickRowsTick = _sealedTick;
                _tickRows = new List<string>();
            }
            if (_tickRows.Count < BurstRowLimit) _tickRows.Add(row);
            long written = _rowsThisTick + 1L;

            if (_peakTick == _sealedTick || written > _peakCount)
            {
                _peakTick = _sealedTick;
                _peakCount = written;
                _peakRows = _tickRows;
            }

            // Only the anchored record forgets. The list it was aliasing is
            // left alone, because the whole-generation record may still hold
            // it and because the tick now running may already have rows in it.
            if (anchor > 0L && _burstTick >= 0L && _burstTick < anchor)
                ForgetAnchoredBurst();
            if (_burstTick != _sealedTick && written <= _burstCount) return;
            _burstTick = _sealedTick;
            _burstCount = written;
            _burstRows = _tickRows;
        }

        /// <summary>
        /// Drops the comparable record, keeping the whole-generation one.
        /// </summary>
        private static void ForgetAnchoredBurst()
        {
            _burstTick = -1L;
            _burstCount = 0L;
            _burstRows = new List<string>();
        }

        private static void ForgetBurst()
        {
            ForgetAnchoredBurst();
            _peakTick = -1L;
            _peakCount = 0L;
            _peakRows = new List<string>();
            _tickRowsTick = -1L;
            _tickRows = new List<string>();
        }

        /// <summary>
        /// Drops the rows the joiner was not running this world for.
        /// </summary>
        private static void DropRowsBeforeAnchor(long anchor)
        {
            if (anchor <= 0L) return;
            for (int index = _rows.Count - 1; index >= 0; index--)
            {
                if (_rows[index].Tick >= anchor) continue;
                _rows.RemoveAt(index);
                _dropped++;
            }
        }

        /// <summary>
        /// Drops the row farthest from the anchor once the budget is full.
        /// </summary>
        /// <remarks>
        /// Spent by the shared canonical distance, never by a per-process
        /// count of what this peer happened to observe. That is the same rule
        /// the census and the retained snapshots spend theirs by, and it is the
        /// defect this repository has repaired twice: a budget spent on arrival
        /// order fills one peer's payload from a window the other peer's
        /// payload does not cover, and the paired diff is then worthless.
        ///
        /// Farthest-first keeps the rows nearest the join point, which is where
        /// the measured step is: the join point sits at about tick 300 and the
        /// step lands between 420 and 450.
        /// </remarks>
        private static void EvictBeyondBudget(long anchor)
        {
            while (_rows.Count > RetainedRowLimit)
            {
                int farthest = -1;
                long worst = long.MinValue;
                for (int index = 0; index < _rows.Count; index++)
                {
                    long distance = CanonicalSealDistance.Of(
                        anchor, _rows[index].Tick);
                    if (distance <= worst) continue;
                    worst = distance;
                    farthest = index;
                }
                if (farthest < 0) return;
                _rows.RemoveAt(farthest);
                _dropped++;
            }
        }

        private static long Milli(float value)
            => (long)Math.Round((double)value * 1000d);

        /// <summary>
        /// Keeps the first failure rather than the last.
        /// </summary>
        /// <remarks>
        /// The first one is the one with a cause; every later one is likely to
        /// be the same fault repeating at a different call site, and a field
        /// that keeps overwriting itself reports the least informative of them.
        /// </remarks>
        private static void Note(Exception error)
        {
            _error ??= error.GetType().Name + ": " + error.Message;
        }

        /// <summary>
        /// One retained write: the canonical tick it is spent against, and the
        /// row a reader diffs.
        /// </summary>
        /// <remarks>
        /// The tick is kept beside the text rather than parsed back out of it,
        /// because the eviction rule reads it on every admission once the
        /// budget is full and a rule that re-parses its own output is one
        /// format change away from spending the wrong budget.
        /// </remarks>
        private readonly struct SolidWrite
        {
            internal long Tick { get; }
            internal string Text { get; }

            internal SolidWrite(long tick, string text)
            {
                Tick = tick;
                Text = text;
            }
        }
    }
}
#endif
