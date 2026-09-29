"""The bucket-layout probe must stay Debug-only, read-only, and complete.

It exists to settle the standing hypothesis behind the remaining cell-state
divergence: BucketGroup.AddBucket assigns `bucket.frame = nextBucketFrame` and
rotates, so a bucket's frame counts how many buckets this process registered
into that group before it. If a bucket sits at a different frame on the two
peers it is dispatched on a different sub-tick. A probe that silently skipped a
rate, or that moved a bucket while reading it, would answer that question
wrongly rather than not at all.
"""
from pathlib import Path
import re
import unittest

from scripts.oni_source_text import uncommented

ROOT = Path(__file__).resolve().parents[1] / 'ONI_Together/DebugTools'
PROBE = ROOT / 'AgentControl/AgentBucketLayoutQuery.cs'
QUERIES = ROOT / 'DebugMenu.AgentQueries.cs'

SIM_RATES = ('SIM_EVERY_TICK', 'SIM_33ms', 'SIM_200ms', 'SIM_1000ms', 'SIM_4000ms')


class BucketLayoutProbeTests(unittest.TestCase):
    def setUp(self):
        self.source = PROBE.read_text()
        self.queries = QUERIES.read_text()
        # The remarks quote the game's own `bucket.frame = nextBucketFrame`,
        # so mutation checks have to read code, not prose.
        self.code = uncommented(self.source)

    def test_probe_is_debug_only(self):
        self.assertTrue(self.source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(self.source.rstrip().endswith('#endif'))

    def test_probe_covers_every_sim_rate(self):
        rates = re.search(r'SimRates\s*=\s*\{(.*?)\};', self.source, re.DOTALL)
        self.assertIsNotNone(rates)
        for rate in SIM_RATES:
            self.assertIn('UpdateRate.' + rate, rates.group(1))
        # Render rates are deliberately absent: they do not dispatch the
        # simulation, and including them would make two peers at different
        # frame rates look divergent when nothing about the sim differs.
        self.assertNotIn('RENDER_', rates.group(1))

    def test_probe_never_mutates_the_graph_it_reads(self):
        self.assertNotRegex(
            self.code,
            r'\.(?:frame|lastUpdateTime|nextUpdateIndex|nextBucketFrame'
            r'|accumulatedTime|count|name)\s*=(?!=)')
        # Building a local list is fine; touching the graph's own collections
        # is not, and neither is patching anything to observe it.
        self.assertNotRegex(
            self.code,
            r'\b(?:AddBucket|SetData|Allocate|Free)\s*\(')
        self.assertNotRegex(
            self.code, r'\b(?:bucket|group|frames|entries)\.'
                       r'(?:Add|Remove|Clear|Update|Sort|Insert)\s*\(')
        # No patching. The word itself is allowed now: the probe reads
        # CanonicalBucketAxis.SlotFor -- the same pure function the axis patch
        # places buckets with -- to report how many buckets are *not* on the
        # sub-tick their name hashes to, and calling that function is a read.
        # Installing a patch is what this has to refuse.
        self.assertNotRegex(self.code, r'\bnew\s+Harmony\s*\(')
        self.assertNotIn('HarmonyMethod', self.code)
        self.assertNotIn('HarmonyLib', self.code)
        self.assertNotRegex(self.code, r'\.Patch\s*\(')
        self.assertNotIn('Prefix', self.code)
        self.assertNotIn('Postfix', self.code)

    def test_probe_reports_placement_and_both_group_cursors(self):
        for field in ('rate', 'frameCount', 'nextUpdateIndex', 'nextBucketFrame',
                      'accumulatedTime', 'bucketCount', 'entryCount', 'placements'):
            self.assertIn('["' + field + '"]', self.source)
        # Placements are sorted so two peers' lists can be compared directly
        # instead of being matched up first.
        self.assertIn('placements.Sort(StringComparer.Ordinal)', self.source)
        # bucket.frame is what dispatch uses; the enclosing list index is only
        # a cross-check, and a disagreement between them has to be visible.
        self.assertIn('bucket.frame == frame', self.source)

    def test_desync_probe_uses_comparable_keys_for_non_entity_entries(self):
        # Per-world diagnostics and their UI rows are not GameObjects, so a
        # KPrefabID lookup cannot name them. Their explicit world/type keys
        # remain portable; manager types are accepted only when unique within
        # the bucket, and collisions stay visible as incomplete coverage.
        self.assertIn('data is ColonyDiagnostic diagnostic', self.code)
        self.assertIn('"diagnostic:" + diagnostic.worldID', self.code)
        self.assertIn('data is ColonyDiagnosticScreen.DiagnosticRow row', self.code)
        self.assertIn('"diagnostic-row:" + row.worldID', self.code)
        self.assertIn('EntryIdentityKind.TypeFallback', self.code)
        self.assertIn('typeCounts[candidate.RuntimeType] > 1', self.code)
        self.assertIn('"unknown:" + candidate.Value', self.code)
        self.assertIn('missingIds += unresolved', self.code)

    def test_population_is_recorded_inside_the_canonical_seal(self):
        watch = (ROOT / 'AgentControl/AgentCellSampleWatch.cs').read_text()
        # An unaligned read cannot separate a real divergence from having
        # looked a moment apart, because transient state-machine populations
        # move constantly. Both peers must sample the same simulation point.
        self.assertIn('AgentBucketLayoutQuery.CaptureCanonicalSummary()', watch)
        self.assertIn('AgentBucketLayoutQuery.RecordCanonicalSnapshot(', watch)
        self.assertIn('__result.Tick', watch)
        # Recorded from the seal, but no longer *read* from the cell_samples
        # response. A snapshot carries a line per bucket entry, so its size is
        # bounded by no declared constant, and while it rode that response no
        # arithmetic over the constants could say whether the pair fit under
        # the CLI's 1 MiB cap -- a live capture measured 1,439,773 bytes and
        # was refused whole, which costs the acceptance reading rather than
        # costing a snapshot.
        self.assertNotIn('CaptureCanonicalSnapshots()', watch)
        queries = (ROOT / 'DebugMenu.AgentQueries.cs').read_text()
        self.assertIn('"bucket_snapshots"', queries)
        self.assertIn('AgentBucketLayoutQuery.ReadCanonicalSnapshots(request)',
                      queries)
        # Arming the watch has to clear the retained snapshots, or a second
        # session in the same process reports the first session's population.
        self.assertIn('AgentBucketLayoutQuery.Reset()', watch)
        # The retained-snapshot budget is spent by canonical coordinate, not
        # by how many this process has already stored. It used to read
        # `_canonicalSnapshots.Count >= CanonicalSnapshotLimit`, and that is a
        # per-process counter: a host sampling since it opened the colony has
        # spent all eight before the joiner takes its first seal, so every
        # paired comparison of these rows came back populated on one side and
        # empty on the other -- which reads as a divergence in the probe rather
        # than in the colony.
        self.assertNotRegex(
            self.source,
            r'_canonicalSnapshots\.Count\s*>=\s*CanonicalSnapshotLimit')
        self.assertNotRegex(
            self.source,
            r'_canonicalSnapshots\.Count\s*<\s*Canonical(Placement|SlotRow|OrdinalRow)Limit')
        self.assertRegex(self.source, r'rank >= CanonicalSnapshotLimit\) return;')
        self.assertRegex(self.source, r'CanonicalSnapshotLimit\s*=\s*8\s*;')
        # The anchor is the generation's join point when it has one, because
        # that is the seal the acceptance reading is taken at and the only
        # coordinate both peers can name.
        self.assertIn('CanonicalJoinPointObservation.ExecutedTick(', self.source)
        self.assertIn('SealsRankedBefore(anchor, tick)', self.source)
        # And the budget has to be re-spendable: a join point that lands after
        # eight seals were already kept would otherwise find no room for the
        # seals it is the anchor for.
        self.assertIn('EvictBeyondBudget(anchor)', self.source)
        self.assertIn('DropSealsBeforeAnchor(anchor)', self.source)
        # The row payloads inside a snapshot have to be re-spendable too, and
        # that is what they were not: `withSlots` was decided once, at capture,
        # and nothing ever revisited it -- so the rows went to the seals each
        # process reached first rather than to the seals both peers share, and
        # every paired reading of them was empty on the host and full on the
        # client at every rate and every tick.
        self.assertIn('RespendRowBudget(anchor)', self.source)
        respend = re.search(
            r'private static void RespendRowBudget\(.*?\n        \}',
            self.source, re.DOTALL).group(0)
        for payload in ('placements', 'slots', 'screens', 'ordinals'):
            self.assertIn('retained["' + payload + '"] = null', respend)
        # Restamped, because the anchor moves and TrimToResponseBudget drops by
        # exactly this field.
        self.assertIn('retained["anchorDistance"] =', respend)

    def test_population_is_aggregated_by_name_sorted_and_digested(self):
        # Aggregated by name because a load-balanced name owns one bucket per
        # frame; sorted and digested so two peers compare as one value.
        # Keyed on name AND owning updater type: bucket names collide --
        # about ten monitors register Transition(root.satisfied) -- and a
        # name-only key merges unrelated owners into an unattributable number.
        self.assertIn('bucket.name + "|" + OwnerOf(bucket)', self.code)
        self.assertIn('GetGenericArguments()', self.code)
        self.assertIn('totals[key] = running + bucket.count', self.code)
        self.assertIn('lines.Sort(StringComparer.Ordinal)', self.code)
        self.assertIn('pair.Value > 0', self.code)
        self.assertIn('["digest"]', self.source)

    def test_probe_is_registered_as_a_query(self):
        self.assertIn('"bucket_layout"', self.queries)
        self.assertIn('"bucket_layout" => AgentBucketLayoutQuery.Execute(request)',
                      self.queries)
        # Queries reject parameters wholesale, so this one takes none.
        self.assertIn('does not accept parameters', self.queries)


if __name__ == '__main__':
    unittest.main()


class AlignedPlacementContract(unittest.TestCase):
    """Placements have to be compared at the same simulation point.

    The unaligned query already reports them, and it already shows them
    differing -- but the two peers claim a query at different instants, so that
    reading cannot separate a real divergence from having looked a moment apart.
    The canonical snapshot can, and it is the only one of the two whose
    disagreement is evidence.
    """

    def setUp(self):
        self.source = PROBE.read_text()

    def test_the_canonical_snapshot_records_placements(self):
        body = re.search(
            r'internal static void RecordCanonicalSnapshot\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(body)
        self.assertIn('Placements(rate, occupiedOnly: true)', body.group(0))
        self.assertIn('["placements"]', body.group(0))

    def test_query_and_snapshot_share_one_placement_walk(self):
        """Two copies of the walk would let the aligned one drift silently."""
        self.assertEqual(1, self.source.count(
            'private static IReadOnlyList<string> Placements('))
        self.assertEqual(2, self.source.count('Placements(rate,'))
        self.assertEqual(1, self.source.count('bucket.name + "@" + bucket.frame'))


class IntraBucketOrdinalContract(unittest.TestCase):
    """The slot digest says nothing about the order inside a bucket.

    UpdateBucketWithUpdater<T>.Update walks entries.GetDataList() by index, and
    that list is a KCompactedVector whose Free is a swap-remove -- so a bucket's
    order is a function of its whole add/remove history. A host that simulated
    into the colony and a peer that loaded it hold the same entries in different
    positions, and every updater in one bucket that touches shared state in the
    same sub-tick resolves in that order. Collapsing to one bucket per name did
    not create this; it concentrated it.

    This is the only reading that can tell "the join point re-synchronised
    update order" from "the join point happened to help".
    """

    def setUp(self):
        self.source = PROBE.read_text()
        self.code = uncommented(self.source)

    def test_every_seal_carries_an_ordinal_digest(self):
        summary = re.search(
            r'internal static JArray CaptureCanonicalSummary\(\).*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(summary)
        self.assertIn('["ordinalDigest"]', summary.group(0))
        self.assertIn('Digest(Ordinals(rate))', summary.group(0))

    # Actual block ordering and within-bucket permutations are exercised by
    # BucketObservationIdentityRegressionTests against production methods.

    def test_the_identity_is_the_serialized_entity_id_where_it_reaches_one(self):
        """KPrefabID.InstanceID is [Serialize]d, so it is the same number on
        both peers; a Unity instance id never would be."""
        body = re.search(
            r'private static EntryIdentity IdentityOf\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(body)
        self.assertIn('KPrefabID', body.group(0))
        self.assertIn('InstanceID', body.group(0))
        self.assertNotIn('GetInstanceID', body.group(0))
        self.assertIn('dataType.FullName ?? dataType.Name', body.group(0))

    def test_destroyed_queue_entries_reuse_previously_confirmed_entity_ids(self):
        # Unity objects may stay in a compacted scheduler bucket until the
        # next pending-removal drain. Their native GameObject can already be
        # gone, so the last confirmed KPrefabID must survive by managed-object
        # reference long enough to name that stale queue entry.
        self.assertIn('ConditionalWeakTable<object, EntryIdentity>', self.code)
        self.assertIn('CachedStableIdentities.TryGetValue(data, out EntryIdentity cached)', self.code)
        self.assertIn('return cached;', self.code)
        self.assertIn('RememberStableIdentity(data, prefab.InstanceID.ToString()', self.code)
        self.assertIn('CachedStableIdentities = new ConditionalWeakTable<object, EntryIdentity>()', self.code)
        self.assertIn('unknown:identity:', self.code)

    def test_the_ordinal_walk_reads_and_never_writes(self):
        walk = re.search(
            r'private static List<string> ReadOrdinals\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(walk)
        self.assertNotIn('SetValue', self.code)
        self.assertNotIn('.Invoke(vector, new', walk.group(0))
        # One unreadable bucket must not cost the whole seal its reading, and
        # it must not be silent either.
        self.assertIn('catch (Exception', walk.group(0))
        self.assertIn('error.GetType().Name', walk.group(0))

    def test_the_rows_are_bounded_and_the_digest_is_not(self):
        """A line per entry against a 1 MiB ceiling this probe has already been
        pushed through once."""
        self.assertIn('CanonicalOrdinalRowLimit = 1', self.code)
        self.assertIn('MaximumOrdinalRows', self.code)
        self.assertIn('rows.Count <= MaximumOrdinalRows', self.code)

    def test_the_reflection_is_resolved_once_per_bucket_type(self):
        """This walk runs inside the canonical tick on every seal."""
        self.assertIn('OrdinalReaders', self.code)
        self.assertIn('OrdinalReaders.TryGetValue', self.code)


class SlotDigestCoverageContract(unittest.TestCase):
    """What the slot digest covers, said in the payload rather than assumed.

    A bucket's sub-tick is `FNV-1a(bucket.name) % subTickCount`
    (CanonicalBucketAxis.SlotFor) and every group's subTickCount is a literal in
    StateMachineUpdater.Initialize -- 1, 2, 12, 60, 240 -- so the `@frame` on a
    slot row is a pure function of the row's own name. Two peers holding the
    same name cannot disagree about it, which means a differing `slotDigest`
    can only be reporting a differing bucket *name set*, never a differing
    schedule.

    And a bucket is never removed once it is made: StateMachineUpdater has no
    remove-bucket path, only BaseUpdateBucket.Remove for an entry. So the name
    set is a first-touch record since world load -- and KMonoBehaviour.Spawn
    registers every ISim* implementor, which includes AllDiagnosticsScreen and
    AllResourcesScreen (ISim4000ms, ISim1000ms) and ColonyDiagnosticScreen
    (ISim1000ms). Opening a panel once moves that peer's digest for the rest of
    the world load. A digest that reports a difference for an open panel is a
    false alarm, and this project has already been misled four times by an
    instrument that did not measure what it appeared to.
    """

    def setUp(self):
        self.source = PROBE.read_text()
        self.code = uncommented(self.source)
        self.watch = (ROOT / 'AgentControl/AgentCellSampleWatch.cs').read_text()

    def test_the_schedule_has_its_own_absolute_reading(self):
        # Not a comparison. Zero on a peer whose buckets are all on the
        # sub-tick their name hashes to, which covers names the other peer
        # never made at all.
        self.assertIn('internal static int CountMisplacedSlots()', self.code)
        self.assertIn('CanonicalBucketAxis.SlotFor(bucket.name, subTicks)',
                      self.code)
        self.assertIn('group.subTickCount', self.code)
        # Carried on every canonical seal, beside the digests it explains.
        self.assertIn(
            '["slotMisplaced"] = AgentBucketLayoutQuery.CountMisplacedSlots()',
            self.watch)
        # And per rate on the on-demand query, which is not paid once per
        # retained sample.
        self.assertIn('["slotMisplaced"] = MisplacedSlots(rate)', self.code)
        self.assertIn('["subTickCount"] = group.subTickCount', self.code)

    def test_the_presentation_rows_are_listed_not_silently_subtracted(self):
        body = re.search(
            r'private static IReadOnlyList<string> PresentationRows\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(body)
        # Same key format as the slot rows, or the reader cannot subtract one
        # set from the other.
        self.assertIn('rows.Add(SlotRow(bucket))', body.group(0))
        self.assertIn('rows.Sort(StringComparer.Ordinal)', body.group(0))
        # Carried beside the rows, never instead of them: a probe that drops
        # rows it has classified is a probe nobody can audit.
        self.assertIn('["screens"] = withSlots ? screens : null', self.code)
        self.assertIn('new JArray(PresentationRows(rate))', self.code)
        slots = re.search(
            r'private static IReadOnlyList<string> Slots\(.*?\n        \}',
            self.source, re.DOTALL).group(0)
        self.assertNotIn('IsScreenBucket', slots)

    def test_the_classification_is_read_off_the_registered_object(self):
        body = re.search(
            r'private static bool IsScreenBucket\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(body)
        # The entry is the registered object itself; the name is a string the
        # game built, and a name-shaped rule would be a guess.
        self.assertIn('IsPresentation(reader.EntryData.GetValue(entries[0]))',
                      body.group(0))
        self.assertNotIn('bucket.name.StartsWith', body.group(0))
        self.assertNotIn('Contains("Screen"', body.group(0))
        # Two facts and no judgement: a KScreen, or a type declared inside one
        # -- which is what ColonyDiagnosticScreen.DiagnosticRow is.
        rule = re.search(r'private static bool IsPresentation\(.*?\n        \}',
                         self.source, re.DOTALL).group(0)
        self.assertIn('typeof(KScreen).IsAssignableFrom(type)', rule)
        self.assertIn('typeof(KScreen).IsAssignableFrom(type.DeclaringType)',
                      rule)
        # An empty bucket answers "not listed" and that must not be memoised as
        # "not a screen" for the rest of the session.
        memoise = body.group(0).index('ScreenBuckets[bucket.name] = screen')
        for undecided in ('entries.Count == 0', 'vector == null'):
            self.assertLess(body.group(0).index(undecided), memoise)
        # Arming the watch clears it with the snapshots.
        self.assertIn('ScreenBuckets.Clear()', self.code)

    def test_one_row_format_for_every_reader(self):
        # The slot rows, the presentation rows and the ordinal keys are only
        # comparable to each other if they are literally the same string.
        self.assertEqual(1, self.code.count(
            'bucket.name + "|" + OwnerOf(bucket) + "@" + bucket.frame'))
        # Pin the consumers that need a shared identity, not the global number
        # of call sites: adding a diagnostic reader must not break this check.
        for reader in ('Slots', 'PresentationRows', 'OrdinalBucketKeys', 'CaptureForDesync'):
            body = re.search(r'(?:private|internal) static [^\n]+\b' + reader
                             + r'\(.*?\n        \}', self.code, re.DOTALL)
            self.assertIsNotNone(body, reader)
            self.assertIn('SlotRow(bucket)', body.group(0), reader)


class SnapshotResponseBudgetContract(unittest.TestCase):
    """The snapshots are the one surface here no projection can bound.

    Every other part of a capture is bounded by a declared constant -- the
    sample ring, the eight selectable cells, the sixteen grid bands, the five
    sim rates. A snapshot is not: it carries a line per updater name, a line
    per bucket, and a line per bucket *entry*, and MaximumSlotRows /
    MaximumOrdinalRows are sanity guards against an uncollapsed bucket graph
    rather than expected sizes. So this response answers for its own size at
    read time, where serialising to measure costs the canonical tick nothing.
    """

    def setUp(self):
        self.source = PROBE.read_text()
        self.code = uncommented(self.source)

    def test_the_response_is_measured_in_bytes_against_a_declared_budget(self):
        self.assertIn('SnapshotResponseBudgetBytes = 768 * 1024', self.code)
        # UTF-8, because that is what the CLI counts. A UTF-16 char count
        # would under-report exactly the rows most likely to overrun.
        self.assertIn('Encoding.UTF8.GetByteCount', self.code)

    def test_it_drops_farthest_first_and_says_how_many(self):
        body = re.search(r'private static int TrimToResponseBudget\(.*?\n        \}',
                         self.source, re.DOTALL)
        self.assertIsNotNone(body)
        # Farthest from the anchor, for the same reason the retention budget is
        # spent nearest-first: the seal at the join point is the one the
        # acceptance reading is taken at.
        self.assertIn("anchorDistance", body.group(0))
        self.assertIn('farthest.Remove()', body.group(0))
        # Never silent: a reader must be able to tell "never taken" from
        # "taken and would not fit".
        self.assertIn('["dropped"] = dropped', self.code)
        self.assertIn('["budgetBytes"] = SnapshotResponseBudgetBytes', self.code)

    def test_the_budget_is_enforced_off_the_canonical_path(self):
        """Serialising to measure must never ride the seal."""
        record = re.search(
            r'internal static void RecordCanonicalSnapshot\(.*?\n        \}',
            self.source, re.DOTALL)
        self.assertIsNotNone(record)
        self.assertNotIn('TrimToResponseBudget', record.group(0))
        self.assertNotIn('GetByteCount', record.group(0))
