"""Reject command-order divergence even when another tick agrees."""
import unittest

from scripts import oni_control
from scripts import oni_integration
from scripts import oni_state_hash_evidence as evidence
from scripts.oni_control_protocol import ControlProtocolError


GENERATION = 7
FIRST_TICK = 40
SECOND_TICK = 41
FIRST_SEQUENCE = 12
SECOND_SEQUENCE = 13
THIRD_SEQUENCE = 14
MATCHING_HASH = "1234567890abcdef"
TIMEOUT_SECONDS = 1


def seal(tick, sequence):
    return {
        "canonicalGeneration": GENERATION,
        "tick": tick,
        "phase": "PostExecution",
        "lastExecutedSequence": sequence,
        "combined": MATCHING_HASH,
    }


class SealClient:
    def __init__(self, entries):
        self.entries = entries

    def call(self, operation, arguments, timeout):
        assert operation == "query.state_hash_seals"
        return {"ok": True, "result": {"seals": self.entries}}


class SealOrderRegressionTests(unittest.TestCase):
    def test_evidence_report_cannot_skip_different_prefix_at_shared_tick(self):
        host = {"seals": [seal(FIRST_TICK, FIRST_SEQUENCE),
                          seal(SECOND_TICK, SECOND_SEQUENCE)]}
        peer = {"seals": [seal(FIRST_TICK, FIRST_SEQUENCE),
                          seal(SECOND_TICK, THIRD_SEQUENCE)]}

        verdict = evidence.compare_seals(host, peer)

        self.assertFalse(verdict["passed"])
        self.assertEqual(2, verdict["comparedSeals"])
        self.assertEqual(0, verdict["skippedTicks"])
        self.assertIn("sequence", " ".join(verdict["failures"]))

    def test_evidence_parser_rejects_two_prefixes_for_one_simulation_point(self):
        capture = {"seals": [seal(FIRST_TICK, FIRST_SEQUENCE),
                             seal(SECOND_TICK, SECOND_SEQUENCE),
                             seal(SECOND_TICK, THIRD_SEQUENCE)]}

        with self.assertRaises(ValueError):
            evidence.parse_seal_payload(capture)

    def test_integration_verdict_keeps_historical_order_failure(self):
        captures = {
            "host": {"seals": [seal(FIRST_TICK, FIRST_SEQUENCE),
                               seal(SECOND_TICK, SECOND_SEQUENCE)]},
            "client": {"seals": [seal(FIRST_TICK, FIRST_SEQUENCE),
                                 seal(SECOND_TICK, THIRD_SEQUENCE)]},
        }
        current = {"lastExecutedSequence": THIRD_SEQUENCE,
                   "lastAppliedTick": SECOND_TICK,
                   "stateHash": MATCHING_HASH}

        verdict = oni_integration.evaluate_sync_evidence(
            captures, {"host": current, "client": current})

        self.assertTrue(verdict["lockstep"]["passed"])
        self.assertFalse(verdict["passed"])
        self.assertIn("sequence", " ".join(verdict["failures"]))

    def test_different_prefix_at_same_tick_cannot_hide_behind_matching_tick(self):
        endpoints = {
            "host": SealClient([
                seal(FIRST_TICK, FIRST_SEQUENCE),
                seal(SECOND_TICK, SECOND_SEQUENCE),
            ]),
            "client": SealClient([
                seal(FIRST_TICK, FIRST_SEQUENCE),
                seal(SECOND_TICK, THIRD_SEQUENCE),
            ]),
        }
        with self.assertRaises(ControlProtocolError) as raised:
            oni_control._compare_state_hash_seals(endpoints, TIMEOUT_SECONDS)

        self.assertEqual("command_order_mismatch", raised.exception.code)
        self.assertEqual(2, raised.exception.details["comparedSeals"])
        mismatch = raised.exception.details["mismatches"][0]
        self.assertEqual(SECOND_TICK, mismatch["tick"])
        self.assertEqual(SECOND_SEQUENCE, mismatch["hostSequence"])
        self.assertEqual(THIRD_SEQUENCE, mismatch["clientSequence"])
        self.assertEqual(GENERATION, mismatch["canonicalGeneration"])

    def test_one_simulation_point_cannot_claim_two_command_prefixes(self):
        endpoints = {
            "host": SealClient([
                seal(FIRST_TICK, FIRST_SEQUENCE),
                seal(SECOND_TICK, SECOND_SEQUENCE),
                seal(SECOND_TICK, THIRD_SEQUENCE),
            ]),
            "client": SealClient([
                seal(FIRST_TICK, FIRST_SEQUENCE),
                seal(SECOND_TICK, SECOND_SEQUENCE),
            ]),
        }
        with self.assertRaises(ControlProtocolError) as raised:
            oni_control._compare_state_hash_seals(endpoints, TIMEOUT_SECONDS)

        self.assertEqual("verification_failed", raised.exception.code)
        self.assertEqual("host", raised.exception.details["role"])
        self.assertEqual(SECOND_TICK, raised.exception.details["tick"])


if __name__ == "__main__":
    unittest.main()
