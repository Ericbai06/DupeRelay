#!/usr/bin/env python3
import argparse
import json
from pathlib import Path
import sys
import time
from typing import cast
from urllib.parse import unquote
import uuid
if __package__ in {None, ""}:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts.oni_mcp_client import McpClient, parse_mcp_response
from scripts.oni_integration_cli import (
    build_parser,
    nonnegative_float,
    nonnegative_int,
    parse_selector,
)
from scripts.oni_target import (
    LOG_REL,
    MCP_DLL_REL,
    Target,
    create_target_adapter,
    resolve_adapter_artifacts,
)
from scripts.oni_control import (
    MailboxClient,
    _SessionJoinLease,
    _join_session_failed,
    _session_failure_message,
)
from scripts.oni_control_protocol import ControlProtocolError
from scripts import oni_traffic_evidence
from scripts.oni_run_evidence import persist_run_evidence
from scripts.oni_execution_receipts import JsonValue
from scripts.oni_debug_outcome import unit_tests_ran_in_current_process
from scripts.oni_receipt_producer import (
    ObservedExecutionReceiptProducer,
    read_execution_digests,
)
from scripts.oni_scenario_execution import (
    CLEANUP_REGISTRY,
    DRIVER_REGISTRY,
    ScenarioRuntimeCapabilityError,
    run_scenario_execution,
)
from scripts.oni_target_contracts import (
    SCENARIO_EXECUTION_SPECS,
    validate_execution_specs,
    validate_multiplayer_preflight,
    validate_target_selector,
)
from scripts.oni_scenario_contracts import (
    SCENARIOS,
    evaluate,
    evaluate_scenario_contract,
    evaluate_soak_log,
    evaluate_soak_post_keyframes,
    parse_fields,
    parse_scenario_evidence,
)
CONTROL_TIMEOUT = 5.0
POLL_INTERVAL = 0.25
VERDICT_QUIET_WINDOW = 1.0
def is_mod_enabled(mods_data, static_id):
    return any(
        mod.get("staticID") == static_id and mod.get("enabled") is True
        for mod in mods_data.get("mods", [])
    )


def validate_session_facts(facts):
    failures = []
    host_status = facts.get("host_status", {})
    client_status = facts.get("client_status", {})
    for role, status in (("host", host_status), ("client", client_status)):
        if not status.get("ready") or status.get("role") != role:
            failures.append(f"{role}: multiplayer status is not ready")
        if status.get("protocol") != "12":
            failures.append(f"{role}: protocol v12 is required")
    if host_status.get("host") in {None, "0"} or host_status.get("host") != client_status.get("host"):
        failures.append("host and client are not in the same multiplayer session")
    if host_status.get("dlc") != client_status.get("dlc"):
        failures.append("host and client active DLC sets differ")
    if not facts.get("host_mcp_enabled"):
        failures.append("host: OniMcp must be enabled")
    if facts.get("client_mcp_enabled"):
        failures.append("client: OniMcp must be disabled")
    return failures


def _target_endpoint(target):
    platform = "windows" if hasattr(target, "_powershell") else "macos"
    return platform, target.name


def _control_call(target, operation, arguments, timeout=CONTROL_TIMEOUT,
                  client_factory=MailboxClient):
    platform, name = _target_endpoint(target)
    try:
        response = client_factory(platform, name).call(
            operation, arguments, timeout)
    except ControlProtocolError as error:
        if (operation.startswith("session.")
                and error.code == "response_timeout"):
            return _unknown_session_mutation_result(error.code)
        raise
    if response.get("ok") is not True:
        error = response.get("error", {})
        code = error.get("code", "control_failed")
        message = error.get("message", "AgentBridge request failed")
        if (operation.startswith("session.")
                and code == "interrupted_unknown_outcome"):
            return _unknown_session_mutation_result(str(code))
        raise RuntimeError(f"{operation}: {code}: {message}")
    result = response.get("result")
    if not isinstance(result, dict):
        raise RuntimeError(f"{operation}: AgentBridge returned no result object")
    return result


