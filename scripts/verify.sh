#!/bin/bash
# The full verification, as fast as it can honestly be run.
#
# Build first, then the headless suite and the python suite concurrently: they
# share no state, one is dotnet and the other is python, and the machine has 16
# cores. Serially they were 255 + 79 seconds; this is bounded by the slower of
# the two.
#
# -p:DoNotBuildAsMod=true is mandatory on every build here. A plain build
# deploys into the live two-machine rig's mod folder, and a verification run
# must never move what the rig is running.
#
# Usage:  scripts/verify.sh            from the repository root
#         scripts/verify.sh --no-build skip the compile, when nothing changed
set -uo pipefail
cd "$(dirname "$0")/.."

PRODUCTION=ONI_Together/ONI_Together.csproj
HEADLESS=ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj
STAMP=$(date +%s)
if [ -n "${ONI_VERIFY_LOG_DIR:-}" ]; then
    mkdir -p "$ONI_VERIFY_LOG_DIR" || exit 1
    LOGS=$(cd "$ONI_VERIFY_LOG_DIR" && pwd) || exit 1
    echo "logs      $LOGS"
else
    LOGS=$(mktemp -d)
    trap 'rm -rf "$LOGS"' EXIT
fi

if [ "${1:-}" != "--no-build" ]; then
    echo "building..."
    if ! dotnet build "$PRODUCTION" -c Debug -p:DoNotBuildAsMod=true > "$LOGS/prod.log" 2>&1; then
        grep -E "error " "$LOGS/prod.log" | sort -u | head -20
        echo "FAIL production build"; exit 1
    fi
    if ! dotnet build "$HEADLESS" -c Debug -p:DoNotBuildAsMod=true > "$LOGS/test.log" 2>&1; then
        grep -E "error " "$LOGS/test.log" | sort -u | head -20
        echo "FAIL headless build"; exit 1
    fi
fi

dotnet run --no-build --project "$HEADLESS" -c Debug > "$LOGS/headless.log" 2>&1 &
HEADLESS_PID=$!
# Split off the one heavy file rather than running scripts/ as a whole. Measured
# per file: test_package_workshop_transaction 53s, everything else together 22s,
# so serially the run is bounded by their sum and split it is bounded by the
# larger. Each of these files builds its own tempfile.TemporaryDirectory, so
# they share no path and can run at the same time. No pytest plugin is needed --
# xdist is not installed and this needs nothing installed.
HEAVY=scripts/test_package_workshop_transaction.py
/opt/anaconda3/bin/python -m pytest "$HEAVY" -q > "$LOGS/pytest_heavy.log" 2>&1 &
HEAVY_PID=$!
/opt/anaconda3/bin/python -m pytest scripts/ -q --ignore="$HEAVY" > "$LOGS/pytest.log" 2>&1 &
PYTEST_PID=$!

wait $HEADLESS_PID; HEADLESS_RC=$?
wait $PYTEST_PID;   PYTEST_RC=$?
wait $HEAVY_PID;    HEAVY_RC=$?

echo "headless  $(grep -E '^[0-9]+/[0-9]+ passed$' "$LOGS/headless.log" | tail -1)"
echo "pytest    $(tail -1 "$LOGS/pytest.log")"
echo "pytest*   $(tail -1 "$LOGS/pytest_heavy.log")   [$(basename "$HEAVY")]"
echo "elapsed   $(( $(date +%s) - STAMP ))s"

FAILED=0
if [ $HEADLESS_RC -ne 0 ]; then
    echo "--- headless failures ---"; grep -E "^FAIL" "$LOGS/headless.log" | head -20; FAILED=1
fi
if [ $PYTEST_RC -ne 0 ]; then
    echo "--- pytest failures ---"; grep -E "^FAILED|^ERROR" "$LOGS/pytest.log" | head -20; FAILED=1
fi
if [ $HEAVY_RC -ne 0 ]; then
    echo "--- pytest failures ($HEAVY) ---"; grep -E "^FAILED|^ERROR" "$LOGS/pytest_heavy.log" | head -20; FAILED=1
fi
exit $FAILED
