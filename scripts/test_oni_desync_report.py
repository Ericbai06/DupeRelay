import gzip
import json
from pathlib import Path
import struct

import pytest

from .oni_desync_report import compare_runs, FIELDS


def peer(root, frames=None, **changes):
    root.mkdir()
    if frames is None:
        frames = [{'canonicalGeneration': 1, 'tick': 10, 'phase': 'PostExecution', 'ordinal': 0,
                   'sequence': 10, 'width': 2, 'height': 2, 'gridFile': 'grid.bin.gz'}]
    raw = b''.join(struct.pack('<' + fmt, 0) * 4 for _, fmt, _ in FIELDS)
    for frame in frames:
        name = frame['gridFile']
        if '..' not in name and not Path(name).is_absolute():
            with gzip.open(root / name, 'wb') as output:
                output.write(raw)
    manifest = {'schemaVersion': 1, 'runId': 'shared', 'frames': frames,
                'coverage': {'complete': True, 'fullGrid': True, 'intervalTicks': 1},
                'identity': {'modSha256': 'mod', 'gameSha256': 'game', 'firstpassSha256': 'firstpass'}, 'errors': [], 'dropped': {'frames': 0, 'bytes': 0, 'errors': 0}}
    manifest.update(changes)
    (root / 'manifest.json').write_text(json.dumps(manifest))
    return root


def run(tmp_path, host_changes=None, client_changes=None):
    a = peer(tmp_path / 'host', **(host_changes or {}))
    b = peer(tmp_path / 'client', **(client_changes or {}))
    return a, b, tmp_path / 'out'


def mutate(path, offset, raw):
    with gzip.open(path, 'rb') as source:
        data = bytearray(source.read())
    data[offset:offset + len(raw)] = raw
    with gzip.open(path, 'wb') as target:
        target.write(data)


def test_equal_captured_evidence(tmp_path):
    report = compare_runs(*run(tmp_path))
    assert report['status'] == 'no_divergence_observed'
    assert report['complete']


def test_all_fields_multiple_cells_raw_signed_zero_and_nan(tmp_path):
    a, b, out = run(tmp_path)
    grid = b / 'grid.bin.gz'
    mutate(grid, 0, struct.pack('<H', 4))
    mutate(grid, 8 + 4, struct.pack('<I', 0x80000000))
    mutate(grid, 24 + 8, struct.pack('<I', 0x7fc00001))
    mutate(grid, 40 + 3, b'\x01')
    mutate(grid, 44 + 12, struct.pack('<i', -3))
    report = compare_runs(a, b, out)
    assert report['status'] == 'observed_divergence'
    assert report['fieldDifferenceCounts'] == dict.fromkeys([f[0] for f in FIELDS], 1)
    assert report['frames'][0]['differingCells'] == 4
    assert report['frames'][0]['samples'][1]['client']['rawBits'] == '0x80000000'
    assert report['frames'][0]['samples'][2]['client']['value'] == 'NaN'
    with gzip.open(out / 'differences.jsonl.gz', 'rt') as source:
        rows = [json.loads(line) for line in source]
    assert len(rows) == 7  # Five differences, spatial distribution, frame summary.


@pytest.mark.parametrize('changes,fragment', [
    ({'runId': 'other'}, 'runId mismatch'),
    ({'schemaVersion': 9}, 'schemaVersion'),
    ({'frames': []}, 'no common'),
    ({'errors': ['failed']}, 'collection errors'),
    ({'dropped': {'frames': 1}}, 'dropped'),
    ({'coverage': {}}, 'coverage declaration'),
])
def test_incomplete_never_green(tmp_path, changes, fragment):
    report = compare_runs(*run(tmp_path, client_changes=changes))
    assert report['status'] == 'incomplete'
    assert any(fragment in item for item in report['issues'])


@pytest.mark.parametrize('kind', ['corrupt', 'truncated', 'oversized'])
def test_invalid_gzip(tmp_path, kind):
    a, b, out = run(tmp_path)
    path = b / 'grid.bin.gz'
    if kind == 'corrupt':
        path.write_bytes(b'not gzip')
    elif kind == 'truncated':
        path.write_bytes(path.read_bytes()[:-8])
    else:
        with gzip.open(path, 'wb') as target:
            target.write(b'\0' * 61)
    report = compare_runs(a, b, out)
    assert report['status'] == 'incomplete'
    assert report['comparedFrames'] == 0


