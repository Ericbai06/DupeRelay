#!/usr/bin/env python3
import argparse
import json
import math
import os
from pathlib import Path
import re
import shlex
import sys
import time
from typing import Any, Callable
import uuid

if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from scripts.oni_control_protocol import (
    ControlProtocolError,
    MailboxPaths,
    atomic_write_json,
    decode_json,
    encode_json,
    make_request,
    validate_response_size,
)
from scripts.oni_target import (
    MacTargetAdapter,
    Target,
    WindowsTargetAdapter,
    create_target_adapter,
)


POLL_INTERVAL = 0.1
BOTH_ALLOWED = frozenset({"capabilities", "query"})
SESSION_JOIN_CONNECT_TIMEOUT = 30.0
SESSION_JOIN_WORLD_LOAD_TIMEOUT = 120.0
SESSION_JOIN_SYNC_STALL_TIMEOUT = 45.0
SESSION_JOIN_TOTAL_TIMEOUT = 600.0
SESSION_SYNC_PHASE_ORDER = {
    "connecting": 0,
    "transportConnected": 1,
    "canonicalCutScheduled": 2,
    "canonicalCapturing": 3,
    "canonicalSnapshotReady": 4,
    "canonicalQuorumReady": 5,
    "worldLoading": 6,
    "worldLoadLoading": 6,
    "worldLoadAwaitingWorldSpawn": 7,
    "deterministicBaseline": 8,
    "deterministicBaselineDeferred": 9,
    "worldData": 10,
    "worldBaseline": 10,
    "gridConvergence": 11,
    "worldLoadContinuing": 12,
    "worldLoadCompleted": 13,
    "readyReplay": 14,
    "readyCommitted": 15,
}
SESSION_CANONICAL_STATE_ORDER = {
    "Empty": 0,
    "CutScheduled": 1,
    "Capturing": 2,
    "Ready": 3,
    "Failed": 4,
}
SESSION_WORLD_LOAD_PHASE_ORDER = {
    "Idle": 0,
    "Loading": 1,
    "AwaitingWorldSpawn": 2,
    "Continuing": 3,
    "Completed": 4,
    "Failed": 5,
}
SEMANTIC_NAME_PATTERN = re.compile(
    r"^[a-z][a-z0-9_-]*(?:\.[a-z][a-z0-9_-]*)*$")
TEST_NAME_PATTERN = re.compile(r"^[A-Za-z][A-Za-z0-9_.-]*$")


def positive_float(value: str) -> float:
    parsed = float(value)
    if not math.isfinite(parsed) or parsed <= 0:
        raise argparse.ArgumentTypeError("value must be finite and positive")
    return parsed


def json_object(value: str) -> dict[str, Any]:
    source = value
    if value.startswith("@"):
        path = Path(value[1:])
        try:
            source = path.read_text(encoding="utf-8")
        except OSError as error:
            raise argparse.ArgumentTypeError(
                f"cannot read args file: {path}") from error
    try:
        parsed = json.loads(source)
    except json.JSONDecodeError as error:
        raise argparse.ArgumentTypeError("args must be valid JSON") from error
    if not isinstance(parsed, dict):
        raise argparse.ArgumentTypeError("args must be a JSON object")
    return parsed


def semantic_name(value: str) -> str:
    if SEMANTIC_NAME_PATTERN.fullmatch(value) is None:
        raise argparse.ArgumentTypeError("name must start lowercase and be identifier-like")
    return value


def test_name(value: str) -> str:
    if TEST_NAME_PATTERN.fullmatch(value) is None:
        raise argparse.ArgumentTypeError("test name must be identifier-like")
    return value


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="ONI AgentBridge mailbox v1 client")
    parser.add_argument("--target", choices=("host", "client", "both"), required=True)
    parser.add_argument("--timeout", type=positive_float, default=120.0)
    parser.add_argument("--host", default=os.environ.get("ONI_CONTROL_HOST", "local"))
    parser.add_argument("--client", default=os.environ.get(
        "ONI_CONTROL_CLIENT", "eric@100.87.209.104"))
    parser.add_argument("--host-platform", choices=("macos", "windows"),
                        default=os.environ.get("ONI_CONTROL_HOST_PLATFORM", "macos"))
    parser.add_argument("--client-platform", choices=("macos", "windows"),
                        default=os.environ.get("ONI_CONTROL_CLIENT_PLATFORM", "macos"))
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("capabilities")
    _add_named_command(commands, "query", "domain")
    _add_named_command(commands, "action", "name")
    _add_session_command(commands)
    screenshot = commands.add_parser("screenshot")
    screenshot.add_argument("--args", type=json_object, default={})
    test = commands.add_parser("test")
    test.add_argument("--name", type=test_name, required=True)
    test.add_argument("--args", type=json_object, default={})
    return parser


