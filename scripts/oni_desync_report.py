#!/usr/bin/env python3
"""Compare paired flight-recorder evidence without equating correlation with causality."""
import argparse
import ast
import re
from collections import Counter, OrderedDict
import gzip
import json
import math
from pathlib import Path
import struct
import zlib

FIELDS = (('elementIdx', 'H', 2), ('mass', 'f', 4), ('temperature', 'f', 4),
          ('diseaseIdx', 'B', 1), ('diseaseCount', 'i', 4))
MAX_GRID_BYTES = 256 * 1024 * 1024
MAX_MANIFEST_BYTES = 128 * 1024 * 1024
MAX_FRAMES = 8192
SAMPLE_LIMIT = 100
FRAME_LIMIT = 1000
PRECEDING_FRAME_LIMIT = 16
PHASES = {'PreExecution', 'PostExecution'}


def _key(frame):
    values = [frame.get(k) for k in ('canonicalGeneration', 'tick', 'phase', 'ordinal')]
    if any(type(values[i]) is not int or values[i] < 0 for i in (0, 1, 3)) or not isinstance(values[2], str):
        raise ValueError('invalid frame generation/tick/phase/ordinal')
    return tuple(values)


def _coordinate(key):
    return dict(zip(('canonicalGeneration', 'tick', 'phase', 'ordinal'), key))


def _path(directory, relative):
    if not isinstance(relative, str) or not relative or Path(relative).is_absolute() or '..' in Path(relative).parts:
        raise ValueError('gridFile must be a safe relative path')
    target = (directory / relative).resolve()
    if not target.is_relative_to(directory.resolve()):
        raise ValueError('gridFile escapes peer directory')
    return target


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('duplicate JSON key: ' + key)
        result[key] = value
    return result