def _unknown_session_mutation_result(code):
    return {
        "state": "outcome-unknown",
        "outcomeRecovery": {
            "code": code,
            "strategy": "query.session",
        },
    }


def _action_catalog(target):
    capabilities = _control_call(target, "capabilities", {})
    catalog = capabilities.get("actionCatalog")
    if not isinstance(catalog, list):
        raise ScenarioRuntimeCapabilityError(
            "AgentBridge capabilities omitted actionCatalog")
    entries = {}
    for entry in catalog:
        if not isinstance(entry, dict) or not isinstance(entry.get("name"), str):
            raise ScenarioRuntimeCapabilityError(
                "AgentBridge actionCatalog contains an invalid entry")
        entries[entry["name"]] = entry
    return entries


def _require_action(catalog, name):
    descriptor = catalog.get(name)
    if descriptor is None:
        raise ScenarioRuntimeCapabilityError(
            f"{name}: action is not present in the production AgentBridge catalog")
    if descriptor.get("available") is not True:
        reason = descriptor.get("unavailableReason")
        if not isinstance(reason, str) or not reason.strip():
            reason = "catalog did not provide an unavailable reason"
        raise ScenarioRuntimeCapabilityError(f"{name}: {reason}")


def _scenario_action_request(scenario, selector, trigger):
    if scenario == "remote-dig":
        return "tool.dig", {
            "cell": selector["cell"],
            "animation_delay": 0,
        }
    if scenario == "building-lifecycle":
        return "tool.build", {
            "prefab_id": trigger["prefab"],
            "cell": selector["cell"],
            "orientation": "neutral",
            "material_tags": [trigger["material"]],
            "facade_id": "",
            "priority_class": "basic",
            "priority_value": 5,
            "object_layer": 0,
        }
    if scenario == "priority":
        return "entity.set_priority", {
            "target_net_id": selector["netId"],
            "priority_class": "basic",
            "priority_value": 5,
        }
    if scenario in {"building-config", "door", "toggle", "effect"}:
        return "building.config", {
            "target_net_id": selector["netId"],
            "property": scenario,
            "value": True,
        }
    if scenario == "uproot":
        return "tool.cancel", {"cell": 0, "distance": 0}
    if scenario == "research":
        return "research.select", {"tech_id": selector["techId"]}
    if scenario == "schedule":
        return "schedule.set_block", {
            "schedule_id": selector["scheduleId"],
            "block_index": 0,
            "group_id": "Work",
        }
    if scenario == "pickup":
        return "tool.move", {
            "target_net_id": selector["itemNetId"],
            "cell": selector["targetCell"],
        }
    if scenario == "deconstruct":
        return "tool.deconstruct", {
            "cell": selector["targetCell"],
            "distance": 0,
        }
    if scenario == "dlc-runtime":
        return "bionic.select_remote_dock", {
            "target_net_id": 0,
            "dock_net_id": 0,
        }
    if scenario == "rocket":
        return "rocket.settings", {"target_net_id": selector["rocketNetId"]}
    raise ScenarioRuntimeCapabilityError(
        f"{scenario}: no exact production packet action exists in actionCatalog")


def get_integration_status(target, client_factory=MailboxClient):
    result = _control_call(
        target, "query.integration_status", {}, client_factory=client_factory)
    ready = result.get("ready")
    encoded = result.get("status")
    if not isinstance(ready, bool) or not isinstance(encoded, str):
        raise RuntimeError(
            "query.integration_status returned an invalid status payload")
    return {
        "ready": ready,
        **{key: unquote(value) for key, value in parse_fields(encoded).items()},
    }