def _add_named_command(commands, command: str, field: str) -> None:
    subcommand = commands.add_parser(command)
    subcommand.add_argument(field, type=semantic_name)
    subcommand.add_argument("--args", type=json_object, default={})


def _add_session_command(commands) -> None:
    session = commands.add_parser("session")
    actions = session.add_subparsers(dest="session_action", required=True)
    host = actions.add_parser("host")
    host.add_argument("--transport", choices=("steam", "lan"), required=True)
    host.add_argument("--address")
    host.add_argument("--port", type=int)
    join = actions.add_parser("join")
    join.add_argument("--transport", choices=("steam", "lan"), required=True)
    join.add_argument("--address")
    join.add_argument("--port", type=int)
    join.add_argument("--lobby-code")
    actions.add_parser("leave")
    actions.add_parser("exit")
    actions.add_parser("quit")


def operation_for(args) -> tuple[str, dict[str, Any]]:
    if args.command == "capabilities":
        return "capabilities", {}
    if args.command == "query":
        return f"query.{args.domain}", args.args
    if args.command == "action":
        return f"action.{args.name}", args.args
    if args.command == "session":
        return f"session.{args.session_action}", _session_payload(args)
    if args.command == "screenshot":
        return "screenshot", args.args
    return f"test.{args.name}", args.args


def _session_payload(args) -> dict[str, Any]:
    if args.session_action in {"leave", "exit", "quit"}:
        return {}
    if args.transport == "lan":
        if not args.address or args.port is None:
            raise ControlProtocolError(
                "invalid_args", "LAN session requires --address and --port")
        if not 1 <= args.port <= 65534:
            raise ControlProtocolError(
                "invalid_args", "LAN port must be between 1 and 65534")
        if getattr(args, "lobby_code", None):
            raise ControlProtocolError(
                "invalid_args", "LAN session does not accept --lobby-code")
        return {
            "transport": "lan",
            "address": args.address,
            "port": args.port,
        }
    if args.address is not None or args.port is not None:
        raise ControlProtocolError(
            "invalid_args", "Steam session does not accept LAN endpoint flags")
    if args.session_action == "join":
        if not args.lobby_code:
            raise ControlProtocolError(
                "invalid_args", "Steam join requires --lobby-code")
        return {"transport": "steam", "lobbyCode": args.lobby_code}
    return {"transport": "steam"}


def resolve_endpoint_specs(args) -> list[tuple[str, str, str]]:
    if args.target == "both" and args.command not in BOTH_ALLOWED:
        raise ControlProtocolError(
            "target_not_allowed",
            f"{args.command} does not allow --target both",
        )
    roles = ("host", "client") if args.target == "both" else (args.target,)
    return [(role, getattr(args, f"{role}_platform"), getattr(args, role))
            for role in roles]


class MailboxTransport:
    def __init__(self, platform: str, name: str):
        self.platform = platform
        self.name = name
        self.adapter = create_target_adapter(platform, name)
        self.paths = MailboxPaths(self.adapter.game_data_root())

    def write_request(self, path, value: dict[str, Any]) -> None:
        if self.platform == "macos" and self.name == "local":
            atomic_write_json(Path(path), value)
            return
        payload = encode_json(value)
        if isinstance(self.adapter, MacTargetAdapter):
            self._write_remote_macos(path, payload)
            return
        if isinstance(self.adapter, WindowsTargetAdapter):
            self._write_remote_windows(path, payload)
            return
        raise ControlProtocolError("unsupported_target", "unsupported target adapter")

    def _write_remote_macos(self, path, payload: str) -> None:
        destination = shlex.quote(str(path))
        directory = shlex.quote(str(path.parent))
        command = (
            f"umask 077; mkdir -p {directory}; "
            f"if test -e {destination}; then exit 17; fi; "
            f"temporary={destination}.agent.$$; "
            "trap 'rm -f \"$temporary\"' EXIT; "
            "cat > \"$temporary\"; mv \"$temporary\" "
            f"{destination}; trap - EXIT"
        )
        Target(self.name)._remote(command, payload)

    def _write_remote_windows(self, path, payload: str) -> None:
        destination = str(path).replace("'", "''")
        directory = str(path.parent).replace("'", "''")
        escaped_payload = payload.replace("'", "''")
        script = (
            f"$d='{directory}';$p='{destination}';"
            "[IO.Directory]::CreateDirectory($d)|Out-Null;"
            "if(Test-Path -LiteralPath $p){throw 'request id conflict'};"
            "$t=$p+'.agent.'+$PID;"
            "try{"
            f"[IO.File]::WriteAllText($t,'{escaped_payload}',"
            "(New-Object Text.UTF8Encoding($false)));"
            "Move-Item -LiteralPath $t -Destination $p"
            "}finally{if(Test-Path -LiteralPath $t){"
            "Remove-Item -LiteralPath $t -Force}}"
        )
        self.adapter._powershell(script)

    def response_exists(self, path) -> bool:
        return self.adapter.exists(path)

    def read_response(self, path) -> str:
        return self.adapter.read_text(path)

    def response_size(self, path) -> int:
        return self.adapter.size(path)

    def game_running(self) -> bool:
        return self.adapter.game_running()


