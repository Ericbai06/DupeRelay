#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
dotnet build bridge/OniMcp/OniMcp.csproj --configuration Release --nologo
npm run build
mkdir -p dist/mod
cp bridge/OniMcp/bin/Release/netstandard2.1/OniAgentMcp.dll dist/mod/
cp bridge/OniMcp/mod.yaml bridge/OniMcp/mod_info.yaml dist/mod/
echo 'Built MCP server and dist/mod (game DLLs excluded).'