def _collect_endpoint_artifacts(host, client, adapters, failures, facts):
    for role, target in (("host", host), ("client", client)):
        try:
            facts[f"{role}_game_running"] = target.game_running()
            artifacts = resolve_adapter_artifacts(adapters[role])
            facts[f"{role}_log_bytes"] = adapters[role].size(
                adapters[role].player_log_path())
            facts[f"{role}_mod_sha256"] = artifacts["dllHash"]
            facts[f"{role}_pdb_sha256"] = artifacts["pdbHash"]
            mods_data = artifacts["modsData"]
            facts[f"{role}_mcp_enabled"] = is_mod_enabled(
                mods_data, "LIghtJUNction.OniMcp")
            if not facts[f"{role}_game_running"]:
                failures.append(f"{role}: ONI is not running")
        except Exception as error:
            failures.append(f"{role}: {error}")
    if facts.get("host_mod_sha256") != facts.get("client_mod_sha256"):
        failures.append("ONI Together DLL hashes differ")
    if facts.get("host_pdb_sha256") != facts.get("client_pdb_sha256"):
        failures.append("ONI Together PDB hashes differ")


def _endpoint_identity(role, status, dll_hash):
    return {
        "build": status.get("build"),
        "dllHash": dll_hash,
        "protocol": status.get("protocol"),
        "dlcFingerprint": status.get("dlcFingerprint"),
        "sessionIdentity": status.get("sessionIdentity"),
        "role": status.get("role"),
    }


def _collect_session_facts(host, client, adapters, failures, facts):
    identities = {}
    for role, target in (("host", host), ("client", client)):
        try:
            status = get_integration_status(target)
            facts[f"{role}_status"] = status
            log = adapters[role].read_text(adapters[role].player_log_path())
            if unit_tests_ran_in_current_process(log):
                failures.append(f"{role}: restart ONI after unit tests before integration testing")
            identities[role] = _endpoint_identity(
                role, status, facts[f"{role}_mod_sha256"])
        except Exception as error:
            failures.append(f"{role}: {error}")
    failures.extend(validate_session_facts(facts))
    if set(identities) == {"host", "client"}:
        failures.extend(validate_multiplayer_preflight(
            identities["host"], identities["client"]))


def _collect_mcp(host, mcp_url, failures, facts):
    try:
        facts["host_mcp_sha256"] = host.sha256(MCP_DLL_REL)
        mcp = McpClient(mcp_url)
        mcp.initialize()
        facts["mcp_tools"] = sorted(tool["name"] for tool in mcp.list_tools().get("tools", []))
    except Exception as error:
        failures.append(f"host MCP unavailable: {error}")


def preflight(host, client, mcp_url, *, host_adapter=None, client_adapter=None):
    failures = []
    facts = {}
    adapters = {
        "host": host_adapter or create_target_adapter("macos", host.name),
        "client": client_adapter or create_target_adapter("macos", client.name),
    }
    _collect_endpoint_artifacts(host, client, adapters, failures, facts)
    if not failures:
        _collect_session_facts(host, client, adapters, failures, facts)
    _collect_mcp(host, mcp_url, failures, facts)
    return {"passed": not failures, "failures": failures, "facts": facts}


def _log_path(target):
    if hasattr(target, "player_log_path"):
        return target.player_log_path()
    return LOG_REL


def _read_log(target, path, offset=0):
    if hasattr(target, "read_text"):
        return target.read_text(path, offset)
    return target.read(path, offset)


def begin_state(scenario, selector, host, client):
    failures = validate_target_selector(scenario, selector)
    if failures:
        raise ValueError("; ".join(failures))
    return {
        "scenario": scenario,
        "selector": selector,
        "executionSpec": SCENARIO_EXECUTION_SPECS[scenario],
        "runId": "run-" + uuid.uuid4().hex,
        "created_at": time.time(),
        "targets": {"host": host.name, "client": client.name},
        "platforms": {
            "host": "windows" if hasattr(host, "_powershell") else "macos",
            "client": "windows" if hasattr(client, "_powershell") else "macos",
        },
        "offsets": {"host": host.size(_log_path(host)),
                    "client": client.size(_log_path(client))},
    }


def read_state_logs(state):
    logs = {}
    for role in ("host", "client"):
        platform = state["platforms"][role]
        target = (Target(state["targets"][role]) if platform == "macos"
                  else create_target_adapter(platform, state["targets"][role]))
        path = _log_path(target)
        current = target.size(path)
        offset = state["offsets"][role]
        if current < offset:
            raise RuntimeError(f"{role} Player.log was truncated after scenario start")
        logs[role] = _read_log(target, path, offset)
    return logs