class MailboxClient:
    def __init__(self, platform: str, name: str,
                 transport_factory: Callable = MailboxTransport):
        self.transport = transport_factory(platform, name)

    def call(self, op: str, args: dict[str, Any], timeout: float,
             request_id: str | None = None) -> dict[str, Any]:
        if not self.transport.game_running():
            raise ControlProtocolError(
                "game_not_running", "Oxygen Not Included is not running", True)
        request_id = request_id or uuid.uuid4().hex
        request = make_request(request_id, op, args)
        request_path = self.transport.paths.request(request_id)
        response_path = self.transport.paths.response(request_id)
        self.transport.write_request(request_path, request)
        return self._wait_for_response(response_path, request_id, timeout)

    def _wait_for_response(self, path, request_id: str,
                           timeout: float) -> dict[str, Any]:
        deadline = time.monotonic() + timeout
        while True:
            if self.transport.response_exists(path):
                validate_response_size(self.transport.response_size(path))
                return decode_json(self.transport.read_response(path), request_id)
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise ControlProtocolError(
                    "response_timeout",
                    f"no response for request {request_id} within {timeout:g}s",
                    True,
                    {"id": request_id},
                )
            time.sleep(min(POLL_INTERVAL, remaining))


def execute(args, client_factory: Callable = MailboxClient) -> dict[str, Any]:
    op, payload = operation_for(args)
    endpoint_specs = resolve_endpoint_specs(args)
    if args.target != "both":
        _, platform, name = endpoint_specs[0]
        client = client_factory(platform, name)
        if args.command == "action":
            _require_action_capability(client, args.name, args.timeout)
        try:
            response = client.call(op, payload, args.timeout)
        except ControlProtocolError as error:
            if args.command != "session" or error.code != "response_timeout":
                raise
            response = _unknown_session_outcome_response(
                op, error.code, error.details.get("id"))
        if args.command == "action" and response.get("ok") is True:
            return _verify_action(args, response, client_factory)
        if args.command == "session":
            if response.get("ok") is not True:
                error = response.get("error", {})
                if error.get("code") != "interrupted_unknown_outcome":
                    return response
                response = _unknown_session_outcome_response(
                    op, str(error["code"]), response.get("id"))
            if args.session_action == "quit":
                return _wait_for_game_quit(args, response, client)
            return _wait_for_session(args, response, client)
        return response
    return _execute_both(endpoint_specs, op, payload, args.timeout, client_factory)


def _unknown_session_outcome_response(
        operation: str, code: str, request_id: Any) -> dict[str, Any]:
    return {
        "v": 1,
        "id": request_id if isinstance(request_id, str) else "unknown-outcome",
        "ok": True,
        "result": {
            "state": "outcome-unknown",
            "outcomeRecovery": {
                "code": code,
                "strategy": "query.session",
            },
        },
    }


def _require_action_capability(client, action: str, timeout: float) -> None:
    response = client.call("capabilities", {}, timeout)
    if response.get("ok") is not True:
        error = response.get("error", {})
        raise ControlProtocolError(
            str(error.get("code", "capabilities_failed")),
            str(error.get("message", "AgentBridge capabilities failed")),
            bool(error.get("retryable", False)),
        )
    result = response.get("result")
    catalog = result.get("actionCatalog") if isinstance(result, dict) else None
    if not isinstance(catalog, list):
        raise ControlProtocolError(
            "invalid_capabilities",
            "AgentBridge capabilities omitted actionCatalog",
        )
    descriptor = next(
        (
            entry for entry in catalog
            if isinstance(entry, dict) and entry.get("name") == action
        ),
        None,
    )
    if descriptor is None:
        raise ControlProtocolError(
            "unsupported_action",
            f"{action}: action is not present in the production catalog",
        )
    if descriptor.get("available") is not True:
        reason = descriptor.get("unavailableReason")
        if not isinstance(reason, str) or not reason.strip():
            raise ControlProtocolError(
                "invalid_capabilities",
                f"{action}: unavailable action has no catalog reason",
            )
        raise ControlProtocolError(
            "action_unavailable",
            f"{action}: {reason}",
            details={"action": action, "unavailableReason": reason},
        )


