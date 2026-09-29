"""Debug-only, non-mutating registration for tick-stamped cell measurements."""
from pathlib import Path
import re
import unittest

from scripts.oni_source_text import uncommented

ROOT = Path(__file__).resolve().parents[1]
WATCH = ROOT / 'ONI_Together/DebugTools/AgentControl/AgentCellSampleWatch.cs'
GRID_PROBE = WATCH.parent / 'AgentGridDigestProbe.cs'
CONTROL = ROOT / 'ONI_Together/DebugTools/DebugMenu.AgentControl.cs'
QUERIES = ROOT / 'ONI_Together/DebugTools/DebugMenu.AgentQueries.cs'


class CellSampleWatchBoundaryTests(unittest.TestCase):
    def test_watch_action_and_sample_query_are_registered_and_routed(self):
        control = CONTROL.read_text()
        queries = QUERIES.read_text()
        self.assertGreaterEqual(control.count('"diagnostics.watch_cells"'), 3)
        self.assertIn('AgentCellSampleWatch.', control)
        self.assertGreaterEqual(queries.count('"cell_samples"'), 2)
        self.assertIn('AgentCellSampleWatch.', queries)

    def test_watch_is_guarded_and_only_patches_the_seal_observation_boundary(self):
        source = WATCH.read_text()
        self.assertTrue(source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(source.rstrip().endswith('#endif'))
        self.assertIn('StateHashCollector', source)
        self.assertIn('Collect', source)
        self.assertIn('postfix', source.lower())
        self.assertNotRegex(source, r'\bref\s+StateHashSeal\s+__result')
        self.assertNotRegex(source, r'\b__result\s*(?:\.\w+)?\s*=(?!=)')
        self.assertNotRegex(source, r'\b(?:AttachObservations|PlaceDig|TryPlace|SetMasterPriority|Submit|KInstantiate)\s*\(')

    def test_cell_state_is_read_without_grid_assignment(self):
        source = WATCH.read_text()
        for field in ('Element', 'Mass', 'Temperature', 'Solid', 'Foundation'):
            self.assertIn('Grid.' + field, source)
        self.assertNotRegex(source, r'Grid\.\w+\[[^\]]+\]\s*=(?!=)')
        for name in ('canonicalGeneration', 'tick', 'lastExecutedSequence', 'phase'):
            self.assertIn('"' + name + '"', source)

    def test_the_sampled_cell_reports_both_of_its_element_sources(self):
        """`element` used to be the managed mirror and nothing checked it.

        Grid.Element is a mirror of the sim's element buffer, and this field
        was its only reader in the whole evidence chain -- the band digest, the
        solid write trace and the world-grid snapshot port all read
        Grid.ElementIdx instead. So a mismatch reported on these rows had two
        readings nobody could separate: the two peers really hold different
        elements, or one peer's mirror has fallen behind its own buffer.

        The row is built out of both reads now. It carries the shared id when
        this peer's two sources agree -- which is what the field always carried,
        so every earlier run still compares -- and `simIdx!=mirrorIdx` when they
        do not, which is a statement about one peer and needs no second one.
        """
        code = uncommented(WATCH.read_text())
        capture = code[code.index('private static JObject CaptureCell'):]
        capture = capture[:capture.index('\n        }')]
        self.assertIn('Grid.ElementIdx[cell]', capture)
        self.assertIn('Grid.Element[cell]', capture)
        # One spelling of a disagreement, shared with the per-band skew rows
        # the same walk records: two spellings are two formats.
        self.assertIn('AgentGridDigestProbe.ElementSources(', capture)
        sources = re.search(
            r'internal static string ElementSources\(.*?\n        \}',
            uncommented(GRID_PROBE.read_text()), re.DOTALL)
        self.assertIsNotNone(sources)
        self.assertIn('"!="', sources.group(0))
        # Clamped to the width the response projection multiplies, so the
        # priced field is a bound rather than a hope. A mod can declare an id
        # longer than the nineteen characters the installed yaml tops out at.
        self.assertIn('ElementIdCharacterLimit', sources.group(0))
        self.assertIn('internal const int ElementIdCharacterLimit',
                      GRID_PROBE.read_text())

    def test_disable_clears_samples_and_grid_validation_waits_for_capture(self):
        source = WATCH.read_text()
        configure = source[source.index('Configure('):source.index('ParseCells(JObject')]
        self.assertIn('_cells = selected;', configure)
        self.assertIn('Samples.Clear();', configure)
        self.assertNotIn('Grid.', configure)
        capture = source[source.index('private static JObject CaptureCell'):]
        self.assertLess(capture.index('Grid.IsValidCell'), capture.index('Grid.Objects'))
        self.assertIn('_error != null', source)


class SampleCadenceTests(unittest.TestCase):
    """The cadence has to be settable, because 30 hid the first divergence.

    With the host holding until the joiner is live, a 30-tick cadence put the
    first shared sample at tick 90, and the cells already disagreed there.
    Whatever happens first happens inside a window that cadence never looks at.
    """

    def setUp(self):
        self.source = WATCH.read_text()

    def test_interval_is_settable_bounded_and_reported(self):
        self.assertIn('DefaultSampleIntervalTicks = 30', self.source)
        self.assertIn('MaximumSampleIntervalTicks = 600', self.source)
        self.assertIn('seal.Tick % _sampleIntervalTicks == 0', self.source)
        # Echoed back on arming, so a run's cadence is evidence rather than
        # something the caller has to remember it asked for.
        self.assertIn('["intervalTicks"] = _sampleIntervalTicks', self.source)

    def test_interval_rejects_values_that_would_sample_nothing(self):
        body = re.search(r'ParseInterval\(JToken value\)\s*\{(.*?)\n        \}',
                         self.source, re.DOTALL)
        self.assertIsNotNone(body)
        body = body.group(1)
        # Zero or negative divides by zero or samples nothing; an unbounded
        # upper value reads exactly like a broken probe.
        self.assertIn('interval < 1 || interval > MaximumSampleIntervalTicks', body)
        self.assertIn('JTokenType.Integer', body)
        self.assertIn('return DefaultSampleIntervalTicks;', body)

    def test_arming_still_rejects_unknown_arguments(self):
        self.assertIn(
            'p.Name != "cells" && p.Name != "intervalTicks"', self.source)


class CanonicalDiscriminatorTests(unittest.TestCase):
    """The three readings that separate the remaining divergence hypotheses.

    All three must be taken at the same canonical seal as the cells, because
    two peers reading at different wall-clock instants disagree about
    duplicant positions and animation cursors even when nothing is wrong.
    """

    def setUp(self):
        self.source = WATCH.read_text()
        self.sample = re.search(r'Samples\.Record\(new JObject(.*?)\n\s*\}\);',
                                self.source, re.DOTALL)

    def test_all_three_ride_on_the_canonical_sample(self):
        self.assertIsNotNone(self.sample)
        for field in ('fallingWaterParticles', 'minionCells', 'navigators'):
            self.assertIn('["' + field + '"]', self.sample.group(1))

    def test_the_live_grid_digest_rides_the_same_canonical_sample(self):
        """Two peers' grids can only be compared at a shared instant.

        Five sampled cells say the peers disagree; they cannot say whether the
        disagreement is everywhere at once -- a transport losing the last bits
        of every float -- or started in one place. The banded digest can, and
        it is worthless unless both peers take it at the same generation, tick
        and phase, which is what riding this sample buys.
        """
        self.assertIsNotNone(self.sample)
        self.assertIn('["grid"] = AgentGridDigestProbe.Capture(bandCells)',
                      self.sample.group(1))
        # The per-band named cells are filled by that same walk and handed to
        # the census afterwards. A second whole-world walk on the canonical
        # path is the shape that once cost this mod 33 fps, and a field holding
        # the last capture is the shape that has cost it five defects.
        self.assertIn('AgentGridCellCensus.Record(', self.source)

    def test_navigator_ordering_key_is_measured_before_being_relied_on(self):
        """The plan orders path probes by KPrefabID.InstanceID.

        NativeIdentity.NetId was measured absent on all 39 navigators, so the
        key was revised to the game's own serialized id. That key has to be
        validated on two machines before anything sorts by it: complete,
        valid, unique, and bound to the same object on both peers.
        """
        body = self._body('CaptureNavigatorIdentities')
        # The remarks name the rejected sources, so negative checks read code.
        code = uncommented(body)
        # Every Navigator, not the prefab-id tracker: the native tracker
        # overwrites duplicate mappings, which would hide a collision.
        self.assertIn('FindObjectsByType<Navigator>', body)
        self.assertNotIn('KPrefabIDTracker', code)
        self.assertNotIn('Components.Brains', code)
        # Unity's sorted variant orders by its own per-process instance id.
        self.assertIn('FindObjectsSortMode.None', body)
        self.assertIn('prefab.InstanceID', body)
        self.assertIn('KPrefabID.InvalidInstanceID', body)
        for reported in ('navigators', 'invalidIds', 'duplicateIds',
                         'netIdBound', 'nextUniqueId', 'digest', 'rows'):
            self.assertIn('["' + reported + '"]', body)
        # Prefab, world and cell travel with the id, so a swapped binding is
        # visible rather than hidden behind two equal id sets.
        self.assertIn('prefab.PrefabTag.ToString()', body)
        self.assertIn('Grid.WorldIdx[cell]', body)
        self.assertIn('rows.Sort(StringComparer.Ordinal)', body)
        # Never a Unity instance id or an object hash in place of the key.
        self.assertNotRegex(code, r'GetInstanceID\(\)|GetHashCode')

    def test_navigator_detail_is_bounded_by_canonical_distance(self):
        """The rows ride the samples nearest the join point on both peers.

        It used to be `_detailedCaptures++ < DetailedCaptureLimit`, and that is
        a per-process capture index deciding what is recorded at a canonical
        instant -- the same defect the retained bucket snapshots had. Two peers
        do not reach their first eight seals at the same canonical ticks: a host
        that armed sampling before the join point spends the budget on seals the
        joiner never took, and the paired comparison of the dwell rows, which is
        the acceptance reading, then has rows on one side and null on the other.
        """
        source = self.source
        self.assertIn('DetailedCaptureLimit = 8', source)
        # The counter is gone, and so is the field it counted. Read code, not
        # prose: the remarks name what it used to be and why.
        self.assertNotIn('_detailedCaptures', uncommented(source))
        # The rows are written unconditionally and taken away by a budget that
        # is re-spent, because the anchor moves when a join point lands.
        self.assertIn('["rows"] = new JArray(rows)', source)
        self.assertIn('RespendDetailRowBudget(', source)
        budget = self._body('RespendDetailRowBudget')
        self.assertIn('CanonicalSealDistance.RowRank(', budget)
        self.assertIn('DetailedCaptureLimit', budget)
        self.assertIn("census[\"rows\"] = null", budget)
        # Ranked against the same anchor the snapshot budget uses: the
        # generation's join point, or the start of the generation until there
        # is one.
        self.assertIn('RespendDetailRowBudget(CanonicalJoinPointObservation',
                      source)

    def test_the_canonical_distance_rule_has_one_definition(self):
        """Two copies of a ranking rule are two rules, and the whole point of
        the rule is that both peers apply the same one."""
        shared = (ROOT / 'ONI_Together/DebugTools/AgentControl/CanonicalSealDistance.cs')\
            .read_text()
        self.assertTrue(shared.lstrip().startswith('#if DEBUG'))
        # A total order, or two seals equidistant either side of the anchor
        # both take the last row budget and it is spent twice.
        # The order is the seals at or after the anchor by ascending tick, and
        # nothing else: it names the same seals on both peers because both seal
        # on the same canonical ticks, and it depends on neither when a peer
        # armed sampling nor on how many seals it has taken.
        self.assertIn('if (anchor > 0 && tick < anchor) return int.MaxValue;',
                      shared)
        self.assertIn('if (anchor > 0 && other < anchor) continue;', shared)
        self.assertIn('if (other < tick) before++;', shared)
        # The seal itself is skipped by tick, which is what lets one rule
        # decide both what a new capture pays for and what a retained one keeps.
        self.assertIn('if (other == tick) continue;', shared)
        layout = (ROOT / 'ONI_Together/DebugTools/AgentControl/AgentBucketLayoutQuery.cs')\
            .read_text()
        self.assertIn('CanonicalSealDistance.Of(anchor, tick)', layout)
        self.assertIn('CanonicalSealDistance.RowRank(', layout)
        # No second copy of the distance arithmetic anywhere it is spent.
        for spender in (layout, self.source):
            self.assertNotIn('Math.Abs(tick - anchor)', spender)

    def test_falling_water_count_is_read_not_driven(self):
        # World.LateUpdate drives UpdateParticles(Time.deltaTime) and its
        # AddToSim writes mass/temperature/disease into cells. The probe only
        # counts particles; it must never step or clear them.
        body = self._body('CaptureFallingWaterParticles')
        self.assertIn('FallingWater.instance.physics.Count', body)
        self.assertNotRegex(body, r'\b(?:UpdateParticles|AddToSim|RemoveParticle|Clear)\s*\(')
        self.assertIn('== null ? -1', body)

    def test_minion_cells_are_sorted_so_roster_order_cannot_fake_a_difference(self):
        body = self._body('CaptureMinionCells')
        self.assertIn('Components.LiveMinionIdentities.Items', body)
        self.assertIn('Grid.PosToCell', body)
        self.assertIn('cells.Sort()', body)
        self.assertNotRegex(body, r'\b(?:SetPosition|Teleport|MoveTo)\s*\(')

    def test_door_reading_covers_the_latch_and_the_animation_that_releases_it(self):
        body = self._body('CaptureCell')
        self.assertIn('door.IsOpen()', body)
        self.assertIn('door.CurrentState.ToString()', body)
        self.assertIn('anim.GetPositionPercent()', body)
        # Reading only. A probe that opened the door it is measuring would
        # change the very traversal timing under test.
        self.assertNotRegex(body, r'\bdoor\.(?:Open|Close|SetWorldState|Toggle)\s*\(')

    def _body(self, name):
        found = re.search(r'\b' + name + r'\([^)]*\)\s*(?:=>(.*?);|\{(.*?)\n        \})',
                          self.source, re.DOTALL)
        if found is None:
            raise AssertionError('missing method body: ' + name)
        return found.group(1) or found.group(2)


if __name__ == '__main__':
    unittest.main()


class GridDigestProbeContract(unittest.TestCase):
    """The grid digest walks every cell, so where it runs is the contract.

    A whole-grid pass belongs to a Debug probe that an agent arms explicitly.
    On the canonical path it would be a per-tick scan of the entire world --
    the exact shape of the defect that once cost this mod six frames a second.
    """

    def setUp(self):
        self.source = GRID_PROBE.read_text()

    def test_it_lives_in_the_debug_tools(self):
        self.assertIn('namespace ONI_Together.DebugTools.AgentControl',
                      self.source)

    def test_it_is_banded_so_a_mismatch_localises(self):
        self.assertIn('const int Bands', self.source)
        self.assertIn('["bands"]', self.source)
        self.assertIn('["digest"]', self.source)

    def test_each_band_says_where_along_both_axes_its_fluid_sits(self):
        """A band is a horizontal strip, so it cannot say which column.

        The row centroid localised bands 1 and 2 to one body of liquid whose
        mass-weighted mean row differs by about four hundredths of a row. It
        says nothing about band 12, whose offset is flat -- 102 kg on every one
        of 37 paired seals, 1.3 kg of drift across all of them, with the band's
        occupied-cell count equal on both peers. A column that differs while
        the row does not names a place on the map a reader can go and look at,
        and it costs 194 bytes a sample against 30,254 of headroom.
        """
        for field in ('["bandFluidRow"]', '["bandFluidColumn"]'):
            self.assertIn(field, self.source)
        # Both centroids over the same denominator, and both over movable mass
        # only: a band's total is dominated by rock at about 1800 kg a cell, so
        # a centroid taken over everything moves by ten-thousandths of a cell
        # for a difference that moves the fluid centroid by hundredths.
        self.assertIn('bandFluidColumnMass[band] += (double)(cell % width) * mass',
                      self.source)
        self.assertIn('bandFluidRowMass[band] += (double)(cell / width) * mass',
                      self.source)
        centroid = re.search(r'private static long Centroid\(.*?;',
                             self.source, re.DOTALL)
        self.assertIsNotNone(centroid)
        # -1 where a band holds no movable mass at all, which is a band of
        # solid rock and not a band whose centroid is coordinate zero.
        self.assertIn('-1L', centroid.group(0))

    def test_each_band_carries_quantities_not_only_a_digest(self):
        """A digest says a band differs; it cannot say by how much or where.

        A measured one-sided release of 1577 kg into 390 cells stayed
        unlocalised for exactly this reason: by the time it began, all sixteen
        band digests already differed in their last bits, so the digests could
        not separate the event from the noise. Per-band mass, temperature and
        occupancy can.
        """
        for field in ('["bandMass"]', '["bandTemperature"]', '["bandOccupied"]'):
            self.assertIn(field, self.source)

    def test_each_band_carries_an_element_reading_no_float_can_move(self):
        """Every other quantity in this probe is mass, temperature or a count.

        The band digest does mix `Grid.ElementIdx`, but it mixes the exact
        float bits of mass and temperature alongside it, so it differs on any
        last-bit mass difference and can never say that two peers' elements
        agree. Two peers could differ on thousands of cells' elements and every
        aggregate this project reports would be identical, provided the mass
        and the occupancy matched -- which is exactly the shape of the first
        divergence ever recorded here, cell 144483 holding Oxygen against
        ContaminatedOxygen, a relabel that moves no mass at all.

        So the element digest is its own accumulator over the element indices
        alone.
        """
        code = uncommented(self.source)
        self.assertIn('bandElement[band] = FnvOffsetBasis', code)
        mix = re.search(r'Mix\(ref bandElement\[band\][^;]*;', code)
        self.assertIsNotNone(mix)
        for forbidden in ('SingleToInt32Bits', 'Mass', 'Temperature',
                          'Grid.Solid'):
            self.assertNotIn(forbidden, mix.group(0))
        for field in ('["digest"]', '["vacuum"]', '["solid"]', '["liquid"]',
                      '["gas"]', '["unresolved"]', '["mirrorSkew"]',
                      '["mirrorSkewCells"]'):
            self.assertIn(field, self.source)

    def test_the_element_reading_is_taken_before_the_mass_branch(self):
        """A relabelled vacuum cell carries no mass and is the case at issue."""
        code = uncommented(self.source)
        walk = code.index('for (int cell = 0; cell < cells; cell++)')
        mass = code.index('if (mass <= 0f) continue;', walk)
        for taken in ('Mix(ref bandElement[band]', 'bandPhase[band * PhaseCount',
                      'bandSkew[band]++'):
            self.assertLess(walk, code.index(taken, walk))
            self.assertLess(code.index(taken, walk), mass)
        # And the block between them reads the per-element phase table rather
        # than a mass-derived buffer. Grid.Solid there compiles, counts every
        # cell, keeps the five buckets summing, and answers a question about
        # element identity with the contents of something else.
        block = code[code.index('int elementIdx = Grid.ElementIdx[cell];', walk):mass]
        self.assertIn('phases[elementIdx]', block)
        for forbidden in ('Grid.Solid', 'Grid.Mass'):
            self.assertNotIn(forbidden, block)

    def test_the_phase_counts_come_from_the_element_not_from_the_grid(self):
        """Grid.Solid is a second buffer; counting from it folds the element
        reading back into the one it is meant to be independent of."""
        phases = re.search(
            r'private static byte\[\] ElementPhases\(.*?\n        \}',
            uncommented(self.source), re.DOTALL)
        self.assertIsNotNone(phases)
        self.assertNotIn('Grid.', phases.group(0))
        for asked in ('IsVacuum', 'IsSolid', 'IsLiquid', 'IsGas'):
            self.assertIn(asked, phases.group(0))
        # Vacuum is an identity rather than a state, and asking in the other
        # order files every empty cell in the world as gas.
        self.assertLess(phases.group(0).index('IsVacuum'),
                        phases.group(0).index('IsGas'))

    def test_the_managed_mirror_is_checked_against_the_sim_buffer(self):
        """Grid.Element had one reader in the whole chain and no cross-check.

        Every other reader here -- this probe, the solid write trace, the
        world-grid snapshot port -- reads the raw Grid.ElementIdx buffer. If
        the mirror is stale, every element mismatch this project has ever
        reported is an instrument artifact.
        """
        code = uncommented(self.source)
        self.assertIn('Element[] mirror = Grid.Element;', code)
        self.assertIn('ElementLoader.elements', code)
        # FinaliseElementsTable skips a null entry rather than removing it, so
        # an in-range index can hand back nothing and a bounds check alone is
        # not a guard.
        at = re.search(r'private static Element ElementAt\(.*?\n        \}',
                       code, re.DOTALL)
        self.assertIsNotNone(at)
        self.assertIn('elementIdx >= loaded.Count', at.group(0))
        self.assertIn('elementIdx < 0', at.group(0))
        # Compared by id: a duplicate instance carrying the same id is not the
        # divergence this is looking for, and reporting it as one would bury
        # the divergence that is.
        same = re.search(r'private static bool SameElement\(.*?;', code,
                         re.DOTALL)
        self.assertIsNotNone(same)
        self.assertIn('held.id == declared.id', same.group(0))

    def test_it_digests_the_exact_float_bits(self):
        """Rounded values would hide the last-bits loss this exists to find."""
        for field in ('Grid.Mass[cell]', 'Grid.Temperature[cell]',
                      'Grid.ElementIdx[cell]', 'Grid.WorldIdx[cell]',
                      'Grid.DiseaseIdx[cell]', 'Grid.DiseaseCount[cell]'):
            self.assertIn(field, self.source)
        for value in ('mass', 'temperature'):
            self.assertIn(
                f'Mix(ref bands[band], (uint)BitConverter.SingleToInt32Bits({value}));',
                uncommented(self.source))

    def test_nothing_on_the_canonical_path_calls_it(self):
        """Comments are stripped first: naming the probe is not calling it.

        A previous contract test in this repository matched a doc comment that
        quoted the very identifier it was asserting absent, and passed while the
        code said the opposite.
        """
        root = GRID_PROBE.parents[2]
        callers = []
        for path in root.rglob('*.cs'):
            if path == GRID_PROBE:
                continue
            code = uncommented(path.read_text())
            if 'AgentGridDigestProbe' in code:
                callers.append(path)
        # Two, and the second one is not a path. The watch calls the probe
        # inside the canonical seal; the census calls it from the control
        # query's own read, which runs from DebugMenu.Update when a request
        # file arrives and never from a simulation tick. So the assertion is
        # sharpened rather than loosened: the census may name the probe, but
        # only inside Read.
        self.assertEqual(
            ['AgentCellSampleWatch.cs', 'AgentGridCellCensus.cs'],
            sorted(p.name for p in callers))
        census = uncommented((GRID_PROBE.parent / 'AgentGridCellCensus.cs').read_text())
        read = re.search(
            r'internal static AgentControlResponse Read\(.*?\n        \}',
            census, re.DOTALL).group(0)
        self.assertEqual(census.count('AgentGridDigestProbe.Capture'),
                         read.count('AgentGridDigestProbe.Capture'))


class NavigatorBehaviourContract(unittest.TestCase):
    """A cell says two peers disagree; it does not say at which step.

    The row carries what the navigator chose alongside where it ended up, so a
    single reading separates "picked different work" from "picked the same work
    in a different order" from "agreed and moved differently".
    """

    def setUp(self):
        self.source = WATCH.read_text()

    def test_the_row_carries_choice_as_well_as_position(self):
        body = re.search(r'private static string DescribeBehaviour\(.*?\n        \}',
                         self.source, re.DOTALL)
        self.assertIsNotNone(body)
        for evidence in ('IsMoving()', 'CurrentNavType', 'GetCurrentChore()',
                         'chore.id', 'Amounts.Calories'):
            self.assertIn(evidence, body.group(0))

    def test_the_row_is_appended_not_substituted(self):
        """Prefab, world and cell stay: a swapped binding must remain visible."""
        row = re.search(r'rows\.Add\((.*?)\);', self.source, re.DOTALL)
        self.assertIsNotNone(row)
        for kept in ('PrefabTag', 'Grid.WorldIdx[cell]', '"|" + cell'):
            self.assertIn(kept, row.group(1))
        self.assertIn('DescribeBehaviour(navigator)', row.group(1))


class JoinPointMarkerContract(unittest.TestCase):
    """The seal has to say which join point, if any, this peer has executed.

    The acceptance criterion for the canonical join point is falsifiable and
    exact: after a simultaneous reload, every navigator's dwell field must come
    back byte-identical on both peers, not merely closer. "After" is only
    meaningful against a marker -- without one there is no way to say which
    paired seal is the first one that should be equal, and a run that cannot
    report its own verdict costs the same ten minutes as one that can.
    """

    def setUp(self):
        self.source = WATCH.read_text()
        self.code = uncommented(self.source)

    def test_the_envelope_carries_the_last_executed_join_point_tick(self):
        self.assertIn('"joinPointTick"', self.source)
        self.assertIn('CanonicalJoinPointObservation', self.code)
        self.assertIn('.ExecutedTick(', self.code)

    def test_the_marker_is_keyed_by_the_seal_s_own_generation(self):
        """A mark from a previous session must read as 0, not as this one.

        Session state in a process slot is the recorded root cause of every
        second-session failure in this project. The marker cannot be reset on a
        world boundary -- it has to survive the world spawn it causes, or it is
        erased exactly when it becomes useful -- so the generation is what
        scopes it.
        """
        self.assertIn('ExecutedTick(__result.CanonicalGeneration.Value)',
                      self.code)

    def test_the_probe_only_reads_the_marker(self):
        """A Debug probe that could stamp a join point would invent evidence."""
        self.assertNotIn('NoteExecuted', self.code)
        self.assertNotIn('CanonicalJoinPointObservation.Reset', self.code)


BUFFER = WATCH.parent / 'AgentCellSampleBuffer.cs'


class ResponseBudgetContract(unittest.TestCase):
    """The response has to fit, or the reading is not taken at all.

    The control CLI refuses a response above 1 MiB whole, so an oversized
    capture costs every sample rather than the sample that overran. This
    surface has crossed that ceiling twice -- once from a duplicated
    session-start block, and once measured at 1,439,773 bytes against
    1,048,576 with nothing duplicated. The projection that keeps it under is
    pinned in the headless suite; what is pinned here is the two trims that
    bought the room.
    """

    def setUp(self):
        self.watch = WATCH.read_text()
        self.buffer = BUFFER.read_text()

    def test_the_sample_ring_is_the_term_the_response_is_dominated_by(self):
        # Every retained sample carries the whole per-tick census, so the ring
        # is a response budget rather than a taste.
        self.assertIn('private const int Capacity = 128;', self.buffer)

    def test_span_is_bought_back_with_cadence_not_with_retention(self):
        """Halving the ring costs span at a fixed cadence, and nothing else.

        The acceptance reading is one paired sample at the join point and the
        ring keeps the newest samples, so that reading is untouched. A capture
        that needs hours of coverage raises intervalTicks instead -- trading
        resolution for span, which the retention budget cannot do.
        """
        self.assertIn('MaximumSampleIntervalTicks = 600', self.watch)

    def test_the_response_carries_the_samples_and_not_the_snapshots(self):
        read = re.search(r'internal static AgentControlResponse Read\(.*?\n            \}\);',
                         self.watch, re.DOTALL)
        self.assertIsNotNone(read)
        for field in ('cells', 'error', 'count', 'samples', 'sessionStart'):
            self.assertIn('["' + field + '"]', read.group(0))
        # The one part of the capture bounded by no declared constant. It is
        # still recorded inside this same seal; only the read moved.
        self.assertNotIn('bucketSnapshots', read.group(0))
        self.assertIn('AgentBucketLayoutQuery.RecordCanonicalSnapshot(', self.watch)


DWELL = (ROOT / 'ONI_Together/Multiplayer/GameBridge/Native/Simulation/'
         'CanonicalStateDwell.cs')


class DwellStampOriginContract(unittest.TestCase):
    """Dwell differing is not yet an attribution of why.

    A record stamped at state entry -- from the postfix on
    StateMachine.BaseTransition.Register -- holds the same canonical instant on
    both peers by construction, so after a join point its dwell must agree
    exactly. A record stamped lazily holds whenever something first asked, and
    nothing makes two peers ask at the same canonical instant. Counting the two
    per navigator is what turns "20 of 35 still differ" into a statement about
    which population they are in.
    """

    def setUp(self):
        self.watch = WATCH.read_text()
        self.dwell = DWELL.read_text()
        self.code = uncommented(self.dwell)

    def test_every_stamp_records_how_it_was_taken(self):
        self.assertIn('internal enum CanonicalDwellStamp', self.code)
        for origin in ('None', 'Entry', 'Lazy'):
            self.assertIn(origin, self.code)
        # Entry only from the Register postfix; every read-taken stamp lazy.
        entered = re.search(r'internal static void Enter\(.*?\n        \}',
                            self.dwell, re.DOTALL).group(0)
        self.assertIn('record.Stamp = CanonicalDwellStamp.Entry;', entered)
        adopt = re.search(r'private static Record Adopt\(.*?\n            \};',
                          self.dwell, re.DOTALL).group(0)
        self.assertIn('Stamp = CanonicalDwellStamp.Lazy', adopt)
        # Both restamping paths in the game-facing read.
        game = re.search(r'internal static float TimeInState\(.*?\n        \}',
                         self.dwell, re.DOTALL).group(0)
        self.assertEqual(2, game.count('record.Stamp = CanonicalDwellStamp.Lazy;'))

    def test_the_diagnostic_read_reports_the_origin_without_taking_one(self):
        observe = re.search(
            r'internal static float Observe\(.*?\n        \}',
            self.dwell, re.DOTALL).group(0)
        self.assertIn('out CanonicalDwellStamp stamp', observe)
        # Still a pure read. TimeInState creates, adopts and restamps; a probe
        # calling it would advance the lazy fallback ahead of the game's next
        # read, on whichever peer happened to have sampling armed.
        self.assertIn('Records.TryGetValue(smi, out Record record)', observe)
        self.assertNotIn('Records.GetValue', observe)
        self.assertNotRegex(observe, r'record\.(?:EnteredAt|State|AwaitingState|Stamp)\s*=(?!=)')

    def test_the_census_row_counts_both_origins_per_navigator(self):
        body = re.search(r'private static string DescribeDwell\(.*?\n        \}',
                         self.watch, re.DOTALL).group(0)
        self.assertIn('out CanonicalDwellStamp stamp', body)
        self.assertIn('CanonicalDwellStamp.Entry', body)
        self.assertIn('CanonicalDwellStamp.Lazy', body)
        self.assertIn('+ "/" + entered + "e" + lazy + "l"', body)
        # One lookup, not two: this walk runs inside the canonical tick's
        # critical path, once per state machine instance of every navigator.
        self.assertEqual(1, body.count('CanonicalStateDwell.'))


CENSUS = WATCH.parent / 'AgentGridCellCensus.cs'


class GridCellCensusContract(unittest.TestCase):
    """The band totals cannot go further; the named cells can.

    Band 12 of 16 differs by a flat 102.20 kg -- median over 37 paired seals,
    1.3 kg of drift across all of them -- with the band's occupied-cell count
    equal on both peers. The same cells are occupied and their masses sum to a
    constant apart, which is either a handful of cells differing by a lot or
    every cell differing by a little. Those are different defects with
    different repairs, and a band total reads identically in both cases.

    A single peer cannot diff; it can only report. So the census reports each
    band's movable mass, how many cells hold it, how many of those are heavy
    enough to be liquid rather than gas, and the eight heaviest named with
    element, mass and temperature -- and two peers' reports diff to either
    "these three cells differ by 34 kg each" or "the difference is spread
    below the eight heaviest".
    """

    def setUp(self):
        self.source = CENSUS.read_text()
        self.code = uncommented(self.source)

    def test_it_is_debug_only_and_lives_with_the_other_probes(self):
        self.assertTrue(self.source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(self.source.rstrip().endswith('#endif'))
        self.assertIn('namespace ONI_Together.DebugTools.AgentControl',
                      self.source)

    def test_it_is_read_on_its_own_query_not_on_the_sample_response(self):
        """5 KB a seal against 5,422 bytes of headroom paid 128 times over.

        The sample response is projected from its declared constants at 912,082
        bytes against a 1 MiB cap with a 128 KiB reserve. The CLI refuses an
        oversized response whole, so a payload that does not fit there costs
        the acceptance reading rather than costing itself.
        """
        queries = QUERIES.read_text()
        self.assertGreaterEqual(queries.count('"grid_cells"'), 2)
        self.assertIn('AgentGridCellCensus.Read(request, args)', queries)
        read = re.search(
            r'internal static AgentControlResponse Read\(.*?\n            \}\);',
            WATCH.read_text(), re.DOTALL)
        self.assertIsNotNone(read)
        self.assertNotIn('AgentGridCellCensus', read.group(0))

    def test_the_row_budget_is_canonical_and_not_a_per_process_count(self):
        """Found three times in this probe, each time emptying one peer.

        A host that armed sampling before the join point spends a per-process
        budget on seals the joiner never took, and every paired comparison then
        comes back full on one side and empty on the other.
        """
        self.assertIn('CanonicalSealDistance.RowRank(', self.code)
        self.assertIn('CanonicalSealDistance.Of(', self.code)
        self.assertNotIn('_captures', self.code)
        respend = re.search(r'private static void RespendRowBudget\(.*?\n        \}',
                            self.source, re.DOTALL)
        self.assertIsNotNone(respend)
        # Re-spent, not decided once at capture: the anchor moves when a join
        # point lands and the seals worth the rows move with it.
        self.assertIn('band["top"] = null', respend.group(0))
        self.assertIn('CensusRowLimit', respend.group(0))
        # Ranked, not indexed. A retained-set index is a per-process quantity
        # wearing a canonical name: two peers that armed sampling at different
        # ticks hold different sets, so the same seal ranks differently.
        self.assertIn('Rank(anchor,', respend.group(0))
        self.assertNotIn('IndexOf(', respend.group(0))
        record = re.search(r'internal static void Record\(.*?\n        \}',
                           self.source, re.DOTALL).group(0)
        self.assertLess(record.index('DropSealsBeforeAnchor(anchor);'),
                        record.index('Rank(anchor, tick)'))

    def test_the_response_answers_for_its_own_size(self):
        """A refused response costs the whole reading, not the part over."""
        self.assertIn('CensusResponseBudgetBytes', self.source)
        self.assertIn('Encoding.UTF8.GetByteCount', self.source)
        self.assertIn('["dropped"] = dropped', self.source)

    # Direct Grid references are checked by the Roslyn-based census regression.
    # A text search also matches API names in diagnostic strings and misses the
    # distinction between a literal and executable string interpolation.


class NamedCellSelectionContract(unittest.TestCase):
    """Two peers with equal grids must report equal rows.

    Otherwise an offline diff reads a difference that is not in the world: the
    same eight cells in a different order, or a different eight out of a set of
    equal masses, purely from the order the two tables were evicted in.
    """

    def setUp(self):
        self.source = GRID_PROBE.read_text()
        self.code = uncommented(self.source)

    def test_the_selection_is_over_movable_mass_only(self):
        """A band's mass is dominated by rock, which the sim does not move.

        Top-eight taken over everything is eight rock cells at about 1800 kg on
        both peers, every time, and says nothing about the liquid the residue
        is in.
        """
        offer = re.search(r'Offer\(topCell, topMass, topKept, topWeakest, band, cell, mass\);',
                          self.code)
        self.assertIsNotNone(offer)
        solid = self.code.index('if (!Grid.Solid[cell])')
        self.assertLess(solid, self.code.index(
            'Offer(topCell, topMass, topKept, topWeakest, band, cell, mass);'))

    def test_ties_resolve_by_cell_so_the_order_is_total(self):
        order = re.search(r'private static void Order\(.*?\n        \}',
                          self.source, re.DOTALL).group(0)
        self.assertIn('cells[slot + index] < cells[slot + best]', order)
        weakest = re.search(r'private static int Weakest\(.*?\n        \}',
                            self.source, re.DOTALL).group(0)
        # <= rather than <: the table fills in ascending cell order, so
        # evicting the later of two equal masses keeps the lower cell index.
        self.assertIn('<= masses[slot + weakest]', weakest)

    def test_the_row_is_integers_so_no_culture_decides_the_separator(self):
        named = re.search(r'private static JObject Named\(.*?\n        \}',
                          self.source, re.DOTALL).group(0)
        self.assertIn('Row(topCell[slot + rank], topMass[slot + rank])', named)
        self.assertNotIn('ToString("F', named)
        for reported in ('band', 'fluidMass', 'fluidCells', 'heavyCells',
                         'solidMass', 'solidCells', 'elements', 'top'):
            self.assertIn('["' + reported + '"]', named)
        # One spelling of a row, because the seal's heaviest cells and the
        # band solid dump are diffed against each other and two formats are
        # two instruments.
        row = re.search(r'private static string Row\(.*?;',
                        self.source, re.DOTALL).group(0)
        self.assertIn('Milli(mass)', row)
        self.assertIn('Milli(Grid.Temperature[cell])', row)
        self.assertIn('Grid.ElementIdx[cell]', row)
        self.assertNotIn('ToString("F', row)

    def test_the_skew_rows_survive_the_row_budget(self):
        """A skew twenty seals into a capture is the whole finding.

        The heaviest-cell rows are stripped from every seal outside the row
        budget, because eight rows a band is the bulk of the payload and the
        totals are what is worth having over a span. The element block is not:
        it is bounded by two declared constants -- five counts and four named
        cells a band -- and a skew that first appears late would otherwise be
        reported as a number with nowhere to go.
        """
        census = uncommented(CENSUS.read_text())
        respend = re.search(
            r'private static void RespendRowBudget\(.*?\n        \}',
            census, re.DOTALL)
        self.assertIsNotNone(respend)
        self.assertIn('band["top"] = null', respend.group(0))
        self.assertNotIn('elements', respend.group(0))

    def test_the_census_costs_no_second_walk_of_the_world(self):
        """A per-frame whole-scene scan once cost this mod 33 fps.

        The probe already walks every cell inside the canonical tick. The rows
        are selected during that walk -- one float compare for a cell that does
        not make its band's table -- and built once per band afterwards.
        """
        capture = re.search(r'internal static JObject Capture\(JArray bandCells\).*?\n        \}',
                            self.source, re.DOTALL).group(0)
        self.assertEqual(1, capture.count('for (int cell = 0; cell < cells; cell++)'))
        self.assertLess(capture.index('for (int cell = 0; cell < cells; cell++)'),
                        capture.index('for (int band = 0; band < Bands; band++)',
                                      capture.index('for (int cell = 0;')))
        offer = re.search(r'private static void Offer\(.*?\n        \}',
                          self.source, re.DOTALL).group(0)
        self.assertNotIn('Order(', offer)
