#!/usr/bin/env python3
"""Compare sealed element bands; never align live reads or different seal keys."""
import argparse
import base64
from collections import Counter
import json
from pathlib import Path
import struct


def unwrap(payload):
    if 'ok' in payload:
        if payload['ok'] is not True:
            raise ValueError(f"query failed: {payload.get('error')}")
        payload = payload['result']
    if payload.get('schema') != 'sealed-element-band/v1':
        raise ValueError('expected sealed-element-band/v1')
    if payload.get('count') != len(payload['seals']):
        raise ValueError('seal count disagrees with payload')
    return payload


def indexed(payload):
    result = {}
    for seal in payload['seals']:
        key = (seal['canonicalGeneration'], seal['tick'], seal['phase'])
        if key in result:
            raise ValueError(f'duplicate seal {key}')
        result[key] = seal
    return result


def decode(elements):
    if elements['encoding'] != 'uint16-le-base64' or elements['validEncoding'] != 'lsb0-bitset-base64':
        raise ValueError('unsupported element encoding')
    count = elements['capturedSlotCount']
    if count < 0 or elements['bandSlotCount'] != count + elements['droppedSlots']:
        raise ValueError('invalid slot count')
    raw = base64.b64decode(elements['indices'], validate=True)
    valid = base64.b64decode(elements['valid'], validate=True)
    if len(raw) != count * 2 or len(valid) != (count + 7) // 8:
        raise ValueError('encoded length disagrees with capturedSlotCount')
    return struct.unpack('<' + 'H' * count, raw), valid


def compare(host, client):
    host, client = unwrap(host), unwrap(client)
    if host['elementBand'] != client['elementBand']:
        raise ValueError('different bands')
    h, c = indexed(host), indexed(client)
    keys = sorted(h.keys() & c.keys())
    if not keys:
        raise ValueError('no matching canonicalGeneration/tick/phase')
    rows = []
    for key in keys:
        if h[key]['anchorTick'] != c[key]['anchorTick']:
            raise ValueError(f'{key}: incompatible join anchor')
        a, b = h[key]['elements'], c[key]['elements']
        for field in ('band', 'width', 'height', 'gridCellCount', 'firstCell',
                      'bandSlotCount', 'capturedSlotCount', 'elementTableDigest'):
            if a[field] != b[field]:
                raise ValueError(f'{key}: incompatible {field}')
        aa, av = decode(a)
        bb, bv = decode(b)
        table = host.get('elementTables', {}).get(a['elementTableDigest'], [])
        def name(index):
            return table[index] if index < len(table) else None
        mismatches, validity, substitutions = [], [], Counter()
        compared = 0
        for offset, (x, y) in enumerate(zip(aa, bb)):
            cell = a['firstCell'] + offset
            va, vb = (av[offset // 8] >> (offset % 8)) & 1, (bv[offset // 8] >> (offset % 8)) & 1
            if va != vb:
                validity.append(cell)
            if not (va and vb):
                continue
            compared += 1
            if x != y:
                mismatches.append({'cell': cell, 'x': cell % a['width'],
                                   'y': cell // a['width'], 'hostElement': x, 'clientElement': y,
                                   'hostName': name(x), 'clientName': name(y)})
                substitutions[(x, y)] += 1
        rows.append({
            'canonicalGeneration': key[0], 'tick': key[1], 'phase': key[2],
            'hostAnchorTick': h[key]['anchorTick'], 'clientAnchorTick': c[key]['anchorTick'],
            'comparedCells': compared, 'differingCells': len(mismatches),
            'validityMismatchCells': validity,
            'completeBand': not validity and a['droppedSlots'] == 0 and b['droppedSlots'] == 0,
            'substitutions': [{'hostElement': x, 'clientElement': y,
                              'hostName': name(x), 'clientName': name(y), 'count': n}
                              for (x, y), n in substitutions.most_common()],
            'cells': mismatches,
        })
    return {'band': host['elementBand'], 'pairedSeals': len(keys),
            'hostUnpairedSeals': len(h.keys() - c.keys()),
            'clientUnpairedSeals': len(c.keys() - h.keys()),
            'hostDroppedSeals': host['dropped'], 'clientDroppedSeals': client['dropped'],
            'seals': rows}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path,
                        help='directory containing host-elements-NN.json and client-elements-NN.json')
    args = parser.parse_args()
    reports = []
    for path in sorted(args.directory.glob('host-elements-*.json')):
        peer = path.with_name(path.name.replace('host-', 'client-', 1))
        reports.append(compare(json.loads(path.read_text()), json.loads(peer.read_text())))
    if not reports:
        parser.error('no element capture files')
    if len({r['band'] for r in reports}) != len(reports):
        parser.error('duplicate band payloads')
    world_seals = []
    if {r['band'] for r in reports} == set(range(16)):
        key = lambda s: (s['canonicalGeneration'], s['tick'], s['phase'])
        indexed_bands = [{key(s): s for s in r['seals']} for r in reports]
        for coordinate in sorted(set.intersection(*(set(b) for b in indexed_bands))):
            rows = [b[coordinate] for b in indexed_bands]
            world_seals.append({'canonicalGeneration': coordinate[0], 'tick': coordinate[1],
                                'phase': coordinate[2], 'completeWorld': all(s['completeBand'] for s in rows),
                                'comparedCells': sum(s['comparedCells'] for s in rows),
                                'differingCells': sum(s['differingCells'] for s in rows)})
    output = args.directory / 'element-comparison.json'
    output.write_text(json.dumps({'bands': reports, 'worldSeals': world_seals}, indent=2) + '\n')
    for report in reports:
        counts = ', '.join(f"t{s['tick']}:{s['differingCells']}/{s['comparedCells']}"
                           + ('' if s['completeBand'] else ' INCOMPLETE') for s in report['seals'])
        print(f"band {report['band']:02d}  {counts}")
    for row in world_seals:
        print(f"world t{row['tick']} {row['differingCells']}/{row['comparedCells']}"
              + ('' if row['completeWorld'] else ' INCOMPLETE'))
    print(f'output    {output.resolve()}')


if __name__ == '__main__':
    main()