class _SessionJoinLease:
    def __init__(self, started_at: float):
        self.started_at = started_at
        self.total_deadline = started_at + SESSION_JOIN_TOTAL_TIMEOUT
        self.transport_deadline = started_at + SESSION_JOIN_CONNECT_TIMEOUT
        self.world_load_deadline: float | None = None
        self.last_progress_at: float | None = None
        self.connection_generation = 0
        self.canonical_generation = 0
        self.snapshot_generation = 0
        self.world_load_operation_generation = 0
        self.applied_through = -1
        self.journal_frame_count = -1
        self.journal_bytes = -1
        self.last_ordinal = -1
        self.tail_through_ordinal = -1
        self.snapshot_ready = False
        self.global_peer_quorum_ready = False
        self.sync_phase: str | None = None
        self.sync_phase_rank = -1
        self.canonical_state: str | None = None
        self.canonical_state_rank = -1
        self.world_load_phase: str | None = None
        self.world_load_phase_rank = -1
        self.progress_revision = -1
        self.reported_progress_at: float | None = None
        self.transport_connected = False

    def observe(self, state: dict[str, Any], now: float) -> None:
        connected = state.get("transportConnected") is True
        if connected and not self.transport_connected:
            self.world_load_deadline = now + SESSION_JOIN_WORLD_LOAD_TIMEOUT
        elif not connected and self.transport_connected:
            self.transport_deadline = now + SESSION_JOIN_CONNECT_TIMEOUT
            self.world_load_deadline = None
            self.last_progress_at = None
            self.reported_progress_at = None
            self.canonical_generation = 0
            self.snapshot_generation = 0
            self.world_load_operation_generation = 0
            self.applied_through = -1
            self.journal_frame_count = -1
            self.journal_bytes = -1
            self.last_ordinal = -1
            self.tail_through_ordinal = -1
            self.snapshot_ready = False
            self.global_peer_quorum_ready = False
            self.sync_phase = None
            self.sync_phase_rank = -1
            self.canonical_state = None
            self.canonical_state_rank = -1
            self.world_load_phase = None
            self.world_load_phase_rank = -1
            self.progress_revision = -1
        self.transport_connected = connected
        if not connected:
            return

        reported_age = _non_negative_int(
            state.get("lastProgressAgeMs"), -1)
        world_load_phase = _world_load_value(
            state, "worldLoadPhase", "phase")
        tail_replay_phase = world_load_phase == "AwaitingTailReplay"

        progressed = False
        connection_generation = _non_negative_int(
            state.get("connectionGeneration"), 0)
        stale_connection = (
            connection_generation > 0
            and connection_generation < self.connection_generation
        )
        if connection_generation > self.connection_generation:
            self.connection_generation = connection_generation
            self.world_load_deadline = now + SESSION_JOIN_WORLD_LOAD_TIMEOUT
            self.last_progress_at = None
            self.reported_progress_at = None
            self._reset_join_point_progress()

        canonical_generation = _non_negative_int(
            state.get("canonicalGeneration"), 0)
        stale_canonical = (
            canonical_generation > 0
            and canonical_generation < self.canonical_generation
        )
        if (not stale_connection
                and canonical_generation > self.canonical_generation):
            self.canonical_generation = canonical_generation
            self._reset_canonical_progress()
            progressed = True

        generation = _non_negative_int(state.get("snapshotGeneration"), 0)
        applied = _non_negative_int(state.get("appliedThrough"), -1)
        stale_generation = (
            generation > 0 and generation < self.snapshot_generation)
        if (not stale_connection
                and generation > self.snapshot_generation):
            self.snapshot_generation = generation
            self.applied_through = -1
            self.sync_phase = None
            self.sync_phase_rank = -1
            self.progress_revision = -1
            progressed = True

        sync_phase = state.get("syncPhase")
        if (not stale_connection
                and not stale_generation
                and isinstance(sync_phase, str) and sync_phase):
            phase_rank = SESSION_SYNC_PHASE_ORDER.get(sync_phase, -1)
            if phase_rank > self.sync_phase_rank:
                if self.sync_phase_rank >= 0:
                    progressed = True
                    self.applied_through = -1
                    self.progress_revision = -1
                self.sync_phase_rank = phase_rank
                self.sync_phase = sync_phase
            elif self.sync_phase is None:
                self.sync_phase = sync_phase
            elif phase_rank == self.sync_phase_rank:
                self.sync_phase = sync_phase

        canonical_state = state.get("canonicalState")
        if (not stale_connection
                and not stale_canonical
                and not tail_replay_phase
                and isinstance(canonical_state, str)
                and canonical_state):
            canonical_rank = SESSION_CANONICAL_STATE_ORDER.get(
                canonical_state, -1)
            if canonical_rank > self.canonical_state_rank:
                if self.canonical_state_rank >= 0:
                    progressed = True
                self.canonical_state_rank = canonical_rank
                self.canonical_state = canonical_state
            elif self.canonical_state is None:
                self.canonical_state = canonical_state
            elif canonical_rank == self.canonical_state_rank:
                self.canonical_state = canonical_state

        world_load_generation = _non_negative_int(
            _world_load_value(
                state,
                "worldLoadOperationGeneration",
                "operationGeneration",
            ),
            0,
        )
        stale_world_load = (
            world_load_generation > 0
            and world_load_generation < self.world_load_operation_generation
        )
        if (not stale_connection
                and world_load_generation
                > self.world_load_operation_generation):
            self.world_load_operation_generation = world_load_generation
            self.world_load_phase = None
            self.world_load_phase_rank = -1
            progressed = True
        if (not stale_connection
                and not stale_world_load
                and isinstance(world_load_phase, str)
                and world_load_phase):
            world_load_rank = SESSION_WORLD_LOAD_PHASE_ORDER.get(
                world_load_phase, -1)
            if world_load_rank > self.world_load_phase_rank:
                if self.world_load_phase_rank >= 0:
                    progressed = True
                self.world_load_phase_rank = world_load_rank
                self.world_load_phase = world_load_phase
            elif self.world_load_phase is None:
                self.world_load_phase = world_load_phase
            elif world_load_rank == self.world_load_phase_rank:
                self.world_load_phase = world_load_phase

        if (not stale_connection
                and not stale_generation
                and not tail_replay_phase
                and generation == self.snapshot_generation
                and applied > self.applied_through):
            self.applied_through = applied
            progressed = True

        if not stale_connection and not stale_canonical:
            if not tail_replay_phase:
                for field, attribute in (
                        ("journalFrameCount", "journal_frame_count"),
                        ("journalBytes", "journal_bytes"),
                        ("lastOrdinal", "last_ordinal")):
                    value = _non_negative_int(state.get(field), -1)
                    if value > getattr(self, attribute):
                        setattr(self, attribute, value)
                        progressed = True
            tail_through = _non_negative_int(
                state.get("tailThroughOrdinal"), -1)
            if (tail_replay_phase
                    and tail_through > self.tail_through_ordinal):
                self.tail_through_ordinal = tail_through
                progressed = True
            if (state.get("snapshotReady") is True
                    and not self.snapshot_ready):
                self.snapshot_ready = True
                progressed = True
            if (state.get("globalPeerQuorumReady") is True
                    and not self.global_peer_quorum_ready):
                self.global_peer_quorum_ready = True
                progressed = True

        revision = _non_negative_int(state.get("progressRevision"), -1)
        if (not stale_connection
                and not stale_generation
                and not tail_replay_phase
                and revision > self.progress_revision):
            self.progress_revision = revision
            progressed = True

        if progressed:
            self._record_progress(now, reported_age)
        self._record_reported_progress(now, reported_age, progressed)

    def _reset_join_point_progress(self) -> None:
        self.canonical_generation = 0
        self.snapshot_generation = 0
        self.world_load_operation_generation = 0
        self.sync_phase = None
        self.sync_phase_rank = -1
        self.world_load_phase = None
        self.world_load_phase_rank = -1
        self._reset_canonical_progress()

    def _reset_canonical_progress(self) -> None:
        self.applied_through = -1
        self.journal_frame_count = -1
        self.journal_bytes = -1
        self.last_ordinal = -1
        self.tail_through_ordinal = -1
        self.snapshot_ready = False
        self.global_peer_quorum_ready = False
        self.canonical_state = None
        self.canonical_state_rank = -1
        self.progress_revision = -1

    def _record_progress(self, now: float, reported_age_ms: int) -> None:
        if self.last_progress_at is None and reported_age_ms >= 0:
            self.last_progress_at = now - reported_age_ms / 1000.0
            return
        self.last_progress_at = now

    def _record_reported_progress(
            self, now: float, reported_age_ms: int, progressed: bool) -> None:
        if reported_age_ms < 0:
            return
        reported_at = now - reported_age_ms / 1000.0
        if self.reported_progress_at is None or progressed:
            self.reported_progress_at = reported_at
        else:
            self.reported_progress_at = min(
                self.reported_progress_at, reported_at)

    def expired(self, now: float) -> tuple[str, float] | None:
        if now >= self.total_deadline:
            return "total", SESSION_JOIN_TOTAL_TIMEOUT
        if not self.transport_connected and now >= self.transport_deadline:
            return "connect", SESSION_JOIN_CONNECT_TIMEOUT
        if self.last_progress_at is not None:
            if now - self.last_progress_at >= SESSION_JOIN_SYNC_STALL_TIMEOUT:
                return "sync_stall", SESSION_JOIN_SYNC_STALL_TIMEOUT
            return None
        if (self.transport_connected and self.world_load_deadline is not None
                and now >= self.world_load_deadline):
            return "world_load", SESSION_JOIN_WORLD_LOAD_TIMEOUT
        return None

    def phase(self, state: dict[str, Any]) -> str:
        sync_phase = state.get("syncPhase")
        if isinstance(sync_phase, str) and sync_phase:
            return sync_phase
        if self.sync_phase is not None:
            return self.sync_phase
        if not self.transport_connected:
            return "connecting"
        if self.last_progress_at is not None:
            return "synchronizing"
        return "worldLoading"

    def last_progress_age_ms(self, now: float) -> int | None:
        if self.last_progress_at is None:
            return None
        return max(0, round((now - self.last_progress_at) * 1000))

    def game_last_progress_age_ms(self, now: float) -> int | None:
        if self.reported_progress_at is None:
            return None
        return max(0, round((now - self.reported_progress_at) * 1000))