def wait_for_verdict(state, timeout):
    deadline = time.monotonic() + timeout
    success_since = None
    while True:
        selector = state["selector"]
        expected_cell = selector.get("cell") if selector.get("kind") == "cell" else None
        verdict = evaluate(state["scenario"], read_state_logs(state), expected_cell)
        now = time.monotonic()
        if verdict.get("forbidden"):
            return verdict
        if verdict["passed"]:
            success_since = success_since or now
            if now - success_since >= VERDICT_QUIET_WINDOW:
                return verdict
        else:
            success_since = None
        if now >= deadline and success_since is None:
            return verdict
        time.sleep(POLL_INTERVAL)


class ScenarioRuntime:
    def __init__(self, state, host, client, timeout_override=None):
        self.state = state
        self.targets = {"host": host, "client": client}
        self.timeout_override = timeout_override
        self.catalogs = {}

    def _catalog(self, target_role):
        if target_role not in self.catalogs:
            self.catalogs[target_role] = _action_catalog(
                self.targets[target_role])
        return self.catalogs[target_role]

    def invoke_native_action(self, action, target_role, profile=None):
        _ = profile
        scenario = action.removesuffix("-action")
        if scenario != self.state["scenario"]:
            raise ScenarioRuntimeCapabilityError(
                f"{action}: action does not match scenario {self.state['scenario']}")
        target = self.targets[target_role]
        catalog = self._catalog(target_role)
        operation, arguments = _scenario_action_request(
            scenario, self.state["selector"], {})
        _require_action(catalog, operation)
        return _control_call(
            target, f"action.{operation}", arguments,
            self.timeout_override or CONTROL_TIMEOUT)

    def run_scenario_debug_command(self, builder, trigger):
        target_role = trigger["target"]
        if builder == "reconnect-evidence":
            capabilities = _control_call(
                self.targets[target_role], "capabilities", {})
            sessions = capabilities.get("sessions", [])
            if "session.join" not in sessions:
                raise ScenarioRuntimeCapabilityError(
                    "reconnect-world-state: session.join is unavailable")
            raise ScenarioRuntimeCapabilityError(
                "reconnect-world-state requires an explicit lobby code; "
                "use reconnect-client")
        operation, arguments = _scenario_action_request(
            self.state["scenario"], self.state["selector"], trigger)
        _require_action(self._catalog(target_role), operation)
        return _control_call(
            self.targets[target_role],
            f"action.{operation}",
            arguments,
            self.timeout_override or CONTROL_TIMEOUT,
        )

    def wait_for_typed_barrier(self, predicate, timeout):
        expected = f"typed-final-state:{self.state['scenario']}"
        if predicate != expected:
            raise ScenarioRuntimeCapabilityError(
                f"unexpected typed barrier predicate: {predicate}")
        window = self.timeout_override if self.timeout_override is not None else timeout
        return wait_for_verdict(self.state, window)

    def cleanup_scenario(self, spec):
        _ = spec
        return None
def parse_arguments(value):
    if value.startswith("@"):
        value = Path(value[1:]).read_text()
    parsed = json.loads(value)
    if not isinstance(parsed, dict):
        raise ValueError("MCP tool arguments must be a JSON object")
    return parsed


def save_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n")


def _execute_state_action(args, host, client):
    if args.action == "preflight":
        return None
    if args.action == "begin":
        state = begin_state(args.scenario, args.selector, host, client)
        save_json(args.state, state)
        return {"passed": True, "state": str(args.state), **state}
    if args.action == "verify":
        return wait_for_verdict(json.loads(args.state.read_text()), args.timeout)
    return None


def _execute_traffic_action(args, host, client):
    if args.action == "traffic-sample":
        evidence = oni_traffic_evidence.sample_status(
            get_integration_status, host, client, args.duration, args.interval)
        save_json(args.output, evidence)
        return {
            "passed": True,
            "output": str(args.output),
            "sampleCount": len(evidence["samples"]),
            "totals": oni_traffic_evidence.window_totals(evidence),
            "health": oni_traffic_evidence.acceptance_health(evidence),
        }
    if args.action == "traffic-compare":
        before = json.loads(args.before.read_text())
        after = json.loads(args.after.read_text())
        return oni_traffic_evidence.compare_evidence(
            before, after, args.minimum_reduction)
    if args.action == "traffic-health":
        evidence = json.loads(args.evidence.read_text())
        return oni_traffic_evidence.acceptance_health(evidence)
    return None
