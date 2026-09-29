#!/usr/bin/env python3
"""Locate raw float32 temperature differences at matching canonical seals."""
import argparse
import base64
import json
import math
from pathlib import Path
import struct


def parse(path):
    response = json.loads(path.read_text())
    if response.get('ok') is not True:
        raise ValueError(f'{path}: query did not succeed')
    data = response['result']
    if data['schema'] != 'sealed-temperature-band/v1' or data['count'] != len(data['seals']):
        raise ValueError('invalid sealed temperature response')
    rows = {}
    for seal in data['seals']:
        key = (seal['canonicalGeneration'], seal['tick'], seal['phase'])
        if key in rows:
            raise ValueError('duplicate seal')
        rows[key] = seal
    return data, rows


def decode(record):
    count = record['capturedSlotCount']
    if record['encoding'] != 'float32-bits-le-base64' or record['validEncoding'] != 'lsb0-bitset-base64':
        raise ValueError('unsupported encoding')
    raw = base64.b64decode(record['bits'], validate=True)
    valid = base64.b64decode(record['valid'], validate=True)
    if len(raw) != count * 4 or len(valid) != (count + 7) // 8:
        raise ValueError('encoded length mismatch')
    return raw, valid


def compare(host_path, client_path):
    host, h = parse(host_path)
    client, c = parse(client_path)
    if host['temperatureBand'] != client['temperatureBand']:
        raise ValueError('different bands')
    common = sorted(h.keys() & c.keys())
    if not common:
        raise ValueError('no matching canonical seals')
    results = []
    for key in common:
        if h[key]['anchorTick'] != c[key]['anchorTick']:
            raise ValueError('different join anchors')
        a, b = h[key]['temperature'], c[key]['temperature']
        for field in ('band', 'width', 'height', 'gridCellCount', 'firstCell', 'bandSlotCount', 'capturedSlotCount'):
            if a[field] != b[field]:
                raise ValueError(f'incompatible {field}')
        ar, av = decode(a)
        br, bv = decode(b)
        diffs, invalid, compared = [], [], 0
        for offset in range(a['capturedSlotCount']):
            va, vb = (av[offset // 8] >> (offset % 8)) & 1, (bv[offset // 8] >> (offset % 8)) & 1
            cell = a['firstCell'] + offset
            if va != vb:
                invalid.append(cell)
            if not (va and vb):
                continue
            compared += 1
            x, y = ar[offset * 4:offset * 4 + 4], br[offset * 4:offset * 4 + 4]
            if x != y:
                hx, cy = struct.unpack('<f', x)[0], struct.unpack('<f', y)[0]
                finite = math.isfinite(hx) and math.isfinite(cy)
                diffs.append({'cell': cell, 'x': cell % a['width'], 'y': cell // a['width'],
                              'hostBits': f'{int.from_bytes(x, "little"):08x}',
                              'clientBits': f'{int.from_bytes(y, "little"):08x}',
                              'hostK': hx if math.isfinite(hx) else str(hx),
                              'clientK': cy if math.isfinite(cy) else str(cy),
                              'deltaK': cy - hx if finite else None})
        results.append({'canonicalGeneration': key[0], 'tick': key[1], 'phase': key[2],
                        'comparedCells': compared, 'differingCells': len(diffs),
                        'validityMismatchCells': invalid,
                        'completeBand': not invalid and a['droppedSlots'] == 0 and b['droppedSlots'] == 0,
                        'cells': diffs})
    return {'band': host['temperatureBand'], 'hostDroppedSeals': host['dropped'],
            'clientDroppedSeals': client['dropped'], 'seals': results}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('host', type=Path)
    parser.add_argument('client', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    result = compare(args.host, args.client)
    args.output.write_text(json.dumps(result, indent=2, allow_nan=False) + '\n')
    for row in result['seals']:
        print(f"t{row['tick']} different={row['differingCells']}/{row['comparedCells']} complete={row['completeBand']}")
        for cell in row['cells'][:8]:
            print(cell)
    print(f'output    {args.output.resolve()}')


if __name__ == '__main__':
    main()
