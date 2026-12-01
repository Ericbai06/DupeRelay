import base64
import json
from pathlib import Path
import struct
import tempfile
import unittest

from scripts.oni_compare_temperature import compare


def response(bits=(0x43960000, 0x43960000), tick=60):
    return {'ok': True, 'result': {'schema': 'sealed-temperature-band/v1',
        'temperatureBand': 0, 'count': 1, 'dropped': 0, 'seals': [{
            'canonicalGeneration': 1, 'tick': tick, 'phase': 'PostExecution', 'anchorTick': 45,
            'temperature': {'band': 0, 'width': 2, 'height': 16, 'gridCellCount': 32,
                'firstCell': 0, 'bandSlotCount': 2, 'capturedSlotCount': 2, 'droppedSlots': 0,
                'encoding': 'float32-bits-le-base64', 'validEncoding': 'lsb0-bitset-base64',
                'bits': base64.b64encode(struct.pack('<2I', *bits)).decode(),
                'valid': base64.b64encode(bytes([3])).decode()}}]}}


class TemperatureComparisonTests(unittest.TestCase):
    def call(self, host, client):
        with tempfile.TemporaryDirectory() as root:
            h, c = Path(root) / 'host.json', Path(root) / 'client.json'
            h.write_text(json.dumps(host)); c.write_text(json.dumps(client))
            return compare(h, c)

    def test_one_ulp_is_retained(self):
        row = self.call(response(), response((0x43960000, 0x43960001)))['seals'][0]
        self.assertEqual(1, row['differingCells'])
        self.assertEqual(1, row['cells'][0]['cell'])
        self.assertEqual(2 ** -15, row['cells'][0]['deltaK'])

    def test_no_alignment_across_ticks(self):
        with self.assertRaisesRegex(ValueError, 'no matching'):
            self.call(response(), response(tick=90))

    def test_invalid_cell_is_not_a_temperature_difference(self):
        c = response((0x43960000, 0x43960001))
        c['result']['seals'][0]['temperature']['valid'] = base64.b64encode(bytes([1])).decode()
        row = self.call(response(), c)['seals'][0]
        self.assertEqual(0, row['differingCells'])
        self.assertEqual([1], row['validityMismatchCells'])
        self.assertFalse(row['completeBand'])

    def test_nonfinite_payload_still_has_raw_bits_and_valid_json(self):
        result = self.call(response(), response((0x7fc00001, 0x43960000)))
        self.assertEqual('7fc00001', result['seals'][0]['cells'][0]['clientBits'])
        json.dumps(result, allow_nan=False)

    def test_validity_across_byte_boundary_preserves_signed_zero_difference(self):
        host, client = response(), response()
        for capture, mask, bits in (
            (host, bytes([0x81, 0x01]), (0,) * 10),
            (client, bytes([0x01, 0x03]), (0,) * 8 + (0x80000000, 0)),
        ):
            capture['result']['seals'][0]['temperature'].update(
                width=8, firstCell=16, bandSlotCount=10, capturedSlotCount=10,
                valid=base64.b64encode(mask).decode(),
                bits=base64.b64encode(struct.pack('<10I', *bits)).decode())
        row = self.call(host, client)['seals'][0]
        self.assertEqual(2, row['comparedCells'])
        self.assertEqual([23, 25], row['validityMismatchCells'])
        self.assertFalse(row['completeBand'])
        self.assertEqual([(24, '00000000', '80000000')], [
            (cell['cell'], cell['hostBits'], cell['clientBits']) for cell in row['cells']])