def _execute_replay_action(args, host, client):
    if args.action == "replay-compare":
        before = json.loads(args.before.read_text()).get("window", {})
        after = json.loads(args.after.read_text()).get("window", {})
        return oni_traffic_evidence.compare_replay_windows(
            before, after, args.minimum_reduction)
    return None
def _execute_control_action(args, host, client):
    if args.action == "reconnect-client":
        capabilities = _control_call(client, "capabilities", {})
        sessions = capabilities.get("sessions", [])
        required = {"session.exit", "session.join"}
        missing = sorted(required.difference(
            entry for entry in sessions if isinstance(entry, str)))
        if missing:
            raise RuntimeError(
                "reconnect-client missing AgentBridge operations: "
                + ", ".join(missing))
        before = _control_call(client, "query.session", {})
        before_generation = before.get("connectionGeneration")
        if (not isinstance(before_generation, int)
                or isinstance(before_generation, bool)):
            raise RuntimeError("query.session returned an invalid connectionGeneration")
        if args.transport == "steam":
            if not args.lobby_code or args.address is not None or args.port is not None:
                raise RuntimeError(
                    "Steam reconnect requires --lobby-code and no LAN endpoint")
            join_arguments = {
                "transport": "steam",
                "lobbyCode": args.lobby_code,
            }
        else:
            if not args.address or args.port is None or not 1 <= args.port <= 65534:
                raise RuntimeError(
                    "LAN reconnect requires --address and --port 1..65534")
            if args.lobby_code is not None:
                raise RuntimeError("LAN reconnect does not accept --lobby-code")
            join_arguments = {
                "transport": "lan",
                "address": args.address,
                "port": args.port,
            }
        _control_call(client, "session.exit", {}, args.launch_timeout)
        deadline = time.monotonic() + args.launch_timeout
        observed = {}
        while time.monotonic() < deadline:
            try:
                observed = _control_call(client, "query.session", {})
            except ControlProtocolError:
                time.sleep(POLL_INTERVAL)
                continue
            if (
                observed.get("teardownComplete") is True
                and observed.get("scene") == "frontend"
            ):
                break
            time.sleep(POLL_INTERVAL)
        else:
            raise RuntimeError(
                "session.exit did not reach the frontend without a process restart")
        _control_call(
            client,
            "session.join",
            join_arguments,
            args.launch_timeout,
        )
        lease = _SessionJoinLease(time.monotonic())
        deadline = lease.total_deadline
        observed = {}
        last_query_error = None
        while time.monotonic() < deadline:
            now = time.monotonic()
            try:
                observed = _control_call(client, "query.session", {})
            except ControlProtocolError as error:
                last_query_error = error.as_error()
            else:
                last_query_error = None
                now = time.monotonic()
                lease.observe(observed, now)
                if _join_session_failed(observed):
                    raise RuntimeError(
                        _session_failure_message("join", observed))
                generation = observed.get("connectionGeneration")
                complete = (
                    observed.get("inSession") is True
                    and observed.get("transportConnected") is True
                    and observed.get("scene") == "backend"
                    and observed.get("transport") == args.transport
                    and observed.get("role") == "client"
                    and observed.get("state") == "InGame"
                    and observed.get("readyState") == "ReadyCommitted"
                    and isinstance(generation, int)
                    and not isinstance(generation, bool)
                    and generation > before_generation
                )
                if complete:
                    return {
                        "passed": True,
                        "target": "client",
                        "operation": "session.join",
                        "transport": args.transport,
                        "beforeGeneration": before_generation,
                        "session": observed,
                    }
            now = time.monotonic()
            expired = lease.expired(now)
            if expired is not None:
                kind, seconds = expired
                raise RuntimeError(
                    "session.join "
                    + f"{kind} lease expired after {seconds:g}s; "
                    + f"phase={lease.phase(observed)},"
                    + "lastProgressAgeMs="
                    + f"{lease.last_progress_age_ms(now)},session={observed},"
                    + f"lastQueryError={last_query_error}")
            time.sleep(POLL_INTERVAL)
        raise RuntimeError(
            "session.join did not reconnect with a newer connection generation")
    if args.action == "soak-verdict":
        target = {"host": host, "client": client}[args.target]
        return {"target": args.target,
                **evaluate_soak_log(_read_log(target, _log_path(target)))}
    return None


