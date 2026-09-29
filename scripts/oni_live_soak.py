#!/usr/bin/env python3
"""Bounded two-machine observation with durable every-tick desync evidence.

Replay samples are used only for generation/cursor progress. Their hashes are
never compared: independently sampled peers can stand on different ticks.
Deterministic agreement is established only by compare_seals at equal
(generation, tick, phase), comparing both executed sequence and state hash.
Full diagnostic mode arms observers, never changes gameplay, and freezes and
retrieves both peers even if the session has already terminated.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import json
import math
import multiprocessing
import os
from pathlib import Path
import signal
import sys
import time
import uuid

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from scripts.oni_control import MailboxClient
from scripts.oni_control_protocol import ControlProtocolError
from scripts.oni_state_hash_evidence import compare_seals, parse_seal_payload, seal_key

ROLES = ("host", "client")
QUERIES = ("session", "replay", "state_hash_seals")
DEFAULT_DURATION = 300.0
DEFAULT_INTERVAL = 1.0
DEFAULT_STALL = 30.0
DEFAULT_QUERY_TIMEOUT = 10.0
WORKER_JOIN_SECONDS = 0.2
SCHEMA_VERSION = 1


def positive(value):
    number = float(value)
    if not math.isfinite(number) or number <= 0:
        raise argparse.ArgumentTypeError("must be finite and positive")
    return number


def parser():
    result = argparse.ArgumentParser(description=__doc__)
    result.add_argument("--host", default="mm")
    result.add_argument("--client", default="local")
    result.add_argument("--duration-seconds", type=positive, default=DEFAULT_DURATION)
    result.add_argument("--interval-seconds", type=positive, default=DEFAULT_INTERVAL)
    result.add_argument("--stall-seconds", type=positive, default=DEFAULT_STALL)
    result.add_argument("--query-timeout-seconds", type=positive,
                        default=DEFAULT_QUERY_TIMEOUT)
    result.add_argument("--output-dir", type=Path, required=True)
    result.add_argument("--diagnostics", choices=("full", "off"), default="full",
                        help="Full every-tick evidence is required by default; off is only the legacy seal observer.")
    result.add_argument("--diagnostic-run-id",
                        help="Attach a capture armed on both peers before joining; never clears its history.")
    result.add_argument("--diagnostic-transfer-timeout-seconds", type=positive, default=120.0,
                        help="Separate bounded transfer budget; world evidence can exceed a control response.")
    return result


def _query(target, query, timeout):
    started = time.monotonic()
    try:
        response = MailboxClient("macos", target).call("query." + query, {}, timeout)
    except Exception as error:
        detail = error.as_error() if isinstance(error, ControlProtocolError) else {
            "type": type(error).__name__, "message": str(error)}
        response = {"ok": False, "error": detail}
    return {"elapsedSeconds": time.monotonic() - started, "response": response}


def _round_worker(connection, targets, timeout):
    os.setsid()
    try:
        with ThreadPoolExecutor(max_workers=len(ROLES) * len(QUERIES)) as pool:
            pending = {pool.submit(_query, targets[role], query, timeout):
                       (role, query) for role in ROLES for query in QUERIES}
            for future in as_completed(pending):
                role, query = pending[future]
                connection.send((role, query, future.result()))
    finally:
        connection.close()


def _stop_worker(worker):
    if worker.is_alive():
        try:
            os.killpg(worker.pid, signal.SIGKILL)
        except ProcessLookupError:
            worker.kill()
    worker.join(WORKER_JOIN_SECONDS)


def collect_round(targets, timeout):
    context = multiprocessing.get_context("spawn")
    receiver, sender = context.Pipe(duplex=False)
    worker = context.Process(target=_round_worker, args=(sender, targets, timeout))
    worker.start()
    sender.close()
    observations = {role: {} for role in ROLES}
    deadline = time.monotonic() + timeout
    try:
        for _ in range(len(ROLES) * len(QUERIES)):
            if not receiver.poll(max(0, deadline - time.monotonic())):
                break
            try:
                role, query, observation = receiver.recv()
            except EOFError:
                break
            observations[role][query] = observation
    finally:
        receiver.close()
        _stop_worker(worker)
    for role in ROLES:
        for query in QUERIES:
            observations[role].setdefault(query, {"response": {
                "ok": False, "error": {"message": "bounded query round timed out"}}})
    return observations


def _result(observations, role, query):
    response = observations[role][query]["response"]
    if response.get("ok") is not True or not isinstance(response.get("result"), dict):
        raise ValueError(f"{role} {query} failed: {response.get('error', response)}")
    return response["result"]


def _index(value, name):
    if not isinstance(value, int) or isinstance(value, bool) or value < 0:
        raise ValueError(name + " must be a non-negative integer")
    return value


def _check_session(session, role):
    expected = "HostLive" if role == "host" else "ClientLive"
    if (session.get("state") != expected or session.get("inSession") is not True
            or session.get("isLive") is not True or session.get("failed") is True
            or session.get("clientTerminal") is True):
        raise ValueError(f"{role} session is not active: {session}")


def _record_progress(state, role, replay, elapsed):
    tick = _index(replay.get("lastAppliedTick"), role + " tick")
    sequence = _index(replay.get("lastExecutedSequence"), role + " sequence")
    generation = _index(replay.get("canonicalGeneration"), role + " generation")
    progress = state["progress"].get(role)
    if progress is None:
        state["progress"][role] = {"generation": generation, "firstTick": tick,
            "lastTick": tick, "sequenceMin": sequence, "sequenceMax": sequence,
            "lastProgressSeconds": elapsed}
        return
    if generation != progress["generation"]:
        raise ValueError(role + " generation changed during the soak")
    if tick < progress["lastTick"] or sequence < progress["sequenceMax"]:
        raise ValueError(role + " execution cursor moved backwards")
    if tick > progress["lastTick"]:
        progress["lastProgressSeconds"] = elapsed
    if elapsed - progress["lastProgressSeconds"] > state["stallSeconds"]:
        raise ValueError(role + " has made no tick progress beyond the stall budget")
    progress["lastTick"] = tick
    progress["sequenceMax"] = sequence


def _record_seals(state, role, payload):
    observations = parse_seal_payload(payload)
    if not observations:
        raise ValueError(role + " has no seal observations")
    for seal in observations:
        progress = state["progress"].get(role)
        if ((progress is not None and seal["canonicalGeneration"] != progress["generation"])
                or not seal["phase"]):
            raise ValueError(role + " seals lack the active generation and phase")
        key = seal_key(seal)
        previous = state["seals"][role].get(key)
        if previous is not None and previous != seal:
            raise ValueError(f"{role} changed its recorded seal at {key}")
        state["seals"][role][key] = seal


def evaluate_round(state, observations, elapsed):
    current, failures = {}, []
    # A failed session is the moment we most need its seals. Collect all
    # readable evidence before reporting liveness, cursor or comparison faults.
    for role in ROLES:
        try:
            _check_session(_result(observations, role, "session"), role)
        except ValueError as error:
            failures.append(str(error))
        try:
            _record_progress(state, role, _result(observations, role, "replay"), elapsed)
        except ValueError as error:
            failures.append(str(error))
        try:
            current[role] = _result(observations, role, "state_hash_seals")
            _record_seals(state, role, current[role])
        except (ValueError, KeyError) as error:
            failures.append(f"{role}: {error}")
    if len(current) == 2:
        try:
            verdict = compare_seals(current["host"], current["client"])
            failures.extend(verdict["failures"])
        except ValueError as error:
            failures.append(str(error))
    cumulative = {role: {"seals": list(state["seals"][role].values())}
                  for role in ROLES}
    verdict = compare_seals(cumulative["host"], cumulative["client"])
    failures.extend(verdict["failures"])
    state["uniquePairs"] = verdict["comparedSeals"]
    if state["initialRingPairs"] is None:
        state["initialRingPairs"] = state["uniquePairs"]
    if failures:
        raise ValueError("; ".join(dict.fromkeys(failures)))
    return verdict


def initial_state(stall_seconds):
    return {"progress": {}, "seals": {role: {} for role in ROLES},
            "uniquePairs": 0, "initialRingPairs": None, "stallSeconds": stall_seconds,
            "firstObservationSeconds": None, "lastObservationSeconds": None}


def write_json(path, value):
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n")
    temporary.replace(path)


def summarize(state, started, rounds, failures):
    paired = set(state["seals"]["host"]) & set(state["seals"]["client"])
    ticks = [key[1] for key in paired]
    return {"schemaVersion": SCHEMA_VERSION, "passed": not failures,
            "failures": failures, "rounds": rounds,
            "durationSeconds": time.monotonic() - started,
            "firstObservationSeconds": state["firstObservationSeconds"],
            "lastObservationSeconds": state["lastObservationSeconds"],
            "observedSpanSeconds": (state["lastObservationSeconds"]
                - state["firstObservationSeconds"])
                if state["firstObservationSeconds"] is not None else 0,
            "uniqueComparedPairs": state["uniquePairs"],
            "initialRingPairs": state["initialRingPairs"],
            "newPairsAfterFirstRound": state["uniquePairs"]
                - (state["initialRingPairs"] or 0),
            "firstComparedTick": min(ticks) if ticks else None,
            "lastComparedTick": max(ticks) if ticks else None,
            "peers": state["progress"],
            "comparisonBoundary": "Equal generation/tick/phase; sequence and seal "
                "hash compared. Replay hashes are never compared."}


def run(args):
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=False)
    targets = {role: getattr(args, role) for role in ROLES}
    write_json(output / "configuration.json", {**vars(args), "output_dir": str(output)})
    started = time.monotonic()
    deadline = started + args.duration_seconds
    state, failures, rounds = initial_state(args.stall_seconds), [], 0
    diagnostic_run = None
    diagnostics = None
    capture_statuses = None
    try:
        if args.diagnostics == "full":
            from scripts import oni_desync_capture
            diagnostic_run = args.diagnostic_run_id or uuid.uuid4().hex
            operation = (oni_desync_capture.attach if args.diagnostic_run_id
                         else oni_desync_capture.arm)
            status = operation(targets, diagnostic_run, args.query_timeout_seconds)
            capture_statuses = status
            write_json(output / "diagnostic-armed.json", {
                "runId": diagnostic_run, "targets": status,
                "prearmed": bool(args.diagnostic_run_id)})
            frozen = [f"{role}: {peer.get('reason', 'capture frozen')}"
                      for role, peer in status.items() if peer.get("frozen")]
            if frozen:
                raise RuntimeError("Capture froze before observation started; collecting preserved evidence: "
                                   + "; ".join(frozen))
        while time.monotonic() < deadline:
            remaining = deadline - time.monotonic()
            if rounds and remaining < args.query_timeout_seconds:
                break
            timeout = min(args.query_timeout_seconds, remaining)
            observations = collect_round(targets, timeout)
            elapsed = time.monotonic() - started
            rounds += 1
            raw = {"round": rounds, "elapsedSeconds": elapsed, "targets": observations}
            write_json(output / f"round-{rounds:04d}.json", raw)
            if state["firstObservationSeconds"] is None:
                state["firstObservationSeconds"] = elapsed
            state["lastObservationSeconds"] = elapsed
            verdict = evaluate_round(state, observations, elapsed)
            print(json.dumps({"round": rounds, "uniquePairs": state["uniquePairs"],
                              "comparedSeals": verdict["comparedSeals"]}), flush=True)
            time.sleep(max(0, min(args.interval_seconds, deadline - time.monotonic())))
    except (Exception, KeyboardInterrupt) as error:
        failures.append(f"{type(error).__name__}: {error}")
    finally:
        if diagnostic_run is not None:
            try:
                from scripts import oni_desync_capture
                diagnostics = oni_desync_capture.collect(
                    targets, output / "diagnostics", diagnostic_run,
                    args.diagnostic_transfer_timeout_seconds, capture_statuses)
                if not diagnostics["complete"]:
                    failures.append("Diagnostic coverage is incomplete; see diagnostics/collection.json")
                report = diagnostics.get("report") or {}
                if report.get("status") == "observed_divergence":
                    failures.append("Every-tick evidence differs; see diagnostics/comparison/report.md")
            except Exception as error:
                failures.append(f"Diagnostic collection failed: {type(error).__name__}: {error}")
    for role in ROLES:
        progress = state["progress"].get(role)
        if not progress or progress["lastTick"] <= progress["firstTick"]:
            failures.append(role + " did not demonstrate tick progress")
    verdict = summarize(state, started, rounds, failures)
    verdict["diagnosticRunId"] = diagnostic_run
    verdict["diagnostics"] = diagnostics
    write_json(output / "verdict.json", verdict)
    return verdict


def main(argv=None):
    command = parser()
    args = command.parse_args(argv)
    if args.host == args.client:
        command.error("host and client must name different endpoints")
    verdict = run(args)
    print(json.dumps(verdict, indent=2))
    return 0 if verdict["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
