# Validation

The development source targets ONI build `U59-744825-S` and multiplayer protocol 14. Offline checks cover protocol, snapshots, recovery, and native assembly contracts. The gameplay observations below apply to earlier builds on two macOS machines over LAN.

## Gameplay observations

| Run | Result |
| --- | --- |
| September 29, 2026, initial Protocol 13 Debug run | Host and client joined, performed digging and construction, and rejoined the same process. The peers matched on 703 aligned PostExecution state samples. A separate pause check exposed that physical state could still advance while the shared pause flag was set. |
| September 29, 2026, later Protocol 13 Debug run | The pause fix was exercised with shared pause and resume, paused reconnect, and ordinary digging and construction. The final performance run matched on 241 aligned state records, including the combined state, contributors, and command sequence. |
| September 30, 2026, Protocol 13 release package | Workshop accepted version 1.10.1 for the private item. The seven downloaded files matched the frozen package. This verified package delivery and identity. See the [publication record](release-1.10.1-2026-09-30.md). |

The initial Debug run also compared 33 full-hash log records from ticks 420–1380. The later performance run used synthetic journal and encoding benchmarks alongside live observation. These results do not establish coverage for every tick or gameplay action.

## Development builds

Run the checks in [Contributing](../CONTRIBUTING.md) to verify a specific checkout. The headless tests exercise multiple-client recovery with native game loading replaced by a fixture. Protocol 14 still needs gameplay evidence for Steam networking, Windows and Linux, more than two players, extended sessions, and fault injection across recovery. [Recovery behavior](automatic-recovery.md) and [grid recovery details](host-authoritative-recovery.md) document the supported paths and their limits.
