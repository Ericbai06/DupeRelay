#!/usr/bin/env python3
"""Bounded real-process pause test. Run only against an authorized test session."""
import argparse
from datetime import datetime, timezone
import json
import multiprocessing
import os
from pathlib import Path
import shlex
import signal
import subprocess
import sys
import time
import uuid

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts.oni_live_soak import _query, _stop_worker, positive, write_json
from scripts.oni_target import Target

GAME_NAME = "Oxygen Not Included"
COMMAND_TIMEOUT = 8
QUERY_TIMEOUT = 10
QUERY_COUNT = 2
INTERVAL = 3
DEFAULT_HOLD = 35
MAX_HOLD = 90
WATCHDOG_MARGIN = 15
RETIRE_SECONDS = 30
TIMING_TOLERANCE = 3
MIN_HOLD_EVIDENCE = 9
WARNING_MILLISECONDS = 10000
POST_RESUME_SECONDS = 6


def command(target, script):
    Target(target)
    invocation = ["/bin/sh", "-c", script]
    if target != "local":
        invocation = ["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=5",
                      target, script]
    return subprocess.run(invocation, text=True, capture_output=True,
                          timeout=COMMAND_TIMEOUT, check=True).stdout.strip()


def identify(target):
    pids = command(target, "pgrep -x " + shlex.quote(GAME_NAME)).splitlines()
    if len(pids) != 1 or not pids[0].isdigit():
        raise ValueError("Need exactly one Oxygen Not Included process: " + repr(pids))
    pid = int(pids[0])
    identity = command(target, f"ps -p {pid} -o lstart= -o comm=")
    if not identity or GAME_NAME not in identity:
        raise ValueError("Game process identity could not be verified")
    return {"target": target, "pid": pid, "identity": identity,
            "marker": "/tmp/oni-silence-" + uuid.uuid4().hex}


def identity_guard(process):
    return (f'[ "$(ps -p {process["pid"]} -o lstart= -o comm= | '
            "sed 's/^[[:space:]]*//;s/[[:space:]]*$//')\" = "
            + shlex.quote(process["identity"]) + " ]")


def arm_and_suspend(process, hold):
    marker = shlex.quote(process["marker"])
    guard = identity_guard(process)
    watchdog = (f"sleep {hold + WATCHDOG_MARGIN}; if test -f {marker}; then "
                f"{guard} && kill -CONT {process['pid']}; rm -f {marker}; fi")
    script = (f"{guard} || exit 20; umask 077; : > {marker}; "
              f"nohup /bin/sh -c {shlex.quote(watchdog)} "
              f"</dev/null >/dev/null 2>&1 & watchdog_pid=$!; "
              f"kill -0 $watchdog_pid || exit 21; "
              f"kill -STOP {process['pid']} || exit 22; echo $watchdog_pid")
    return command(process["target"], script)


def resume(process):
    marker = shlex.quote(process["marker"])
    return command(process["target"], f"if test -f {marker}; then "
                   f"{identity_guard(process)} || exit 23; "
                   f"kill -CONT {process['pid']} || exit 24; rm -f {marker}; fi; "
                   f"ps -p {process['pid']} -o state= -o comm=")


def query_worker(sender, target, timeout):
    os.setsid()
    try:
        for query in ("session", "replay"):
            sender.send((query, _query(target, query, timeout)))
    finally:
        sender.close()


def observe(target, timeout):
    context = multiprocessing.get_context("spawn")
    receiver, sender = context.Pipe(duplex=False)
    worker = context.Process(target=query_worker, args=(sender, target, timeout))
    worker.start()
    sender.close()
    deadline, result = time.monotonic() + timeout * QUERY_COUNT, {}
    try:
        for _ in range(QUERY_COUNT):
            if not receiver.poll(max(0, deadline - time.monotonic())):
                break
            try:
                key, value = receiver.recv()
            except EOFError:
                break
            result[key] = value
    finally:
        receiver.close()
        _stop_worker(worker)
    return result


def record(args, phase, started):
    observed_role = "host" if args.suspend == "client" else "client"
    begin = time.monotonic() - started
    raw = observe(getattr(args, observed_role), args.query_timeout_seconds)
    row = {"phase": phase, "observedRole": observed_role,
           "startedSeconds": begin, "elapsedSeconds": time.monotonic() - started,
           "utc": datetime.now(timezone.utc).isoformat(), "raw": raw}
    write_json(args.output_dir / f"sample-{time.time_ns()}.json", row)
    return row


