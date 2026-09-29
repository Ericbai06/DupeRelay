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
STEAM_DEFAULT_BIND_ADDRESS = "127.0.0.1"
STEAM_DEFAULT_PORT = 7777
# Mirrors LobbySessionPassword.MaximumLength, so an over-long password is
# refused here instead of being carried to the game and refused there.
LOBBY_PASSWORD_MAX_LENGTH = 128
# The catalog's submissionKind for an action that enters the simulation as a
# proposal, so it is the only kind whose execution the two ends can be caught
# converging on. SessionActivation actions change the session, not the world.
PROPOSAL_INTENT_KIND = "ProposalIntent"
# A join fails when it stops making observable progress, not when it takes
# longer than some transport is expected to take. Steam lobby resolution is
# slower than LAN by a wide and variable margin, and no wall-clock number
# distinguishes "slower transport" from "not progressing".
#
# 120s is the longest run of *identical* session readings a healthy join may
# produce. Two things make that stretch long: Steam lobby resolution reports
# nothing observable while it runs (measured at 30s+ on a live two-machine
# run), and native world load blocks the main thread hard enough that the
# mailbox pump cannot answer query.session at all. The old world-load budget
# was already 120s for the second reason; one number now covers both.
SESSION_JOIN_STALL_TIMEOUT = 120.0
SESSION_JOIN_TOTAL_TIMEOUT = 600.0
# How long a peer may leave a session query unanswered while its process is
# still alive. A native world load blocks the main thread hard enough to miss
# response windows, so this has to outlast a slow load; what it must not do is
# let an unresponsive peer be reported as a session that stalled. A peer whose
# *process* is gone is not covered by this at all -- that is answered on the
# next poll, because MailboxClient.call checks the process before every send.
SESSION_PEER_UNRESPONSIVE_TIMEOUT = 90.0
# Per-poll mailbox budget while waiting on a session. 2s was too tight: a
# client mid-world-load misses its response window entirely, so the lease saw
# nothing and had to judge a join it could not observe.
SESSION_QUERY_TIMEOUT = 5.0
# The ordered milestones a client join passes through, over the vocabulary
# query.session actually reports. Terminal and failed values are deliberately
# unranked -- they are failures, caught by _session_failed, not progress.
SESSION_JOIN_STATE_ORDER = {
    "Idle": 0,
    "ClientJoining": 1,
    "ClientLoading": 2,
    "ClientLive": 3,
}
SESSION_WORLD_LOAD_PHASE_ORDER = {
    "Quarantined": 0,
    "Loading": 1,
    "Live": 2,
}
SESSION_CLIENT_EPOCH_ORDER = {
    "Unbound": 0,
    "Loading": 1,
    "SnapshotValidated": 2,
    "ReplayingTail": 3,
    "Prepared": 4,
    "Gameplay": 5,
}
# Every field below is one query.session reports; see AgentControlQueries in
# ONI_Together/DebugTools/DebugMenu.AgentQueries.cs.
SESSION_JOIN_RANKED_FIELDS = (
    ("state", SESSION_JOIN_STATE_ORDER),
    ("worldLoadPhase", SESSION_WORLD_LOAD_PHASE_ORDER),
    ("clientEpochState", SESSION_CLIENT_EPOCH_ORDER),
)
SESSION_JOIN_COUNTER_FIELDS = (
    "connectionGeneration", "canonicalGeneration", "clientCanonicalGeneration",
)
SESSION_JOIN_LATCH_FIELDS = ("inSession", "isLive")
# Null until the transport binds one, so first sighting is real progress --
# and lobbyCode is the only thing that moves during Steam lobby resolution.
SESSION_JOIN_BOUND_FIELDS = ("lobbyCode", "role", "transport")
SEMANTIC_NAME_PATTERN = re.compile(
    r"^[a-z][a-z0-9_-]*(?:\.[a-z][a-z0-9_-]*)*$")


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


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="ONI AgentBridge mailbox v1 client")
    parser.add_argument("--target", choices=("host", "client", "both"), required=True)
    parser.add_argument("--timeout", type=positive_float, default=120.0)
    parser.add_argument("--host", default=os.environ.get("ONI_CONTROL_HOST", "local"))
    parser.add_argument("--client", default=os.environ.get(
        "ONI_CONTROL_CLIENT", "mm"))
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
    process = commands.add_parser("process")
    process_actions = process.add_subparsers(
        dest="process_action", required=True)
    for name in ("status", "quit", "restart"):
        process_actions.add_parser(name)
    return parser


def _add_named_command(commands, command: str, field: str) -> None:
    subcommand = commands.add_parser(command)
    subcommand.add_argument(field, type=semantic_name)
    subcommand.add_argument("--args", type=json_object, default={})
    if command != "action":
        return
    subcommand.add_argument(
        "--verify",
        action="store_true",
        help="Wait for both ends to execute the proposal and agree on the "
             "state hash, instead of reporting only that ingress queued it.",
    )


