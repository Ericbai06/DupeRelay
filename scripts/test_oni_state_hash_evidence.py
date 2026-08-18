"""Contract tests for the live state-hash / replay comparison.

These are pure-function tests over payload shapes copied from
``DebugMenu.AgentQueries.cs``. They need no game and drive no hardware; what
they pin is that the comparison cannot report agreement it did not observe, and
that when it does report divergence it names the contributor that moved.
"""

import unittest

from scripts import oni_state_hash_evidence as evidence


def seal(tick, sequence, combined, contributors=None, observations=None):
    return {
        "tick": tick,
        "lastExecutedSequence": sequence,
        "combined": combined,
        "contributors": contributors if contributors is not None else {
            "grid": "aaaa", "entity": "bbbb",
        },
        "observations": observations if observations is not None else {
            "storage": "cccc",
        },
    }


def payload(*seals):
    return {"count": len(seals), "seals": list(seals)}


def replay(sequence, tick=100, state_hash="dddd"):
    return {
        "availability": "Available",
        "canonicalGeneration": 1,
        "lastAppliedTick": tick,
        "lastExecutedSequence": sequence,
        "stateHash": state_hash,
        "detail": "",
    }


class SealParsingTests(unittest.TestCase):
    def test_seals_are_returned_in_tick_order(self):
        parsed = evidence.parse_seal_payload(
            payload(seal(7, 1, "ffff"), seal(3, 1, "eeee")))
        self.assertEqual([item["tick"] for item in parsed], [3, 7])

    def test_count_disagreeing_with_the_array_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "disagrees with"):
            evidence.parse_seal_payload({"count": 9, "seals": [seal(1, 1, "ab")]})

    def test_repeated_tick_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "repeats a tick"):
            evidence.parse_seal_payload(payload(seal(4, 1, "ab"), seal(4, 2, "cd")))

    def test_non_hex_and_negative_fields_are_rejected(self):
        for broken, pattern in (
            (seal(1, 1, "zzzz"), "combined is not a hex digest"),
            (seal(-1, 1, "ab"), "tick must be a non-negative integer"),
            (seal(1, -3, "ab"), "lastExecutedSequence must be"),
            (seal(1, 1, "ab", contributors={"grid": "nothex"}), "not a hex digest"),
        ):
            with self.subTest(pattern=pattern):
                with self.assertRaisesRegex(ValueError, pattern):
                    evidence.parse_seal_payload(payload(broken))

    def test_missing_seals_array_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "lacks a seals array"):
            evidence.parse_seal_payload({"count": 0})

    def test_digest_case_is_normalized_before_comparison(self):
        verdict = evidence.compare_seals(
            payload(seal(1, 5, "ABCD", {"grid": "FFFF"}, {"storage": "1A"})),
            payload(seal(1, 5, "abcd", {"grid": "ffff"}, {"storage": "1a"})))
        self.assertTrue(verdict["passed"], verdict["failures"])