def _non_negative_int(value: Any, fallback: int) -> int:
    return value if isinstance(value, int) and not isinstance(value, bool) and value >= 0 else fallback


def _world_load_value(
        state: dict[str, Any], flat_name: str, nested_name: str) -> Any:
    value = state.get(flat_name)
    if value is not None:
        return value
    world_load = state.get("worldLoad")
    if isinstance(world_load, dict):
        return world_load.get(nested_name)
    return None


def _wait_for_session(args, response: dict[str, Any], client) -> dict[str, Any]:
    started_at = time.monotonic()
    join_lease = (
        _SessionJoinLease(started_at)
        if args.session_action == "join"
        else None
    )
    deadline = (
        join_lease.total_deadline
        if join_lease is not None
        else started_at + args.timeout
    )
    observed: dict[str, Any] = {}
    last_query_error: dict[str, Any] | None = None
    while time.monotonic() < deadline:
        remaining = max(0.1, deadline - time.monotonic())
        try:
            query = client.call("query.session", {}, min(2.0, remaining))
        except ControlProtocolError as error:
            last_query_error = error.as_error()
        else:
            if query.get("ok") is True:
                last_query_error = None
                observed = query.get("result", {})
                now = time.monotonic()
                if join_lease is not None:
                    join_lease.observe(observed, now)
                if _session_failed(args, observed):
                    raise ControlProtocolError(
                        "session_failed",
                        _session_failure_message(
                            args.session_action, observed),
                        False,
                        {"session": observed},
                    )
                if _session_complete(args, observed):
                    result = dict(response["result"])
                    result["session"] = observed
                    if observed.get("lobbyCode"):
                        result["lobbyCode"] = observed["lobbyCode"]
                    result["state"] = "completed"
                    return {**response, "result": result}
        now = time.monotonic()
        if join_lease is not None:
            expired = join_lease.expired(now)
            if expired is not None:
                lease, timeout = expired
                details = {
                    "lease": lease,
                    "phase": join_lease.phase(observed),
                    "lastProgressAgeMs":
                        join_lease.last_progress_age_ms(now),
                    "gameLastProgressAgeMs":
                        join_lease.game_last_progress_age_ms(now),
                    "session": observed,
                }
                if last_query_error is not None:
                    details["lastQueryError"] = last_query_error
                raise ControlProtocolError(
                    "session_timeout",
                    f"session.join {lease} lease expired after {timeout:g}s",
                    True,
                    details,
                )
        time.sleep(min(POLL_INTERVAL, max(0, deadline - time.monotonic())))
    if join_lease is not None:
        now = time.monotonic()
        raise ControlProtocolError(
            "session_timeout",
            f"session.join total safety cap expired after "
            f"{SESSION_JOIN_TOTAL_TIMEOUT:g}s",
            True,
            {
                "lease": "total",
                "phase": join_lease.phase(observed),
                "lastProgressAgeMs": join_lease.last_progress_age_ms(now),
                "gameLastProgressAgeMs":
                    join_lease.game_last_progress_age_ms(now),
                "session": observed,
                "lastQueryError": last_query_error,
            },
        )
    raise ControlProtocolError(
        "session_timeout",
        f"session.{args.session_action} did not complete within {args.timeout:g}s",
        True,
        {"session": observed},
    )


