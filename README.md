# DupeRelay

DupeRelay is an independent, unofficial multiplayer fork for **Oxygen Not Included**, previously presented as **ONI ONLINE**. This development branch targets ONI build `U59-744825-S`, Mod version `1.10.13`, and network protocol **14**.

The project is based on the MIT-licensed [ONI Together](https://github.com/Lyraedan/Oxygen_Not_Included_Together) project by Lyraedan (ItsLuke), Sgt_Imalas, and its contributors. Original license and attribution notices are retained.

[ONI MCP](ONI_MCP/README.md) provides a local MCP server, CLI, and game bridge. It can run in single-player and uses DupeRelay's multiplayer interfaces for supported operations.

## Current status

The 1.10.13 development branch adds current-world snapshots for multiple clients, checkpoint recovery, and per-chunk grid checksums. Recovery uses full snapshots when the native grid cannot be corrected locally. See the [recovery implementation and validation status](docs/host-authoritative-recovery.md) for supported behavior and remaining work. The Steam Workshop package remains on version 1.10.1.

The candidate also routes planting orders and fabricator queue changes through the existing confirmed building-configuration command. It retains fixes for skill learning, the breathing timer, planting preview isolation, macOS `ElementChunkInfo` initialization, research, speed, personal priorities, construction identity, utility paths, and room chat. These changes still require fresh two-peer gameplay validation.

Version **1.10.1** was uploaded as the Release package to the existing [ONI ONLINE Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3768243603) on September 30, 2026 UTC. Steam accepted the update, an uncached query confirmed the title and full description, and a successful download callback was followed by exact size and SHA-256 checks for all seven installed files. The item retains its previous **Private** visibility. The repository display name is DupeRelay; the game-facing name, DLL `ONI_Together.dll`, and internal identity `ONI_Together` are retained. See the [1.10.1 publication record](docs/release-1.10.1-2026-09-30.md).

This version includes shared pause, paused reconnect, measured loading progress, teammate activity previews, Chinese interface copy, reduced message allocations and direct journal-tail queries. Host pacing retains frame timing remainder and clears it at session reset and join-point loading boundaries. Release keeps lifecycle/fault logs while removing developer telemetry and throttling repeated network warnings.

The September 29, 2026 two-macOS Debug LAN runs checked joining, same-process reconnect, pause/resume, digging and construction operations. The final performance round compared **241 aligned state records**, with matching combined state, contributor hashes and command sequence. These gameplay observations are separate from the frozen Release assembly and package checks. Steam remote transport, Windows/Linux, more than two players and long-duration runtime acceptance require their own evidence.

See the [pause and reconnect record](docs/validation-pause-presence-2026-09-29.md), [first performance report](docs/performance-2026-09-29.md), [second performance report](docs/performance-round2-2026-09-29.md), and [earlier validation record](docs/validation-2026-09-29.md) for exact build identities and evidence boundaries.

## Getting started

The Workshop item uses the visibility selected by its owner. If it is Private, only the owner can access it; other developers can use the [source installation instructions](INSTALL.md) with a licensed copy of ONI and the .NET SDK.

1. Build and enable the development Mod for the active DLC, then restart ONI.
2. Open **MULTIPLAYER** from the main menu.
3. Select **Host** to choose a colony, or **Join** to connect to a host.
4. Use the same Mod DLL and enabled DLCs on both machines. Test with a copy of a colony save.

The UI exposes Steam lobby/invite and direct LAN entry points. The current native LAN implementation uses LiteNetLib. Two-macOS LAN is the connection path exercised in the latest recorded test; UI-only and Steam invitation flows need their own verification.

## Synchronization approach

Protocol 14 separates player proposals from host-authorized commands. Commands enter a shared execution order, and clients replay confirmed simulation work. State contributors cover the physical grid, entity lifecycle, native simulation cursors and layout, random streams, and pending world work. Joining uses a generation-bound world snapshot and subsequent journal catch-up. Protocol 14 adds per-contributor and per-chunk checksums to tick completion and requires matching builds across peers.

The current native integration brings simulation-sensitive scheduler, random, lifecycle, and physical-grid behavior into a controlled execution path. This work is sensitive to the installed game version. Matching observations in a bounded run do not establish all gameplay surfaces or all platforms.

The source is organized under `ONI_Together/Multiplayer/` into `Host`, `Client`, `Common`, `GameBridge`, and `Integration`. Architecture and design records are under [docs/](docs/); dated historical records describe their own snapshots and should not override the current validation status above.

## Development and validation

- Configure local game references with the ignored `Directory.Build.props.user` file.
- Use `-p:DoNotBuildAsMod=true` for validation builds to avoid changing a live test rig.
- The Debug-only [Agent Control CLI](docs/agent_control_cli.md) exposes typed game operations and read-only diagnostic queries.
- [scripts/verify.sh](scripts/verify.sh) runs compilation and the offline test suites. Offline checks do not replace two-machine gameplay validation.
- Release packaging follows the [frozen candidate chain](docs/frozen_candidate_release_chain.md): frozen source, bound build inputs, isolated builds, assembly audit, and verified package contents.

Generated game assemblies, local configuration, raw runtime captures, and test build backups are not part of the source upload.

## License

Distributed under the upstream project's [MIT License](LICENSE.md). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for attribution and dependency notices.