def _add_session_command(commands) -> None:
    session = commands.add_parser("session")
    actions = session.add_subparsers(dest="session_action", required=True)
    host = actions.add_parser("host")
    host.add_argument("--transport", choices=("steam", "lan"), required=True)
    host.add_argument("--address")
    host.add_argument("--port", type=int)
    host.add_argument("--artifact-id")
    host.add_argument("--password", default="")
    join = actions.add_parser("join")
    join.add_argument("--transport", choices=("steam", "lan"), required=True)
    join.add_argument("--address")
    join.add_argument("--port", type=int)
    join.add_argument("--lobby-code")
    join.add_argument("--password", default="")
    actions.add_parser("terminate")


def operation_for(args) -> tuple[str, dict[str, Any]]:
    if args.command == "capabilities":
        return "capabilities", {}
    if args.command == "query":
        return f"query.{args.domain}", args.args
    if args.command == "action":
        return f"action.{args.name}", args.args
    if args.command == "session":
        return f"action.session.{args.session_action}", _session_payload(args)
    if args.command == "screenshot":
        return "screenshot", args.args
    if args.command == "process":
        return f"process.{args.process_action}", {}
    raise ControlProtocolError(
        "unsupported_command", f"unsupported CLI command: {args.command}")


def _lobby_password(args) -> str:
    """The stated lobby password, empty for an open lobby.

    Empty is a password, not the absence of one: it is sent through the same
    field, compared by the host the same way, and admits only peers that also
    stated it. Omitting ``--password`` states the empty one -- it does not ask
    the host to skip the check, and there is no flag that does.
    """
    password = getattr(args, "password", "") or ""
    if len(password) > LOBBY_PASSWORD_MAX_LENGTH:
        raise ControlProtocolError(
            "invalid_args",
            f"--password must not exceed {LOBBY_PASSWORD_MAX_LENGTH} characters",
        )
    return password


def _with_lobby_password(payload: dict[str, Any], args) -> dict[str, Any]:
    password = _lobby_password(args)
    if password:
        payload["lobbyPassword"] = password
    return payload


def _session_payload(args) -> dict[str, Any]:
    if args.session_action == "terminate":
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
        payload = {
            "transport": "lan",
            "bindAddress": args.address
            if args.session_action == "host" else args.address,
            "port": args.port,
        }
        if args.session_action == "join":
            payload["hostAddress"] = payload.pop("bindAddress")
        if args.session_action == "host" and args.artifact_id:
            payload["artifactId"] = args.artifact_id
        return _with_lobby_password(payload, args)
    if args.address is not None or args.port is not None:
        raise ControlProtocolError(
            "invalid_args", "Steam session does not accept LAN endpoint flags")
    if args.session_action == "join":
        if not args.lobby_code:
            raise ControlProtocolError(
                "invalid_args", "Steam join requires --lobby-code")
        return _with_lobby_password(
            {"transport": "steam", "lobbyCode": args.lobby_code}, args)
    if not args.artifact_id:
        raise ControlProtocolError(
            "invalid_args", "Steam host requires --artifact-id")
    payload = {
        "transport": "steam",
        "bindAddress": STEAM_DEFAULT_BIND_ADDRESS,
        "port": STEAM_DEFAULT_PORT,
    }
    if args.artifact_id:
        payload["artifactId"] = args.artifact_id
    return _with_lobby_password(payload, args)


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
    if args.command == "process":
        return _execute_process(args)
    op, payload = operation_for(args)
    endpoint_specs = resolve_endpoint_specs(args)
    if args.target != "both":
        _, platform, name = endpoint_specs[0]
        client = client_factory(platform, name)
        action_descriptor = None
        if args.command in {"action", "session"}:
            action_name = op.removeprefix("action.")
            action_descriptor = _require_action_capability(
                client, action_name, args.timeout)
        # Everything --verify needs is established before the action is
        # submitted: an action that cannot be verified must be refused
        # rather than applied and then reported as unverifiable.
        verification = (
            _open_verification(args, action_descriptor, client_factory)
            if args.command == "action" and getattr(args, "verify", False)
            else None
        )
        try:
            response = client.call(op, payload, args.timeout)
        except ControlProtocolError as error:
            if args.command != "session" or error.code != "response_timeout":
                raise
            response = _unknown_session_outcome_response(
                op, error.code, error.details.get("id"))
        if (args.command == "action"
                and response.get("ok") is True):
            return _complete_action(args, response, verification)
        if args.command == "session":
            if response.get("ok") is not True:
                error = response.get("error", {})
                if error.get("code") != "interrupted_unknown_outcome":
                    return response
                response = _unknown_session_outcome_response(
                    op, str(error["code"]), response.get("id"))
            return _wait_for_session(args, response, client)
        return response
    return _execute_both(endpoint_specs, op, payload, args.timeout, client_factory)


