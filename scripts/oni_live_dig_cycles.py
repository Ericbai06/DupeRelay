#!/usr/bin/env python3
"""Bounded real dig/cancel cycles on explicitly inspected colony cells.

Every wave has one submitter per cell. Dig ownership alternates by cycle and
cell; cancellation uses the opposite peer. Each wave requires exactly the
expected command-prefix increase, visible marker effects on both peers, and
matching post-execution seals at or beyond that prefix. No game process is
started, stopped, or recovered by this harness.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import json
import multiprocessing
import os
from pathlib import Path
import sys
import time

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from scripts.oni_control import MailboxClient
from scripts.oni_control_protocol import ControlProtocolError
from scripts.oni_live_soak import positive, write_json, _stop_worker, _check_session
from scripts.oni_state_hash_evidence import compare_seals, parse_seal_payload, seal_key

ROLES = ("host", "client")
MAX_CELLS = 16
DEFAULT_CYCLES = 10
MAX_CYCLES = 100
QUERY_TIMEOUT = 30.0
WAVE_TIMEOUT = 120.0
POLL_INTERVAL = 1.0
PRIORITY = 5


def selected_cells(value):
    try:
        cells = [int(part.strip()) for part in value.split(",")]
    except ValueError as error:
        raise argparse.ArgumentTypeError("cells must be comma-separated integers") from error
    if not cells or len(cells) > MAX_CELLS or len(set(cells)) != len(cells):
        raise argparse.ArgumentTypeError("provide 1 to 16 unique cells")
    if any(cell < 0 for cell in cells):
        raise argparse.ArgumentTypeError("cell indices must be non-negative")
    return cells


def cycle_count(value):
    number = int(value)
    if not 1 <= number <= MAX_CYCLES:
        raise argparse.ArgumentTypeError("cycles must be between 1 and 100")
    return number


def parser():
    result = argparse.ArgumentParser(description=__doc__)
    result.add_argument("--host", default="mm")
    result.add_argument("--client", default="local")
    result.add_argument("--cells", type=selected_cells, required=True)
    result.add_argument("--cycles", type=cycle_count, default=DEFAULT_CYCLES)
    result.add_argument("--query-timeout-seconds", type=positive, default=QUERY_TIMEOUT)
    result.add_argument("--wave-timeout-seconds", type=positive, default=WAVE_TIMEOUT)
    result.add_argument("--output-dir", type=Path, required=True)
    return result


def _call(job, targets, timeout):
    try:
        return MailboxClient("macos", targets[job["role"]]).call(
            job["operation"], job["args"], timeout)
    except Exception as error:
        detail = error.as_error() if isinstance(error, ControlProtocolError) else {
            "type": type(error).__name__, "message": str(error)}
        return {"ok": False, "error": detail}


def _batch_worker(connection, jobs, targets, timeout):
    os.setsid()
    try:
        with ThreadPoolExecutor(max_workers=min(MAX_CELLS, len(jobs))) as pool:
            pending = {pool.submit(_call, job, targets, timeout): job for job in jobs}
            for future in as_completed(pending):
                job = pending[future]
                connection.send((job["id"], {"request": job, "response": future.result()}))
    finally:
        connection.close()


def exchange(jobs, targets, timeout):
    context = multiprocessing.get_context("spawn")
    receiver, sender = context.Pipe(duplex=False)
    worker = context.Process(target=_batch_worker, args=(sender, jobs, targets, timeout))
    worker.start()
    sender.close()
    deadline, result = time.monotonic() + timeout, {}
    try:
        for _ in jobs:
            if not receiver.poll(max(0, deadline - time.monotonic())):
                break
            try:
                key, response = receiver.recv()
            except EOFError:
                break
            result[key] = response
    finally:
        receiver.close()
        _stop_worker(worker)
    for job in jobs:
        result.setdefault(job["id"], {"request": job, "response": {
            "ok": False, "error": {"code": "batch_timeout",
                                    "message": "No response before bounded batch deadline"}}})
    return result


def query_jobs(names, cells=None):
    return [{"id": role + "." + name, "role": role, "operation": "query." + name,
             "args": {"cells": cells} if name == "tool_targets" else {}}
            for role in ROLES for name in names]


def result_of(responses, key):
    response = responses[key]["response"]
    if response.get("ok") is not True or not isinstance(response.get("result"), dict):
        raise ValueError(f"{key}: {response.get('error', response)}")
    return response["result"]


def cursor(replay):
    values = tuple(replay.get(name) for name in (
        "canonicalGeneration", "lastExecutedSequence", "lastAppliedTick"))
    if any(not isinstance(value, int) or isinstance(value, bool) or value < 0
           for value in values):
        raise ValueError("malformed replay generation/sequence/tick")
    return values


def baseline(responses):
    cursors, watermarks = {}, {}
    for role in ROLES:
        _check_session(result_of(responses, role + ".session"), role)
        cursors[role] = cursor(result_of(responses, role + ".replay"))
        records = refusal_records(responses, role)
        watermarks[role] = max((item["ordinal"] for item in records), default=0)
    if cursors["host"][:2] != cursors["client"][:2]:
        raise ValueError(f"wave must begin at equal generation and command prefix: {cursors}")
    return {"cursors": cursors, "watermarks": watermarks}


def refusal_records(responses, role):
    records = result_of(responses, role + ".proposal_refusals").get("refusals")
    if not isinstance(records, list):
        raise ValueError(role + " refusal ledger is unavailable")
    for item in records:
        if (not isinstance(item, dict) or not isinstance(item.get("ordinal"), int)
                or isinstance(item["ordinal"], bool)):
            raise ValueError(role + " refusal record is malformed")
    return records


def action_jobs(cells, cycle, action):
    jobs = []
    for index, cell in enumerate(cells):
        owner = (index + cycle + (action == "cancel")) % len(ROLES)
        jobs.append({"id": f"{action}.{cell}", "role": ROLES[owner],
            "operation": "action.tool.cell_range", "args": {
                "action": action, "cell_start": cell, "cell_end": cell,
                "distance_from_origin": 0, "animation_delay": 0,
                "priority_class": "basic", "priority_value": PRIORITY,
                "enabled_filters": ["DIGPLACER"] if action == "cancel" else []}})
    return jobs


def submitted_keys(responses):
    keys = {role: set() for role in ROLES}
    for key, record in responses.items():
        payload = result_of(responses, key)
        causal = payload.get("causalKey")
        if payload.get("state") != "queued" or not isinstance(causal, str) or not causal:
            raise ValueError(f"{key} did not return a queued receipt with causalKey: {payload}")
        owner = record["request"]["role"]
        if causal in keys[owner]:
            raise ValueError("duplicate causal key in one action wave")
        keys[owner].add(causal)
    return keys


def markers(responses, cells, expected):
    worlds = set()
    for role in ROLES:
        rows = result_of(responses, role + ".tool_targets").get("cells")
        if not isinstance(rows, list) or len(rows) != len(cells):
            raise ValueError(role + " cell query has incomplete observations")
        by_cell = {row.get("cell"): row for row in rows}
        if set(by_cell) != set(cells):
            raise ValueError(role + " cell query omits or duplicates a chosen cell")
        for cell in cells:
            row = by_cell[cell]
            worlds.add(row.get("worldId"))
            if row.get("digPlaced") is not expected:
                return False
            if (row.get("solid") is not True or row.get("foundation") is not False
                    or row.get("constructable") is not False or row.get("visible") is not True):
                raise ValueError(f"{role} cell {cell} is no longer visible natural dig terrain: {row}")
    if len(worlds) != 1 or None in worlds:
        raise ValueError("chosen cells are not all in the same world on both peers")
    return True


def check_wave(responses, before, keys, expected):
    ready = True
    for role in ROLES:
        _check_session(result_of(responses, role + ".session"), role)
        current = cursor(result_of(responses, role + ".replay"))
        initial = before["cursors"][role]
        if current[0] != initial[0] or current[1] < initial[1] or current[1] > expected:
            raise ValueError(f"{role} unexpected execution prefix: baseline {initial}, now {current}, expected {expected}")
        for item in refusal_records(responses, role):
            if item["ordinal"] > before["watermarks"][role] and item.get("causalKey") in keys[role]:
                raise ValueError(f"{role} proposal refused: {item}")
        ready = ready and current[1] == expected
    return ready


def compare_after_wave(responses, generation, expected):
    payloads, indexed = {}, {}
    for role in ROLES:
        seals = parse_seal_payload(result_of(responses, role + ".state_hash_seals"))
        seals = [seal for seal in seals if seal["canonicalGeneration"] == generation
                 and seal["phase"]]
        payloads[role] = {"seals": seals}
        indexed[role] = {seal_key(seal): seal for seal in seals}
    verdict = compare_seals(payloads["host"], payloads["client"])
    shared = set(indexed["host"]) & set(indexed["client"])
    if not shared:
        return None
    if not verdict["passed"]:
        raise ValueError("; ".join(verdict["failures"]))
    fresh = [key for key in shared if key[2] == "PostExecution"
             and indexed["host"][key]["lastExecutedSequence"] >= expected]
    if not fresh:
        return None
    return {**verdict, "comparedSeals": len(fresh), "allSharedSeals": len(shared)}


def capture(context, label, jobs, timeout=None):
    timeout = context["args"].query_timeout_seconds if timeout is None else timeout
    responses = exchange(jobs, context["targets"], timeout)
    write_json(context["output"] / (label + ".json"), {
        "elapsedSeconds": time.monotonic() - context["started"], "responses": responses})
    return responses


def wait_for_wave(context, label, before, keys):
    args = context["args"]
    expected = before["cursors"]["host"][1] + len(args.cells)
    deadline, attempt = time.monotonic() + args.wave_timeout_seconds, 0
    while time.monotonic() < deadline:
        attempt += 1
        responses = capture(context, f"{label}-poll-{attempt:03d}",
            query_jobs(("session", "replay", "proposal_refusals", "tool_targets", "state_hash_seals"), args.cells),
            min(args.query_timeout_seconds, deadline - time.monotonic()))
        ready = check_wave(responses, before, keys, expected)
        effect = markers(responses, args.cells, label.endswith("dig"))
        agreement = compare_after_wave(responses, before["cursors"]["host"][0], expected)
        if ready and effect and agreement is not None:
            return {"expectedSequence": expected, "comparedSeals": agreement["comparedSeals"],
                    "polls": attempt, "causalKeys": {role: sorted(keys[role]) for role in ROLES}}
        time.sleep(max(0, min(POLL_INTERVAL, deadline - time.monotonic())))
    raise ValueError(f"{label}: timeout waiting for exact prefix {expected}, matching seals and marker effects; causalKeys={keys}")


def run_wave(context, cycle, action):
    args = context["args"]
    label = f"cycle-{cycle:03d}-{action}"
    context["activeWave"] = {"label": label, "causalKeys": {}}
    observed = capture(context, label + "-baseline", query_jobs(
        ("session", "replay", "proposal_refusals", "tool_targets"), args.cells))
    before = baseline(observed)
    context["activeWave"]["baselineCursors"] = before["cursors"]
    context["activeWave"]["expectedSequence"] = before["cursors"]["host"][1] + len(args.cells)
    if not markers(observed, args.cells, action == "cancel"):
        raise ValueError(label + ": marker baseline is wrong; no wave submitted")
    submitted = capture(context, label + "-submitted", action_jobs(args.cells, cycle, action))
    keys = submitted_keys(submitted)
    context["activeWave"]["causalKeys"] = {role: sorted(keys[role]) for role in ROLES}
    result = wait_for_wave(context, label, before, keys)
    write_json(context["output"] / (label + "-verdict.json"), {"passed": True, **result})
    return result


def preflight(context):
    jobs = [{"id": role, "role": role, "operation": "capabilities", "args": {}}
            for role in ROLES]
    responses = capture(context, "capabilities", jobs)
    for role in ROLES:
        descriptors = result_of(responses, role).get("actionCatalog", [])
        match = [item for item in descriptors if item.get("name") == "tool.cell_range"]
        if (len(match) != 1 or match[0].get("available") is not True
                or match[0].get("submissionKind") != "ProposalIntent"):
            raise ValueError(role + " lacks an available tool.cell_range proposal action")


def run(args):
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=False)
    context = {"args": args, "output": output, "started": time.monotonic(),
               "targets": {role: getattr(args, role) for role in ROLES}}
    write_json(output / "configuration.json", {**vars(args), "output_dir": str(output)})
    completed, failures = [], []
    try:
        preflight(context)
        for cycle in range(args.cycles):
            for action in ("dig", "cancel"):
                result = run_wave(context, cycle, action)
                completed.append({"cycle": cycle, "action": action, **result})
                print(json.dumps(completed[-1]), flush=True)
    except (Exception, KeyboardInterrupt) as error:
        failures.append(f"{type(error).__name__}: {error}")
    verdict = {"passed": not failures, "failures": failures, "completedWaves": completed,
               "failureWave": context.get("activeWave") if failures else None,
               "verifiedCommands": len(completed) * len(args.cells),
               "expectedCommands": args.cycles * len(args.cells) * 2,
               "durationSeconds": time.monotonic() - context["started"]}
    write_json(output / "verdict.json", verdict)
    return verdict


def main(argv=None):
    command = parser()
    args = command.parse_args(argv)
    if args.host == args.client:
        command.error("host and client must be different endpoints")
    verdict = run(args)
    print(json.dumps(verdict, indent=2))
    return 0 if verdict["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