def _session_complete(args, state: dict[str, Any]) -> bool:
    if args.session_action == "leave":
        return state.get("teardownComplete") is True
    if args.session_action == "exit":
        return (
            state.get("teardownComplete") is True
            and state.get("scene") == "frontend"
        )
    expected_role = "host" if args.session_action == "host" else "client"
    if (state.get("inSession") is not True
            or state.get("transportConnected") is not True
            or state.get("scene") != "backend"
            or state.get("role") != expected_role
            or state.get("transport") != args.transport):
        return False
    expected_state = "Started" if args.session_action == "host" else "InGame"
    if state.get("state") != expected_state:
        return False
    if args.transport == "steam" and args.session_action == "host":
        if not isinstance(state.get("lobbyCode"), str) or not state["lobbyCode"]:
            return False
    return (
        args.session_action != "join"
        or state.get("readyState") == "ReadyCommitted"
    )


def _session_failed(args, state: dict[str, Any]) -> bool:
    if args.session_action == "host":
        return state.get("serverState") == "Error"
    if args.session_action == "join":
        return _join_session_failed(state)
    return False


def _join_session_failed(state: dict[str, Any]) -> bool:
    return (
        state.get("clientState") == "Error"
        or state.get("canonicalState") == "Failed"
        or _world_load_value(
            state, "worldLoadPhase", "phase") == "Failed"
    )


