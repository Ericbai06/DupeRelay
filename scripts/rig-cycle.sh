#!/bin/bash
# Restart the existing two-Mac rig, arm diagnostics, and reload its test colony.
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
if [ "$#" -ne 1 ] || [ -z "${ONI_RIG_ADDRESS:-}" ]; then
    echo 'Usage: ONI_RIG_ADDRESS=<host IP> scripts/rig-cycle.sh <new output directory>' >&2
    exit 2
fi
mkdir "$1"
OUT=$(cd "$1" && pwd)
export ONI_DEBUG_TIMEOUT=${ONI_DEBUG_TIMEOUT:-120}
ARTIFACT=${ONI_RIG_ARTIFACT:-ONI Together Session/ONI Together Session}
PORT=${ONI_RIG_PORT:-8080}
PYTHON=${ONI_PYTHON:-/opt/anaconda3/bin/python}
HOST=${ONI_CONTROL_HOST:-local}
CLIENT=${ONI_CONTROL_CLIENT:-mm}
RUN_ID=$($PYTHON -c 'import uuid; print(uuid.uuid4().hex)')
COLLECT_ON_EXIT=0
collect_failure() {
    rc=$?
    if [ "$COLLECT_ON_EXIT" -eq 1 ] && [ ! -f "$OUT/soak/verdict.json" ]; then
        "$PYTHON" "$ROOT/scripts/oni_desync_capture.py" collect \
            --host "$HOST" --client "$CLIENT" --run-id "$RUN_ID" \
            --capture-status-file "$OUT/diagnostic-armed.json" \
            --output-dir "$OUT/setup-failure-evidence" > "$OUT/setup-failure-collection.json" 2> "$OUT/setup-failure-collection.stderr" || true
    fi
    exit "$rc"
}
trap collect_failure EXIT

echo "output    $OUT"
"$ROOT/scripts/debug.sh" host process restart > "$OUT/host-restart.json" 2> "$OUT/host-restart.stderr" &
host_pid=$!
"$ROOT/scripts/debug.sh" client process restart > "$OUT/client-restart.json" 2> "$OUT/client-restart.stderr" &
client_pid=$!
rc=0
wait "$host_pid" || rc=1
wait "$client_pid" || rc=1
[ "$rc" -eq 0 ] || exit "$rc"
echo 'restarted both peers'
COLLECT_ON_EXIT=1
"$PYTHON" "$ROOT/scripts/oni_desync_capture.py" arm --host "$HOST" --client "$CLIENT" \
    --run-id "$RUN_ID" > "$OUT/diagnostic-armed.json" 2> "$OUT/diagnostic-armed.stderr"
# Selected-cell observation is optional extra detail; full-grid capture never depends on it.
if [ -n "${ONI_RIG_WATCH_ARGS:-}" ]; then
    for role in host client; do
        "$ROOT/scripts/debug.sh" "$role" action diagnostics.watch_cells --args "$ONI_RIG_WATCH_ARGS" \
            > "$OUT/$role-watch.json" 2> "$OUT/$role-watch.stderr"
    done
fi
echo 'armed diagnostics'
"$ROOT/scripts/debug.sh" host session host --transport lan --address 0.0.0.0 \
    --port "$PORT" --artifact-id "$ARTIFACT" > "$OUT/host-start.json" 2> "$OUT/host-start.stderr"
echo 'host live'
"$ROOT/scripts/debug.sh" client session join --transport lan --address "$ONI_RIG_ADDRESS" \
    --port "$PORT" > "$OUT/client-join.json" 2> "$OUT/client-join.stderr"
echo 'client live'
"$ROOT/scripts/debug.sh" status > "$OUT/session.json"
"$PYTHON" "$ROOT/scripts/oni_live_soak.py" --host "$HOST" --client "$CLIENT" \
    --diagnostic-run-id "$RUN_ID" --duration-seconds "${ONI_RIG_DURATION:-120}" \
    --output-dir "$OUT/soak" > "$OUT/soak-summary.json" 2> "$OUT/soak.stderr"
COLLECT_ON_EXIT=0