class SealComparisonTests(unittest.TestCase):
    def test_identical_seals_at_equal_sequence_pass(self):
        verdict = evidence.compare_seals(
            payload(seal(1, 5, "abcd"), seal(2, 6, "ef01")),
            payload(seal(1, 5, "abcd"), seal(2, 6, "ef01")))
        self.assertTrue(verdict["passed"], verdict["failures"])
        self.assertEqual(verdict["comparedTicks"], 2)
        self.assertEqual(verdict["skippedTicks"], 0)

    def test_no_overlapping_tick_is_not_a_pass(self):
        verdict = evidence.compare_seals(
            payload(seal(1, 5, "abcd")), payload(seal(9, 5, "abcd")))
        self.assertFalse(verdict["passed"])
        self.assertEqual(verdict["comparedTicks"], 0)
        self.assertIn("no agreement can be claimed", " ".join(verdict["failures"]))

    def test_unequal_executed_sequence_is_skipped_not_failed(self):
        # The peers are at the same tick but have executed different commands.
        # That is lag, not divergence -- and it is also not agreement.
        verdict = evidence.compare_seals(
            payload(seal(1, 5, "abcd")), payload(seal(1, 4, "9999")))
        self.assertFalse(verdict["passed"])
        self.assertEqual(verdict["skippedTicks"], 1)
        self.assertEqual(verdict["comparedTicks"], 0)
        self.assertNotIn("differs", " ".join(verdict["failures"]))

    def test_divergence_names_the_contributor_that_moved(self):
        verdict = evidence.compare_seals(
            payload(seal(3, 5, "abcd", {"grid": "1111", "entity": "2222"})),
            payload(seal(3, 5, "beef", {"grid": "1111", "entity": "3333"})))
        self.assertFalse(verdict["passed"])
        joined = " ".join(verdict["failures"])
        self.assertIn("tick 3: contributors entity differs", joined)
        self.assertIn("host 2222 peer 3333", joined)
        self.assertNotIn("grid differs", joined)

    def test_observation_divergence_is_reported_separately(self):
        verdict = evidence.compare_seals(
            payload(seal(3, 5, "abcd", observations={"storage": "1111"})),
            payload(seal(3, 5, "beef", observations={"storage": "2222"})))
        self.assertFalse(verdict["passed"])
        self.assertIn("observations storage differs", " ".join(verdict["failures"]))

    def test_absent_contributor_on_either_side_is_named(self):
        verdict = evidence.compare_seals(
            payload(seal(3, 5, "abcd", {"grid": "1111", "entity": "2222"})),
            payload(seal(3, 5, "beef", {"grid": "1111"})))
        self.assertFalse(verdict["passed"])
        self.assertIn("entity is absent on the peer", " ".join(verdict["failures"]))

    def test_combined_mismatch_with_matching_contributors_is_still_reported(self):
        # A digest that moved without any contributor moving means the seal
        # itself is unreliable; it must not be silently swallowed.
        verdict = evidence.compare_seals(
            payload(seal(3, 5, "abcd", {"grid": "1111"}, {})),
            payload(seal(3, 5, "beef", {"grid": "1111"}, {})))
        self.assertFalse(verdict["passed"])
        self.assertIn("every reported contributor matches",
                      " ".join(verdict["failures"]))

    def test_minimum_compared_is_enforced(self):
        both = payload(seal(1, 5, "abcd"))
        self.assertTrue(evidence.compare_seals(both, both)["passed"])
        verdict = evidence.compare_seals(both, both, minimum_compared=10)
        self.assertFalse(verdict["passed"])
        self.assertIn("need 10", " ".join(verdict["failures"]))


class ReplayLockstepTests(unittest.TestCase):
    def test_equal_nonzero_frontier_passes(self):
        verdict = evidence.compare_replay_lockstep(replay(12), replay(12))
        self.assertTrue(verdict["passed"], verdict["failures"])

    def test_differing_frontier_fails_and_names_both_sides(self):
        verdict = evidence.compare_replay_lockstep(replay(12), replay(9))
        self.assertFalse(verdict["passed"])
        self.assertIn("host 12 peer 9", " ".join(verdict["failures"]))

    def test_both_idle_at_zero_is_not_lockstep(self):
        verdict = evidence.compare_replay_lockstep(replay(0), replay(0))
        self.assertFalse(verdict["passed"])
        self.assertIn("nothing was executed", " ".join(verdict["failures"]))

    def test_state_hash_mismatch_at_equal_sequence_fails(self):
        verdict = evidence.compare_replay_lockstep(
            replay(12, state_hash="aaaa"), replay(12, state_hash="bbbb"))
        self.assertFalse(verdict["passed"])
        self.assertIn("replay state hash differs", " ".join(verdict["failures"]))

    def test_absent_state_hash_does_not_manufacture_a_failure(self):
        verdict = evidence.compare_replay_lockstep(
            replay(12, state_hash=None), replay(12, state_hash="bbbb"))
        self.assertTrue(verdict["passed"], verdict["failures"])

    def test_malformed_payloads_are_rejected(self):
        for host, peer, pattern in (
            ("not-an-object", replay(1), "host replay payload must be an object"),
            (replay(1), {"lastAppliedTick": 3}, "peer replay lacks a non-negative"),
            ({"lastExecutedSequence": 1}, replay(1), "host replay lacks a non-negative lastAppliedTick"),
        ):
            with self.subTest(pattern=pattern):
                verdict = evidence.compare_replay_lockstep(host, peer)
                self.assertFalse(verdict["passed"])
                self.assertIn(pattern, " ".join(verdict["failures"]))


if __name__ == "__main__":
    unittest.main()