def _session_failure_message(
        session_action: str, state: dict[str, Any]) -> str:
    if session_action == "host":
        diagnostic = state.get("serverTerminalDiagnostic")
        if isinstance(diagnostic, dict):
            stage = diagnostic.get("stage")
            reason = diagnostic.get("reason")
            if (isinstance(stage, str) and stage
                    and isinstance(reason, str) and reason):
                return f"session.host failed at {stage}: {reason}"
    if session_action == "join":
        if state.get("canonicalState") == "Failed":
            reason = state.get("canonicalFailureDetail")
            if isinstance(reason, str) and reason:
                return f"session.join canonical join point failed: {reason}"
            return "session.join canonical join point failed"
        if _world_load_value(
                state, "worldLoadPhase", "phase") == "Failed":
            reason = _world_load_value(
                state, "worldLoadFailureReason", "failureReason")
            if isinstance(reason, str) and reason:
                return f"session.join world load failed: {reason}"
            return "session.join world load failed"
    reason = state.get("lastError")
    if isinstance(reason, str) and reason:
        return f"session.{session_action} failed: {reason}"
    return f"session.{session_action} entered Error state"


def _wait_for_game_quit(args, response: dict[str, Any], client) -> dict[str, Any]:
    deadline = time.monotonic() + args.timeout
    while time.monotonic() < deadline:
        if not client.transport.game_running():
            result = dict(response["result"])
            result["state"] = "completed"
            return {**response, "result": result}
        time.sleep(min(POLL_INTERVAL, max(0, deadline - time.monotonic())))
    raise ControlProtocolError(
        "session_timeout",
        f"session.quit did not stop the game within {args.timeout:g}s",
        True,
    )


def _verify_action(args, response: dict[str, Any],
                   client_factory: Callable) -> dict[str, Any]:
    scheduled = response.get("result", {})
    packet_hash = scheduled.get("packetHash")
    correlation = scheduled.get("correlation")
    if not isinstance(packet_hash, str) or not packet_hash:
        raise ControlProtocolError(
            "verification_failed", "action response did not include packetHash")
    if not isinstance(correlation, str) or not correlation:
        raise ControlProtocolError(
            "verification_failed", "action response did not include correlation")
    endpoints = {
        role: client_factory(
            getattr(args, f"{role}_platform"), getattr(args, role))
        for role in ("host", "client")
    }
    deadline = time.monotonic() + args.timeout
    origin = _wait_for_origin_receipt(
        endpoints[args.target], correlation, packet_hash, deadline)
    expected_sequence = origin["sequence"]
    receipts = _wait_for_endpoint_receipts(
        endpoints, packet_hash, expected_sequence, deadline)
    _require_matching_receipts(receipts)
    result = dict(response["result"])
    host = receipts["host"]
    result.update({
        "state": "verified",
        "sequence": host["sequence"],
        "scheduledTick": host["scheduledTick"],
        "executedTick": host["executedTick"],
        "verifiedRoles": ["host", "client"],
        "beforeHash": host["beforeHash"],
        "afterHash": host["afterHash"],
        "receipts": receipts,
    })
    return {**response, "result": result}


