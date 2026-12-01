# DupeRelay

DupeRelay is an experimental multiplayer mod for **Oxygen Not Included**. Play a shared colony over LAN or Steam lobbies. The game lists the mod as **ONI ONLINE**.

The development source targets game build `U59-744825-S` and uses multiplayer protocol **14**. Every peer needs the same mod build and enabled DLCs. The older Steam Workshop package, version 1.10.1, is private and uses protocol 13. See the [validation record](docs/validation.md) for the game scenarios tested and the limits of those results.

## Getting started

1. Build and install the mod from source. You need a licensed copy of the game and the .NET 8 SDK.
2. Enable **ONI ONLINE** in the game's mod menu and restart.
3. Open **Multiplayer** to host or join a colony. Use a copy of a save for testing.

See the [installation and multiplayer guide](INSTALL.md) for build commands, compatibility, and connection options.

[ONI MCP](ONI_MCP/README.md) is an optional local MCP server, CLI, and game bridge. It runs in single-player and can submit supported operations through DupeRelay in multiplayer.

## Development

- [Architecture](docs/architecture.md) describes command authority, snapshots, and state verification.
- [Recovery and checkpoints](docs/automatic-recovery.md) describes reconnects, rollback, and their limits.
- [Contributing](CONTRIBUTING.md) covers builds, automated checks, and bug reports.
- [Report an issue](https://github.com/Ericbai06/DupeRelay/issues/new) with the game build, mod version, platform, enabled DLCs, and steps to reproduce.

## License and credits

DupeRelay derives from the MIT-licensed version of [ONI Together](https://github.com/Lyraedan/Oxygen_Not_Included_Together) by Lyraedan (ItsLuke), Sgt_Imalas, and its contributors. See the [MIT license](LICENSE.md) and [third-party notices](THIRD_PARTY_NOTICES.md).