def _execute_process(args) -> dict[str, Any]:
    if args.target == "both":
        raise ControlProtocolError(
            "target_not_allowed", "process control requires one target")
    platform = getattr(args, f"{args.target}_platform")
    name = getattr(args, args.target)
    adapter = create_target_adapter(platform, name)
    if args.process_action == "status":
        running = adapter.game_running()
        return {"ok": True, "result": {"running": running}}
    if args.process_action == "quit":
        adapter.quit_game(args.timeout)
        return {"ok": True, "result": {"state": "stopped"}}
    if args.process_action == "restart":
        adapter.restart_game(args.timeout)
        return {"ok": True, "result": {"state": "running"}}
    raise ControlProtocolError(
        "unsupported_command",
        f"unsupported process command: {args.process_action}")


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


def _require_action_capability(
        client, action: str, timeout: float) -> dict[str, Any]:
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
    return descriptor


def _complete_action(
        args, response: dict[str, Any],
        verification: dict[str, Any] | None) -> dict[str, Any]:
    result = response.get("result")
    if not isinstance(result, dict):
        raise ControlProtocolError(
            "verification_failed",
            "action response did not include a result object")
    if verification is None:
        return response
    return _verify_applied(args, response, verification)


def _open_verification(
        args, descriptor: dict[str, Any],
        client_factory: Callable) -> dict[str, Any]:
    """Establishes, before submitting, that this action can be verified.

    ``--verify`` reads the Applied Simulation Receipt: the command prefix a
    simulator has actually executed to, and the state hash it reached doing
    so. In this build that is ``query.replay``'s ``lastExecutedSequence`` plus
    ``query.state_hash_seals``, read on *both* ends.

    What this replaced asked ``query.action_receipt`` for a receipt keyed by
    packet hash. That operation exists nowhere in the game -- grep the C# and
    there is not one reference -- and it was gated on
    ``submissionKind == "DeterministicPacket"``, which no registered action
    has been for some time. So the branch never ran, on either count.

    It was also the wrong shape. Under the rwmt model a receipt advances a
    *command prefix*, not a per-packet record; CONTEXT.md names the packet as
    the thing an Applied Simulation Receipt is explicitly not. Rebuilding a
    per-packet receipt store to revive that branch would have added a concept
    the domain model rejects, to read a fact the two existing queries already
    carry.
    """
    action = args.name
    kind = descriptor.get("submissionKind")
    if kind != PROPOSAL_INTENT_KIND:
        raise ControlProtocolError(
            "verification_unsupported",
            f"{action}: --verify needs a {PROPOSAL_INTENT_KIND} action, "
            f"which enters the simulation and moves the execution cursor; "
            f"this one is {kind}",
            details={"action": action, "submissionKind": kind},
        )
    endpoints = {
        role: client_factory(
            getattr(args, f"{role}_platform"), getattr(args, role))
        for role in ("host", "client")
    }
    baseline = _read_execution_cursors(endpoints, args.timeout)
    # The origin of the action is the end it was submitted to, so that is the
    # end the authority's refusal comes home to. Reading the ledger *before*
    # submitting does two jobs: it proves this build can report a refusal at
    # all -- without which a refusal and silence are the same observation --
    # and it fixes the watermark that separates this proposal's answer from
    # every earlier one's.
    return {
        "endpoints": endpoints,
        "baseline": baseline,
        "submitter": args.target,
        "refusalWatermark": _read_refusal_watermark(
            args.target, endpoints[args.target], args.timeout),
    }


def _read_refusal_watermark(role: str, client, timeout: float) -> int:
    """The highest refusal ordinal this end had recorded before submission."""
    return max(
        (record["ordinal"] for record in
         _read_refusals(role, client, timeout)),
        default=0,
    )


def _read_refusals(role: str, client, timeout: float) -> list[dict[str, Any]]:
    """The refusals this end's own proposals have come back with.

    Fails rather than returning nothing when the query is unreachable. An
    empty list and an unanswerable question look identical to the waiter, and
    the whole point of reading this is to stop reporting one as the other.
    """
    try:
        observed = client.call("query.proposal_refusals", {}, timeout)
    except ControlProtocolError as error:
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.proposal_refusals is unreachable, so a refusal "
            f"could not be told apart from silence: {error}",
            details={"role": role, "queryError": error.as_error()},
        ) from error
    if observed.get("ok") is not True:
        error = observed.get("error", {})
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.proposal_refusals refused, so a refusal could "
            f"not be told apart from silence: "
            f"{error.get('message', 'no detail')}",
            details={"role": role, "queryError": error},
        )
    result = observed.get("result", {})
    refusals = result.get("refusals")
    if not isinstance(refusals, list):
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.proposal_refusals did not report a refusal list",
            details={"role": role, "refusals": result},
        )
    records = []
    for entry in refusals:
        if not isinstance(entry, dict):
            continue
        ordinal = entry.get("ordinal")
        if not isinstance(ordinal, int) or isinstance(ordinal, bool):
            continue
        records.append({
            "ordinal": ordinal,
            "proposalId": entry.get("proposalId"),
            "causalKey": entry.get("causalKey"),
            "reason": entry.get("reason"),
        })
    return records


