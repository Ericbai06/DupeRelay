from datetime import datetime, timezone
import json
from pathlib import Path
import tempfile
import threading
import time
import unittest
from scripts.oni_recovery_observe import NewLogBytes, observe


class NewByteTailTests(unittest.TestCase):
    def test_history_is_skipped_and_split_lines_retained(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "Player.log"
            path.write_text("historical event\n")
            tail = NewLogBytes(path)
            try:
                tail.prime()
                self.assertEqual(tail.read(), ([], []))
                with path.open("ab") as sink:
                    sink.write("new 哈".encode())
                self.assertEqual(tail.read(), ([], []))
                with path.open("ab") as sink:
                    sink.write("哈\n".encode())
                self.assertEqual(tail.read(), (["new 哈哈"], []))
            finally:
                tail.close()

    def test_rotation_truncation_and_missing_file_report_gap(self):
        for kind in ("rotate", "truncate", "missing"):
            with self.subTest(kind=kind), tempfile.TemporaryDirectory() as folder:
                path = Path(folder) / "Player.log"
                path.write_text("historical event\n")
                tail = NewLogBytes(path)
                try:
                    tail.prime()
                    if kind == "rotate":
                        replacement = Path(folder) / "replacement"
                        replacement.write_text("old replacement bytes\n")
                        replacement.replace(path)
                    elif kind == "truncate":
                        path.write_text("")
                    else:
                        path.unlink()
                    lines, gaps = tail.read()
                    self.assertFalse(lines)
                    self.assertTrue(gaps)
                    if kind != "missing":
                        with path.open("a") as sink:
                            sink.write("genuinely new\n")
                        self.assertEqual(tail.read(), (["genuinely new"], []))
                finally:
                    tail.close()

    def test_invalid_utf8_reports_gap(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "Player.log"
            path.write_bytes(b"")
            tail = NewLogBytes(path)
            try:
                tail.prime()
                path.write_bytes(b"\xff\n")
                self.assertEqual(tail.read(), ([], ["log-line-invalid-utf8"]))
            finally:
                tail.close()


class ObserveTests(unittest.TestCase):
    def test_short_actual_collection_has_real_markers_and_new_live_proof_only(self):
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder) / "Player.log"
            output = Path(folder) / "observation.jsonl"
            log.write_text('[grid-recovery] {"historical":"must not be parsed"}\n')
            def writer():
                for _ in range(100):
                    if output.exists() and output.stat().st_size:
                        break
                    time.sleep(.002)
                for tick in (10, 11):
                    value = {"schema": 1, "event": "observation-heartbeat",
                             "utc": datetime.now(timezone.utc).isoformat(), "domain": "all",
                             "phase": "PostExecution", "tick": tick, "generation": 1}
                    with log.open("a") as sink:
                        sink.write("[grid-recovery] " + json.dumps(value) + "\n")
                    time.sleep(.01)
            thread = threading.Thread(target=writer)
            thread.start()
            report = observe(log, output, duration_seconds=.12, poll_seconds=.005)
            thread.join()
            self.assertEqual(report["evidenceStatus"], "incomplete")
            self.assertEqual(report["heartbeatsParsed"], 2)
            self.assertEqual(len(report["problems"]), 1)  # Actual duration below eight hours.
            self.assertGreater(report["observedHours"], 0)
            self.assertEqual(report["totals"]["correction-success"]["perHour"], 0)
            values = [json.loads(line) for line in output.read_text().splitlines()]
            self.assertEqual(values[0]["event"], "observation-start")
            self.assertEqual(values[-1]["event"], "observation-end")
            self.assertEqual(len({e["streamId"] for e in values}), 1)

    def test_silent_log_or_missing_log_cannot_pass_as_zero_success(self):
        for missing in (False, True):
            with self.subTest(missing=missing), tempfile.TemporaryDirectory() as folder:
                log = Path(folder) / "Player.log"
                if not missing:
                    log.write_text("")
                report = observe(log, Path(folder) / "run.jsonl", duration_seconds=.01, poll_seconds=.002)
                self.assertEqual(report["evidenceStatus"], "incomplete")
                self.assertIsNone(report["totals"]["correction-success"]["perHour"])
                self.assertIn("no live simulation heartbeat proof", report["problems"])

    def test_existing_output_is_never_overwritten(self):
        with tempfile.TemporaryDirectory() as folder:
            log = Path(folder) / "Player.log"
            log.write_text("")
            output = Path(folder) / "run.jsonl"
            output.write_text("retained evidence")
            with self.assertRaises(FileExistsError):
                observe(log, output, duration_seconds=.01)
            self.assertEqual(output.read_text(), "retained evidence")


if __name__ == "__main__":
    unittest.main()