def decoded(row):
    values = {}
    for query in ("session", "replay"):
        response = row["raw"].get(query, {}).get("response", {})
        if response.get("ok") is not True or not isinstance(response.get("result"), dict):
            raise ValueError(f"{query} observation failed: {response}")
        values[query] = response["result"]
    replay = values["replay"]
    available = replay.get("availability") == "Available"
    tick = replay.get("lastAppliedTick") if available else None
    if available and (not isinstance(tick, int) or isinstance(tick, bool) or tick < 0):
        raise ValueError("Missing or invalid lastAppliedTick")
    return {**values["session"], "tick": tick, "seconds": row["elapsedSeconds"],
            "startedSeconds": row["startedSeconds"], "replayAvailable": available,
            "replayGeneration": replay.get("canonicalGeneration"),
            "replayDetail": replay.get("detail")}


def longest_plateau(rows):
    best, first = 0, None
    for row in rows:
        if row["tick"] is None:
            first = None
            continue
        if first is None or first["tick"] != row["tick"]:
            first = row
        best = max(best, row["seconds"] - first["seconds"])
    return best


def evaluate_client_suspension(baseline, rows):
    before = [row for row in rows if row["replayAvailable"]
              and row["seconds"] < RETIRE_SECONDS - TIMING_TOLERANCE]
    after = [row for row in rows if row["replayAvailable"]
             and row["startedSeconds"] >= RETIRE_SECONDS]
    held = longest_plateau(before)
    plateau_tick = before[-1]["tick"] if before else baseline["tick"]
    resumed = [row for row in after if row["tick"] > plateau_tick
               and row.get("peerWorstTicksBehind") is None]
    early_retirement = any(row.get("peerWorstTicksBehind") is None for row in before)
    checks = {"hostHeldAtLeastNineSeconds": held >= MIN_HOLD_EVIDENCE,
              "peerWasTrackedInitially": baseline.get("peerWorstTicksBehind") is not None,
              "peerStayedTrackedBeforeDeadline": not early_retirement,
              "hostResumedAndPeerTrackingClearedAfterDeadline": bool(resumed)}
    return checks, {"heldSeconds": held, "firstObservedResumedSeconds":
                    resumed[0]["seconds"] if resumed else None,
                    "retirementEvidence": "Inferred from peerWorstTicksBehind becoming null "
                    "and host tick resuming; query.session has no explicit removal event."}


def evaluate_host_suspension(baseline, rows):
    settled = [row for row in rows if row["startedSeconds"] >= INTERVAL]
    ages = [row.get("msSinceAuthorityFrame") for row in settled]
    ages = [value for value in ages if isinstance(value, (int, float))]
    checks = {"clientHeldAtLeastNineSeconds": longest_plateau(settled) >= MIN_HOLD_EVIDENCE,
              "clientStayedAtOneTickAfterSettling": bool(settled)
              and all(row["replayAvailable"] for row in settled)
              and len({row["tick"] for row in settled if row["replayAvailable"]}) == 1,
              "authorityAgeExceededTenSeconds": bool(ages) and max(ages) >= WARNING_MILLISECONDS,
              "authorityAgeIncreasedTenSeconds": bool(ages)
              and max(ages) - (baseline.get("msSinceAuthorityFrame") or 0) >= WARNING_MILLISECONDS}
    return checks, {"maximumAuthorityAgeMilliseconds": max(ages) if ages else None,
                    "warningEvidence": "Telemetry threshold only; warning UI requires a screenshot."}


def transport_terminal(rows):
    terminal = [row for row in rows if row.get("clientTerminal") is True
                or row.get("clientTransportFaultCause") is not None]
    first = terminal[0] if terminal else {}
    return {"observed": bool(terminal), "firstObservedSeconds": first.get("seconds"),
            "cause": first.get("clientTransportFaultCause"),
            "state": first.get("clientTransportState"),
            "endReason": first.get("clientTransportEndReason"),
            "endDebug": first.get("clientTransportEndDebug")}