def _verify_applied(args, response: dict[str, Any],
                    verification: dict[str, Any]) -> dict[str, Any]:
    endpoints = verification["endpoints"]
    baseline = verification["baseline"]
    submitter = verification["submitter"]
    verdict = {
        "submitter": submitter,
        "client": endpoints[submitter],
        "watermark": verification["refusalWatermark"],
        "causalKey": _submitted_causal_key(response),
    }
    deadline = time.monotonic() + args.timeout
    applied = _wait_for_execution(endpoints, baseline, deadline, verdict)
    seals = _compare_state_hash_seals(endpoints, args.timeout)
    result = dict(response["result"])
    result.update({
        "state": "executed",
        "sequence": applied["sequence"],
        "verifiedRoles": ["client", "host"],
        "executionCursors": {
            role: {"before": baseline[role], "after": applied["cursors"][role]}
            for role in ("host", "client")
        },
        "stateHashAgreement": seals,
    })
    return {**response, "result": result}


def _submitted_causal_key(response: dict[str, Any]) -> str:
    """The key the authority's answer to this submission will carry.

    The bridge mints it and hands it back on the queued receipt. Nothing here
    reconstructs it: a second copy of that rule in this file is one that can
    drift from the one in the game, and a correlation key that silently stops
    matching turns every refusal back into a timeout.
    """
    key = response.get("result", {}).get("causalKey")
    if not isinstance(key, str) or not key.strip():
        raise ControlProtocolError(
            "verification_failed",
            "the action was queued without a causalKey, so the authority's "
            "answer to it could not be recognised when it arrives",
            details={"result": response.get("result")},
        )
    return key


def _read_execution_cursors(
        endpoints: dict[str, Any], timeout: float) -> dict[str, dict[str, Any]]:
    cursors = {}
    for role, client in endpoints.items():
        cursors[role] = _read_execution_cursor(role, client, timeout)
    return cursors


def _read_execution_cursor(
        role: str, client, timeout: float) -> dict[str, Any]:
    try:
        observed = client.call("query.replay", {}, timeout)
    except ControlProtocolError as error:
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.replay is unreachable, so execution cannot be "
            f"verified: {error}",
            details={"role": role, "queryError": error.as_error()},
        ) from error
    if observed.get("ok") is not True:
        error = observed.get("error", {})
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.replay refused, so execution cannot be "
            f"verified: {error.get('message', 'no detail')}",
            details={"role": role, "queryError": error},
        )
    result = observed.get("result", {})
    sequence = result.get("lastExecutedSequence")
    if not isinstance(sequence, int) or isinstance(sequence, bool):
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.replay did not report lastExecutedSequence",
            details={"role": role, "replay": result},
        )
    generation = result.get("canonicalGeneration")
    if not isinstance(generation, int) or isinstance(generation, bool):
        # An endpoint outside a session has no generation to anchor the two
        # cursors to, and comparing across generations is meaningless. Fail
        # here so it is refused before the action is submitted.
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.replay reported no canonical generation, so this "
            f"endpoint is not in a session that could execute the action",
            details={"role": role, "replay": result},
        )
    return {
        "canonicalGeneration": result.get("canonicalGeneration"),
        "lastAppliedTick": result.get("lastAppliedTick"),
        "lastExecutedSequence": sequence,
        "detail": result.get("detail"),
    }


