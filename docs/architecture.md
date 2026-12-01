# Multiplayer architecture

DupeRelay uses host-authorized commands and deterministic simulation. Native game callbacks capture player proposals. The host validates origin, target, and payload, assigns a command sequence, and schedules execution at a simulation tick. Peers execute the same ordered commands through typed game adapters. The host and peers compare state seals at matching execution boundaries.

## Repository layout

| Location | Responsibility |
| --- | --- |
| `ONI_Together/Multiplayer/Common` | Wire types, commands, snapshots, and shared contracts |
| `ONI_Together/Multiplayer/Host` | Admission, command scheduling, journal, and snapshot publication |
| `ONI_Together/Multiplayer/Client` | Snapshot restore, journal replay, and client activation |
| `ONI_Together/Multiplayer/GameBridge` | Native callbacks, stable entity identities, deterministic state, and world loading |
| `ONI_Together/Multiplayer/Integration` | Session ownership, Steam and LAN transports, and game UI |
| `ONI_Together.HeadlessTests` and `scripts/` | Offline contracts, game-assembly checks, and development tooling |
| `ONI_MCP` | Optional local game-control bridge with its own build and protocol |

## Admission and replay

Each generation establishes one genesis cut. The first journal frame anchors that cut in a tick-start record and the next frame records its completion. A host serving a current-world snapshot can advance the published snapshot boundary without inserting a second genesis cut.

A joining peer receives the snapshot and the authority journal after its boundary. Admission checks connection identity, the snapshot and journal commitment, and a Ready proof before live execution. Shared reloads retain a barrier until the required peers validate their loads. A transport acknowledgement records delivery. An applied simulation receipt records the command prefix a peer actually executed and the state hash it reached.

The snapshot-and-journal design follows ideas from [RimWorld Multiplayer](https://github.com/rwmt/Multiplayer/tree/4a3be276bbf90cc597abfa5b299935ca8eeeb285).

## Desync and recovery

Protocol 14 includes contributor and grid-chunk digests in tick completion. A mismatched peer is isolated while recovery checks whether a trustworthy snapshot can be loaded. The code can authenticate and validate a bounded grid correction, but the production native port currently falls back to full snapshot recovery. See [recovery and checkpoints](automatic-recovery.md) and [grid recovery details](host-authoritative-recovery.md).

The integration inventory and coverage mapping record which synchronization entries have test claims. A claim becomes execution evidence only when a run produces a receipt bound to the tested catalog and binary. Developer-only game control belongs to Debug builds. The Workshop build verifies Release isolation and stages a fixed file list.