def _execute_full_run(args, host, client, host_adapter, client_adapter):
    check = preflight(host, client, args.mcp_url,
                      host_adapter=host_adapter, client_adapter=client_adapter)
    if not check["passed"]:
        return check
    spec_failures = validate_execution_specs(SCENARIO_EXECUTION_SPECS)
    if spec_failures:
        return {"passed": False, "failures": spec_failures}
    state = begin_state(args.scenario, args.selector, host, client)
    runtime = ScenarioRuntime(state, host, client, args.timeout)
    verdict = run_scenario_execution(SCENARIO_EXECUTION_SPECS[args.scenario], runtime)
    logs = read_state_logs(state)
    run_id = state.get("runId")
    scenario = state.get("scenario")
    if not isinstance(run_id, str) or not isinstance(scenario, str):
        raise ValueError("scenario state lacks stable run identity")
    evidence = parse_scenario_evidence(scenario, logs)
    raw_records = [] if evidence is None else evidence["records"]
    records = [cast(dict[str, JsonValue], record)
               for _, record in cast(list[tuple[str, object]], raw_records)]
    typed_verdict = cast(dict[str, JsonValue], verdict)
    driver = SCENARIO_EXECUTION_SPECS[args.scenario].get("driver")
    if not isinstance(driver, str):
        raise ValueError("scenario lacks a stable control driver")
    inventory_digest, coverage_digest = read_execution_digests(
        cast(Path, args.inventory), cast(Path, args.coverage))
    facts = check.get("facts")
    if (not isinstance(facts, dict) or not isinstance(
            facts.get("host_mod_sha256"), str) or
            not isinstance(facts.get("host_pdb_sha256"), str)):
        raise ValueError("preflight lacks the host DLL/PDB hash")
    receipt_producer = ObservedExecutionReceiptProducer(
        run_id=run_id, scenario=scenario,
        inventory_digest=inventory_digest, coverage_digest=coverage_digest,
        dll_hash=cast(str, facts["host_mod_sha256"]), pdb_hash=cast(
            str, facts["host_pdb_sha256"]),
        records=records,
        logs=logs, verdict=typed_verdict, evidence_root=args.evidence_root,
        control_driver=driver,
    )
    output = persist_run_evidence({
        "state": state, "logs": logs, "verdict": verdict,
        "dllHash": facts["host_mod_sha256"],
        "inventory": args.inventory, "coverage": args.coverage,
        "outputRoot": args.evidence_root,
        "receiptProducer": receipt_producer,
    })
    return {**typed_verdict, "evidenceBundle": str(output)}


def execute(args):
    host_adapter = create_target_adapter(args.host_platform, args.host)
    client_adapter = create_target_adapter(args.client_platform, args.client)
    host = Target(args.host) if args.host_platform == "macos" else host_adapter
    client = Target(args.client) if args.client_platform == "macos" else client_adapter
    if args.action == "preflight":
        return preflight(host, client, args.mcp_url,
                         host_adapter=host_adapter, client_adapter=client_adapter)
    for handler in (_execute_state_action, _execute_traffic_action,
                    _execute_replay_action, _execute_control_action):
        result = handler(args, host, client)
        if result is not None:
            return result
    return _execute_full_run(args, host, client, host_adapter, client_adapter)
def main():
    try:
        result = execute(build_parser().parse_args())
    except Exception as error:
        result = {"passed": False, "failures": [f"{type(error).__name__}: {error}"]}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result.get("passed") else 1


if __name__ == "__main__":
    sys.exit(main())
