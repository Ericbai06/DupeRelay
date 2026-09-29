import base64
import copy
import struct
import unittest

from scripts.oni_compare_elements import compare


def payload(indices=(1, 2, 3), validity=7, tick=90, generation=1, phase='PostExecution'):
    return {'schema': 'sealed-element-band/v1', 'elementBand': 0, 'count': 1,
            'dropped': 0, 'seals': [{'canonicalGeneration': generation, 'tick': tick,
            'phase': phase, 'anchorTick': 62, 'elements': {
                'band': 0, 'width': 3, 'height': 16, 'gridCellCount': 48,
                'firstCell': 0, 'bandSlotCount': 3, 'capturedSlotCount': 3,
                'droppedSlots': 0, 'elementTableDigest': 'same',
                'encoding': 'uint16-le-base64', 'validEncoding': 'lsb0-bitset-base64',
                'indices': base64.b64encode(struct.pack('<3H', *indices)).decode(),
                'valid': base64.b64encode(bytes([validity])).decode()}}]}


class ElementComparisonTests(unittest.TestCase):
    def test_exact_cell_difference_including_high_byte(self):
        row = compare(payload(), payload((1, 258, 3)))['seals'][0]
        self.assertEqual(1, row['differingCells'])
        self.assertEqual({'cell': 1, 'x': 1, 'y': 0, 'hostElement': 2, 'clientElement': 258,
                          'hostName': None, 'clientName': None}, row['cells'][0])

    def test_never_pairs_other_tick_generation_or_phase(self):
        for kwargs in ({'tick': 120}, {'generation': 2}, {'phase': 'PreExecution'}):
            with self.assertRaisesRegex(ValueError, 'no matching'):
                compare(payload(), payload(**kwargs))

    def test_invalid_cells_are_not_element_zero(self):
        row = compare(payload(validity=3), payload((1, 2, 0), validity=7))['seals'][0]
        self.assertEqual(0, row['differingCells'])
        self.assertEqual([2], row['validityMismatchCells'])
        self.assertFalse(row['completeBand'])

    def test_incompatible_element_tables_are_rejected(self):
        p = payload()
        p['seals'][0]['elements']['elementTableDigest'] = 'other'
        with self.assertRaisesRegex(ValueError, 'elementTableDigest'):
            compare(payload(), p)

    def test_join_anchor_mismatch_is_rejected(self):
        p = payload()
        p['seals'][0]['anchorTick'] = 0
        with self.assertRaisesRegex(ValueError, 'join anchor'):
            compare(payload(), p)

    def test_truncated_payload_is_not_agreement(self):
        p = payload()
        p['seals'][0]['elements']['indices'] = ''
        with self.assertRaisesRegex(ValueError, 'length'):
            compare(payload(), p)

    def test_dropped_slots_mark_result_incomplete(self):
        p = payload()
        p['seals'][0]['elements'].update(bandSlotCount=4, droppedSlots=1)
        self.assertFalse(compare(p, copy.deepcopy(p))['seals'][0]['completeBand'])

    def test_duplicate_seals_are_not_silently_overwritten(self):
        p = payload()
        p['seals'].append(copy.deepcopy(p['seals'][0]))
        p['count'] = 2
        with self.assertRaisesRegex(ValueError, 'duplicate'):
            compare(p, payload())
