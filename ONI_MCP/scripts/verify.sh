#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
npm test
sh scripts/build.sh
dotnet run --project bridge/OniMcp.Tests/OniMcp.Tests.csproj
node --check scripts/install-mod.mjs
node --check scripts/live-smoke.mjs
echo 'Automated checks passed. Real-game validation: node scripts/live-smoke.mjs'
