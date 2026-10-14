"""Continuously collect only new structured recovery log bytes without changing ONI.

Live proof comes from game PostExecution observation-heartbeat events. Silence,
missing heartbeats, file rotation/truncation, and read errors cannot prove a
successful zero-correction run. Duration defaults to eight wall-clock hours.
"""
from __future__ import annotations
import argparse
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import sys
import time
import uuid

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts.oni_recovery_metrics import PREFIX, _event, summarize

DEFAULT_LOG = Path.home() / "Library/Logs/Klei/Oxygen Not Included/Player.log"


class NewLogBytes:
    """A new-byte-only tail. Any lost continuity is returned as an explicit gap."""
    def __init__(self, path: Path):
        self.path = path
        self.source = None
        self.identity = None
        self.offset = 0
        self.pending = b""
        self.initialized = False

    def close(self):
        if self.source:
            self.source.close()
            self.source = None

    def _open_at_end(self):
        self.close()
        self.source = self.path.open("rb")
        stat = os.fstat(self.source.fileno())
        self.identity = (stat.st_dev, stat.st_ino)
        self.source.seek(0, 2)
        self.offset = self.source.tell()
        self.pending = b""
        self.initialized = True

    def prime(self):
        """Establish initial EOF before observation-start, never read historical bytes."""
        self._open_at_end()

    def read(self) -> tuple[list[str], list[str]]:
        gaps = []
        try:
            if not self.initialized or self.source is None:
                self._open_at_end()
                return [], ["log-read-reconnected; intervening bytes are unobserved"]
            stat = self.path.stat()
            if (stat.st_dev, stat.st_ino) != self.identity or stat.st_size < self.offset:
                self._open_at_end()
                return [], ["log-rotated-or-truncated; replacement historical bytes skipped"]
            data = self.source.read()
            self.offset += len(data)
            self.pending += data
            lines = self.pending.split(b"\n")
            self.pending = lines.pop()
            decoded = []
            for line in lines:
                try:
                    decoded.append(line.decode("utf-8"))
                except UnicodeDecodeError:
                    gaps.append("log-line-invalid-utf8")
            return decoded, gaps
        except OSError as error:
            self.close()
            self.pending = b""
            return [], [f"log-read-error: {error}"]


def positive(value: str) -> float:
    parsed = float(value)
    if not math.isfinite(parsed) or parsed <= 0:
        raise argparse.ArgumentTypeError("must be finite and positive")
    return parsed


def observe(log_file: Path, output: Path, *, duration_seconds: float = 8 * 3600,
            poll_seconds: float = .5, heartbeat_gap_seconds: float = 45) -> dict:
    if any(not math.isfinite(v) or v <= 0 for v in (duration_seconds, poll_seconds, heartbeat_gap_seconds)):
        raise ValueError("duration, poll and heartbeat gap must be finite and positive")
    stream_id = uuid.uuid4().hex
    tail = NewLogBytes(log_file)
    startup_gap = None
    try:
        tail.prime()
    except OSError as error:
        startup_gap = f"log-unavailable-at-start: {error}"
    tick = generation = 0
    # Exclusive create protects previous run evidence. Use a fresh output path for each run.
    try:
        opened_sink = output.open("x", encoding="utf-8")
    except OSError:
        tail.close()
        raise
    with opened_sink as sink:
        def write(value: dict):
            sink.write(json.dumps({**value, "streamId": stream_id}, ensure_ascii=False) + "\n")
            sink.flush()
        def marker(kind: str, reason: str | None = None):
            value = {"schema": 1, "event": kind, "utc": datetime.now(timezone.utc).isoformat(),
                     "tick": tick, "generation": generation, "phase": "Observation", "domain": "all"}
            if reason:
                value["reason"] = reason
            if kind == "observation-end":
                value["elapsedMonotonicSeconds"] = time.monotonic() - started
            write(value)
        def drain():
            nonlocal tick, generation
            lines, gaps = tail.read()
            for reason in gaps:
                marker("observation-gap", reason)
            for line in lines:
                if PREFIX not in line:
                    continue
                try:
                    value = _event(json.loads(line.split(PREFIX, 1)[1]))
                    value.pop("_utc")
                    if value["event"] in {"observation-start", "observation-end", "observation-gap"}:
                        marker("observation-gap", "unexpected game-log observation marker")
                        continue
                    tick, generation = value["tick"], value["generation"]
                    write(value)
                except (ValueError, TypeError) as error:
                    marker("observation-gap", f"invalid-structured-event: {error}")
        marker("observation-start")
        started = time.monotonic()
        if startup_gap:
            marker("observation-gap", startup_gap)
        try:
            while time.monotonic() - started < duration_seconds:
                drain()
                remaining = duration_seconds - (time.monotonic() - started)
                if remaining > 0:
                    time.sleep(min(poll_seconds, remaining))
            drain()
            if tail.pending and PREFIX.encode() in tail.pending:
                marker("observation-gap", "incomplete structured log line at observation end")
        except KeyboardInterrupt:
            marker("observation-gap", "collector interrupted before requested duration")
        finally:
            marker("observation-end")
            tail.close()
    with output.open(encoding="utf-8") as source:
        return summarize(source, heartbeat_gap_seconds=heartbeat_gap_seconds)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--log-file", type=Path, default=DEFAULT_LOG)
    parser.add_argument("--output", type=Path, required=True, help="New JSONL path; existing files are refused")
    parser.add_argument("--summary", type=Path)
    parser.add_argument("--duration-seconds", type=positive, default=8 * 3600)
    parser.add_argument("--poll-seconds", type=positive, default=.5)
    parser.add_argument("--heartbeat-gap-seconds", type=positive, default=45)
    args = parser.parse_args()
    result = observe(args.log_file, args.output, duration_seconds=args.duration_seconds,
                     poll_seconds=args.poll_seconds, heartbeat_gap_seconds=args.heartbeat_gap_seconds)
    text = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if args.summary:
        args.summary.write_text(text, encoding="utf-8")
    else:
        print(text, end="")
    return 0 if result["evidenceStatus"] == "complete" else 2


if __name__ == "__main__":
    raise SystemExit(main())
