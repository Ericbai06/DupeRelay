# DupeRelay and ONI Multiplayer (Co-op): performance and UI

Research date: September 29, 2026. DupeRelay is the repository display name for the fork currently installed/published as ONI ONLINE 1.10.0. The comparison target is [ONI Multiplayer (Co-op), Workshop 3807965885](https://steamcommunity.com/sharedfiles/filedetails/?id=3807965885), whose latest observed change note is version 0.2.3.

## Evidence and overall assessment

DupeRelay has a recent two-machine Debug LAN run, source code, runtime telemetry, and a recorded pause defect. The other Mod has an author-maintained description, change notes, and seven public screenshots. No confirmed public source repository or reproducible performance benchmark for that Mod was found in this research. It was not installed or benchmarked here.

**A performance winner cannot be determined.** DupeRelay's measured strength is bounded synchronization consistency with modest steady-state LAN traffic. The other Mod's public UI demonstrates more developed cooperative-player awareness. DupeRelay's lobby structure and failure feedback are useful, while its known pause defect and blocking rejoin require work.

## Performance

The [DupeRelay validation record](validation-2026-09-29.md) reports:

| Metric | Host | Client | Interpretation |
|---|---:|---:|---|
| Median window FPS | 38.65 | 42.6 | Whole-game Debug observations on different Macs; no vanilla baseline |
| State hash work | 1.36 ms/tick | 1.29 ms/tick | Median of per-window means; a meaningful CPU cost |
| Native simulation work | 2.19 ms/tick | 1.69 ms/tick | A separate reported phase; not a complete CPU budget |
| Outbound bandwidth | 10.27 KiB/s | 0.267 KiB/s | Ordinary one-client LAN traffic; snapshot transfer excluded |
| Inbound bandwidth | 0.265 KiB/s | 10.61 KiB/s | Windows are offset; not a packet-for-packet network comparison |

DupeRelay compared 703 aligned state samples without a mismatch and completed both directions of construction/deconstruction plus leave/rejoin. That is correctness evidence, not proof of lower latency or higher FPS. Its rejoin reload window included a worst frame of about 19.9 seconds. Its pause flags can remain set while physical cells continue changing.

The competing Mod's [author change notes](https://steamcommunity.com/sharedfiles/filedetails/changelog/3807965885) describe improvements to client FPS with large order queues, slow-upload command delays and long-session memory growth, and a roughly 20-second rocket-interior freeze and slower-PC large-colony join problem. These are statements that earlier problems were addressed; they are neither measured comparative gains nor evidence that the problems remain in the latest version. The author still notes limited testing beyond two players and waits associated with host pause/save.

Bandwidth, CPU use, memory, command latency, and large-colony simulation speed cannot be ranked from these sources. A fair benchmark needs the same machines, colony, game/DLC version, transport, time interval, resolution, and speed setting, with vanilla and both Mods measured separately. The unresolved pause behavior must be handled explicitly in such a protocol.

## UI and cooperation

| Area | DupeRelay evidence | Competing Mod evidence | Assessment |
|---|---|---|---|
| Entry flow | Source separates Host/Join and Steam/LAN; advanced bind/port settings are collapsible | Screenshots group host/load/join in one compact hub | DupeRelay has a clearer separation of tasks; the other hub puts common entry actions close together |
| Colony selection | Cycle, saved time, duplicate-name disambiguation, and incompatible-DLC explanations | Public images show a world section; equivalent save disambiguation was not established | DupeRelay has a useful documented/source-backed information hierarchy |
| Player awareness | Lobby roster, role, connection state, ping, and lag/disconnect warnings | Author describes player details, location jumps, colored pointers, tool/drag previews, and ownership labels | The other Mod exposes richer coordination cues; equivalent active DupeRelay presentation was not established |
| Shared control | Shared command timeline; no verified per-player duplicant ownership UI | Author describes personal duplicants, transfers, and optional broader client control | Different cooperation styles: unrestricted shared management versus clearer personal responsibility and more permission rules |
| Joining feedback | Stage labels such as connecting/receiving, without demonstrated byte progress or ETA | Screenshot identifies who is loading and offers a waiting/resume choice | The other design communicates the reason for a wait more concretely |
| Connection details | Steam code/entry options and an advanced LAN section | Public lobby image displays several IP/Steam connection values | DupeRelay's progressive disclosure can reduce connection-setting clutter |
| Language | New lobby and warning strings are largely hardcoded English; Chinese game screenshot still shows MULTIPLAYER | English/Portuguese UI and author-reported fixes for international player-name glyphs | Neither evidence set establishes fully localized Chinese menus |
| Error handling | Dedicated host-silence, lag, disconnect, and rejoin guidance | Join/wait status and author-documented player metrics | Both communicate connection state; runtime coverage differs |

Sources for the other Mod's current features: [description](https://steamcommunity.com/sharedfiles/filedetails/?id=3807965885) and [change notes](https://steamcommunity.com/sharedfiles/filedetails/changelog/3807965885). The current feature summary is based on author claims, not a local acceptance test.

Observed visual references:

- [Multiplayer entry](https://images.steamusercontent.com/ugc/15548964623211289192/4AEEB0FC9025B20BD238F3ABD98DD4364C8FB5BC/)
- [Lobby](https://images.steamusercontent.com/ugc/11774664570080056057/B3077311FBE845D39BC339C781E660A459D7CE2C/)
- [Waiting for a joining player](https://images.steamusercontent.com/ugc/11266935034343384375/F2591226CF36382C81A8E50A5E7F1ECAE249D893/)
- [Post-join help](https://images.steamusercontent.com/ugc/10033591949395827216/9A8F17A8C5206A6C149C2FB93B6A10AD967512AD/)

The images use ONI-style purple headers and dark panels. Some central panels are dense, and the post-join help interrupts the world with a long explanation. The screenshots predate newer change notes; they establish layout, not the absence of features added later.

DupeRelay source references:

- [Lobby layout and save rows](../ONI_Together/Multiplayer/Integration/Presentation/MultiplayerLobbyDialog.Layout.cs)
- [Lobby refresh](../ONI_Together/Multiplayer/Integration/Presentation/MultiplayerLobbyDialog.Refresh.cs)
- [Lag and disconnect indicators](../ONI_Together/Multiplayer/Integration/Presentation/SessionLagIndicator.cs)
- [Entry status presenter](../ONI_Together/Multiplayer/Integration/Presentation/SessionEntryPresenter.cs)

One source-level issue worth checking: the roster renders ping but its refresh signature omits latency. Ping-only changes may not refresh the displayed value. This is a review finding, not a newly reproduced runtime failure. Previous DupeRelay live actions used the Debug entry points, so pure mouse/keyboard onboarding remains a separate acceptance task.

## Priorities for DupeRelay

1. Fix the pause/simulation discrepancy and verify actual world state stops, rather than checking only UI flags.
2. Reduce or better explain the rejoin loading interruption, including a clear current stage and progress when available.
3. Add reliable player-awareness cues: live ping, location jump, pointer/tool previews, and a clear indication of who issued an order.
4. Localize the new lobby/help/error strings and fix roster refresh behavior.
5. Profile physical-grid hashing and run a controlled cross-Mod benchmark before advertising performance advantages.