def _wait_for_execution(endpoints: dict[str, Any],
                        baseline: dict[str, dict[str, Any]],
                        deadline: float,
                        verdict: dict[str, Any]) -> dict[str, Any]:
    """Waits for this proposal's outcome: executed, or refused.

    The bar for execution is the *higher* of the two starting cursors, not
    each end's own: the host orders the command, so a client cursor can only
    pass the host's starting point once the host has ordered and both have
    run it.

    An advancing cursor is not by itself proof that *this* proposal is the
    one that moved it -- a concurrent action would do the same. The evidence
    for that inference travels in the result, so it can be judged rather
    than assumed.

    A refusal ends the wait. Under the rwmt model an Intent the authority
    refused has a verdict; what it lacks is an execution -- so waiting for
    the cursor to move is waiting for something that has already been decided
    not to happen. A submitting client used to sit here until the deadline
    and report ``verification_timeout``, which says "no answer arrived" about
    a question the host answered immediately and told this machine the answer
    to. Refusals are matched on the submitter's own causal key, which only
    this submission carries.
    """
    bar = max(
        cursor["lastExecutedSequence"] for cursor in baseline.values())
    generations = {
        role: cursor["canonicalGeneration"] for role, cursor in baseline.items()
    }
    cursors: dict[str, dict[str, Any]] = {}
    while time.monotonic() < deadline:
        remaining = max(0.1, deadline - time.monotonic())
        _raise_if_refused(verdict, min(SESSION_QUERY_TIMEOUT, remaining))
        cursors = _read_execution_cursors(
            endpoints, min(SESSION_QUERY_TIMEOUT, remaining))
        for role, cursor in cursors.items():
            if cursor["canonicalGeneration"] != generations[role]:
                raise ControlProtocolError(
                    "verification_failed",
                    f"{role}: the canonical generation changed while the "
                    f"action was in flight, so the cursors either side of it "
                    f"are not comparable",
                    details={"role": role, "cursors": cursors},
                )
        sequences = {
            role: cursor["lastExecutedSequence"]
            for role, cursor in cursors.items()
        }
        if (all(value > bar for value in sequences.values())
                and len(set(sequences.values())) == 1):
            return {"sequence": sequences["host"], "cursors": cursors}
        time.sleep(min(POLL_INTERVAL, max(0, deadline - time.monotonic())))
    # One last read before calling it silence: the refusal may have landed
    # between the previous poll and the deadline.
    _raise_if_refused(verdict, SESSION_QUERY_TIMEOUT)
    raise ControlProtocolError(
        "verification_timeout",
        "host and client did not both execute past the submitted proposal",
        True,
        {"baseline": baseline, "cursors": cursors},
    )


def _raise_if_refused(verdict: dict[str, Any], timeout: float) -> None:
    """Ends the wait when the authority has answered this proposal with no.

    ``proposal_refused`` is not a verification failure. Verification worked:
    it read a definite verdict. The action is what was refused, and the
    reason is the authority's own words, carried home by the refusal message
    and reported here unedited.
    """
    for record in _read_refusals(
            verdict["submitter"], verdict["client"], timeout):
        if (record["ordinal"] > verdict["watermark"]
                and record["causalKey"] == verdict["causalKey"]):
            raise ControlProtocolError(
                "proposal_refused",
                f"the authority refused this proposal: {record['reason']}",
                False,
                {
                    "submitter": verdict["submitter"],
                    "causalKey": record["causalKey"],
                    "proposalId": record["proposalId"],
                    "reason": record["reason"],
                },
            )


def _seal_key(seal: dict[str, Any]) -> tuple:
    """The simulation point both peers must agree on.

    Sequence is compared as evidence, never used to pair observations:
    putting it in the key silently excludes divergent command prefixes.
    Phase keeps the first tick's before/after observations distinct.
    """
    return (
        seal.get("canonicalGeneration"),
        seal.get("tick"),
        seal.get("phase"),
    )


def _seal_mismatch(key: tuple, host: dict, client: dict) -> dict | None:
    if (host.get("lastExecutedSequence") == client.get("lastExecutedSequence")
            and host.get("combined") == client.get("combined")):
        return None
    return {
        "canonicalGeneration": key[0],
        "tick": key[1],
        "phase": key[2],
        "hostSequence": host.get("lastExecutedSequence"),
        "clientSequence": client.get("lastExecutedSequence"),
        "host": host.get("combined"),
        "client": client.get("combined"),
    }


def _compare_state_hash_seals(
        endpoints: dict[str, Any], timeout: float) -> dict[str, Any]:
    """Diffs the two ends' seals over the seals they share.

    An advanced cursor says both ends ran the command; matching seals say
    they ran it to the same state. Without the second, "executed" would be
    the queue-accepted claim wearing a better name.

    Pair by generation, tick and phase, then compare command prefix and
    state. Both halves of a first-tick pre/post pair are checked.
    """
    seals = {
        role: _current_generation_seals(role, client, timeout)
        for role, client in endpoints.items()
    }
    common = sorted(
        set(seals["host"]) & set(seals["client"]),
        key=lambda key: tuple(
            (part is not None, part) for part in key),
    )
    if not common:
        raise ControlProtocolError(
            "verification_failed",
            "host and client share no sealed tick, so their states cannot be "
            "compared",
            details={
                "hostSeals": len(seals["host"]),
                "clientSeals": len(seals["client"]),
            },
        )
    mismatches = [
        mismatch
        for key in common
        if (mismatch := _seal_mismatch(
            key, seals["host"][key], seals["client"][key])) is not None
    ]
    if mismatches:
        order_mismatch = any(
            item["hostSequence"] != item["clientSequence"]
            for item in mismatches)
        raise ControlProtocolError(
            "command_order_mismatch" if order_mismatch else "state_hash_mismatch",
            f"host and client disagree on {len(mismatches)} of "
            f"{len(common)} shared seals",
            False,
            {"comparedSeals": len(common), "mismatches": mismatches[:16]},
        )
    ticks = [key[1] for key in common if isinstance(key[1], int)]
    return {
        "comparedSeals": len(common),
        "comparedTicks": len(set(ticks)),
        "firstTick": min(ticks) if ticks else None,
        "lastTick": max(ticks) if ticks else None,
        "mismatches": [],
    }