def _load(directory):
    path = directory / 'manifest.json'
    with path.open('rb') as handle:
        raw = handle.read(MAX_MANIFEST_BYTES + 1)
    if len(raw) > MAX_MANIFEST_BYTES:
        raise ValueError('manifest exceeds size limit')
    manifest = json.loads(raw, object_pairs_hook=_unique_object, parse_constant=lambda value: (_ for _ in ()).throw(ValueError('non-finite JSON constant: ' + value)))
    if type(manifest.get('schemaVersion')) is not int or manifest.get('schemaVersion') != 1 or not isinstance(manifest.get('runId'), str) or not manifest['runId']:
        raise ValueError('unsupported schemaVersion or missing runId')
    frames = manifest.get('frames')
    if not isinstance(frames, list) or len(frames) > MAX_FRAMES:
        raise ValueError('frames must be an array of at most 8192 records')
    indexed, issues, last_tick, last_sequence = {}, [], {}, None
    for frame in frames:
        key = _key(frame)
        if key in indexed:
            raise ValueError(f'duplicate frame key: {key}')
        sequence = frame.get('sequence')
        if type(sequence) is not int or sequence < 0:
            raise ValueError(f'invalid sequence: {key}')
        if last_sequence is not None and sequence < last_sequence:
            issues.append(f'sequence rollback at {key}')
        last_sequence = sequence
        if key[1] < last_tick.get(key[0], -1):
            issues.append(f'time rollback at {key}')
        last_tick[key[0]] = key[1]
        for name in ('width', 'height'):
            if type(frame.get(name)) is not int or frame[name] <= 0:
                raise ValueError(f'invalid {name}: {key}')
        if frame['width'] * frame['height'] * 15 > MAX_GRID_BYTES:
            raise ValueError(f'grid exceeds decompression limit: {key}')
        _path(directory, frame.get('gridFile'))
        indexed[key] = frame
        diagnostics = frame.get('diagnostics') or {}
        if isinstance(diagnostics, dict):
            state = diagnostics.get('state')
            if isinstance(state, dict):
                buckets = state.get('bucketOrder') or {}
                coverage = state.get('coverage') or {}
                state_reasons = []
                if state.get('truncated') or buckets.get('truncated'):
                    state_reasons.append('state collection truncated')
                if buckets.get('available') is False:
                    state_reasons.append('bucket collection unavailable')
                if coverage.get('minionsWithoutStableIdentity'):
                    state_reasons.append(f"minion identity unknown count={coverage['minionsWithoutStableIdentity']}")
                for error in (state.get('errors') or []) + (buckets.get('errors') or []):
                    state_reasons.append('state collection error ' + json.dumps(error, ensure_ascii=False)[:256])
                for row in buckets.get('buckets', []):
                    if row.get('error'):
                        state_reasons.append('bucket collection error ' + str(row['error'])[:256])
                for reason in sorted(set(state_reasons)):
                    issues.append(f'{reason} at {key}')
                if buckets.get('entriesWithoutStableIdentity'):
                    issues.append(f"bucket identity unknown count={buckets['entriesWithoutStableIdentity']} at {key}")
                identities = []
                for minion in state.get('minions', []):
                    if minion.get('error') or minion.get('unavailableFields') or type(minion.get('instanceId')) is not int:
                        issues.append(f"minion state unavailable fields={minion.get('unavailableFields', [])} error={minion.get('error')} at {key}")
                    else:
                        identities.append(minion['instanceId'])
                if len(identities) != len(set(identities)):
                    issues.append(f'duplicate minion stable identity at {key}')
            messages = diagnostics.get('messages')
            if isinstance(messages, dict):
                for name in ('dropped', 'sourceDropped', 'cellCountsDropped', 'errorCount', 'errors', 'installationErrors'):
                    if messages.get(name):
                        count = len(messages[name]) if isinstance(messages[name], list) else messages[name]
                        issues.append(f'message collection incomplete {name} count={count} at {key}')
    if manifest.get('errors'):
        issues.append('recorder reports collection errors')
    dropped = manifest.get('dropped')
    if (any(dropped.values()) if isinstance(dropped, dict) else bool(dropped)):
        issues.append('recorder reports dropped evidence')
    if not manifest.get('coverage'):
        issues.append('coverage declaration missing')
    elif not isinstance(manifest['coverage'], dict) or manifest['coverage'].get('complete') is not True:
        issues.append('recorder has not declared complete coverage')
    if isinstance(manifest.get('coverage'), dict):
        if manifest['coverage'].get('fullGrid') is not True or manifest['coverage'].get('intervalTicks') != 1:
            issues.append('fullGrid=true and intervalTicks=1 required for complete execution-grid coverage')
    coverage = manifest.get('coverage')
    if isinstance(coverage, dict):
        declared_phases = set(coverage.get('phases', [])) & PHASES
        ticks = {(key[0], key[1], key[3]) for key in indexed if key[2] in PHASES}
        missing = sum((generation, tick, phase, ordinal) not in indexed
                      for generation, tick, ordinal in ticks for phase in declared_phases)
        if missing:
            issues.append(f'{missing} declared execution phase snapshots missing')
        if 'retainedFrames' in coverage and coverage['retainedFrames'] != len(indexed):
            issues.append('coverage retainedFrames disagrees with manifest')
    trailing = (manifest.get('diagnostics') or {}).get('trailingMessages')
    if isinstance(trailing, dict) and any(trailing.get(name) for name in
            ('dropped', 'sourceDropped', 'cellCountsDropped', 'errorCount', 'errors', 'installationErrors')):
        issues.append('trailing message collection incomplete')
    return manifest, indexed, issues