def _wait_for_origin_receipt(client, correlation: str, packet_hash: str,
                             deadline: float) -> dict[str, Any]:
    while time.monotonic() < deadline:
        receipt = _query_receipt(client, correlation, deadline)
        sequence = receipt.get("sequence")
        if (receipt.get("packetHash") == packet_hash
                and receipt.get("state") == "execution_failed"):
            raise ControlProtocolError(
                "execution_failed",
                receipt.get("error") or "action execution failed",
                details={"receipt": receipt},
            )
        if (receipt.get("packetHash") == packet_hash
                and receipt.get("state") in {"scheduled", "executed"}
                and isinstance(sequence, str)
                and sequence.isdecimal()
                and int(sequence) > 0):
            return receipt
        time.sleep(min(POLL_INTERVAL, max(0, deadline - time.monotonic())))
    raise ControlProtocolError(
        "verification_failed",
        "issuing endpoint did not report this action's scheduled sequence",
    )


def _wait_for_endpoint_receipts(endpoints, packet_hash: str,
                                expected_sequence: str,
                                deadline: float) -> dict[str, dict[str, Any]]:
    receipts: dict[str, dict[str, Any]] = {}
    while time.monotonic() < deadline and len(receipts) < len(endpoints):
        for role, client in endpoints.items():
            if role in receipts:
                continue
            receipt = _query_receipt(client, packet_hash, deadline)
            if (receipt.get("sequence") == expected_sequence
                    and receipt.get("state") == "execution_failed"):
                raise ControlProtocolError(
                    "execution_failed",
                    receipt.get("error") or f"{role} action execution failed",
                    details={"role": role, "receipt": receipt},
                )
            if (receipt.get("state") == "executed"
                    and receipt.get("packetHash") == packet_hash
                    and receipt.get("sequence") == expected_sequence):
                receipts[role] = receipt
        if len(receipts) < len(endpoints):
            time.sleep(min(POLL_INTERVAL, max(0, deadline - time.monotonic())))
    return receipts


def _query_receipt(client, key: str, deadline: float) -> dict[str, Any]:
    remaining = max(0.1, deadline - time.monotonic())
    try:
        observed = client.call(
            "query.action_receipt",
            {"correlation": key},
            min(2.0, remaining),
        )
    except ControlProtocolError:
        return {}
    return observed.get("result", {}) if observed.get("ok") is True else {}


def _require_matching_receipts(receipts: dict[str, dict[str, Any]]) -> None:
    if set(receipts) != {"host", "client"}:
        raise ControlProtocolError(
            "verification_failed",
            "action did not produce executed receipts on host and client",
            details={"verifiedRoles": sorted(receipts)},
        )
    comparable = (
        "packetHash", "sequence", "scheduledTick", "executedTick",
        "beforeHash", "afterHash",
    )
    mismatches = [
        field for field in comparable
        if receipts["host"].get(field) != receipts["client"].get(field)
    ]
    if not all(
            isinstance(receipts[role].get(field), str)
            and receipts[role][field].startswith("sha256:")
            for role in ("host", "client")
            for field in ("packetHash", "beforeHash", "afterHash")):
        mismatches.append("hash")
    if mismatches:
        raise ControlProtocolError(
            "verification_failed",
            "host and client action receipts differ",
            details={"mismatches": mismatches, "receipts": receipts},
        )


def _execute_both(endpoint_specs, op: str, payload: dict[str, Any],
                  timeout: float, client_factory: Callable) -> dict[str, Any]:
    targets: dict[str, Any] = {}
    for role, platform, name in endpoint_specs:
        try:
            targets[role] = client_factory(platform, name).call(op, payload, timeout)
        except ControlProtocolError as error:
            targets[role] = {"ok": False, "error": error.as_error()}
        except Exception as error:
            targets[role] = {
                "ok": False,
                "error": {
                    "code": "client_failure",
                    "message": f"{type(error).__name__}: {error}",
                    "retryable": False,
                },
            }
    return {
        "ok": all(response.get("ok") is True for response in targets.values()),
        "targets": targets,
    }


def main(argv=None) -> int:
    try:
        result = execute(build_parser().parse_args(argv))
    except ControlProtocolError as error:
        result = {"ok": False, "error": error.as_error()}
    except Exception as error:
        result = {
            "ok": False,
            "error": {
                "code": "client_failure",
                "message": f"{type(error).__name__}: {error}",
                "retryable": False,
            },
        }
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result.get("ok") is True else 1


if __name__ == "__main__":
    sys.exit(main())