@pytest.mark.parametrize('name', ['../outside.gz', '/tmp/outside.gz'])
def test_path_escape(tmp_path, name):
    a, b, out = run(tmp_path)
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'][0]['gridFile'] = name
    (b / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, out)
    assert report['status'] == 'incomplete'
    assert any('safe relative' in issue for issue in report['issues'])


def test_symlink_escape(tmp_path):
    a, b, out = run(tmp_path)
    (b / 'grid.bin.gz').unlink()
    (b / 'grid.bin.gz').symlink_to(a / 'grid.bin.gz')
    assert compare_runs(a, b, out)['status'] == 'incomplete'


@pytest.mark.parametrize('field,value', [('canonicalGeneration', 2), ('phase', 'PreExecution'), ('ordinal', 1)])
def test_no_cross_coordinate_pairing(tmp_path, field, value):
    a, b, out = run(tmp_path)
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'][0][field] = value
    (b / 'manifest.json').write_text(json.dumps(manifest))
    assert compare_runs(a, b, out)['comparedFrames'] == 0


def test_duplicate_key(tmp_path):
    a, b, out = run(tmp_path)
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'] *= 2
    (b / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, out)
    assert any('duplicate' in issue for issue in report['issues'])


def test_gaps_and_time_rollback(tmp_path):
    frames = [{'canonicalGeneration': 1, 'tick': tick, 'phase': 'PostExecution', 'ordinal': 0,
               'sequence': tick, 'width': 2, 'height': 2, 'gridFile': f'{tick}.gz'} for tick in (12, 10)]
    report = compare_runs(*run(tmp_path, {'frames': frames}, {'frames': frames}))
    assert report['missingTickPhaseSlots'] == 1
    assert any('time rollback' in issue for issue in report['issues'])
    assert report['status'] == 'incomplete'


def test_wallclock_pointer_ignored_and_candidates_not_causes(tmp_path):
    a, b, out = run(tmp_path)
    for directory, pointer in ((a, 123), (b, 999)):
        manifest = json.loads((directory / 'manifest.json').read_text())
        manifest['frames'][0]['diagnostics'] = {'pointer': pointer, 'clock': pointer,
            'messages': [{'cell': 0, 'method': 'ModifyEnergy', 'pointer': pointer}]}
        (directory / 'manifest.json').write_text(json.dumps(manifest))
    assert compare_runs(a, b, out)['status'] == 'no_divergence_observed'
    mutate(b / 'grid.bin.gz', 0, struct.pack('<H', 1))
    report = compare_runs(a, b, tmp_path / 'changed')
    assert report['attribution'] == 'unknown'
    assert report['frames'][0]['candidateWriters']['host'][0]['cell'] == 0


def test_portable_message_projection_and_source_resolution(tmp_path):
    a, b, out = run(tmp_path)
    for directory, source_id, handle in ((a, 0, 42), (b, 1, 9000)):
        manifest = json.loads((directory / 'manifest.json').read_text())
        manifest['frames'][0]['diagnostics'] = {'messages': {'events': [{'cells': [0], 'method': 'Foo',
            'sourceId': source_id, 'args': {'amount': {'float32Bits': '3f800000'},
                                         'handle': {'value': handle, 'crossPeerComparable': False}}}],
            'sources': ['callerA', 'callerB'], 'dropped': 0}}
        (directory / 'manifest.json').write_text(json.dumps(manifest))
    assert compare_runs(a, b, out)['status'] == 'no_divergence_observed'
    mutate(b / 'grid.bin.gz', 0, struct.pack('<H', 1))
    report = compare_runs(a, b, tmp_path / 'changed')
    assert report['frames'][0]['candidateWriters']['client'][0]['resolvedSource'] == 'callerB'
    assert not report['frames'][0]['semanticDiagnosticDifferences']


def test_rng_is_observation_not_physical_grid_divergence(tmp_path):
    a, b, out = run(tmp_path)
    for directory, value in ((a, 'AA=='), (b, 'AB==')):
        manifest = json.loads((directory / 'manifest.json').read_text())
        manifest['frames'][0]['diagnostics'] = {'rng': {'rng/00': value}}
        (directory / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, out)
    assert report['firstObservedDivergence']
    assert report['firstPhysicalGridDivergence'] is None
    assert report['attribution'] == 'unknown'
    with gzip.open(out / 'differences.jsonl.gz', 'rt') as source:
        row = json.loads(next(source))
    assert row['diagnosticDifference']['name'] == 'rng'


