#!/usr/bin/env python3
"""Arm before joining, then freeze and fetch both peers' durable diagnostic bundles."""
import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import json
from pathlib import Path, PurePosixPath
import re
import shlex
import subprocess
import sys
import uuid

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from scripts.oni_control import MailboxClient
from scripts.oni_target import SAFE_TARGET

ROLES = ("host", "client")
MAX_MANIFEST_BYTES = 64 * 1024 * 1024
MAX_FILE_BYTES = 64 * 1024 * 1024
MAX_BUNDLE_BYTES = 768 * 1024 * 1024
MAX_FILES = 8192


def run_id(value):
    if not isinstance(value, str) or not re.fullmatch(r"[A-Za-z0-9_-]{1,64}", value):
        raise ValueError("runId must contain 1–64 ASCII letters, digits, underscores or hyphens")
    return value


def call(target, operation, args, timeout):
    response = MailboxClient("macos", target).call(operation, args, timeout)
    if response.get("ok") is not True or not isinstance(response.get("result"), dict):
        raise RuntimeError(f"{operation}: {response.get('error', response)}")
    return response["result"]


def _both(targets, function):
    results, errors = {}, []
    with ThreadPoolExecutor(max_workers=2) as pool:
        pending = {pool.submit(function, role, targets[role]): role for role in ROLES}
        for future in as_completed(pending):
            role = pending[future]
            try:
                results[role] = future.result()
            except Exception as error:
                errors.append(f"{role}: {type(error).__name__}: {error}")
    return results, errors


def arm(targets, identifier, timeout=15.0):
    identifier = run_id(identifier)
    def start(role, target):
        status = call(target, "action.diagnostics.desync_capture",
                      {"operation": "arm", "runId": identifier}, timeout)
        if status.get("runId") != identifier or status.get("enabled") is not True:
            raise RuntimeError(f"recorder did not acknowledge arming: {status}")
        return status
    results, errors = _both(targets, start)
    if errors:
        # Preserve any peer that armed successfully; never leave an unnoticed
        # recorder running when its partner cannot participate.
        for role in results:
            try:
                call(targets[role], "action.diagnostics.desync_capture",
                     {"operation": "freeze"}, timeout)
            except Exception as error:
                errors.append(f"{role}: partial-arm freeze failed: {error}")
        raise RuntimeError("; ".join(errors))
    return results


def attach(targets, identifier, timeout=15.0):
    identifier = run_id(identifier)
    def check(role, target):
        status = call(target, "query.desync_capture", {}, timeout)
        if status.get("runId") != identifier or not (status.get("enabled") or status.get("frozen")):
            raise RuntimeError(f"capture {identifier} is unavailable; observed runId={status.get('runId')}, "
                               f"enabled={status.get('enabled')}, frozen={status.get('frozen')}")
        return status
    results, errors = _both(targets, check)
    if errors:
        raise RuntimeError("; ".join(errors))
    return results


def read_file(target, path, limit, timeout):
    if limit < 0:
        raise ValueError("capture bundle byte budget exhausted")
    if target != "local" and (SAFE_TARGET.fullmatch(target) is None or target.startswith("-")):
        raise ValueError("invalid SSH target")
    if not isinstance(path, str) or not Path(path).is_absolute() or "\x00" in path:
        raise ValueError("capture file must have an absolute path")
    if target == "local":
        with Path(path).open("rb") as stream:
            data = stream.read(limit + 1)
    else:
        result = subprocess.run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
            target, f"head -c {limit + 1} -- {shlex.quote(path)}"],
            capture_output=True, timeout=timeout, check=True)
        data = result.stdout
    if len(data) > limit:
        raise ValueError(f"capture file exceeds {limit} bytes: {path}")
    return data


def _relative_file(name):
    if not isinstance(name, str) or not name or "\\" in name or "\x00" in name:
        raise ValueError("invalid capture artifact path")
    path = PurePosixPath(name)
    if path.is_absolute() or ".." in path.parts or str(path) != name:
        raise ValueError("capture artifact path escapes its directory")
    return path


def fetch_bundle(target, directory, destination, identifier, timeout=30.0):
    if not isinstance(directory, str) or not Path(directory).is_absolute():
        raise ValueError("capture has no exported directory")
    base = Path(directory)
    raw = read_file(target, str(base / "manifest.json"), MAX_MANIFEST_BYTES, timeout)
    manifest = json.loads(raw)
    if manifest.get("schemaVersion") != 1 or manifest.get("runId") != identifier:
        raise ValueError("capture manifest version/runId does not match this test")
    frames = manifest.get("frames")
    if not isinstance(frames, list) or len(frames) > MAX_FILES:
        raise ValueError("capture manifest has invalid or excessive frames")
    # Newest evidence first: a partial transfer should preferentially preserve
    # the failure window, rather than spending its budget on the pre-join prefix.
    names = sorted({_relative_file(frame["gridFile"]) for frame in frames}, key=str, reverse=True)
    destination.mkdir(parents=True, exist_ok=False)
    (destination / "manifest.json").write_bytes(raw)
    if target != "local":
        from scripts.oni_capture_transfer import fetch_remote_files
        result = fetch_remote_files(target, directory, [str(name) for name in names],
                                    destination, timeout, MAX_BUNDLE_BYTES - len(raw))
        warnings = []
        remaining = [str(name) for name in names if not (destination / str(name)).is_file()]
        if remaining and result["files"]:
            # One bounded, read-only resume of missing files. Already validated
            # files are not transferred again or overwritten.
            warnings = result["errors"]
            retry = fetch_remote_files(target, directory, remaining, destination, timeout,
                                       MAX_BUNDLE_BYTES - len(raw) - result["bytes"])
            result = {"files": result["files"] + retry["files"],
                      "bytes": result["bytes"] + retry["bytes"], "errors": retry["errors"]}
        return {"directory": str(destination), "files": result["files"] + 1,
                "bytes": result["bytes"] + len(raw), "errors": result["errors"],
                "transferWarnings": warnings}
    total, errors, copied = len(raw), [], 0
    for name in names:
        try:
            source = base / str(name)
            if target == "local" and not source.resolve().is_relative_to(base.resolve()):
                raise ValueError("capture artifact symlink escapes its directory")
            data = read_file(target, str(source), min(MAX_FILE_BYTES, MAX_BUNDLE_BYTES - total), timeout)
            output = destination / str(name)
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(data)
            total += len(data)
            copied += 1
        except Exception as error:
            errors.append(f"{name}: {type(error).__name__}: {error}")
    return {"directory": str(destination), "files": copied + 1, "bytes": total, "errors": errors}