def evaluate(args, samples):
    decoded_samples = [decoded(row) for row in samples]
    baseline = decoded_samples[0]
    rows = [value for raw, value in zip(samples, decoded_samples)
            if raw["phase"] == "suspended"]
    if not rows:
        raise ValueError("No suspended observations")
    expected = "HostLive" if args.suspend == "client" else "ClientLive"
    evaluator = evaluate_client_suspension if args.suspend == "client" else evaluate_host_suspension
    checks, evidence = evaluator(baseline, rows)
    checks["replayAvailableThroughout"] = all(row["replayAvailable"] for row in decoded_samples)
    checks["observedPeerStayedLiveThroughResume"] = all(
        row.get("state") == expected and row.get("isLive") is True
        and row.get("failed") is not True and row.get("clientTerminal") is not True
        for row in decoded_samples)
    terminal = transport_terminal(decoded_samples)
    held = longest_plateau(rows)
    passed = all(checks.values())
    outcome = "Passed" if passed else "Failed acceptance checks"
    if args.suspend == "host" and terminal["cause"] == "NativeCarrierClosed":
        outcome = "Client held then Steam disconnected" if held >= MIN_HOLD_EVIDENCE else "Steam disconnected"
    return {"passed": passed, "checks": checks, "evidence": evidence,
            "outcome": outcome, "heldAvailableTicksSeconds": held,
            "transportTerminal": terminal,
            "unavailableReplayObservedSeconds": [row["seconds"] for row in decoded_samples
                                                  if not row["replayAvailable"]],
            "samples": len(samples), "automaticRejoinVerified": False}


def sample_hold(args, started, samples):
    deadline = started + args.hold_seconds
    while time.monotonic() < deadline:
        round_start = time.monotonic()
        remaining = deadline - round_start
        if remaining < args.query_timeout_seconds * QUERY_COUNT:
            time.sleep(max(0, remaining))
            break
        samples.append(record(args, "suspended", started))
        time.sleep(max(0, min(INTERVAL - (time.monotonic() - round_start),
                              deadline - time.monotonic())))


def interrupted(signum, frame):
    raise KeyboardInterrupt(f"signal {signum}")


def run(args):
    args.output_dir = args.output_dir.resolve()
    args.output_dir.mkdir(parents=True, exist_ok=False)
    process, samples, failures, cleanup = None, [], [], None
    verdict = {"passed": False}
    write_json(args.output_dir / "configuration.json", {**vars(args), "output_dir": str(args.output_dir)})
    try:
        process = identify(getattr(args, args.suspend))
        write_json(args.output_dir / "process.json", process)
        baseline = record(args, "baseline", time.monotonic())
        state = decoded(baseline)
        if (state.get("isLive") is not True or state.get("failed") is True
                or state["replayAvailable"] is not True):
            raise ValueError("Non-suspended peer must be healthy and live before the test")
        started = time.monotonic()
        watchdog_pid = arm_and_suspend(process, args.hold_seconds)
        write_json(args.output_dir / "suspension.json", {"watchdogPid": watchdog_pid,
                   "utc": datetime.now(timezone.utc).isoformat()})
        samples.append(baseline)
        sample_hold(args, started, samples)
    except (Exception, KeyboardInterrupt) as error:
        failures.append(f"{type(error).__name__}: {error}")
    finally:
        if process:
            try:
                cleanup = resume(process)
                if cleanup.split()[0].startswith("T"):
                    raise ValueError("Game remains stopped after SIGCONT")
            except (Exception, KeyboardInterrupt) as error:
                failures.append(f"Resume failed; independent watchdog remains armed: {error}")
    try:
        if samples and not failures:
            samples.append(record(args, "afterResume", started))
            time.sleep(POST_RESUME_SECONDS)
            samples.append(record(args, "afterResume", started))
            verdict = evaluate(args, samples)
    except (Exception, KeyboardInterrupt) as error:
        failures.append(f"{type(error).__name__}: {error}")
    verdict.update({"passed": verdict["passed"] and not failures,
                    "failures": failures, "resumeProcessState": cleanup})
    write_json(args.output_dir / "verdict.json", verdict)
    return verdict


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default="mm")
    parser.add_argument("--client", default="local")
    parser.add_argument("--suspend", choices=("client", "host"), required=True)
    parser.add_argument("--hold-seconds", type=positive, default=DEFAULT_HOLD)
    parser.add_argument("--query-timeout-seconds", type=positive, default=QUERY_TIMEOUT)
    parser.add_argument("--output-dir", type=Path, required=True)
    args = parser.parse_args(argv)
    if args.host == args.client or args.hold_seconds > MAX_HOLD:
        parser.error("Endpoints must differ; hold must not exceed 90 seconds")
    signal.signal(signal.SIGTERM, interrupted)
    verdict = run(args)
    print(json.dumps(verdict, indent=2))
    return 0 if verdict["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
