# September 29, 2026 validation record

## Scope

Two real ONI processes ran on a MacBook Pro host and Mac mini client over LAN. The game was `U59-744825-S`; the installed Debug DLL on both peers had SHA-256:

`545db991814950980ed6b5962c07fbbee2a1ebcc1411b2df5106c59d3743fc5f`

Operations were submitted individually through the game's Debug control entry points. This was not an offline simulation or an automated integration-scenario run. Screenshots, session queries, cell observations, and runtime logs were collected locally. Raw captures are kept outside the public source tree because they include machine-specific information and test artifacts.

## Gameplay observations

| Check | Observation |
|---|---|
| Initial join | HostLive and ClientLive / Gameplay |
| Client digging | Both peers placed the dig order and the sandstone cell became gas |
| Host construction, client deconstruction | Both peers completed the ladder and subsequently removed it; the earlier repeated-permit exception did not recur |
| Client construction cancellation | The construction object disappeared on both peers |
| Leave/rejoin | The client explicitly left, the host stayed live, and the same client process rejoined; prior world changes remained |
| Construction/deconstruction after rejoin | Client-built ladder completed on both peers; host-issued deconstruction removed it on both peers |
| State comparison | 703 distinct aligned PostExecution samples, generation 1, ticks 420–21630, no mismatch in combined state, contributors, or executed sequence |
| Error scan | No unexpected disconnect, repeated-permit exception, StateHashMismatch, or logged runtime error in this run |

Queries expose abbreviated hash values. Separately, 33 matching full-hash log entries at ticks 420–1380 were compared with no mismatch. The sample range contains an intentional leave/rejoin interval; it is not a claim that every simulation tick was independently observed.

## Known pause defect

Both peers continued to report `paused=true`, `speed=2`, and `timeScale=0` after a pause command, with no subsequent resume command. The physical-grid hash continued changing at matching ticks on both peers.

To confirm physical changes rather than only an advancing protocol counter, the same cells were observed twice about 31 seconds apart while pause remained set. On the host, cell 89880 changed from 1.78215432 kg to 1.78471661 kg, and cell 92088 changed from 1.77551234 kg to 1.77602923 kg. Client-side cells also changed over time. Queries across different peers are sequential and should not be compared as if captured at the same instant.

The pause flag synchronizes, but the world does not reliably stop simulating. The test sessions were explicitly terminated after this finding.

## Performance observations

The following figures summarize 30-second runtime telemetry windows after the initial join and before rejoin: eight host windows and seven client windows. They cover ordinary operation and interaction checks, excluding initial world load, rejoin load, and the final pause-defect investigation.

| Metric | Host | Client |
|---|---:|---:|
| Window FPS median | 38.65 | 42.6 |
| Window FPS range | 25.8–46.1 | 40.1–52.0 |
| Ticks / observed seconds | 25.97/s | 26.85/s |
| Outbound data | 10.27 KiB/s | 0.267 KiB/s |
| Inbound data | 0.265 KiB/s | 10.61 KiB/s |
| Median window-average state hash time | 1.36 ms/tick | 1.29 ms/tick |
| Median window-average native simulation time | 2.19 ms/tick | 1.69 ms/tick |
| Managed heap range | 1594.7–2201.9 MiB | 1459.8–1606.9 MiB |

The machines and sampling windows differ. FPS is a whole-game observation, and managed heap is `GC.GetTotalMemory(false)`, not process RSS or memory attributable only to the Mod. Tick rate is not game-seconds per wall-clock second. There is no same-machine vanilla baseline or competing-Mod run here.

Rejoin must be considered separately: the host's reload window recorded a worst frame around 19.9 seconds and window FPS of 8.0. Those values describe a blocking reload period, not steady-state performance.

## Private Release package

The corresponding production source was frozen and built separately for private Workshop item `3768243603`. The resulting version 1.10.0 Release DLL had SHA-256:

`9f2731fb59c9749afc9c9d8d1e8d3098ae620530990ce3e7251bc92ec7b335d2`

Frozen source tree: `7f880960675374727ea1fac7fb3f68d5361aa1e2`.

The isolated Debug/Release builds, Release assembly audit, and package verification passed. The package contains seven allowlisted files and excludes developer-only control interfaces and test artifacts. A separately rebuilt Release DLL is not the byte-identical Debug DLL used for the live run.

The GitHub source publication preserves those production source bytes. Its README, public documentation, and portable development examples are curated separately, so the publication commit is not the same Git tree as the earlier frozen candidate.

## Acceptance limits

This run does not establish fresh Release gameplay, Steam transport, Windows/Linux, more than two peers, recovery from an abrupt network failure, complete UI interaction, or long-duration stability. Earlier dated reports describe older builds; their results do not remove the pause defect or these limits.