def collect(targets, output, identifier, timeout=30.0, known_statuses=None):
    """Attempt every endpoint even after session failure; report partial evidence."""
    identifier = run_id(identifier)
    output = Path(output)
    output.mkdir(parents=True, exist_ok=False)
    def freeze(role, target):
        try:
            status = call(target, "query.desync_capture", {}, timeout)
        except Exception as error:
            cached = (known_statuses or {}).get(role, {})
            if cached.get("runId") != identifier or not cached.get("directory"):
                raise
            # A normal process exit flushes its recorder before the mailbox
            # disappears. Recover only the exact directory acknowledged by arm.
            path = str(Path(cached["directory"]) / "manifest.json")
            manifest = json.loads(read_file(target, path, MAX_MANIFEST_BYTES, timeout))
            if manifest.get("runId") != identifier or manifest.get("frozen") is not True:
                raise ValueError("cached capture has no completed frozen manifest") from error
            return {**cached, "frozen": True, "enabled": False, "recoveredFromDisk": True,
                    "controlUnavailable": str(error), "reason": manifest.get("reason")}
        if status.get("runId") != identifier:
            raise ValueError("refusing to freeze a different diagnostic run")
        if not status.get("frozen"):
            status = call(target, "action.diagnostics.desync_capture",
                          {"operation": "freeze"}, timeout)
        return status
    # Freeze the client first. Freezing the authority's recorder while a slow
    # client status request is in flight can discard the host side of a later
    # client desync, even though the host continues publishing ticks.
    statuses, errors = {}, []
    for role in ("client", "host"):
        try:
            statuses[role] = freeze(role, targets[role])
        except Exception as error:
            errors.append(f"{role}: {type(error).__name__}: {error}")
    (output / "capture-status.json").write_text(json.dumps(
        {"runId": identifier, "targets": statuses, "errors": errors}, indent=2) + "\n")
    def fetch(role, target):
        status = statuses.get(role)
        if status is None:
            raise ValueError("no frozen capture status")
        return fetch_bundle(target, status.get("directory"), output / role, identifier, timeout)
    bundles, fetch_errors = _both(targets, fetch)
    errors.extend(fetch_errors)
    for role, bundle in bundles.items():
        errors.extend(f"{role}: {error}" for error in bundle["errors"])
    report = None
    if len(bundles) == 2:
        try:
            from scripts.oni_desync_report import compare_runs
            report = compare_runs(output / "host", output / "client", output / "comparison")
        except Exception as error:
            errors.append(f"comparison: {type(error).__name__}: {error}")
    result = {"runId": identifier, "bundles": bundles, "errors": errors,
              "report": report, "complete": not errors and report is not None
              and report.get("complete") is True}
    (output / "collection.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n")
    return result


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("arm", "collect"))
    parser.add_argument("--host", default="local")
    parser.add_argument("--client", default="mm")
    parser.add_argument("--run-id")
    parser.add_argument("--output-dir", type=Path)
    parser.add_argument("--capture-status-file", type=Path,
                        help="Arm response used for exact-directory recovery after the game exits.")
    parser.add_argument("--timeout-seconds", type=float, default=120.0,
                        help="Bound for each control/file request and the single SSH bundle transfer.")
    args = parser.parse_args(argv)
    import math
    if not math.isfinite(args.timeout_seconds) or args.timeout_seconds <= 0:
        parser.error("timeout-seconds must be finite and positive")
    if args.host == args.client:
        parser.error("host and client must be different endpoints")
    identifier = args.run_id or uuid.uuid4().hex
    targets = {role: getattr(args, role) for role in ROLES}
    if args.operation == "arm":
        result = {"runId": identifier, "targets": arm(targets, identifier, args.timeout_seconds)}
    else:
        if not args.run_id or not args.output_dir:
            parser.error("collect requires --run-id and --output-dir")
        cached = None
        if args.capture_status_file:
            cached = json.loads(args.capture_status_file.read_text())
            cached = cached.get("targets", cached)
        result = collect(targets, args.output_dir, identifier, args.timeout_seconds, cached)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result.get("complete", True) else 1


if __name__ == "__main__":
    raise SystemExit(main())
