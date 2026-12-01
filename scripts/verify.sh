#!/bin/bash
# Usage:  scripts/verify.sh            from the repository root
#         scripts/verify.sh --no-build reuse existing Debug and Release builds
set -uo pipefail
cd "$(dirname "$0")/.."

PRODUCTION=ONI_Together/ONI_Together.csproj
HEADLESS=ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj
PYTHON=${ONI_PYTHON:-python3}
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
    build() {
        local project=$1 configuration=$2 log=$3
        if ! dotnet build "$project" -c "$configuration" -p:DoNotBuildAsMod=true > "$log" 2>&1; then
            tail -30 "$log"
            echo "FAIL $configuration build for $project"
            exit 1
        fi
    }
    build "$PRODUCTION" Debug "$LOGS/prod.log"
    build "$HEADLESS" Debug "$LOGS/test.log"
    # The headless suite inspects the production Release assembly as well.
    build "$PRODUCTION" Release "$LOGS/release.log"
fi

dotnet run --no-build --project "$HEADLESS" -c Debug > "$LOGS/headless.log" 2>&1 &
HEADLESS_PID=$!
# The packaging transaction tests use independent temporary directories.
HEAVY=scripts/test_package_workshop_transaction.py
"$PYTHON" -m pytest "$HEAVY" -q > "$LOGS/pytest_heavy.log" 2>&1 &
HEAVY_PID=$!
"$PYTHON" -m pytest scripts/ -q --ignore="$HEAVY" > "$LOGS/pytest.log" 2>&1 &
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
