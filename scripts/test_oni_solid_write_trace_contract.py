"""Solid-mass attribution must stay bounded, canonical and observational.

The measurement this serves: two peers sampled every thirty ticks after a
canonical join point differ by one step, in one band, between ticks 420 and
450, and never again -- about 74.2 kg, with every fluid count equal and
whole-world fluid mass agreeing to 0.015 kg. Three instruments turn that into
a cell and a writer: the census measures solid mass per band instead of
deducing it, the dump names one band's solid cells, and this trace records the
game-originated writes that can change solid mass.

What is pinned here is what a green run on one machine cannot show: that the
trace is bounded on both axes and says when a bound bit, that its retention is
the shared canonical rule rather than a count of what this process saw, that
its canonical stamp means the same thing on a host and on a client, and that
every piece of it is cleared when a session is armed.
"""
from pathlib import Path
import re
import unittest

from scripts.oni_source_text import uncommented

ROOT = Path(__file__).resolve().parents[1] / 'ONI_Together/DebugTools'
TRACE = ROOT / 'AgentControl/AgentSolidWriteTrace.cs'
WATCH = ROOT / 'AgentControl/AgentCellSampleWatch.cs'
CENSUS = ROOT / 'AgentControl/AgentGridCellCensus.cs'
PROBE = ROOT / 'AgentControl/AgentGridDigestProbe.cs'
QUERIES = ROOT / 'DebugMenu.AgentQueries.cs'


def method(source: str, signature: str) -> str:
    match = re.search(re.escape(signature) + r'.*?\n        \}',
                      source, re.DOTALL)
    assert match is not None, signature
    return match.group(0)


class SolidWriteTraceBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.source = TRACE.read_text()
        self.code = uncommented(self.source)

    def test_it_is_debug_only_and_lives_with_the_other_probes(self):
        self.assertTrue(self.source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(self.source.rstrip().endswith('#endif'))
        self.assertIn('namespace ONI_Together.DebugTools.AgentControl',
                      self.source)

    def test_it_binds_two_exact_ingress_points_by_signature(self):
        """AccessTools picks an overload by parameter list; a miss returns null.

        Naming the method alone would resolve whichever overload the game
        happens to declare first, and a rename or a new overload would then
        move the probe silently rather than failing.
        """
        install = method(self.code, 'internal static void Install(Harmony harmony)')
        self.assertEqual(2, install.count('harmony.Patch('))
        self.assertEqual(2, install.count('prefix: new HarmonyMethod('))
        self.assertNotIn('postfix', install)
        self.assertNotIn('transpiler', install)
        self.assertIn('nameof(SimMessages.ModifyCell)', install)
        self.assertIn('nameof(SimMessages.Dig)', install)
        # The exact overload, spelled out. ModifyCell's replace_type argument
        # is what the row's operation code comes from, so its position in the
        # list is load bearing.
        self.assertIn('typeof(SimMessages.ReplaceType)', install)
        self.assertIn('typeof(int), typeof(int), typeof(bool), typeof(bool)',
                      install)

    def test_the_prefixes_observe_and_cannot_rewrite_the_write(self):
        for prefix in ('ModifyCellPrefix', 'DigPrefix'):
            body = re.search(r'private static void ' + prefix + r'\(.*?\n        \}',
                             self.code, re.DOTALL)
            self.assertIsNotNone(body, prefix)
            self.assertNotIn('__result', body.group(0))
            self.assertNotIn('ref ', body.group(0))
            self.assertNotIn('out ', body.group(0))
        # Reads the grid; never writes it. The probe is measuring the thing it
        # would otherwise be changing.
        self.assertNotRegex(self.code, r'Grid\.\w+\[[^\]]+\]\s*=(?!=)')
        for forbidden in ('SimMessages.ModifyCell(', 'SimMessages.Dig(',
                          'SimMessages.AddRemoveSubstance(', 'StartCoroutine('):
            self.assertNotIn(forbidden, self.code)

    def test_logerror_is_never_reached(self):
        """It arms the Klei crash dialog and quits at the next scene load.

        That would end the very run this instrument exists to take a reading
        from, and a prefix on a message the sim sends thousands of times a tick
        is the last place to find out.
        """
        self.assertNotIn('Debug.LogError', self.code)
        self.assertNotIn('throw new', method(
            self.code, 'private static void ModifyCellPrefix('))
        for prefix in ('ModifyCellPrefix', 'DigPrefix'):
            body = re.search(r'private static void ' + prefix + r'\(.*?\n        \}',
                             self.code, re.DOTALL).group(0)
            self.assertIn('catch (Exception error) { Note(error); }', body)

    def test_the_volume_is_bounded_by_meaning_and_by_quota(self):
        """Falling water alone calls the funnel thousands of times a tick.

        Two bounds, because they fail differently. The solid filter is what
        keeps the ordinary case free: a liquid element written into a non-solid
        cell fails both halves and costs one array read. The per-tick quota is
        what survives a burst -- a meteor shower writes hundreds of solid cells
        in one tick, and without it that one tick spends the whole retained
        budget and hides the step.
        """
        self.assertIn('private static bool IsSolidWrite(', self.code)
        solid = method(self.code, 'private static bool IsSolidWrite(')
        self.assertIn('Grid.Solid[gameCell]', solid)
        self.assertIn('.IsSolid', solid)
        modify = re.search(r'private static void ModifyCellPrefix\(.*?\n        \}',
                           self.code, re.DOTALL).group(0)
        self.assertLess(modify.index('IsSolidWrite('), modify.index('Record('))
        self.assertRegex(self.code, r'const int RetainedRowLimit\s*=\s*\d+\s*;')
        self.assertRegex(self.code, r'const int RowsPerTickLimit\s*=\s*\d+\s*;')

    def test_every_bound_that_bites_is_counted_and_reported(self):
        """A truncated tick and a quiet tick lead to opposite conclusions."""
        record = method(self.code, 'private static void Record(')
        self.assertIn('_saturatedTicks++', record)
        self.assertIn('_saturatedRows++', record)
        self.assertIn('_unstamped++', record)
        capture = method(self.code, 'internal static JObject Capture()')
        for field in ('dropped', 'saturatedTicks', 'saturatedTick',
                      'saturatedRows', 'unstamped', 'rowLimit', 'perTickLimit',
                      'count', 'burstSinceAnchor', 'burstWholeGeneration',
                      'firstSealedTick', 'gridLiveTick',
                      'elements', 'elementsDropped'):
            self.assertIn('["' + field + '"]', capture)
        # The saturation counter moves once per tick, not once per refused row:
        # a count of refused rows is already carried separately, and conflating
        # them would report one burst as many.
        self.assertIn('if (_rowsThisTick == RowsPerTickLimit)', record)
        self.assertEqual(1, record.count('_saturatedTicks++'))
        # Which tick, not just how many, and the first one rather than the
        # last: a reader given "one tick saturated" over a twelve-hundred-tick
        # run has to walk every seal, and a field that keeps overwriting itself
        # names whichever tick happened to run last before the read.
        self.assertIn('if (_saturatedTick < 0L) _saturatedTick = _sealedTick;',
                      record)

    def test_the_retention_is_the_shared_canonical_rule(self):
        """Spent on arrival order, a budget fills one peer and empties the other.

        This repository has repaired that defect twice, in the retained bucket
        snapshots and in the per-band census rows. Each time the symptom was a
        paired comparison that came back populated on one side only.
        """
        self.assertIn('CanonicalSealDistance.Of(', self.code)
        self.assertNotIn('Math.Abs(', self.code)
        self.assertNotIn('_captures', self.code)
        evict = method(self.code, 'private static void EvictBeyondBudget(')
        self.assertIn('CanonicalSealDistance.Of(', evict)
        self.assertNotIn('IndexOf(', evict)
        record = method(self.code, 'private static void Record(')
        self.assertLess(record.index('DropRowsBeforeAnchor(anchor);'),
                        record.index('_rows.Add('))
        self.assertLess(record.index('_rows.Add('),
                        record.index('EvictBeyondBudget(anchor);'))
        self.assertIn('CanonicalJoinPointObservation.ExecutedTick(', record)

    def test_the_canonical_stamp_means_the_same_thing_on_both_roles(self):
        """A host also seals pre-execution; a client only ever seals after.

        Taking the stamp from any seal would give the host a stamp the client
        never has and put the two peers' rows a tick apart for the whole run --
        a constant offset in exactly the axis the diff is taken along.
        """
        note = method(self.code, 'internal static void NoteCanonicalSeal(')
        self.assertIn('seal.Phase != StateHashSealPhase.PostExecution', note)
        self.assertIn('_sealedTick = seal.Tick;', note)
        self.assertIn('_rowsThisTick = 0;', note)
        # Taken every tick, ahead of the sampling cadence: a stamp taken only
        # on the seals the watch keeps rounds every write down to the last
        # multiple of the sample interval.
        watch = uncommented(WATCH.read_text())
        self.assertIn('AgentSolidWriteTrace.NoteCanonicalSeal(__result);', watch)
        self.assertLess(watch.index('AgentSolidWriteTrace.NoteCanonicalSeal('),
                        watch.index('!ShouldCapture(__result)'))
        # A write with no canonical coordinate is refused rather than stamped,
        # because a row a diff cannot align is worse than no row.
        record = method(self.code, 'private static void Record(')
        self.assertIn('if (_sealedTick < 0L) { _unstamped++; return; }', record)

    def test_a_new_generation_and_a_new_arming_both_clear_it(self):
        """Session state in a process-scoped slot is this repository's defect.

        Two gates, and they close different holes: arming clears what the last
        session left, and a generation boundary clears what the last generation
        left inside one process. A rehost restarts tick numbering at 1, so a
        retained row from the previous generation collides with the new one on
        the same tick key.
        """
        watch = uncommented(WATCH.read_text())
        self.assertIn('AgentSolidWriteTrace.Reset(_cells.Length > 0);', watch)
        self.assertIn('AgentSolidWriteTrace.Install(harmony);', watch)
        reset = method(self.code, 'internal static void Reset(bool enabled)')
        for field in ('_rows', '_sealedTick', '_rowsThisTick', '_saturatedTicks',
                      '_saturatedTick', '_saturatedRows', '_unstamped',
                      '_dropped', '_canonicalGeneration', '_error',
                      '_firstSealedTick', '_gridLiveTick',
                      '_elements', '_elementsDropped'):
            self.assertIn(field + ' =', reset)
        self.assertIn('ForgetBurst();', reset)
        note = method(self.code, 'internal static void NoteCanonicalSeal(')
        self.assertIn('if (generation != _canonicalGeneration)', note)
        self.assertIn('_rows = new List<SolidWrite>();', note)
        # A generation boundary has to clear every one of them, not just the
        # rows: a rehost restarts tick numbering at 1, so a burst tick or a
        # saturated tick from the last generation collides with the new one on
        # the same key and names a tick that never happened.
        for field in ('_saturatedTick', '_firstSealedTick', '_gridLiveTick',
                      '_elements', '_elementsDropped'):
            self.assertIn(field + ' =', note)
        self.assertIn('ForgetBurst();', note)
        # And ForgetBurst clears every list, or a record keeps aliasing the
        # buffer the last generation's busiest tick filled. It reaches the
        # anchored record through ForgetAnchoredBurst, which the anchor move
        # calls on its own; the generation boundary has to clear both records
        # and the shared per-tick buffer.
        forget = method(self.code, 'private static void ForgetBurst()')
        self.assertIn('ForgetAnchoredBurst();', forget)
        for field in ('_peakTick', '_peakCount', '_peakRows',
                      '_tickRowsTick', '_tickRows'):
            self.assertIn(field + ' =', forget)
        anchored = method(self.code, 'private static void ForgetAnchoredBurst()')
        for field in ('_burstTick', '_burstCount', '_burstRows'):
            self.assertIn(field + ' =', anchored)

    def test_the_row_is_integers_so_a_diff_subtracts_rather_than_parses(self):
        row = method(self.code, 'private static string Row(')
        self.assertIn('_sealedTick + ":" + cell + ":" + elementIdx', row)
        self.assertIn('Milli(mass)', row)
        self.assertIn('Milli(temperature)', row)
        self.assertIn('+ operation', row)
        self.assertNotIn('ToString("F', row)
        # One builder, used by both records. Two would let the burst rows and
        # the stream rows drift into formats a reader cannot compare.
        self.assertEqual(1, self.code.count('private static string Row('))
        record = method(self.code, 'private static void Record(')
        self.assertIn('string row = Row(cell, elementIdx, mass, temperature, '
                      'operation);', record)
        self.assertIn('NoteBurstRow(anchor, row);', record)
        self.assertIn('_rows.Add(new SolidWrite(_sealedTick, row));', record)
        # The tick is kept beside the row rather than parsed back out of it:
        # the eviction rule reads it on every admission once the budget is
        # full, and a rule that re-parses its own output is one format change
        # away from spending the wrong budget.
        self.assertIn('internal long Tick { get; }', self.code)
        self.assertNotIn('Split(', self.code)

    def test_the_burst_record_is_bounded_and_says_when_it_truncated(self):
        """The counters found the burst; only the rows can name its writer.

        One host tick refused 930 further solid writes and no client tick
        refused any. That is a count, and a count names no cell. Widening the
        per-tick cap to see those rows would buy them at a thousand times the
        price -- the cap is paid on every retained tick and this record is paid
        once -- so the busiest tick keeps its own bounded record beside the
        capped stream.
        """
        self.assertRegex(self.code, r'const int BurstRowLimit\s*=\s*\d+\s*;')
        capture = method(self.code, 'internal static JObject CaptureBurst(')
        for field in ('scope', 'tick', 'count', 'rowLimit', 'truncated',
                      'comparable', 'rows'):
            self.assertIn('["' + field + '"]', capture)
        # The count is the tick's writes and the rows are what fitted, so a
        # truncated record still reports how much it is missing. Reporting the
        # kept rows as the count would make a thousand-row burst read as a
        # 256-row one.
        self.assertIn('["truncated"] = count > rows.Count', capture)
        note = method(self.code, 'private static void NoteBurstRow(')
        self.assertIn('if (_tickRows.Count < BurstRowLimit) _tickRows.Add(row);',
                      note)
        # A fresh list per tick rather than a cleared one: clearing would empty
        # the record through the alias the moment the next tick wrote.
        self.assertIn('_tickRows = new List<string>();', note)
        self.assertIn('_burstRows = _tickRows;', note)
        # The busiest tick, and ties keep the incumbent.
        self.assertIn('if (_burstTick != _sealedTick && written <= _burstCount) '
                      'return;', note)
        # Offered before the per-tick cap can refuse the write, because the
        # refused rows are the only thing this record exists for.
        record = method(self.code, 'private static void Record(')
        self.assertLess(record.index('NoteBurstRow(anchor, row);'),
                        record.index('if (_rowsThisTick >= RowsPerTickLimit)'))

    def test_the_anchor_rule_bounds_comparison_without_erasing_the_event(self):
        """The rule was right and the record it produced was empty.

        Measured: the host's busiest tick was 120 with 930 writes and the join
        point armed at 136, so the retention rule discarded it -- correctly,
        because a joiner that was not running this world at tick 120 has no
        seal there to be compared with. What it reported instead was tick 510
        with two writes. True by its own rule, and the one event this
        instrument has ever measured was gone from the response.

        So the window became a parameter. The record that is *paired* keeps the
        anchor rule; the record that is *read* ranks the whole generation. Two
        keys, a scope inside each record, and a `comparable` flag, because a
        reader who pairs a pre-anchor burst across peers reads a peer that was
        still loading as a peer that diverged.
        """
        capture = method(self.code, 'internal static JObject Capture()')
        self.assertIn('["burstSinceAnchor"] = CaptureBurst("atOrAfterAnchor"',
                      capture)
        self.assertIn('["burstWholeGeneration"] = CaptureBurst("wholeGeneration"',
                      capture)
        # One anchor read, handed to both, so the anchor the response reports
        # and the anchor the records were judged against cannot differ.
        self.assertIn('long anchor = CanonicalJoinPointObservation.ExecutedTick(',
                      capture)
        self.assertIn('["anchorTick"] = anchor,', capture)
        burst = method(self.code, 'internal static JObject CaptureBurst(')
        self.assertIn('["comparable"] = anchor > 0L && tick >= anchor,', burst)
        note = method(self.code, 'private static void NoteBurstRow(')
        # The whole-generation record is decided first and unconditionally: it
        # is the one the anchor may not touch.
        self.assertIn('if (_peakTick == _sealedTick || written > _peakCount)',
                      note)
        self.assertLess(note.index('_peakRows = _tickRows;'),
                        note.index('ForgetAnchoredBurst();'))
        # And only the anchored record forgets, by the same anchor rule the
        # retained rows follow: the joiner was not running this world then.
        self.assertIn('if (anchor > 0L && _burstTick >= 0L && _burstTick < anchor)',
                      note)
        self.assertIn('ForgetAnchoredBurst();', note)
        # It leaves the shared per-tick list alone. Clearing it would drop the
        # rows the current tick has already taken and empty the record the
        # whole-generation one is still aliasing.
        anchored = method(self.code, 'private static void ForgetAnchoredBurst()')
        self.assertNotIn('_tickRows', anchored)
        self.assertNotIn('_peak', anchored)

    def test_an_absent_row_says_whether_this_peer_had_a_world(self):
        """No rows here is three different findings spelled the same way.

        A peer that never ran that canonical tick, a peer that ran it with no
        cells to write into, and a peer that ran it and wrote nothing lead to
        opposite conclusions, and the first two are the instrument rather than
        the colony. Two coordinates separate them, both per generation and both
        taken on the seal rather than on the sampling cadence -- a joiner's
        first tick is not a multiple of thirty.
        """
        note = method(self.code, 'internal static void NoteCanonicalSeal(')
        self.assertIn('if (_firstSealedTick < 0L) _firstSealedTick = seal.Tick;',
                      note)
        self.assertIn('if (_gridLiveTick < 0L && Grid.CellCount > 0) '
                      '_gridLiveTick = seal.Tick;', note)
        # After the stamp, not inside the generation-change block: inside it
        # the grid reading is taken once at the first seal of the generation,
        # which on a joiner is before its world exists.
        self.assertLess(note.index('_sealedTick = seal.Tick;'),
                        note.index('if (_gridLiveTick < 0L'))
        # Cleared on a generation boundary and on arming, or a second session
        # in one process reports the first one's world timeline.
        clears = note[note.index('if (generation != _canonicalGeneration)')
                      :note.index('_sealedTick = seal.Tick;')]
        reset = method(self.code, 'internal static void Reset(bool enabled)')
        for field in ('_firstSealedTick', '_gridLiveTick'):
            self.assertIn(field + ' = -1L;', clears)
            self.assertIn(field + ' = -1L;', reset)

    def test_the_element_index_is_resolved_to_a_name_beside_the_rows(self):
        """`element 29` is Slime here and Polypropylene without the DLC.

        ElementLoader sorts its table by phase and then by element hash after
        every yaml and every mod has been read, so an index is a property of
        the loaded element set rather than of the element. A reader without
        that installation in front of them cannot resolve one, and two peers
        whose legends disagree at an index are not comparing the same element
        at all.
        """
        self.assertRegex(self.code, r'const int ElementLegendLimit\s*=\s*\d+\s*;')
        self.assertRegex(self.code, r'const int ElementNameLimit\s*=\s*\d+\s*;')
        note = method(self.code, 'private static void NoteElement(')
        # The same table SimMessages.ModifyCell indexes with the argument, read
        # out of the game rather than assumed to be some other index space.
        self.assertIn('ElementLoader.elements[elementIdx]', note)
        self.assertIn('element.id.ToString()', note)
        # FinaliseElementsTable skips a null entry rather than removing
        # it, so an in-range index can still hand back nothing.
        self.assertIn('if (element == null) return;', note)
        # Guarded on both sides, because a prefix that throws on a message the
        # sim sends thousands of times a tick would cost the whole reading.
        self.assertIn('ElementLoader.elements == null', note)
        self.assertIn('elementIdx >= ElementLoader.elements.Count', note)
        # Bounded, and refusals counted rather than dropped in silence.
        self.assertIn('if (_elements.Count >= ElementLegendLimit) '
                      '{ _elementsDropped++; return; }', note)
        # Clamped, so the response projection is a bound rather than a hope: a
        # mod can declare an element id longer than any the game ships.
        self.assertIn('name.Length > ElementNameLimit', note)
        self.assertIn('name.Substring(0, ElementNameLimit)', note)
        # Resolved once per index, not once per write. The trace sits on a
        # message the sim sends thousands of times a tick.
        self.assertIn('if (_elements.ContainsKey(elementIdx)) return;', note)
        # Sorted, so two peers' legends are diffed rather than matched up.
        self.assertIn('SortedDictionary<int, string>', self.code)
        # Both ingress points feed it, or a dig names no element.
        for prefix in ('ModifyCellPrefix', 'DigPrefix'):
            self.assertIn('NoteElement(', method(
                self.code, 'private static void ' + prefix + '('))

    def test_it_is_read_on_the_census_query_and_not_on_the_sample_response(self):
        """cell_samples has about 5 KB of headroom against a 1 MiB cap.

        Every field there is paid 128 times over and the CLI refuses an
        oversized response whole -- which costs the acceptance reading, not
        just the addition.
        """
        census = uncommented(CENSUS.read_text())
        self.assertIn('AgentSolidWriteTrace.Capture()', census)
        watch = uncommented(WATCH.read_text())
        read = re.search(
            r'internal static AgentControlResponse Read\(.*?\n            \}\);',
            watch, re.DOTALL).group(0)
        self.assertNotIn('AgentSolidWriteTrace', read)
        self.assertIn('AgentSolidWriteTrace.Capture()', census)


class BandSolidDumpContract(unittest.TestCase):
    """One band's solid cells, live, with the seal to check them against.

    The seals cannot carry this: sixteen bands of solid cells is about nine
    hundred kilobytes against a budget of seven hundred and sixty-eight, and
    the CLI refuses an oversized response whole. So the band is a read-time
    selector and the dump is taken live -- which is honest only because solid
    cells change on discrete events rather than every tick, and only because
    the dump carries the totals a reader checks against the newest seal.
    """

    def setUp(self):
        self.probe = PROBE.read_text()
        self.code = uncommented(self.probe)
        self.census = uncommented(CENSUS.read_text())

    def test_the_dump_is_bounded_and_says_when_it_saturated(self):
        self.assertRegex(self.code, r'const int SolidDumpRowLimit\s*=\s*\d+\s*;')
        dump = method(self.code, 'internal static JObject CaptureBandSolidDump(')
        self.assertIn('if (rows.Count >= SolidDumpRowLimit) { dropped++; continue; }',
                      dump)
        self.assertIn('["dropped"] = dropped', dump)

    def test_the_dump_carries_the_totals_that_check_it_against_the_seal(self):
        """Live rows are only trustworthy while the live totals match a seal.

        If a dig lands between the two peers' reads, the dump's own totals stop
        matching the newest seal's for that band and the rows read as stale
        instead of reading as a divergence.
        """
        dump = method(self.code, 'internal static JObject CaptureBandSolidDump(')
        for field in ('band', 'firstRow', 'lastRow', 'solidMass', 'solidCells'):
            self.assertIn('["' + field + '"]', dump)
        named = method(self.code, 'private static JObject Named(')
        self.assertIn('["solidMass"] = solidMass', named)
        self.assertIn('["solidCells"] = solidCells', named)

    def test_the_dump_selects_the_same_cells_the_seal_counted(self):
        """Same band arithmetic, same two conditions, same row format."""
        dump = method(self.code, 'internal static JObject CaptureBandSolidDump(')
        self.assertIn('if (row * Bands / height != band) continue;', dump)
        self.assertIn('int band = cell / width * Bands / height;', self.code)
        self.assertIn('if (mass <= 0f || !Grid.Solid[cell]) continue;', dump)
        self.assertIn('rows.Add(Row(cell, mass));', dump)

    def test_the_band_selector_refuses_what_it_cannot_honour(self):
        """A query that ignores an unknown argument answers the wrong thing.

        `--args '{"bands": 12}'` would come back well formed with no dump at
        all, which on two machines reads exactly like "the band has no solid
        cells".
        """
        parse = method(self.census, 'private static int ParseBand(')
        self.assertIn("property.Name != \"band\"", parse)
        self.assertIn('JTokenType.Integer', parse)
        self.assertIn('band < 0 || band >= AgentGridDigestProbe.Bands', parse)
        self.assertIn('throw new System.ArgumentException', parse)
        # Routed ahead of the guard that refuses parameters on every other
        # query, or the selector is unreachable whatever the parser does.
        queries = uncommented(QUERIES.read_text())
        self.assertLess(queries.index('if (name == "grid_cells")'),
                        queries.index('does not accept parameters'))
        self.assertIn('AgentGridCellCensus.Read(request, args)', queries)

    def test_the_read_time_payloads_are_priced_before_the_seals_are_trimmed(self):
        """The seals give way, not the thing the reader asked for."""
        read = method(self.census,
                      'internal static AgentControlResponse Read(')
        self.assertIn('TrimToResponseBudget(', read)
        self.assertIn('Bytes(dump) + Bytes(writes)', read)
        trim = method(self.census, 'private static int TrimToResponseBudget(')
        self.assertIn('+ reserved', trim)
        self.assertIn('CensusResponseBudgetBytes', trim)
        self.assertIn('["dropped"] = dropped', read)


if __name__ == '__main__':
    unittest.main()