class _GridReader:
    """Bounded cache and iterative delta reconstruction; no recursive raw-grid stack."""
    def __init__(self, directory, frames, cache_bytes=64 * 1024 * 1024):
        self.directory, self.files = directory, {}
        self.cache, self.cache_bytes, self.bytes = OrderedDict(), cache_bytes, 0
        for frame in frames.values():
            name = frame['gridFile']
            if name in self.files:
                raise ValueError('duplicate gridFile in manifest: ' + name)
            self.files[name] = frame
        for name, frame in self.files.items():
            base = frame.get('baseGridFile')
            encoding = frame.get('gridEncoding', 'xor-gzip' if base else 'full-gzip')
            if encoding != ('xor-gzip' if base else 'full-gzip'):
                raise ValueError('gridEncoding/baseGridFile disagree: ' + name)
            if base:
                _path(directory, base)
                if base not in self.files:
                    raise ValueError('delta base is not present in same peer manifest: ' + base)
                previous = self.files[base]
                if (frame['width'], frame['height']) != (previous['width'], previous['height']):
                    raise ValueError('delta base dimensions differ: ' + name)
                if (type(frame.get('captureIndex')) is not int or type(previous.get('captureIndex')) is not int
                        or previous['captureIndex'] >= frame['captureIndex']):
                    raise ValueError('delta base captureIndex must precede dependent frame: ' + name)
            chain, seen, current = 0, set(), name
            while current:
                if current in seen:
                    raise ValueError('delta dependency cycle: ' + current)
                seen.add(current)
                chain += 1
                if chain > 32:
                    raise ValueError('delta dependency exceeds 32-frame limit: ' + name)
                current = self.files[current].get('baseGridFile')
                if current and current not in self.files:
                    raise ValueError('delta base is not present in same peer manifest: ' + current)

    def _remember(self, name, raw):
        if len(raw) > self.cache_bytes:
            return
        while self.cache and self.bytes + len(raw) > self.cache_bytes:
            _, old = self.cache.popitem(last=False)
            self.bytes -= len(old)
        self.cache[name] = raw
        self.bytes += len(raw)

    def read(self, frame):
        chain, name = [], frame['gridFile']
        while name not in self.cache:
            chain.append(name)
            base = self.files[name].get('baseGridFile')
            if not base:
                break
            name = base
        raw = self.cache.get(name)
        if raw is not None:
            self.cache.move_to_end(name)
        for name in reversed(chain):
            item = self.files[name]
            size = item['width'] * item['height'] * 15
            with gzip.open(_path(self.directory, name), 'rb') as handle:
                payload = handle.read(size + 1)
            if len(payload) != size:
                raise ValueError(f'grid length {len(payload)} differs from expected {size}: {name}')
            if item.get('baseGridFile'):
                decoded = bytearray(size)
                for offset in range(0, size, 65536):
                    count = min(65536, size - offset)
                    value = int.from_bytes(raw[offset:offset + count], 'little') ^ int.from_bytes(payload[offset:offset + count], 'little')
                    decoded[offset:offset + count] = value.to_bytes(count, 'little')
                raw = bytes(decoded)
            else:
                raw = payload
            self._remember(name, raw)
        return raw


def _value(raw, fmt):
    value = struct.unpack('<' + fmt, raw)[0]
    if isinstance(value, float) and not math.isfinite(value):
        value = 'NaN' if math.isnan(value) else ('Infinity' if value > 0 else '-Infinity')
    return {'value': value, 'rawBits': '0x' + raw[::-1].hex()}


def _portable(value):
    if isinstance(value, dict):
        if value.get('crossPeerComparable') is False:
            return {'excluded': 'process-local value'}
        return {key: _portable(item) for key, item in value.items()}
    if isinstance(value, list):
        return [_portable(item) for item in value]
    return value


def _message_batch(diagnostics):
    if not isinstance(diagnostics, dict):
        return [], []
    batch = diagnostics.get('messages', [])
    if isinstance(batch, dict):
        return batch.get('events', []), batch.get('sources', [])
    return batch if isinstance(batch, list) else [], []


def _comparable_bucket_identity(value):
    """Accept entity/diagnostic IDs and bucket-scoped unique type keys."""
    if not isinstance(value, str):
        return False
    if value.lstrip('-').isdigit():
        return True  # schema-1 numeric KPrefabID.InstanceID
    if value.startswith('type:'):
        return len(value) > len('type:')
    for prefix in ('diagnostic:', 'diagnostic-row:'):
        if not value.startswith(prefix):
            continue
        parts = value.split(':', 2)
        if len(parts) != 3 or not parts[2]:
            return False
        world_id = parts[1]
        return world_id.isdecimal() or (
            world_id.startswith('-') and world_id[1:].isdecimal())
    return False


def _semantic(diagnostics):
    # Only explicitly portable projections are compared. Raw handles, pointers,
    # local timestamps and unschematized details remain supporting evidence.
    if not isinstance(diagnostics, dict):
        return {}
    result = {key: diagnostics[key] for key in ('canonicalRandom', 'canonicalClocks', 'canonicalBucketOrder', 'rng', 'nativeStep')
              if key in diagnostics}
    if isinstance(diagnostics.get('state'), dict):
        state = diagnostics['state']
        if isinstance(state.get('bucketOrder'), dict):
            result['state.bucketOrder'] = [
                {name: row[name] for name in ('rate', 'frame', 'dispatchOrdinal', 'bucket', 'count', 'nextUpdateIndex', 'entries') if name in row}
                for row in state['bucketOrder'].get('buckets', [])]
            for bucket in result['state.bucketOrder']:
                if 'entries' in bucket:
                    bucket['entries'] = [entry if _comparable_bucket_identity(entry)
                                         else {'identityUnavailable': True} for entry in bucket['entries']]
        minions = []
        for row in state.get('minions', []):
            if type(row.get('instanceId')) is not int:
                continue
            projected = {name: row[name] for name in ('instanceId', 'cell', 'position') if name in row}
            breathing = row.get('breathing')
            if isinstance(breathing, dict):
                projected['breathing'] = {name: breathing[name] for name in ('hasAir', 'accumulatedCO2') if name in breathing}
                timer = breathing.get('timer')
                if isinstance(timer, dict) and 'isStarted' in timer:
                    projected['breathing']['timerIsStarted'] = timer['isStarted']
            navigator = row.get('navigator')
            if isinstance(navigator, dict):
                projected['navigator'] = {name: navigator[name] for name in ('navType', 'reservedCell', 'cachedCell') if name in navigator and navigator[name] is not None}
            minions.append(projected)
        result['state.minions'] = sorted(minions, key=lambda row: row['instanceId'])
    if 'messages' in diagnostics:
        events, _ = _message_batch(diagnostics)
        batch = diagnostics.get('messages')
        if isinstance(batch, dict):
            for name in ('inputProjectionSequenceHash', 'methodCounts', 'cellCounts'):
                if name in batch:
                    result['managedMessages.' + name] = batch[name]
        result['managedMessageSubmissions'] = [
            {key: _portable(event[key]) for key in ('method', 'cells', 'args') if key in event}
            for event in events if isinstance(event, dict)]
    return result


