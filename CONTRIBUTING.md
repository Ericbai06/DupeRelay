# Contributing to DupeRelay

Use a licensed installation of ONI build `U59-744825-S` and the .NET 8 SDK. Follow [the source setup instructions](INSTALL.md#install-from-source) to configure `Directory.Build.props.user`. Keep game assemblies and workstation paths local.

On macOS or Linux, use Bash, Python 3 with pytest, and jq to run the offline checks. From the repository root:

```sh
dotnet tool restore
dotnet msbuild ONI_Together/ONI_Together.csproj -target:Publicise
scripts/verify.sh
```

`Publicise` prepares the local game references. The verification script builds Debug and Release without installing the mod. Set `ONI_PYTHON` to select a Python interpreter and `ONI_GAME_LIBS` if the headless suite needs an explicit path to the game assemblies. On macOS, the native thermal regression also needs the matching SimDLL in the game bundle.

For ONI MCP use Node.js 20 or newer. Run `npm ci` and `sh scripts/verify.sh` in `ONI_MCP/`. See its [build instructions](ONI_MCP/README.md#环境与构建) for the game reference path.

For gameplay changes, describe the affected host and client paths. Reproduce on a copied test colony and record the game build, enabled DLCs, platforms, and transport. Include the first relevant error and expected behavior. Keep runtime connection files, save files, and raw captures out of the repository.

See [multiplayer diagnostics](docs/desync-testing.md) for collecting state comparison evidence. Use the [frozen build guide](docs/frozen_candidate_release_chain.md) when preparing a Workshop package.