def _current_generation_seals(
        role: str, client, timeout: float) -> dict[tuple, dict[str, Any]]:
    """The current generation's observations, keyed by simulation point.

    Seals carrying an explicit generation are filtered on it. Where they do
    not, ticks restart from 1 at a rehost and collide with entries retained
    from the previous generation, so the ring is cut at the last point the
    tick number goes backwards and only the tail is kept. Comparing across
    that boundary manufactures mismatches between two ends that agree.

    Two observations at one generation, tick and phase are refused, even
    if they carry different command prefixes. Neither can be discarded.
    """
    try:
        observed = client.call("query.state_hash_seals", {}, timeout)
    except ControlProtocolError as error:
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.state_hash_seals is unreachable, so the two "
            f"states cannot be compared: {error}",
            details={"role": role, "queryError": error.as_error()},
        ) from error
    if observed.get("ok") is not True:
        error = observed.get("error", {})
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.state_hash_seals refused, so the two states "
            f"cannot be compared: {error.get('message', 'no detail')}",
            details={"role": role, "queryError": error},
        )
    entries = observed.get("result", {}).get("seals")
    if not isinstance(entries, list):
        raise ControlProtocolError(
            "verification_unavailable",
            f"{role}: query.state_hash_seals did not report a seal list",
            details={"role": role},
        )
    by_key: dict[tuple, dict[str, Any]] = {}
    for seal in _latest_generation_segment(entries):
        if not isinstance(seal, dict) or not isinstance(seal.get("tick"), int):
            continue
        key = _seal_key(seal)
        if key in by_key:
            raise ControlProtocolError(
                "verification_failed",
                f"{role}: {_indistinguishable_seal_reason(seal)}",
                False,
                {
                    "role": role,
                    "tick": seal.get("tick"),
                    "lastExecutedSequence": seal.get("lastExecutedSequence"),
                    "phase": seal.get("phase"),
                    "digests": [
                        by_key[key].get("combined"), seal.get("combined")],
                },
            )
        by_key[key] = seal
    return by_key


def _indistinguishable_seal_reason(seal: dict[str, Any]) -> str:
    if seal.get("phase") is None:
        return (
            "two seals share a tick and executed sequence and carry no phase "
            "to tell them apart; this game build predates the seal phase "
            "discriminator, so its captures cannot be compared safely"
        )
    return (
        "the collector emitted two seals at the same generation, tick and "
        "phase, so no reader "
        "can tell which state either describes"
    )


def _latest_generation_segment(entries: list) -> list:
    generations = {
        entry.get("canonicalGeneration")
        for entry in entries
        if isinstance(entry, dict)
    }
    generations.discard(None)
    if generations:
        newest = max(generations)
        return [
            entry for entry in entries
            if isinstance(entry, dict)
            and entry.get("canonicalGeneration") == newest
        ]
    ticks = [
        entry.get("tick") if isinstance(entry, dict) else None
        for entry in entries
    ]
    start = 0
    for index in range(1, len(ticks)):
        if (isinstance(ticks[index], int)
                and isinstance(ticks[index - 1], int)
                and ticks[index] < ticks[index - 1]):
            start = index
    return entries[start:]