def test_message_drops_invalidate_complete(tmp_path):
    a, b, out = run(tmp_path)
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'][0]['diagnostics'] = {'messages': {'events': [], 'sourceDropped': 1}}
    (b / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, out)
    assert not report['complete']
    assert any('message collection incomplete' in issue for issue in report['issues'])


def test_dimensions_mismatch(tmp_path):
    a, b, out = run(tmp_path)
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'][0]['width'] = 4
    manifest['frames'][0]['height'] = 1
    (b / 'manifest.json').write_text(json.dumps(manifest))
    assert compare_runs(a, b, out)['status'] == 'incomplete'


def test_nan_payloads_compared_by_bits(tmp_path):
    a, b, out = run(tmp_path)
    mutate(a / 'grid.bin.gz', 8, struct.pack('<I', 0x7fc00001))
    mutate(b / 'grid.bin.gz', 8, struct.pack('<I', 0x7fc00002))
    report = compare_runs(a, b, out)
    row = report['frames'][0]['samples'][0]
    assert row['host']['value'] == row['client']['value'] == 'NaN'
    assert row['host']['rawBits'] != row['client']['rawBits']


def test_all_differences_preserved_beyond_sample_limit(tmp_path, monkeypatch):
    from . import oni_desync_report
    monkeypatch.setattr(oni_desync_report, 'SAMPLE_LIMIT', 1)
    a, b, out = run(tmp_path)
    mutate(b / 'grid.bin.gz', 0, struct.pack('<HHHH', 1, 2, 3, 4))
    report = compare_runs(a, b, out)
    assert len(report['frames'][0]['samples']) == 1
    assert report['fieldDifferenceCounts']['elementIdx'] == 4
    with gzip.open(out / 'differences.jsonl.gz', 'rt') as source:
        assert sum('field' in json.loads(line) for line in source) == 4


def test_declared_phase_coverage_checked(tmp_path):
    report = compare_runs(*run(tmp_path, client_changes={
        'coverage': {'complete': True, 'phases': ['PreExecution', 'PostExecution']}}))
    assert report['status'] == 'incomplete'
    assert any('declared execution phase' in issue for issue in report['issues'])


def test_binary_mismatch_refused(tmp_path):
    report = compare_runs(*run(tmp_path, client_changes={'identity': {
        'modSha256': 'other', 'gameSha256': 'game', 'firstpassSha256': 'firstpass'}}))
    assert report['status'] == 'incomplete'
    assert report['comparedFrames'] == 0


def test_duplicate_json_keys_rejected(tmp_path):
    a, b, out = run(tmp_path)
    (b / 'manifest.json').write_text('{"schemaVersion":1,"schemaVersion":1}')
    report = compare_runs(a, b, out)
    assert any('duplicate JSON key' in issue for issue in report['issues'])


def test_minion_order_and_wallclock_not_compared(tmp_path):
    a, b, out = run(tmp_path)
    for directory, start in ((a, 100), (b, 500)):
        manifest = json.loads((directory / 'manifest.json').read_text())
        manifest['frames'][0]['diagnostics'] = {'state': {'minions': [
            {'instanceId': 12, 'cell': 0, 'breathing': {'hasAir': True, 'timer': {'isStarted': True, 'startTime': start, 'clockDomain': 'unity'}}},
            {'instanceId': 13, 'cell': 1}]}}
        if directory == b:
            manifest['frames'][0]['diagnostics']['state']['minions'].reverse()
        (directory / 'manifest.json').write_text(json.dumps(manifest))
    assert compare_runs(a, b, out)['status'] == 'no_divergence_observed'
    manifest['frames'][0]['diagnostics']['state']['minions'][1]['breathing']['hasAir'] = False
    (b / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, tmp_path / 'changed')
    assert report['frames'][0]['semanticDiagnosticDifferences'] == ['state.minions']
    assert report['firstPhysicalGridDivergence'] is None


def sequence_frames(ticks):
    return [{'canonicalGeneration': 1, 'tick': tick, 'phase': 'PostExecution', 'ordinal': 0,
             'sequence': tick, 'captureIndex': index, 'width': 2, 'height': 2,
             'gridFile': f'{tick}.gz'} for index, tick in enumerate(ticks)]


