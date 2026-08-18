import argparse
import json
import math
from pathlib import Path

from .oni_scenario_catalog import SCENARIOS


def nonnegative_float(value):
    parsed = float(value)
    if not math.isfinite(parsed) or parsed < 0:
        raise argparse.ArgumentTypeError("value must be finite and non-negative")
    return parsed


def nonnegative_int(value):
    parsed = int(value)
    if parsed < 0:
        raise argparse.ArgumentTypeError("value must be non-negative")
    return parsed


def parse_selector(value):
    parsed = json.loads(value)
    if not isinstance(parsed, dict):
        raise argparse.ArgumentTypeError("selector must be a JSON object")
    return parsed


def _add_state_parsers(sub):
    begin = sub.add_parser("begin")
    begin.add_argument("scenario", choices=SCENARIOS)
    begin.add_argument("--selector", type=parse_selector, required=True)
    begin.add_argument("--state", type=Path, default=Path(".codex_tmp/oni-integration-run.json"))
    verify = sub.add_parser("verify")
    verify.add_argument("--state", type=Path, default=Path(".codex_tmp/oni-integration-run.json"))
    verify.add_argument("--timeout", type=nonnegative_float, default=0)


def _add_traffic_parsers(sub):
    traffic = sub.add_parser("traffic-sample")
    traffic.add_argument("--duration", type=nonnegative_float, default=630)
    traffic.add_argument("--interval", type=nonnegative_float, default=1)
    traffic.add_argument("--output", type=Path, default=Path(".codex_tmp/traffic-evidence.json"))
    compare = sub.add_parser("traffic-compare")
    compare.add_argument("before", type=Path)
    compare.add_argument("after", type=Path)
    compare.add_argument("--minimum-reduction", type=nonnegative_float, default=60)
    health = sub.add_parser("traffic-health")
    health.add_argument("evidence", type=Path)


def _add_replay_parsers(sub):
    replay_compare = sub.add_parser("replay-compare")
    replay_compare.add_argument("before", type=Path)
    replay_compare.add_argument("after", type=Path)
    replay_compare.add_argument(
        "--minimum-reduction", type=nonnegative_float, default=50)


def _add_control_parsers(sub):
    # Named for what it drives: query.session -> terminate -> join, the
    # in-process rejoin path. It never depended on the retired typed-evidence
    # log format, and there is no AdmissionMode.Reconnect behind it.
    rejoin = sub.add_parser("rejoin-client")
    rejoin.add_argument("--transport", choices=("steam", "lan"), required=True)
    rejoin.add_argument("--lobby-code")
    rejoin.add_argument("--address")
    rejoin.add_argument("--port", type=int)
    rejoin.add_argument("--launch-timeout", type=nonnegative_float, default=120)


def _add_run_parser(sub):
    run = sub.add_parser("run")
    run.add_argument("scenario", choices=SCENARIOS)
    run.add_argument("--selector", type=parse_selector, required=True)
    run.add_argument("--timeout", type=nonnegative_float, default=120)
    run.add_argument("--evidence-root", type=Path,
                     default=Path(".codex_tmp/integration-evidence"))
    run.add_argument("--inventory", type=Path, default=Path("sync-entry-inventory.json"))
    run.add_argument("--coverage", type=Path, default=Path("sync-entry-coverage.json"))


def build_parser():
    parser = argparse.ArgumentParser(description="ONI Together real multiplayer integration runner")
    parser.add_argument("--host", default="local")
    parser.add_argument("--client", default="eric@100.87.209.104")
    parser.add_argument("--host-platform", choices=("macos", "windows"), default="macos")
    parser.add_argument("--client-platform", choices=("macos", "windows"), default="macos")
    parser.add_argument("--mcp-url", default="http://127.0.0.1:8788/mcp/")
    sub = parser.add_subparsers(dest="action", required=True)
    sub.add_parser("preflight")
    _add_state_parsers(sub)
    _add_traffic_parsers(sub)
    _add_replay_parsers(sub)
    _add_control_parsers(sub)
    _add_run_parser(sub)
    return parser