def _candidates(frame, cells):
    events, sources = _message_batch(frame.get('diagnostics'))
    result = []
    for event in events:
        if not isinstance(event, dict):
            continue
        event_cells = event.get('cells', [event.get('cell')])
        if not isinstance(event_cells, list) or not any(type(cell) is int and cell in cells for cell in event_cells):
            continue
        candidate = dict(event)
        source_id = event.get('sourceId')
        if isinstance(sources, list) and type(source_id) is int and 0 <= source_id < len(sources):
            candidate['resolvedSource'] = sources[source_id]
        encoded = json.dumps(candidate, ensure_ascii=False)
        result.append(candidate if len(encoded) <= 8192 else {'truncated': True, 'preview': encoded[:8192]})
        if len(result) == SAMPLE_LIMIT:
            break
    return result


def _diagnostic_unreliable(frame, name):
    diagnostics = frame.get('diagnostics') or {}
    if name.startswith('state.'):
        state = diagnostics.get('state') or {}
        if state.get('errors') or state.get('truncated'):
            return True
        if name == 'state.bucketOrder':
            order = state.get('bucketOrder') or {}
            return bool(order.get('errors') or order.get('truncated') or
                        any(row.get('error') for row in order.get('buckets', [])))
        return any(row.get('error') or row.get('unavailableFields') for row in state.get('minions', []))
    if name.startswith('managedMessage'):
        batch = diagnostics.get('messages') or {}
        if not isinstance(batch, dict):
            return False
        if batch.get('errors') or batch.get('errorCount') or batch.get('installationErrors'):
            return True
        if name == 'managedMessageSubmissions':
            return bool(batch.get('dropped'))
        if name == 'managedMessages.cellCounts':
            return bool(batch.get('cellCountsDropped'))
    return False


def _diagnostic_sample(name, host, client):
    sample = {'name': name}
    if isinstance(host, list) and isinstance(client, list):
        sample['hostCount'], sample['clientCount'] = len(host), len(client)
        rows = []
        for index in range(max(len(host), len(client))):
            a, b = host[index] if index < len(host) else None, client[index] if index < len(client) else None
            if a != b:
                rows.append({'index': index, 'host': a, 'client': b})
                if len(rows) == 3:
                    break
        sample['firstDifferentItems'] = rows
    else:
        sample.update(host=host, client=client)
    encoded = json.dumps(sample, ensure_ascii=False, allow_nan=False)
    return sample if len(encoded) <= 4096 else {'name': name, 'truncated': True, 'preview': encoded[:4096]}


def _aggregate_issues(issues):
    groups = {}
    for issue in issues:
        match = re.search(r"\(\d+, \d+, '[^']+', \d+\)", issue)
        coordinate = ast.literal_eval(match.group()) if match else None
        reason = issue[:match.start()] + issue[match.end():] if match else issue
        reason = re.sub(r'count=\d+', 'count=<per-frame>', reason).strip()
        reason = re.sub(r'(?: at|:)\s*$', '', reason)
        group = groups.setdefault(reason, {'reason': reason, 'occurrences': 0, 'evidenceCount': 0,
                                            'first': None, 'last': None, 'classification': 'unknown coverage'})
        group['occurrences'] += 1
        count = re.search(r'count=(\d+)', issue)
        group['evidenceCount'] += int(count.group(1)) if count else 1
        if coordinate is not None:
            if group['first'] is None:
                group['first'] = _coordinate(coordinate)
            group['last'] = _coordinate(coordinate)
    return list(groups.values())


