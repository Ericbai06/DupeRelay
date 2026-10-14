import json
from datetime import datetime, timedelta, timezone
import unittest
from scripts.oni_recovery_metrics import summarize


def event(kind, hour, *, tick=100, generation=1, domain="physical-grid", phase="PostExecution", attempt="a", **extra):
    value = {"schema": 1, "event": kind, "utc": f"2026-10-14T{hour:02}:00:00Z",
             "tick": tick, "generation": generation, "domain": domain, "phase": phase}
    if kind.startswith("correction-"):
        value["attemptId"] = attempt
    value.update(extra)
    return json.dumps(value)


def window(*events, end=8, heartbeat=True):
    start = event("observation-start", 0, domain="all", phase="Observation")
    finish = event("observation-end", end, domain="all", phase="Observation", tick=999)
    middle = list(events)
    if heartbeat:
        base = datetime(2026, 10, 14, tzinfo=timezone.utc)
        parsed = []
        for item in events:
            try:
                parsed.append(json.loads(item))
            except ValueError:
                pass
        for seconds in range(0, end * 3600 + 1, 30):
            stamp = base + timedelta(seconds=seconds)
            generation = max([1] + [e.get("generation", 1) for e in parsed if e.get("utc", "") <= stamp.isoformat()])
            middle.append(event("observation-heartbeat", 0, utc=stamp.isoformat(),
                                tick=seconds // 30, generation=generation, domain="all"))
        def stamp(item):
            try:
                return datetime.fromisoformat(json.loads(item)["utc"].replace("Z", "+00:00")).replace(tzinfo=timezone.utc)
            except (ValueError, KeyError):
                return base + timedelta(hours=1)
        middle.sort(key=stamp)
    return [start, *middle, finish]


class RecoveryMetricsTests(unittest.TestCase):
    def test_walltime_rates_with_tick_reset_domain_and_phase_split(self):
        report = summarize(window(
            event("correction-attempt", 1), event("correction-success", 1),
            event("correction-attempt", 3, generation=2, tick=0, domain="thermal-objects"),
            event("correction-failure", 3, generation=2, tick=0, domain="thermal-objects"),
            event("full-resync", 4, generation=2, tick=0, domain="behavior", phase="ReloadStarted")))
        self.assertEqual(report["evidenceStatus"], "complete")
        self.assertEqual(report["acceptanceVerdict"], "not-evaluated")
        self.assertEqual(report["observedHours"], 8)
        self.assertEqual(report["generations"], [1, 2])
        self.assertEqual(report["totals"]["correction-attempt"]["perHour"], .25)
        self.assertEqual(report["totals"]["full-resync"]["perHour"], .125)
        self.assertEqual(report["byDomain"]["thermal-objects"]["correction-failure"]["count"], 1)
        self.assertTrue(any(p["phase"] == "ReloadStarted" for p in report["byPhase"]))

    def test_short_run_reports_rate_but_incomplete(self):
        report = summarize(window(event("correction-attempt", 1), event("correction-success", 1), end=2))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertEqual(report["totals"]["correction-success"]["perHour"], .5)
        self.assertTrue(any("requires at least 8" in p for p in report["problems"]))

    def test_missing_end_cannot_guess_time_from_ticks(self):
        report = summarize(window(event("correction-attempt", 1), event("correction-success", 1))[:-1])
        self.assertIsNone(report["observedHours"])
        self.assertIsNone(report["totals"]["correction-success"]["perHour"])

    def test_pending_attempt_makes_evidence_incomplete(self):
        report = summarize(window(event("correction-attempt", 1)))
        self.assertEqual(report["pendingAttempts"], 1)
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertIsNone(report["totals"]["correction-attempt"]["perHour"])

    def test_no_success_or_resync_inferred_from_prose(self):
        lines = ["snapshot-required and applied successfully", "[grid-correction] applied tick=100"]
        lines.extend("[grid-recovery] " + e for e in window())
        report = summarize(lines, format="log")
        self.assertEqual(report["evidenceStatus"], "complete")
        self.assertEqual(report["totals"]["correction-success"]["count"], 0)
        self.assertEqual(report["totals"]["full-resync"]["count"], 0)

    def test_orphan_terminal_is_not_counted(self):
        report = summarize(window(event("correction-success", 1)))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertEqual(report["totals"]["correction-success"]["count"], 0)

    def test_conflicting_terminal_does_not_double_count(self):
        report = summarize(window(event("correction-attempt", 1), event("correction-success", 1), event("correction-failure", 2)))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertEqual(report["totals"]["correction-success"]["count"], 1)
        self.assertEqual(report["totals"]["correction-failure"]["count"], 0)

    def test_ticks_are_correlated_not_elapsed_time(self):
        report = summarize(window(event("correction-attempt", 1, tick=10), event("correction-success", 2, tick=11)))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertEqual(report["pendingAttempts"], 1)

    def test_malformed_or_local_time_invalidates_coverage(self):
        for bad in ('{broken', event("full-resync", 1, utc="2026-10-14T01:00:00"), event("full-resync", 1, tick=True), event("full-resync", 1, phase="")):
            with self.subTest(bad=bad):
                report = summarize(window(bad))
                self.assertEqual(report["evidenceStatus"], "incomplete")
                self.assertIsNone(report["totals"]["full-resync"]["perHour"])

    def test_multiple_windows_peers_and_out_of_order_are_not_aggregated(self):
        for lines in [window() + window(), window(event("full-resync", 3), event("full-resync", 2), heartbeat=False),
                      window(event("full-resync", 1, streamId="host"), event("full-resync", 2, streamId="client"))]:
            with self.subTest(lines=lines):
                report = summarize(lines)
                self.assertEqual(report["evidenceStatus"], "incomplete")
                self.assertIsNone(report["totals"]["full-resync"]["perHour"])

    def test_outside_observation_is_invalid(self):
        report = summarize([event("full-resync", 0), *window()])
        self.assertEqual(report["evidenceStatus"], "incomplete")

    def test_duplicate_attempt_is_incomplete(self):
        report = summarize(window(event("correction-attempt", 1), event("correction-attempt", 1), event("correction-success", 2)))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertEqual(report["totals"]["correction-attempt"]["count"], 1)

    def test_recovery_event_coordinates_preserved(self):
        report = summarize(window(event("full-resync", 1, tick=2, generation=3, phase="ReloadStarted")))
        extracted = report["recoveryEvents"][0]
        self.assertEqual((extracted["tick"], extracted["generation"], extracted["utc"], extracted["phase"]),
                         (2, 3, "2026-10-14T01:00:00Z", "ReloadStarted"))
        self.assertNotIn("_utc", extracted)

    def test_requirement_cannot_be_lowered_or_nan(self):
        for hours in (1, float("nan"), float("inf")):
            with self.subTest(hours=hours), self.assertRaises(ValueError):
                summarize(window(), minimum_hours=hours)

    def test_full_resync_all_allowed_but_correction_all_rejected(self):
        report = summarize(window(event("full-resync", 1, domain="all", phase="ReloadStarted")))
        self.assertEqual(report["evidenceStatus"], "complete")
        self.assertEqual(report["byDomain"]["all"]["full-resync"]["count"], 1)
        report = summarize(window(event("correction-attempt", 1, domain="all")))
        self.assertEqual(report["evidenceStatus"], "incomplete")

    def test_missing_live_proof_cannot_mean_zero_corrections(self):
        report = summarize(window(heartbeat=False))
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertIsNone(report["totals"]["correction-success"]["perHour"])

    def test_heartbeat_gap_and_stalled_tick_and_generation_regression(self):
        for kind in ("gap", "stalled", "generation"):
            lines = window()
            if kind == "gap":
                lines = [line for line in lines if json.loads(line)["event"] != "observation-heartbeat" or json.loads(line)["tick"] % 4 == 0]
            elif kind == "stalled":
                lines = [json.dumps({**json.loads(line), "tick": 100}) for line in lines]
            else:
                lines = [json.dumps({**json.loads(line), "generation": 2 if json.loads(line)["tick"] == 5 else 1}) for line in lines]
            with self.subTest(kind=kind):
                report = summarize(lines)
                self.assertEqual(report["evidenceStatus"], "incomplete")

    def test_explicit_collector_gap_is_incomplete(self):
        report = summarize(window(event("observation-gap", 1, domain="all", phase="Observation", reason="rotation")))
        self.assertEqual(report["evidenceStatus"], "incomplete")

    def test_wallclock_jump_cannot_fake_eight_hours(self):
        lines = window()
        lines[-1] = json.dumps({**json.loads(lines[-1]), "elapsedMonotonicSeconds": 30})
        report = summarize(lines)
        self.assertEqual(report["evidenceStatus"], "incomplete")
        self.assertIsNone(report["totals"]["full-resync"]["perHour"])
        self.assertIn("UTC observation duration disagrees with monotonic clock", report["problems"])

    def test_dotnet_roundtrip_utc_fraction_accepted(self):
        report = summarize(window(event("full-resync", 1, utc="2026-10-14T01:00:00.1234567+00:00")))
        self.assertEqual(report["evidenceStatus"], "complete")


if __name__ == "__main__":
    unittest.main()
