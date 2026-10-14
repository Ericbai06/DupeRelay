"""Measure one machine's recovery events over an explicitly observed wall-time window.

Input is canonical JSONL or log lines containing ``[grid-recovery] {JSON}``.
No tick-to-time conversion and no inference from prose log messages is performed.
"""
from __future__ import annotations

import argparse
from collections import Counter
from datetime import datetime, timezone
import json
import math
from pathlib import Path
from typing import Iterable

EVENTS = frozenset({"observation-start", "observation-end", "correction-attempt",
                    "correction-success", "correction-failure", "full-resync",
                    "observation-heartbeat", "observation-gap"})
DOMAINS = frozenset({"physical-grid", "thermal-objects", "behavior", "command-lifecycle"})
PREFIX = "[grid-recovery] "


def _utc(value: object) -> datetime:
    if not isinstance(value, str):
        raise ValueError("utc must be an ISO8601 UTC string")
    try:
        stamp = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError as exc:
        raise ValueError("utc must be an ISO8601 UTC string") from exc
    if stamp.utcoffset() != timezone.utc.utcoffset(stamp):
        raise ValueError("utc must include the UTC offset")
    return stamp


def _event(value: object) -> dict:
    if not isinstance(value, dict):
        raise ValueError("event must be a JSON object")
    if type(value.get("schema")) is not int or value["schema"] != 1:
        raise ValueError("schema must be 1")
    if value.get("event") not in EVENTS:
        raise ValueError("unknown event")
    for key in ("tick", "generation"):
        if type(value.get(key)) is not int or value[key] < 0:
            raise ValueError(f"{key} must be a nonnegative integer")
    if not isinstance(value.get("phase"), str) or not value["phase"].strip():
        raise ValueError("phase must be a nonempty string")
    marker = value["event"].startswith("observation-")
    if value.get("domain") not in (DOMAINS | {"all"} if marker or value["event"] == "full-resync" else DOMAINS):
        raise ValueError("unknown domain")
    if value["event"] == "observation-heartbeat" and (value["domain"] != "all" or value["phase"] != "PostExecution"):
        raise ValueError("heartbeat requires all domain and PostExecution phase")
    if value["event"].startswith("correction-"):
        if not isinstance(value.get("attemptId"), str) or not value["attemptId"].strip():
            raise ValueError("correction events require attemptId")
    if "streamId" in value and (not isinstance(value["streamId"], str) or not value["streamId"].strip()):
        raise ValueError("streamId must be a nonempty string when supplied")
    return {**value, "_utc": _utc(value.get("utc"))}