def compare_runs(host_dir, client_dir, output_dir):
    """Write report.json/report.md and complete differences.jsonl.gz; return report dict.

    status is observed_divergence, incomplete, or no_divergence_observed. The latter
    describes captured evidence only and is never a multiplayer release verdict.
    """
    host_dir, client_dir, output_dir = map(Path, (host_dir, client_dir, output_dir))
    output_dir.mkdir(parents=True, exist_ok=False)
    report = {'schemaVersion': 1, 'status': 'incomplete', 'complete': False,
              'issues': [], 'frames': [], 'frameSummaryLimit': FRAME_LIMIT,
              'sampleLimit': SAMPLE_LIMIT, 'comparedFrames': 0, 'differingFrames': 0,
              'fieldDifferenceCounts': {}, 'firstObservedDivergence': None,
              'lastEqualBeforeFirstDivergence': None, 'firstPhysicalGridDivergence': None,
              'lastEqualGridBeforeFirstPhysicalDivergence': None,
              'incompleteDiagnosticComparisons': {},
              'attribution': 'unknown', 'firstDiagnosticFindings': {}, 'commonGridComplete': False, 'allDifferencesFile': 'differences.jsonl.gz',
              'limitations': ['First observed divergence is bounded by recorded frames; it is not necessarily the first causal write.',
                             'Candidate messages are managed submissions, not proof of native consumption or a writer.',
                             'Only portable diagnostic projections are compared; RNG observations can include presentation draws.']}
    counts = Counter()
    with gzip.open(output_dir / 'differences.jsonl.gz', 'wt'):
        pass
    try:
        host, hi, hissues = _load(host_dir)
        client, ci, cissues = _load(client_dir)
        report['runId'] = host['runId']
        report['coverage'] = {'host': host.get('coverage'), 'client': client.get('coverage')}
        report['instrumentationCoverage'] = {}
        for peer_name, frames in (('host', hi), ('client', ci)):
            for frame in frames.values():
                batch = (frame.get('diagnostics') or {}).get('messages')
                if isinstance(batch, dict):
                    report['instrumentationCoverage'][peer_name] = {name: batch[name] for name in
                        ('enabled', 'coverage', 'limitations', 'installedMethods', 'unsupportedCoverage', 'installationErrors')
                        if name in batch}
                    break
        report['issues'].extend('host: ' + issue for issue in hissues)
        report['issues'].extend('client: ' + issue for issue in cissues)
        identity_fields = ('modSha256', 'gameSha256', 'firstpassSha256')
        report['identity'] = {'host': host.get('identity'), 'client': client.get('identity')}
        if not all(isinstance(peer.get('identity'), dict) and all(peer['identity'].get(name) for name in identity_fields)
                   for peer in (host, client)):
            report['issues'].append('build identity missing; evidence cannot establish same binaries')
        elif any(host['identity'][name] != client['identity'][name] for name in identity_fields):
            raise ValueError('binary identity mismatch; refusing to compare different mod/game builds')
        if (host.get('coverage') or {}).get('phaseBoundary') != (client.get('coverage') or {}).get('phaseBoundary'):
            raise ValueError('phase boundary definitions differ; refusing to compare different capture boundaries')
        if host['runId'] != client['runId']:
            raise ValueError('runId mismatch; refusing to compare unrelated runs')
        hk, ck = {k for k in hi if k[2] in PHASES}, {k for k in ci if k[2] in PHASES}
        report['excludedNonExecutionFrames'] = {'host': len(hi) - len(hk), 'client': len(ci) - len(ck)}
        def ranges(frame_keys):
            result = {}
            for generation, tick, _, _ in frame_keys:
                bounds = result.setdefault(generation, [tick, tick])
                bounds[0], bounds[1] = min(bounds[0], tick), max(bounds[1], tick)
            return result
        hr, cr = ranges(hk), ranges(ck)
        shared = {generation: [max(hr[generation][0], cr[generation][0]), min(hr[generation][1], cr[generation][1])]
                  for generation in hr.keys() & cr.keys()
                  if max(hr[generation][0], cr[generation][0]) <= min(hr[generation][1], cr[generation][1])}
        report['peerRanges'] = {'host': hr, 'client': cr}
        report['commonRanges'] = shared
        def in_shared(key):
            return key[0] in shared and shared[key[0]][0] <= key[1] <= shared[key[0]][1]
        report['outsideCommonRangeFrames'] = {'host': sum(not in_shared(k) for k in hk), 'client': sum(not in_shared(k) for k in ck)}
        report['fullRunPaired'] = not any(report['outsideCommonRangeFrames'].values())
        report['evicted'] = {'host': host.get('evicted', {}), 'client': client.get('evicted', {})}
        missing = {key for key in hk ^ ck if in_shared(key)}
        report['unpairedFramesCount'] = len(missing)
        report['unpairedFramesSample'] = [_coordinate(k) for k in sorted(missing)[:SAMPLE_LIMIT]]
        if missing:
            report['issues'].append(f'{len(missing)} execution frames have no peer match')
        keys = sorted(hk & ck, key=lambda k: (k[0], k[1], 0 if k[2] == 'PreExecution' else 1, k[3]))
        if not keys:
            raise ValueError('no common execution frame keys')
        # Gaps on both peers are still missing evidence; do not silently pass them.
        series = {}
        for generation, tick, phase, ordinal in keys:
            series.setdefault((generation, phase, ordinal), []).append(tick)
        gaps = sum(max(0, b - a - 1) for ticks in series.values() for a, b in zip(ticks, ticks[1:]))
        expected_common = 0
        for generation, (first_tick, last_tick) in shared.items():
            slots = {(key[2], key[3]) for key in hk | ck if key[0] == generation and in_shared(key)}
            declared = set((host.get('coverage') or {}).get('phases', [])) | set((client.get('coverage') or {}).get('phases', []))
            slots.update((phase, 0) for phase in declared & PHASES if not any(slot[0] == phase for slot in slots))
            expected_common += (last_tick - first_tick + 1) * len(slots)
        report['missingCommonSlots'] = max(0, expected_common - len(keys))
        if report['missingCommonSlots'] and not missing and not gaps:
            report['issues'].append(f"{report['missingCommonSlots']} declared slots missing from shared interval")
        report['missingTickPhaseSlots'] = gaps
        if gaps:
            report['issues'].append(f'{gaps} tick/phase slots missing between common samples')
        host_reader, client_reader = _GridReader(host_dir, hi), _GridReader(client_dir, ci)
        last_equal, prior_frames = None, []
        with gzip.open(output_dir / 'differences.jsonl.gz', 'wt', encoding='utf-8') as output:
            for key in keys:
                hf, cf = hi[key], ci[key]
                if last_equal and last_equal['canonicalGeneration'] != key[0]:
                    last_equal = None
                if prior_frames and prior_frames[-1][0][0] != key[0]:
                    prior_frames.clear()
                    if report['firstPhysicalGridDivergence'] is None:
                        report['lastEqualGridBeforeFirstPhysicalDivergence'] = None
                try:
                    if (hf['width'], hf['height']) != (cf['width'], cf['height']):
                        raise ValueError('peer grid dimensions differ')
                    a, b = host_reader.read(hf), client_reader.read(cf)
                except (OSError, EOFError, ValueError, zlib.error) as exc:
                    report['issues'].append(f'{key}: {exc}')
                    continue
                frame_counts, cells, sample, offset = Counter(), set(), [], 0
                n, width = hf['width'] * hf['height'], hf['width']
                for field, fmt, size in FIELDS:
                    if a[offset:offset + n * size] == b[offset:offset + n * size]:
                        offset += n * size
                        continue
                    for cell in range(n):
                        pos = offset + cell * size
                        av, bv = a[pos:pos + size], b[pos:pos + size]
                        if av == bv:
                            continue
                        row = {**_coordinate(key), 'cell': cell, 'x': cell % width, 'y': cell // width,
                               'field': field, 'host': _value(av, fmt), 'client': _value(bv, fmt)}
                        output.write(json.dumps(row, allow_nan=False) + '\n')
                        frame_counts[field] += 1
                        cells.add(cell)
                        if len(sample) < SAMPLE_LIMIT:
                            sample.append(row)
                    offset += n * size
                semantic_a, semantic_b = _semantic(hf.get('diagnostics')), _semantic(cf.get('diagnostics'))
                diagnostic_differences = []
                for name in sorted(semantic_a.keys() | semantic_b.keys()):
                    if semantic_a.get(name) == semantic_b.get(name):
                        continue
                    if (name not in semantic_a or name not in semantic_b
                            or _diagnostic_unreliable(hf, name) or _diagnostic_unreliable(cf, name)):
                        # Missing/truncated probe results are evidence gaps, not
                        # a measured difference in the game's corresponding state.
                        skipped = report['incompleteDiagnosticComparisons']
                        skipped[name] = skipped.get(name, 0) + 1
                        report['issues'].append(f'diagnostic comparison unavailable {name} at {key}')
                        continue
                    diagnostic_differences.append(name)
                for name in diagnostic_differences:
                    if name not in report['firstDiagnosticFindings']:
                        report['firstDiagnosticFindings'][name] = {**_coordinate(key), 'sample': _diagnostic_sample(name, semantic_a.get(name), semantic_b.get(name)), 'attribution': 'unknown'}
                    output.write(json.dumps({'diagnosticDifference': {**_coordinate(key), 'name': name,
                        'host': semantic_a.get(name), 'client': semantic_b.get(name),
                        'meaning': 'Portable observation/input difference; not proven physical cause'}}, allow_nan=False) + '\n')
                counts.update(frame_counts)
                report['comparedFrames'] += 1
                divergent = bool(cells or diagnostic_differences)
                summary = {**_coordinate(key), 'differingCells': len(cells), 'fieldCounts': dict(frame_counts),
                           'samples': sample, 'semanticDiagnosticDifferences': diagnostic_differences,
                           'diagnosticSamples': [_diagnostic_sample(name, semantic_a.get(name), semantic_b.get(name))
                                                 for name in diagnostic_differences[:10]],
                           'diagnosticDifferenceMeaning': 'Observed portable input/state differences; writer attribution remains unknown.'}
                if cells:
                    if report['firstPhysicalGridDivergence'] is None:
                        report['firstPhysicalGridDivergence'] = _coordinate(key)
                    xs, ys = [c % width for c in cells], [c // width for c in cells]
                    regions = Counter((cell % width // 16, cell // width // 16) for cell in cells)
                    region_rows = [{'tileX': x, 'tileY': y, 'cells': count} for (x, y), count in regions.most_common()]
                    summary['spatialRegions'] = {'tileSize': 16, 'regionCount': len(regions), 'sample': region_rows[:SAMPLE_LIMIT]}
                    output.write(json.dumps({'spatialDistribution': {**_coordinate(key), 'tileSize': 16, 'regions': region_rows}}) + '\n')
                    summary['spatialBounds'] = {'minX': min(xs), 'maxX': max(xs), 'minY': min(ys), 'maxY': max(ys)}
                    summary['candidateWriters'] = {'host': _candidates(hf, cells), 'client': _candidates(cf, cells)}
                    summary['writerAttribution'] = 'unknown; cell-associated managed submissions are candidates only'
                    if report['firstPhysicalGridDivergence'] == _coordinate(key):
                        summary['lastEqualPhysicalGrid'] = report['lastEqualGridBeforeFirstPhysicalDivergence']
                        summary['precedingCandidateWriters'] = {
                            role: [{**_coordinate(previous[0]), 'candidates': _candidates(previous[index], cells)}
                                   for previous in prior_frames[-PRECEDING_FRAME_LIMIT:]]
                            for role, index in (('host', 1), ('client', 2))}
                        report['firstPhysicalEvidence'] = summary
                elif report['firstPhysicalGridDivergence'] is None:
                    report['lastEqualGridBeforeFirstPhysicalDivergence'] = _coordinate(key)
                prior_frames.append((key, hf, cf))
                prior_frames = prior_frames[-PRECEDING_FRAME_LIMIT:]
                if divergent:
                    report['differingFrames'] += 1
                    if report['firstObservedDivergence'] is None:
                        report['firstObservedDivergence'] = _coordinate(key)
                        report['lastEqualBeforeFirstDivergence'] = last_equal
                else:
                    last_equal = _coordinate(key)
                if len(report['frames']) < FRAME_LIMIT:
                    report['frames'].append(summary)
                output.write(json.dumps({'frameSummary': summary}, allow_nan=False) + '\n')
        report['commonGridComplete'] = (not report['missingCommonSlots'] and report['comparedFrames'] == len(keys)
            and all(isinstance(peer.get('identity'), dict) and all(peer['identity'].get(name) for name in identity_fields)
                    and (peer.get('coverage') or {}).get('fullGrid') is True
                    and (peer.get('coverage') or {}).get('intervalTicks') == 1 for peer in (host, client)))
        report['complete'] = not report['issues'] and report['comparedFrames'] == len(keys)
        report['status'] = ('observed_divergence' if report['differingFrames'] else
                            'no_divergence_observed' if report['complete'] else 'incomplete')
    except (OSError, EOFError, ValueError, TypeError, KeyError, AttributeError, zlib.error) as exc:
        report['issues'].append(str(exc))
    if report['differingFrames']:
        report['status'] = 'observed_divergence'
    report['issueCount'] = len(report['issues'])
    report['issueGroups'] = _aggregate_issues(report['issues'])
    report['issues'] = [f"{group['reason']} (occurrences={group['occurrences']}, evidenceCount={group['evidenceCount']}, first={group['first']}, last={group['last']})" for group in report['issueGroups'][:FRAME_LIMIT]]
    report['fieldDifferenceCounts'] = dict(counts)
    report['omittedFrameSummaries'] = max(0, report['comparedFrames'] - len(report['frames']))
    (output_dir / 'report.json').write_text(json.dumps(report, indent=2, ensure_ascii=False, allow_nan=False) + '\n')
    lines = ['# 双端不同步证据报告', '', f"状态：**{report['status']}**。证据完整：{report['complete']}。",
             f"共享区间网格完整：{report.get('commonGridComplete', False)}；全运行范围完全配对：{report.get('fullRunPaired', False)}。非重叠首尾单独报告，不计作共享区间缺帧。",
             f"两端范围：{report.get('peerRanges', {})}；共享范围：{report.get('commonRanges', {})}。",
             f"已比较 {report['comparedFrames']} 帧，其中 {report['differingFrames']} 帧有差异。",
             f"首次观察到差异：`{report['firstObservedDivergence']}`；此前最后相等：`{report['lastEqualBeforeFirstDivergence']}`。", '',
             f"首次物理网格差异：`{report['firstPhysicalGridDivergence']}`。随机观察差异可能来自表现效果，不能独立证明物理原因。", '',
             f"物理网格最后相等：`{report['lastEqualGridBeforeFirstPhysicalDivergence']}`。首个物理差异还列出之前采样中的同格消息候选，便于检查延迟写入。", '',
             '字段差异次数（跨帧累计）：`' + json.dumps(report['fieldDifferenceCounts']) + '`。', '',
             '采集阶段应按 manifest 的 phaseBoundary 解释；同名阶段不自动等同协议封存点，PreExecution 可能已执行命令。', '',
             '全部格子字段差异与逐帧统计保存在 `differences.jsonl.gz`；JSON 内示例有数量上限。', '',
             '**原因归属：未知。** 同格托管消息仅是候选关联，不能证明原生仿真消费了该消息或由它首次写出不同。', '',
             '## 采集缺口', '']
    lines += ['- ' + issue for issue in report['issues']] or ['- 未发现已声明范围内的采集缺口；这不代表实机联机验收通过。']
    lines += ['', '## 差异帧样例', '']
    for frame in report['frames']:
        if frame['differingCells'] or frame['semanticDiagnosticDifferences']:
            lines.append(f"- generation={frame['canonicalGeneration']} tick={frame['tick']} {frame['phase']} ordinal={frame['ordinal']}: {frame['differingCells']} 个格子，字段 {frame['fieldCounts']}，范围 {frame.get('spatialBounds')}，诊断差异 {frame['semanticDiagnosticDifferences']}。")
            for row in frame['samples'][:5]:
                lines.append(f"  - cell {row['cell']} ({row['x']},{row['y']}) {row['field']}: {row['host']} → {row['client']}")
            for diagnostic in frame.get('diagnosticSamples', [])[:3]:
                lines.append('  - 诊断样例：`' + json.dumps(diagnostic, ensure_ascii=False) + '`')
            if sum(1 for line in lines if line.startswith('- generation=')) >= 20:
                lines.append('- 此处最多展示 20 帧；完整记录见压缩文件。')
                break
    (output_dir / 'report.md').write_text('\n'.join(lines) + '\n', encoding='utf-8')
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--host-dir', required=True)
    parser.add_argument('--client-dir', required=True)
    parser.add_argument('--output-dir', required=True)
    args = parser.parse_args()
    report = compare_runs(args.host_dir, args.client_dir, args.output_dir)
    print(json.dumps({key: report[key] for key in ('status', 'complete', 'comparedFrames', 'differingFrames')}))
    return 0 if report['status'] == 'no_divergence_observed' else 1


if __name__ == '__main__':
    raise SystemExit(main())
