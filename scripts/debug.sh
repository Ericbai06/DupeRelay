#!/bin/bash
# Short entry points for the recurring two-Mac debugging commands.
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
PYTHON=${ONI_PYTHON:-/opt/anaconda3/bin/python}
HOST=${ONI_CONTROL_HOST:-local}
CLIENT=${ONI_CONTROL_CLIENT:-mm}
TIMEOUT=${ONI_DEBUG_TIMEOUT:-15}

usage() {
    cat <<'EOF'
Usage: scripts/debug.sh COMMAND [ARGS]
  verify [--no-build]       Run existing verification and keep full logs
  capture [QUERY ...]       Save both peers' diagnostic responses and exit codes
  elements [BAND ...]       Save sealed element arrays (default all 16 bands)
  temperatures [BAND ...]   Save sealed float32 temperature bits
  compare-elements DIR     Count element differences in an elements capture
  status                   Show both peers' session state
  host CLI_ARGS...         Forward to oni_control.py --target host
  client CLI_ARGS...       Forward to oni_control.py --target client
  both CLI_ARGS...         Forward to oni_control.py --target both

Defaults: host=local, client=mm, Python=conda base, query timeout=15 seconds.
Override: ONI_CONTROL_HOST, ONI_CONTROL_CLIENT, ONI_PYTHON,
          ONI_DEBUG_TIMEOUT, ONI_DEBUG_OUTPUT_ROOT.
Capture defaults: session replay cell_samples bucket_snapshots grid_cells.
Each verify/capture creates a unique directory and prints only a short summary.
Capture stores raw observations; it does not claim cross-peer agreement.
EOF
}

control() {
    local target=$1
    shift
    "$PYTHON" "$ROOT/scripts/oni_control.py" --target "$target" \
        --host "$HOST" --client "$CLIENT" --timeout "$TIMEOUT" "$@"
}

output_dir() {
    local base=${ONI_DEBUG_OUTPUT_ROOT:-"$ROOT/../test-results/debug"}
    mkdir -p "$base"
    base=$(cd "$base" && pwd)
    OUT=$(mktemp -d "$base/$(date +%Y%m%d-%H%M%S)-$1.XXXXXX")
    printf 'output    %s\n' "$OUT"
}

command=${1:-help}
[ "$#" -eq 0 ] || shift
case "$command" in
    help|-h|--help) usage ;;
    verify)
        if [ "$#" -gt 1 ] || { [ "$#" -eq 1 ] && [ "$1" != --no-build ]; }; then
            usage >&2; exit 2
        fi
        output_dir verify
        ONI_VERIFY_LOG_DIR="$OUT" bash "$ROOT/scripts/verify.sh" "$@" 2>&1 | tee "$OUT/summary.log"
        ;;
    capture)
        [ "$#" -gt 0 ] || set -- session replay cell_samples bucket_snapshots grid_cells
        for query in "$@"; do
            if [[ ! "$query" =~ ^[a-z][a-z0-9_]*$ ]]; then
                printf 'Invalid query name: %s\n' "$query" >&2; exit 2
            fi
        done
        output_dir capture
        printf 'host=%s\nclient=%s\ntimeout=%s\n' "$HOST" "$CLIENT" "$TIMEOUT" > "$OUT/targets.txt"
        printf 'role\tquery\texit_code\tstarted_utc\tfinished_utc\n' > "$OUT/status.tsv"
        failed=0
        for query in "$@"; do
            for role in host client; do
                started=$(date -u +%FT%TZ)
                rc=0
                control "$role" query "$query" > "$OUT/$role-$query.json" 2> "$OUT/$role-$query.stderr" || rc=$?
                printf '%s\t%s\t%s\t%s\t%s\n' "$role" "$query" "$rc" "$started" "$(date -u +%FT%TZ)" >> "$OUT/status.tsv"
                printf '%-7s %-20s exit=%s\n' "$role" "$query" "$rc"
                [ "$rc" -eq 0 ] || failed=1
            done
        done
        exit "$failed"
        ;;
    status) control both query session "$@" ;;
    elements|temperatures)
        selector=elementBand
        field=elements
        if [ "$command" = temperatures ]; then
            selector=temperatureBand
            field=temperature
        fi
        [ "$#" -gt 0 ] || set -- {0..15}
        for band in "$@"; do
            if [[ ! "$band" =~ ^([0-9]|1[0-5])$ ]]; then
                printf 'Invalid band: %s\n' "$band" >&2; exit 2
            fi
        done
        output_dir "$command"
        printf 'host=%s\nclient=%s\n' "$HOST" "$CLIENT" > "$OUT/targets.txt"
        printf 'role\tband\texit_code\n' > "$OUT/status.tsv"
        failed=0
        for band in "$@"; do
            for role in host client; do
                printf -v file '%s-%s-%02d' "$role" "$field" "$band"
                rc=0
                control "$role" query grid_cells --args "{\"$selector\":$band}" \
                    > "$OUT/$file.json" 2> "$OUT/$file.stderr" || rc=$?
                printf '%s\t%s\t%s\n' "$role" "$band" "$rc" >> "$OUT/status.tsv"
                printf '%-7s band=%02d exit=%s\n' "$role" "$band" "$rc"
                [ "$rc" -eq 0 ] || failed=1
            done
        done
        exit "$failed"
        ;;
    compare-elements) exec "$PYTHON" "$ROOT/scripts/oni_compare_elements.py" "$@" ;;
    host|client|both) control "$command" "$@" ;;
    *) usage >&2; exit 2 ;;
esac
