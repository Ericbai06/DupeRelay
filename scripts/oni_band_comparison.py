from collections.abc import Iterable
from typing import List, NamedTuple


BAND_FIELDS = ('band', 'width', 'height', 'gridCellCount', 'firstCell',
               'bandSlotCount', 'capturedSlotCount')


class CellComparison(NamedTuple):
    compared_cells: int
    validity_mismatch_cells: List[int]
    differing_offsets: List[int]

    def summary(self, host_band: dict, client_band: dict) -> dict:
        return {
            'comparedCells': self.compared_cells,
            'differingCells': len(self.differing_offsets),
            'validityMismatchCells': self.validity_mismatch_cells,
            'completeBand': (not self.validity_mismatch_cells
                             and host_band['droppedSlots'] == 0
                             and client_band['droppedSlots'] == 0),
        }


def compare_cells(band: dict, host_values: Iterable, client_values: Iterable,
                  host_valid: bytes, client_valid: bytes) -> CellComparison:
    compared = 0
    validity_mismatches = []
    differing_offsets = []
    offsets = range(band['capturedSlotCount'])
    for offset, host, client in zip(offsets, host_values, client_values):
        cell = band['firstCell'] + offset
        byte, bit = divmod(offset, 8)
        mask = 1 << bit
        host_present = host_valid[byte] & mask
        client_present = client_valid[byte] & mask
        if host_present != client_present:
            validity_mismatches.append(cell)
        elif host_present:
            compared += 1
            if host != client:
                differing_offsets.append(offset)
    return CellComparison(compared, validity_mismatches, differing_offsets)