def test_shared_interval_excludes_host_only_prefix(tmp_path):
    a, b, out = run(tmp_path, {'frames': sequence_frames(range(1, 534))},
                    {'frames': sequence_frames(range(531, 534))})
    report = compare_runs(a, b, out)
    assert report['comparedFrames'] == 3
    assert report['commonGridComplete']
    assert report['unpairedFramesCount'] == 0
    assert report['outsideCommonRangeFrames']['host'] == 530
    assert not report['fullRunPaired']
    assert report['status'] == 'no_divergence_observed'


def test_shared_interval_hole_is_incomplete(tmp_path):
    a, b, out = run(tmp_path, {'frames': sequence_frames([1, 2, 3, 4])},
                    {'frames': sequence_frames([2, 4])})
    report = compare_runs(a, b, out)
    assert report['unpairedFramesCount'] == 1
    assert not report['commonGridComplete']


def delta_peer(root, length=4):
    frames = sequence_frames(range(10, 10 + length))
    root = peer(root, frames=frames)
    previous = bytes(60)
    for index, frame in enumerate(frames):
        raw = bytearray(60)
        raw[0] = index
        if index == 0:
            frame['gridEncoding'] = 'full-gzip'
            frame['baseGridFile'] = None
            payload = raw
        else:
            frame['gridEncoding'] = 'xor-gzip'
            frame['baseGridFile'] = frames[index - 1]['gridFile']
            payload = bytes(a ^ b for a, b in zip(raw, previous))
        with gzip.open(root / frame['gridFile'], 'wb') as output:
            output.write(payload)
        previous = raw
    manifest = json.loads((root / 'manifest.json').read_text())
    manifest['frames'] = frames
    (root / 'manifest.json').write_text(json.dumps(manifest))
    return root


def test_delta_reconstruction_matches_full_frames_and_bounded_cache(tmp_path):
    from .oni_desync_report import _GridReader, _load
    host = delta_peer(tmp_path / 'host', 32)
    _, frames, _ = _load(host)
    reader = _GridReader(host, frames, cache_bytes=120)
    for index, frame in enumerate(frames.values()):
        assert reader.read(frame)[0] == index
        assert reader.bytes <= 120
        assert len(reader.cache) <= 2
    assert reader.read(list(frames.values())[-1])[0] == 31
    # Decode last directly from keyframe with no room to retain even one frame.
    assert _GridReader(host, frames, cache_bytes=0).read(list(frames.values())[-1])[0] == 31
    client = peer(tmp_path / 'client', frames=sequence_frames(range(10, 42)))
    for index, frame in enumerate(frames.values()):
        mutate(client / frame['gridFile'], 0, bytes([index]))
    report = compare_runs(host, client, tmp_path / 'out')
    assert report['status'] == 'no_divergence_observed'
    mutate(client / '41.gz', 0, b'\xff')
    report = compare_runs(host, client, tmp_path / 'changed')
    assert report['firstPhysicalGridDivergence']['tick'] == 41
    assert report['firstPhysicalEvidence']['samples'][0]['host']['value'] == 31


def test_physical_last_equal_is_independent_of_earlier_diagnostic_difference(tmp_path):
    frames = sequence_frames([10, 11])
    a = peer(tmp_path / 'host', frames=frames)
    b = peer(tmp_path / 'client', frames=frames)
    initial = json.loads((a / 'manifest.json').read_text())
    initial['frames'][0]['diagnostics'] = {'rng': {'rng/00': 'baseline'}}
    (a / 'manifest.json').write_text(json.dumps(initial))
    manifest = json.loads((b / 'manifest.json').read_text())
    manifest['frames'][0]['diagnostics'] = {'rng': {'rng/00': 'different'}}
    (b / 'manifest.json').write_text(json.dumps(manifest))
    mutate(b / '11.gz', 0, struct.pack('<H', 1))
    report = compare_runs(a, b, tmp_path / 'out')
    assert report['firstObservedDivergence']['tick'] == 10
    assert report['firstPhysicalGridDivergence']['tick'] == 11
    assert report['lastEqualGridBeforeFirstPhysicalDivergence']['tick'] == 10
    assert report['firstPhysicalEvidence']['lastEqualPhysicalGrid']['tick'] == 10


def test_existing_report_is_not_overwritten(tmp_path):
    a, b, out = run(tmp_path)
    compare_runs(a, b, out)
    original = (out / 'report.json').read_bytes()
    with pytest.raises(FileExistsError):
        compare_runs(a, b, out)
    assert (out / 'report.json').read_bytes() == original


