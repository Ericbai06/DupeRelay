"""Contract tests for the live state-hash / replay comparison.

These are pure-function tests over payload shapes copied from
``DebugMenu.AgentQueries.cs``. They need no game and drive no hardware; what
they pin is that the comparison cannot report agreement it did not observe, and
that when it does report divergence it names the contributor that moved.
"""

import unittest

from scripts import oni_state_hash_evidence as evidence


def seal(tick, sequence, combined, contributors=None, observations=None,
         generation=1, phase="PostExecution"):
    return {
        "tick": tick,
        "canonicalGeneration": generation,
        "lastExecutedSequence": sequence,
        "phase": phase,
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

    def test_seals_are_scoped_to_the_generation_the_capture_ends_in(self):
        """A rehost restarts tick numbering, so the ring holds two worlds.

        Comparing tick 1 of one generation against tick 1 of another is how
        two ends that agree get reported as diverged.
        """
        parsed = evidence.parse_seal_payload(payload(
            seal(8, 4, "aaaa", generation=1),
            seal(9, 5, "bbbb", generation=1),
            seal(1, 1, "cccc", generation=2),
            seal(2, 2, "dddd", generation=2),
        ))

        self.assertEqual([item["tick"] for item in parsed], [1, 2])
        self.assertEqual(
            [2, 2], [item["canonicalGeneration"] for item in parsed])

    def test_a_capture_without_generations_is_cut_at_the_tick_restart(self):
        """Older captures carry no generation, so ring order has to decide."""
        parsed = evidence.parse_seal_payload(payload(
            seal(8, 4, "aaaa", generation=None),
            seal(9, 5, "bbbb", generation=None),
            seal(1, 1, "cccc", generation=None),
            seal(2, 2, "dddd", generation=None),
        ))

        self.assertEqual([item["tick"] for item in parsed], [1, 2])

    def test_two_generations_no_longer_read_as_a_repeated_tick(self):
        """It is a valid capture that needs scoping, not a malformed one."""
        parsed = evidence.parse_seal_payload(payload(
            seal(4, 9, "aaaa", generation=1),
            seal(4, 1, "cccc", generation=2),
        ))

        self.assertEqual([item["tick"] for item in parsed], [4])
        self.assertEqual("cccc", parsed[0]["combined"])

    def test_count_disagreeing_with_the_array_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "disagrees with"):
            evidence.parse_seal_payload({"count": 9, "seals": [seal(1, 1, "ab")]})

    def test_a_repeated_full_seal_key_is_still_rejected(self):
        """The rule survives, restated against the key that can separate.

        Two seals identical in generation, tick, executed sequence and phase
        are something no reader can tell apart, and that is a defect however
        the collector produced it.
        """
        with self.assertRaisesRegex(ValueError, "repeats a seal key"):
            evidence.parse_seal_payload(payload(
                seal(4, 1, "ab", generation=1, phase="PostExecution"),
                seal(4, 1, "cd", generation=1, phase="PostExecution")))

    def test_a_pre_post_pair_at_one_tick_is_two_legitimate_seals(self):
        """Same tick, same sequence, different phase -- and both must live.

        This is the shape the collector really emits at a generation's first
        tick, and the shape the old tick-keyed rule rejected as a repeat.
        """
        parsed = evidence.parse_seal_payload(payload(
            seal(1, 1, "aaaa", phase="PreExecution"),
            seal(1, 1, "bbbb", phase="PostExecution"),
        ))

        self.assertEqual(2, len(parsed))
        self.assertEqual(
            ["PreExecution", "PostExecution"],
            sorted((item["phase"] for item in parsed), reverse=True))
        self.assertEqual(
            2, len({evidence.seal_key(item) for item in parsed}))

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

    def test_unequal_executed_sequence_at_same_simulation_point_fails(self):
        # At equal generation, tick and phase, different command prefixes
        # violate the shared execution order and must never be excluded.
        verdict = evidence.compare_seals(
            payload(seal(1, 5, "abcd")), payload(seal(1, 4, "9999")))
        self.assertFalse(verdict["passed"])
        self.assertEqual(verdict["skippedTicks"], 0)
        self.assertEqual(verdict["comparedTicks"], 1)
        self.assertIn("sequence", " ".join(verdict["failures"]))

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


    def test_a_pre_post_pair_compares_as_two_seals(self):
        both = payload(
            seal(1, 1, "aaaa", phase="PreExecution"),
            seal(1, 1, "bbbb", phase="PostExecution"),
            seal(2, 2, "cccc", phase="PostExecution"),
        )

        verdict = evidence.compare_seals(both, both)

        self.assertTrue(verdict["passed"])
        # Three seals across two ticks: the pre/post pair is two comparisons.
        self.assertEqual(3, verdict["comparedSeals"])
        self.assertEqual(2, verdict["comparedTicks"])
        self.assertEqual(0, verdict["skippedTicks"])

    def test_a_divergence_in_only_the_pre_seal_is_caught(self):
        """Keyed by tick, the pre seal was dropped and this read as agreement."""
        host = payload(
            seal(1, 1, "aaaa", phase="PreExecution"),
            seal(1, 1, "bbbb", phase="PostExecution"),
        )
        peer = payload(
            seal(1, 1, "ffff", phase="PreExecution"),
            seal(1, 1, "bbbb", phase="PostExecution"),
        )

        verdict = evidence.compare_seals(host, peer)

        self.assertFalse(verdict["passed"])
        self.assertEqual(2, verdict["comparedSeals"])
        self.assertEqual(1, verdict["comparedTicks"])
        self.assertTrue(verdict["failures"])

    def test_zero_minimum_cannot_accept_an_observed_command_order_failure(self):
        """A minimum count changes coverage, never the meaning of a mismatch."""
        host = payload(seal(5, 9, "aaaa"))
        peer = payload(seal(5, 4, "bbbb"))

        verdict = evidence.compare_seals(host, peer, minimum_compared=0)

        self.assertFalse(verdict["passed"])
        self.assertEqual(1, verdict["comparedSeals"])
        self.assertEqual(0, verdict["skippedTicks"])
        self.assertIn("sequence", " ".join(verdict["failures"]))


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
