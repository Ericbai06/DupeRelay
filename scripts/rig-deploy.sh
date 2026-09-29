#!/bin/bash
# Deploy a verified Debug build to the local-host/Mac-Mini test rig.
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
CLIENT=${ONI_CONTROL_CLIENT:-mm}
if [ "${ONI_CONTROL_HOST:-local}" != local ] || [[ ! "$CLIENT" =~ ^[A-Za-z0-9_.@-]+$ ]]; then
    echo 'This deploy helper requires local host and a valid SSH client alias.' >&2; exit 2
fi
if [ "$#" -ne 1 ]; then
    echo 'Usage: scripts/rig-deploy.sh <new evidence directory> (run verify first)' >&2; exit 2
fi
mkdir "$1"
OUT=$(cd "$1" && pwd)
SRC="$ROOT/ONI_Together/bin/Debug/netstandard2.1"
for file in ONI_Together.dll ONI_Together.pdb; do
    cp "$SRC/$file" "$OUT/$file"
done
export ONI_DEBUG_TIMEOUT=${ONI_DEBUG_TIMEOUT:-120}
echo "output    $OUT"
"$ROOT/scripts/debug.sh" host process quit > "$OUT/host-quit.json" 2> "$OUT/host-quit.stderr" &
host_pid=$!
"$ROOT/scripts/debug.sh" client process quit > "$OUT/client-quit.json" 2> "$OUT/client-quit.stderr" &
client_pid=$!
rc=0
wait "$host_pid" || rc=1
wait "$client_pid" || rc=1
[ "$rc" -eq 0 ] || exit "$rc"

LIVE="$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/mods/dev/ONI_Together_dev"
mkdir "$OUT/host-backup"
cp "$LIVE/ONI_Together.dll" "$LIVE/ONI_Together.pdb" "$OUT/host-backup/"
ssh -o BatchMode=yes "$CLIENT" 'bash -s' > "$OUT/client-backup.txt" <<'REMOTE'
set -euo pipefail
live="$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/mods/dev/ONI_Together_dev"
base="$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/ONI_Together/BuildBackups"
mkdir -p "$base"
backup=$(mktemp -d "$base/$(date +%Y%m%d-%H%M%S).XXXXXX")
cp "$live/ONI_Together.dll" "$live/ONI_Together.pdb" "$backup/"
echo "$backup"
REMOTE

for file in ONI_Together.dll ONI_Together.pdb; do
    # The filename is from the fixed list above; it never comes from input.
    ssh -o BatchMode=yes "$CLIENT" "cat > \"\$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/mods/dev/ONI_Together_dev/$file.candidate\"" < "$OUT/$file"
done
ssh -o BatchMode=yes "$CLIENT" 'bash -s' <<'REMOTE'
set -euo pipefail
live="$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/mods/dev/ONI_Together_dev"
for file in ONI_Together.dll ONI_Together.pdb; do
    mv "$live/$file.candidate" "$live/$file"
done
REMOTE
for file in ONI_Together.dll ONI_Together.pdb; do
    cp "$OUT/$file" "$LIVE/$file"
    expected=$(shasum -a 256 "$OUT/$file" | cut -d ' ' -f 1)
    actual=$(shasum -a 256 "$LIVE/$file" | cut -d ' ' -f 1)
    remote=$(ssh -o BatchMode=yes "$CLIENT" "shasum -a 256 \"\$HOME/Library/Application Support/unity.Klei.Oxygen Not Included/mods/dev/ONI_Together_dev/$file\"" | cut -d ' ' -f 1)
    printf '%s %s %s %s\n' "$file" "$expected" "$actual" "$remote" >> "$OUT/hashes.txt"
    [ "$expected" = "$actual" ] && [ "$expected" = "$remote" ] || exit 1
done
echo 'both deployed files match the staged candidate'
