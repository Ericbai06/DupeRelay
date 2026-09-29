# DupeRelay

DupeRelay is an independent, unofficial multiplayer fork for **Oxygen Not Included**, previously presented as **ONI ONLINE**. The current code targets ONI build `U59-744825-S`, Mod version `1.10.0`, and network protocol **13**.

The project is based on the MIT-licensed [ONI Together](https://github.com/Lyraedan/Oxygen_Not_Included_Together) project by Lyraedan (ItsLuke), Sgt_Imalas, and its contributors. Original license and attribution notices are retained.

## Current status

This is a development preview. The existing [Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3768243603) is **Private** and currently displays **ONI ONLINE 1.10.0**. The repository's display name is DupeRelay; the installed Mod's name, DLL name `ONI_Together.dll`, and internal identity `ONI_Together` are retained in this upload.

The September 29, 2026 two-machine macOS LAN run verified:

- Joining the same colony and leaving/rejoining in the same client process.
- Digging, cancelling construction, and completing construction/deconstruction in both host-to-client and client-to-host directions.
- **703 aligned state samples** with matching combined state, contributor hashes, and executed command sequence.
- Recovery of the world state after rejoining, without an unexpected disconnect during the observed run.

**Known issue:** the pause flag and `timeScale=0` synchronize, but physical world simulation can continue while both peers report paused. This is a gameplay defect, and the development preview is not a complete gameplay acceptance pass.

The privately uploaded Release package passed isolated compilation, assembly audit, and package verification. Those checks are separate from the Debug gameplay run. Fresh Release gameplay, Steam transport, Windows/Linux, more than two players, abrupt network loss, and long-duration stability have not been accepted in this test cycle.

See the [validation record](docs/validation-2026-09-29.md) for versions, evidence boundaries, and observed performance. A [comparison with ONI Multiplayer (Co-op)](docs/comparison-oni-multiplayer-coop-2026-09-29.md) distinguishes measured results from another author's feature claims.

## Getting started

The private Workshop item is only accessible to its owner. Other developers can use the [source installation instructions](INSTALL.md) with a licensed copy of ONI and the .NET SDK.

1. Build and enable the development Mod for the active DLC, then restart ONI.
2. Open **MULTIPLAYER** from the main menu.
3. Select **Host** to choose a colony, or **Join** to connect to a host.
4. Use the same Mod DLL and enabled DLCs on both machines. Test with a copy of a colony save.

The UI exposes Steam lobby/invite and direct LAN entry points. The current native LAN implementation uses LiteNetLib. Two-macOS LAN is the connection path exercised in the latest recorded test; UI-only and Steam invitation flows need their own verification.

## Synchronization approach

Protocol 13 separates player proposals from host-authorized commands. Commands enter a shared execution order, and clients replay confirmed simulation work. State contributors cover the physical grid, entity lifecycle, native simulation cursors/layout, random streams, and pending world work. Joining uses a generation-bound world snapshot and subsequent journal catch-up.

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