def summarize(lines: Iterable[str], *, format: str = "jsonl", minimum_hours: float = 8.0, heartbeat_gap_seconds: float = 45.0) -> dict:
    """Return compact evidence. ``complete`` describes coverage, never a pass verdict.

    A single input is one contiguous observation window for one machine. Concatenated
    windows or mixed streamIds are rejected rather than inflating the denominator.
    """
    if format not in {"jsonl", "log"}:
        raise ValueError("format must be jsonl or log")
    if not math.isfinite(minimum_hours) or minimum_hours < 8:
        raise ValueError("minimum_hours must be finite and at least 8")
    if not math.isfinite(heartbeat_gap_seconds) or heartbeat_gap_seconds <= 0:
        raise ValueError("heartbeat_gap_seconds must be finite and positive")
    problems: list[str] = []
    events: list[dict] = []
    for number, line in enumerate(lines, 1):
        text = line.strip()
        if not text:
            continue
        if format == "log":
            if PREFIX not in text:
                continue
            text = text.split(PREFIX, 1)[1]
        try:
            events.append(_event(json.loads(text)))
        except (ValueError, TypeError) as exc:
            problems.append(f"line {number}: {exc}")
    if not events:
        problems.append("no valid structured recovery events")
    if len({e["streamId"] for e in events if "streamId" in e}) > 1:
        problems.append("mixed streamIds; provide one machine's observation per report")
    if any(a["_utc"] > b["_utc"] for a, b in zip(events, events[1:])):
        problems.append("event UTC timestamps are not monotonic")
    starts = [e for e in events if e["event"] == "observation-start"]
    ends = [e for e in events if e["event"] == "observation-end"]
    hours = None
    if len(starts) != 1 or len(ends) != 1:
        problems.append("exactly one observation-start and observation-end are required")
    else:
        seconds = (ends[0]["_utc"] - starts[0]["_utc"]).total_seconds()
        monotonic_elapsed = ends[0].get("elapsedMonotonicSeconds")
        if monotonic_elapsed is not None:
            if type(monotonic_elapsed) not in (int, float) or not math.isfinite(monotonic_elapsed) or monotonic_elapsed <= 0:
                problems.append("invalid elapsedMonotonicSeconds")
            elif abs(seconds - monotonic_elapsed) > max(1.0, monotonic_elapsed * .01):
                problems.append("UTC observation duration disagrees with monotonic clock")
        if seconds <= 0:
            problems.append("observation window must have positive wall-time duration")
        else:
            hours = seconds / 3600.0
            if hours < minimum_hours:
                problems.append(f"observed {hours:.6g} hours; requires at least {minimum_hours:g} hours")
        if events[0] is not starts[0] or events[-1] is not ends[0]:
            problems.append("recovery events occur outside observation markers")
    heartbeats = [e for e in events if e["event"] == "observation-heartbeat"]
    if any(e["event"] == "observation-gap" for e in events):
        problems.append("collector reported an observation gap")
    if not heartbeats:
        problems.append("no live simulation heartbeat proof")
    elif len(starts) == 1 and len(ends) == 1:
        last_time = starts[0]["_utc"]
        progress_time = heartbeats[0]["_utc"]
        previous = None
        progressed = False
        for heartbeat in heartbeats:
            stamp = heartbeat["_utc"]
            if (stamp - last_time).total_seconds() > heartbeat_gap_seconds:
                problems.append("simulation heartbeat coverage gap")
            if previous:
                if heartbeat["generation"] < previous["generation"] or (heartbeat["generation"] == previous["generation"] and heartbeat["tick"] < previous["tick"]):
                    problems.append("simulation heartbeat generation/tick moved backwards")
                elif heartbeat["generation"] > previous["generation"] or heartbeat["tick"] > previous["tick"]:
                    progress_time = stamp
                    progressed = True
                elif (stamp - progress_time).total_seconds() > heartbeat_gap_seconds:
                    problems.append("simulation stopped advancing")
            previous = heartbeat
            last_time = stamp
        if (ends[0]["_utc"] - last_time).total_seconds() > heartbeat_gap_seconds:
            problems.append("simulation heartbeat missing at observation end")
        if (ends[0]["_utc"] - progress_time).total_seconds() > heartbeat_gap_seconds:
            problems.append("simulation progress missing at observation end")
        if not progressed:
            problems.append("no observed simulation advancement")
    attempts: dict[tuple, dict] = {}
    terminals: dict[tuple, dict] = {}
    counts: Counter = Counter()
    domains: dict[str, Counter] = {}
    stages: Counter = Counter()
    generations = sorted({e["generation"] for e in events})
    for event in events:
        kind = event["event"]
        if kind.startswith("observation-"):
            continue
        key = (event["generation"], event["domain"], event.get("attemptId"))
        if kind == "correction-attempt":
            if key in attempts:
                problems.append(f"duplicate attempt: {key}")
                continue
            attempts[key] = event
        elif kind.startswith("correction-"):
            if key not in attempts:
                problems.append(f"terminal without preceding attempt: {key}")
                continue
            if key in terminals:
                problems.append(f"duplicate/conflicting terminal: {key}")
                continue
            if event["tick"] != attempts[key]["tick"]:
                problems.append(f"attempt tick changed before terminal: {key}")
                continue
            terminals[key] = event
        counts[kind] += 1
        domains.setdefault(event["domain"], Counter())[kind] += 1
        stages[(event["domain"], event["phase"], kind)] += 1
    pending = len(attempts.keys() - terminals.keys())
    if pending:
        problems.append(f"{pending} correction attempts have no terminal result")
    measured = ("correction-attempt", "correction-success", "correction-failure", "full-resync")
    # Incomplete/malformed coverage cannot support a valid per-hour denominator.
    reliable_window = hours is not None and not any(p for p in problems if not p.startswith("observed "))
    def metrics(counter: Counter) -> dict:
        return {kind: {"count": counter[kind], "perHour": counter[kind] / hours if reliable_window else None}
                for kind in measured}
    problems = list(dict.fromkeys(problems))
    return {
        "schema": 1, "evidenceStatus": "incomplete" if problems else "complete",
        "acceptanceVerdict": "not-evaluated", "minimumObservationHours": minimum_hours,
        "heartbeatMaxGapSeconds": heartbeat_gap_seconds, "heartbeatsParsed": len(heartbeats),
        "observedHours": hours, "eventsParsed": len(events), "generations": generations,
        "window": {"startUtc": starts[0]["utc"] if len(starts) == 1 else None,
                   "endUtc": ends[0]["utc"] if len(ends) == 1 else None},
        "totals": metrics(counts),
        "byDomain": {domain: metrics(counter) for domain, counter in sorted(domains.items())},
        "byPhase": [{"domain": domain, "phase": phase, "event": kind, "count": count}
                    for (domain, phase, kind), count in sorted(stages.items())],
        "recoveryEvents": [{key: value for key, value in e.items() if key != "_utc"}
                           for e in events if not e["event"].startswith("observation-")],
        "pendingAttempts": pending, "problems": problems,
        "semantics": "Rates use explicit observation UTC wall time. full-resync counts actual reload starts. Complete evidence is not an acceptance pass.",
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path)
    parser.add_argument("--format", choices=("jsonl", "log"), default="jsonl")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--heartbeat-gap-seconds", type=float, default=45.0)
    parser.add_argument("--minimum-hours", type=float, default=8.0)
    args = parser.parse_args()
    with args.input.open(encoding="utf-8") as source:
        result = summarize(source, format=args.format, minimum_hours=args.minimum_hours, heartbeat_gap_seconds=args.heartbeat_gap_seconds)
    text = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        args.output.write_text(text, encoding="utf-8")
    else:
        print(text, end="")
    return 0 if result["evidenceStatus"] == "complete" else 2


if __name__ == "__main__":
    raise SystemExit(main())