def test_truncated_diagnostic_is_a_gap_not_a_game_difference(tmp_path):
    a, b, out = run(tmp_path)
    for directory, count, truncated in ((a, 4, False), (b, 2, True)):
        manifest = json.loads((directory / 'manifest.json').read_text())
        manifest['frames'][0]['diagnostics'] = {'state': {'bucketOrder': {
            'buckets': [{'bucket': 'test', 'count': count, 'entries': ['1'] * count}],
            'truncated': truncated}}}
        (directory / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(a, b, out)
    assert report['status'] == 'incomplete'
    assert report['firstObservedDivergence'] is None
    assert report['incompleteDiagnosticComparisons']['state.bucketOrder'] == 1


@pytest.mark.parametrize('problem', ['missing', 'future', 'cycle', 'dimensions', 'escape', 'encoding'])
def test_delta_bad_base_refused(tmp_path, problem):
    host = delta_peer(tmp_path / 'host')
    client = delta_peer(tmp_path / 'client')
    manifest = json.loads((client / 'manifest.json').read_text())
    frame = manifest['frames'][1]
    if problem == 'missing':
        frame['baseGridFile'] = 'missing.gz'
    elif problem == 'future':
        frame['baseGridFile'] = manifest['frames'][2]['gridFile']
    elif problem == 'cycle':
        frame['baseGridFile'] = frame['gridFile']
    elif problem == 'dimensions':
        frame['width'], frame['height'] = 4, 1
    elif problem == 'escape':
        frame['baseGridFile'] = '../host/10.gz'
    else:
        frame['gridEncoding'] = 'full-gzip'
    (client / 'manifest.json').write_text(json.dumps(manifest))
    report = compare_runs(host, client, tmp_path / 'out')
    assert report['status'] == 'incomplete'
    assert report['comparedFrames'] == 0


def test_delta_chain_limit(tmp_path):
    host = delta_peer(tmp_path / 'host', 33)
    client = delta_peer(tmp_path / 'client', 33)
    report = compare_runs(host, client, tmp_path / 'out')
    assert report['status'] == 'incomplete'
    assert any('32-frame' in issue for issue in report['issues'])


def test_unknown_identity_reasons_aggregate(tmp_path):
    frames = sequence_frames([10, 11, 12])
    for frame in frames:
        frame['diagnostics'] = {'state': {'bucketOrder': {'entriesWithoutStableIdentity': 179}, 'minions': []}}
    report = compare_runs(*run(tmp_path, {'frames': frames}, {'frames': frames}))
    groups = [group for group in report['issueGroups'] if 'bucket identity unknown' in group['reason']]
    assert len(groups) == 2  # one group per peer, not six frame errors
    assert groups[0]['occurrences'] == 3
    assert groups[0]['evidenceCount'] == 537
    assert groups[0]['first']['tick'] == 10
    assert groups[0]['last']['tick'] == 12
    assert report['commonGridComplete']
    assert not report['complete']


def test_tagged_bucket_identities_are_compared_and_keep_coverage_complete(tmp_path):
    entries = [
        '119073',
        'type:BubbleManager',
        'diagnostic:3:RocketsInOrbitDiagnostic',
        'diagnostic-row:3:RocketsInOrbitDiagnostic',
    ]

    def with_bucket_order(order):
        frames = sequence_frames([10])
        frames[0]['diagnostics'] = {'state': {'bucketOrder': {
            'entriesWithoutStableIdentity': 0,
            'buckets': [{'rate': 'SIM_4000ms', 'frame': 4,
                         'dispatchOrdinal': 0, 'bucket': 'diagnostics',
                         'count': len(order), 'entries': order}],
        }, 'minions': []}}
        return {'frames': frames}

    same_root = tmp_path / 'same'
    same_root.mkdir()
    same = compare_runs(*run(same_root, with_bucket_order(entries),
                            with_bucket_order(entries)))
    assert same['complete']
    assert same['status'] == 'no_divergence_observed'

    changed_root = tmp_path / 'changed'
    changed_root.mkdir()
    changed = compare_runs(*run(changed_root, with_bucket_order(entries),
                               with_bucket_order(list(reversed(entries)))))
    assert changed['status'] == 'observed_divergence'
    assert changed['firstDiagnosticFindings']['state.bucketOrder']['tick'] == 10