class _SessionJoinLease:
    """Fails a join only once it stops making observable progress.

    The lease this replaced watched ``transportConnected``, ``syncPhase``,
    ``snapshotGeneration`` and nine more fields that 850551e deleted from the
    game side along with the reconnect subtree. None of them ever arrived
    again, so ``observe`` returned before recording anything, the lease never
    saw a single unit of progress, and its one reachable gate --
    ``not transport_connected and now >= transport_deadline`` -- degenerated
    into an unconditional 30s wall clock over the whole join. LAN finished
    under it; Steam did not. That is the entire defect: it never measured
    progress, it measured the transport.

    Every field consumed here is one the running build reports. Progress is
    monotone within an attempt -- ranks and counters only count upward,
    latches only count once -- so a join that flaps between two readings
    still expires. A counter or rank that goes *backwards* is a new attempt
    rather than a regression: the high-water marks are cleared and the lease
    is renewed, because a restart is the runtime doing something.
    """

    def __init__(self, started_at: float):
        self.started_at = started_at
        self.total_deadline = started_at + SESSION_JOIN_TOTAL_TIMEOUT
        self.last_progress_at = started_at
        self.ranks: dict[str, int] = {}
        self.counters: dict[str, int] = {}
        self.latched: set[str] = set()
        self.bound: dict[str, str] = {}
        self.state: str | None = None
        self.restarts = 0

    def observe(self, state: dict[str, Any], now: float) -> None:
        if not isinstance(state, dict) or not state:
            return
        observed_state = _session_state_name(state)
        if observed_state is not None:
            self.state = observed_state
        if self._restarted(state):
            self.restarts += 1
            self.ranks.clear()
            self.counters.clear()
            self.latched.clear()
            self.bound.clear()
            self._record(state, now)
            return
        if self._advanced(state):
            self._record(state, now)

    def _restarted(self, state: dict[str, Any]) -> bool:
        """Only a generation going backwards starts the marks over.

        A generation counts a join point, so a lower one is a different
        attempt and its marks are worth nothing. A *rank* going backwards is
        not the same fact: one CLI join submits one request and the runtime
        does not retry it, so a state that slides back is a reading moving
        the wrong way, not a new attempt. Treating that as a restart let two
        alternating readings renew the lease forever, which is exactly what a
        stuck join looks like.
        """
        for field in SESSION_JOIN_COUNTER_FIELDS:
            value = _non_negative_int(state.get(field), -1)
            if value >= 0 and value < self.counters.get(field, -1):
                return True
        return False

    def _advanced(self, state: dict[str, Any]) -> bool:
        advanced = False
        for field, order in SESSION_JOIN_RANKED_FIELDS:
            rank = _session_rank(state, field, order)
            if rank is not None and rank > self.ranks.get(field, -1):
                self.ranks[field] = rank
                advanced = True
        for field in SESSION_JOIN_COUNTER_FIELDS:
            value = _non_negative_int(state.get(field), -1)
            if value >= 0 and value > self.counters.get(field, -1):
                self.counters[field] = value
                advanced = True
        for field in SESSION_JOIN_LATCH_FIELDS:
            if state.get(field) is True and field not in self.latched:
                self.latched.add(field)
                advanced = True
        for field in SESSION_JOIN_BOUND_FIELDS:
            value = state.get(field)
            if (isinstance(value, str) and value
                    and field not in self.bound):
                self.bound[field] = value
                advanced = True
        return advanced

    def _record(self, state: dict[str, Any], now: float) -> None:
        self.last_progress_at = now

    def expired(self, now: float) -> tuple[str, float] | None:
        if now >= self.total_deadline:
            return "total", SESSION_JOIN_TOTAL_TIMEOUT
        if now - self.last_progress_at >= SESSION_JOIN_STALL_TIMEOUT:
            return "no_progress", SESSION_JOIN_STALL_TIMEOUT
        return None

    def phase(self, state: dict[str, Any]) -> str:
        observed = _session_state_name(state) or self.state
        if observed is not None:
            return observed
        return "connecting"

    def last_progress_age_ms(self, now: float) -> int:
        return max(0, round((now - self.last_progress_at) * 1000))

    def milestones(self) -> dict[str, Any]:
        """What the lease has actually seen, for the failure report.

        A stalled join is diagnosed by how far it got, so the operator gets
        the high-water marks rather than only the last reading.
        """
        return {
            "ranks": dict(self.ranks),
            "counters": dict(self.counters),
            "latched": sorted(self.latched),
            "bound": dict(self.bound),
            "restarts": self.restarts,
        }


def _session_state_name(state: dict[str, Any]) -> str | None:
    for field in ("state", "activationState"):
        value = state.get(field)
        if isinstance(value, str) and value:
            return value
    return None


def _session_rank(
        state: dict[str, Any], field: str,
        order: dict[str, int]) -> int | None:
    value = state.get(field)
    if not isinstance(value, str) or not value:
        return None
    return order.get(value)


def _non_negative_int(value: Any, fallback: int) -> int:
    return value if isinstance(value, int) and not isinstance(value, bool) and value >= 0 else fallback


