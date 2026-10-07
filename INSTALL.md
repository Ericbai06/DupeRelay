# Installation and Multiplayer Setup

## Install from Steam Workshop

The existing [Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3768243603) was updated to ONI ONLINE 1.10.1 Release on September 30, 2026 UTC. It retains **Private** visibility, so other developers need the source installation below. The repository display name is DupeRelay; the game-facing Mod name remains ONI ONLINE. The accepted update and package identity are recorded in the [1.10.1 publication record](docs/release-1.10.1-2026-09-30.md).

1. Open **Mods**.
2. Enable `ONI ONLINE` for the active DLC.
3. Accept the restart.
4. Open **Multiplayer** from the main menu after the game restarts.

Every player must use an `ONI_Together.dll` with the same SHA-256 and enable the same DLC set. The handshake reports the exact DLL or DLC mismatch before world transfer. Game build metadata, protocol numbers, packet registry metadata, Mod version metadata, other enabled Mods, load order, and Mod configuration do not block admission.

## Install from source

Source installation uses the repository's existing MSBuild deployment targets. Docker is not required. The example below uses Windows paths with PowerShell, Git, the .NET 8 SDK, and a legally installed Steam copy of Oxygen Not Included. The latest gameplay validation was macOS-to-macOS; the Windows examples are setup instructions, not a Windows runtime acceptance claim. See the [current validation record](docs/validation-2026-09-29.md).

Clone the personal development fork:

```powershell
git clone https://github.com/Ericbai06/Oxygen_Not_Included_Together.git
Set-Location .\Oxygen_Not_Included_Together
```

Create the ignored per-machine build configuration:

```powershell
Copy-Item .\Directory.Build.props.default .\Directory.Build.props.user
notepad .\Directory.Build.props.user
```

Set `GameLibsFolder` to the game's Managed assembly directory and `ModFolder` to the ONI development-mod directory. A standard Steam installation normally uses:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Project>
  <PropertyGroup>
    <GameLibsFolder>C:\Program Files (x86)\Steam\steamapps\common\OxygenNotIncluded\OxygenNotIncluded_Data\Managed</GameLibsFolder>
    <ModFolder>$(UserProfile)\Documents\Klei\OxygenNotIncluded\mods\dev</ModFolder>
  </PropertyGroup>
</Project>
```

Adjust the paths when Steam or the Windows Documents folder is stored elsewhere. `Directory.Build.props.user` is ignored by Git and must remain machine-local.

Restore the repository tool and NuGet dependencies, then build Release:

```powershell
dotnet tool restore
dotnet restore .\ONI_Together\ONI_Together.csproj
dotnet build .\ONI_Together\ONI_Together.csproj `
  --no-restore `
  --configuration Release `
  -p:TargetGameVersion=744825
```

MSBuild performs the complete development deployment:

- `Publicise` regenerates the publicized game assemblies when the installed game assemblies change.
- `GenerateModYaml` and `GenerateModInfoYaml` create `mod.yaml` and `mod_info.yaml`.
- `ILRepack` merges the mod and its private dependencies into `ONI_Together.dll`.
- `CopyModsToDevFolder` deploys the built mod to `$(ModFolder)\ONI_Together_dev`. The DLL embeds the cursor and network-indicator asset bundles for Windows, macOS, and Linux.

With the sample configuration, the deployed directory is:

```text
%USERPROFILE%\Documents\Klei\OxygenNotIncluded\mods\dev\ONI_Together_dev
```

Start Oxygen Not Included, enable the development build in **Mods**, and accept the restart. Disable any subscribed Workshop copy first. Copy the same resulting `ONI_Together.dll` to every multiplayer peer, then enable the same DLCs on every machine.

## Steam and LAN play

Steam play uses a friends-only lobby created by the host. Each participant must run the game from a separate Steam account.

1. The host opens **Multiplayer**, selects Steam, and creates a lobby.
2. The host shares the displayed lobby code or sends a Steam invite.
3. The client opens **Multiplayer** and joins with that code or accepts the invite.
4. The client downloads the host snapshot and enters the colony after the Ready acknowledgement.

Steam sessions use SteamNetworkingSockets for NAT traversal and relay selection. They do not require a public IP address, router port forwarding, VPN, Tailscale, or another LAN tunnel. Both Steam clients must be online, and every peer must pass the DLL SHA-256 and active-DLC checks listed above.

Direct LAN is a separate LiteNetLib transport. Use the host's configured address and UDP port; the recorded two-machine test explicitly used port `8080`. The native carrier sends reliable ordered messages and uses LiteNetLib fragmentation for larger snapshots. The earlier adjacent-TCP-port setup belongs to the retired transport path.

## Build the Workshop directory

Workshop packaging accepts only a verified schema-v4 frozen candidate; it
does not read `bin/Release` or build from the live worktree. Follow
[docs/frozen_candidate_release_chain.md](docs/frozen_candidate_release_chain.md)
to freeze and build the candidate.

Use a fresh, uniquely named release workspace outside this Git checkout for
each run. Keep `frozen-source` and `candidate-build` as separate sibling
directories there; do not use `dist/` or another ignored in-repository path.
Any Python API `temp_root` must also be external and separate. The freezer
rejects output/temp paths inside the captured repository, and the builder
rejects output/temp paths equal to or below its frozen source-evidence
directory, including lexical and symlink-resolved aliases.

Record the builder's returned identity, then export those reviewed values:

```sh
export CANDIDATE_BUILD_MANIFEST=/absolute/path/to/candidate-build/candidate-build-manifest.json
export EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256='sha256:<reviewed manifestSha256>'
export EXPECTED_CANDIDATE_TREE='<reviewed treeHash>'
export EXPECTED_RELEASE_DLL_SHA256='sha256:<reviewed releaseDllSha256>'
./scripts/package_workshop.sh
```

Do not derive the expected values from the manifest at packaging time. The
manifest digest sidecar detects accidental corruption; the separately recorded
`EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256` is the manifest trust anchor.

The script creates:

```text
dist/ONI_Together-workshop/
dist/ONI_Together-workshop-preview.png
```

The 1.10.1 content directory contains exactly seven files: `ONI_Together.dll`, `mod.yaml`, `mod_info.yaml`, `LICENSE.md`, `THIRD_PARTY_NOTICES.md`, `translations/de.po`, and `translations/de.mo`. The six cursor and network-indicator bundles for Windows, macOS, and Linux are embedded in the DLL. The package contains no platform-specific ZIP archives or PDB files.

Internally, each candidate is retained in a content-addressed directory and
both public paths resolve through one atomically switched current pointer.
The first run refuses to replace legacy files or directories already occupying
either public path; move those unmanaged outputs aside before retrying.

Use `dist/ONI_Together-workshop` as the content directory in **Steam Library → Tools → Oxygen Not Included Uploader**. Use `dist/ONI_Together-workshop-preview.png` as the main preview image. The description and change note are stored in `workshop/description.bbcode` and `workshop/changenote.txt`.

Release requirements are recorded in [docs/steam_workshop_release_requirements.md](docs/steam_workshop_release_requirements.md).