class _PeerLiveness:
    """Tells a dead peer apart from a slow one.

    A wait that only measures progress cannot say why progress stopped, so it
    reports every cause as the one thing it does measure. When the remote game
    died three seconds into a join, the join gate spent its whole 120s budget
    polling a process that was already gone and then called it "no progress
    for 120s" -- true in the letter, and wrong about what happened. Reading
    that back out of the failure took cross-referencing host-log timestamps.

    Three conditions, told apart by evidence that already exists rather than
    by new probing:

    ``peer_process_gone``
        ``MailboxClient.call`` runs a real process check before every send,
        so a peer that exits surfaces as ``game_not_running`` on the very next
        poll. This used to be swallowed into ``lastQueryError`` and retried
        until the budget ran out; it is terminal, and now says so within one
        poll interval.

    ``peer_unresponsive``
        The process is alive but the mailbox has answered nothing for
        ``SESSION_PEER_UNRESPONSIVE_TIMEOUT``. That is a wedged or blocked
        game, not a session that is progressing slowly.

    no fault
        The peer is answering. Whether it is *advancing* is the join lease's
        question, not this one.

    Shortening the budget would not have fixed any of this -- it would only
    have traded a slow wrong answer for a fast one.
    """

    def __init__(self, args, started_at: float):
        self.role = args.target
        self.name = getattr(args, args.target, None) \
            if args.target in {"host", "client"} else None
        self.last_answer_at = started_at
        self.process_gone = False

    def record_answer(self, now: float) -> None:
        self.last_answer_at = now

    def record_failure(self, error: ControlProtocolError) -> None:
        if error.code == "game_not_running":
            self.process_gone = True

    def silence_ms(self, now: float) -> int:
        return max(0, round((now - self.last_answer_at) * 1000))

    def fault(self, now: float) -> tuple[str, str] | None:
        where = f"{self.role}" + (f" ({self.name})" if self.name else "")
        if self.process_gone:
            return (
                "peer_process_gone",
                f"the {where} game process is not running, so this session "
                f"cannot make progress",
            )
        silence = now - self.last_answer_at
        if silence >= SESSION_PEER_UNRESPONSIVE_TIMEOUT:
            return (
                "peer_unresponsive",
                f"the {where} game process is running but has answered no "
                f"session query for {silence:.0f}s",
            )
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
    liveness = _PeerLiveness(args, started_at)
    while time.monotonic() < deadline:
        remaining = max(0.1, deadline - time.monotonic())
        answered = False
        try:
            query = client.call(
                "query.session", {}, min(SESSION_QUERY_TIMEOUT, remaining))
        except ControlProtocolError as error:
            last_query_error = error.as_error()
            # Classify before waiting any longer. A peer whose process is gone
            # and a peer that is answering but not advancing are different
            # facts, and only one of them is a stalled session.
            liveness.record_failure(error)
        else:
            answered = True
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
        if answered:
            # Any response at all -- including ok=false -- proves the mailbox
            # is being served, so it clears the silence.
            liveness.record_answer(now)
        fault = liveness.fault(now)
        if fault is not None:
            code, message = fault
            raise ControlProtocolError(
                code,
                message,
                code != "peer_process_gone",
                {
                    "peer": liveness.role,
                    "target": liveness.name,
                    "silenceMs": liveness.silence_ms(now),
                    "phase": (
                        join_lease.phase(observed)
                        if join_lease is not None
                        else args.session_action
                    ),
                    "session": observed,
                    "lastQueryError": last_query_error,
                },
            )
        if join_lease is not None:
            expired = join_lease.expired(now)
            if expired is not None:
                lease, timeout = expired
                details = {
                    "lease": lease,
                    "phase": join_lease.phase(observed),
                    "lastProgressAgeMs":
                        join_lease.last_progress_age_ms(now),
                    "milestones": join_lease.milestones(),
                    "session": observed,
                }
                if last_query_error is not None:
                    details["lastQueryError"] = last_query_error
                raise ControlProtocolError(
                    "session_timeout",
                    f"session.join saw no progress for {timeout:g}s"
                    if lease == "no_progress"
                    else f"session.join {lease} lease expired after "
                         f"{timeout:g}s",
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
                "milestones": join_lease.milestones(),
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
    current = state.get("state")
    if args.session_action == "terminate":
        return current in {"Terminated", "Idle"}
    expected = "HostLive" if args.session_action == "host" else "ClientLive"
    expected_role = "host" if args.session_action == "host" else "client"
    return (
        current == expected
        and state.get("inSession") is True
        and state.get("role") == expected_role
        and state.get("transport") == args.transport
    )


def _session_failed(args, state: dict[str, Any]) -> bool:
    if args.session_action == "terminate":
        return False
    return state.get("failed") is True or state.get("state") == "Error" \
        or state.get("state") == "Terminated" \
        or bool(state.get("lastError"))


def _join_session_failed(state: dict[str, Any]) -> bool:
    return state.get("failed") is True \
        or state.get("state") in {"Error", "Terminated"}


def _session_failure_message(
        session_action: str, state: dict[str, Any]) -> str:
    reason = state.get("detail") or state.get("lastError")
    if isinstance(reason, str) and reason:
        return f"session.{session_action} failed: {reason}"
    return f"session.{session_action} entered Error state"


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
