# Recovery measurement contract

`oni_recovery_metrics.py` measures one machine over one contiguous observation.
Its denominator is explicit UTC wall time between observation markers. Ticks are
identities and are never converted into seconds. Run from `publish-duperelay`:

```sh
/opt/anaconda3/bin/python -m unittest scripts.test_oni_recovery_metrics -v
/opt/anaconda3/bin/python -m scripts.oni_recovery_metrics recovery.jsonl --output recovery-summary.json
/opt/anaconda3/bin/python -m scripts.oni_recovery_metrics player.log --format log --output recovery-summary.json
```

JSONL is the canonical interchange format. Log mode reads only the JSON object
following `[grid-recovery] `; legacy `[grid-correction]` lines and narrative
messages do not establish success or an actual full resynchronization. CLI exit
status is 0 for complete evidence and 2 for incomplete evidence. Complete evidence
does not assert that correction frequency meets an agreed acceptance threshold.

Every event requires `schema: 1`, `event`, `utc`, `domain`, `tick`, `generation`,
and `phase`. `utc` must carry the UTC offset (for example `Z` or `+00:00`); the
.NET `DateTime.UtcNow.ToString("O")` form is accepted. Tick and generation are
nonnegative integers. Domains are `physical-grid`, `thermal-objects`, `behavior`,
and `command-lifecycle`; observation events and actual `full-resync` may use `all`.
Correction events remain restricted to the four specific domains. Phase is a nonempty
string identifying the actual boundary or activity. `streamId` is optional but,
when present, must identify the same machine/run throughout the input.

Events and their precise meanings:

| event | Required additional field | Meaning |
| --- | --- | --- |
| `observation-start` | none | Collector begins continuous observation; `phase=Observation` |
| `observation-end` | none | Collector ends continuous observation; `phase=Observation` |
| `observation-heartbeat` | none | Game produced a real PostExecution seal; `domain=all`, `phase=PostExecution` |
| `observation-gap` | `reason` recommended | Collector lost continuity or was interrupted |
| `correction-attempt` | `attemptId` | A correction actually begins |
| `correction-success` | same `attemptId` | Correction completed and authoritative hash verification succeeded |
| `correction-failure` | same `attemptId` | The correction fails or cannot safely complete |
| `full-resync` | none | Actual full-world reload/rejoin begins; `phase=ReloadStarted` |

Correction terminals must match domain, generation, tick, and attemptId of a
preceding attempt. The Mod can generate attempt IDs using `Guid.NewGuid().ToString("N")`.
A request for fallback, disconnect, or snapshot transfer alone must not emit
`full-resync`. A failure followed by a full resync is counted in both categories.

The collector must write observation markers at the real collection times and
capture the complete structured event stream between them. It must not retrofit
markers to make an old partial log appear complete. Example event shapes (real complete evidence must also contain continuous game heartbeats):

```jsonl
{"schema":1,"event":"observation-start","utc":"2026-10-14T00:00:00Z","domain":"all","tick":100,"generation":1,"phase":"Observation"}
{"schema":1,"event":"correction-attempt","utc":"2026-10-14T01:00:00Z","domain":"physical-grid","tick":200,"generation":1,"phase":"PostExecution","attemptId":"a"}
{"schema":1,"event":"correction-success","utc":"2026-10-14T01:00:01Z","domain":"physical-grid","tick":200,"generation":1,"phase":"PostExecution","attemptId":"a"}
{"schema":1,"event":"observation-end","utc":"2026-10-14T08:00:00Z","domain":"all","tick":500,"generation":1,"phase":"Observation"}
```

Reports contain totals and per-hour rates for attempts, successes, failures, and
full resync starts, split by domain and phase, together with generations and the
observation window. Observation shorter than 8 hours is explicitly incomplete,
although rates over an otherwise valid short window remain available. Missing
markers, malformed events, nonmonotonic UTC, duplicate/conflicting terminals,
unresolved attempts, events outside markers, mixed stream IDs, and multiple
windows produce incomplete evidence and null rates. This avoids presenting a
partial/ambiguous event stream as an established long-run correction rate.
Live proof is mandatory. Game-produced PostExecution heartbeats must cover the
observation window and show advancing ticks, with generation increases allowing
tick reset. Repeated tick heartbeats from correction rehash are allowed briefly;
a prolonged stall, heartbeat gap, or generation/tick regression makes evidence
incomplete. The default heartbeat/progress threshold is 45 seconds and can be
changed explicitly with `--heartbeat-gap-seconds`. This threshold determines the
resolution of observed coverage; it does not prove that shorter gaps never occurred.
A gap that emits no explicit record and falls between heartbeats cannot be detected
by the parser. Noncanonical single-player seals do not establish a multiplayer run.
Heartbeats prove advancement of the observed machine; two-machine acceptance still
requires separate observation on each machine and paired runtime verification.

The static inventory's compact evidence summary is in
`determinism-inventory/README.md`; its 91 MiB graph report is reproduced on demand
and is not added to the repository.

## Continuous collection

The actual collector starts at the current end of the local log, writes a real
UTC start marker, reads only appended bytes, and writes a real end marker when
the requested duration ends. It does not launch, pause, or control the game.
The default log is `~/Library/Logs/Klei/Oxygen Not Included/Player.log`; explicit
`--log-file` supports another local path, including a mounted machine's log.
Start once a multiplayer session is advancing on the observed machine:

```sh
/opt/anaconda3/bin/python -m scripts.oni_recovery_observe \
  --output /tmp/oni-recovery-run.jsonl \
  --summary /tmp/oni-recovery-summary.json
```

Default duration is 28,800 seconds (eight hours). A short wiring check is allowed
with `--duration-seconds 30` and is always incomplete for long-run acceptance.
Use a new output path per observation; existing event streams are refused to
preserve evidence. The end marker also records monotonic elapsed seconds. Metrics reject disagreement
between the UTC duration and monotonic measurement, so a system-clock jump cannot
turn a short collection into valid eight-hour evidence.
The collector flushes each event so partial run evidence is
available if the process stops. Ctrl-C records a gap and actual end time. Killing
the process without cleanup leaves no end marker, which is incomplete evidence.
Rotation, truncation, invalid UTF-8, malformed structured events, incomplete
structured lines at the end, and read interruptions emit explicit gap events.
After a rotation/reconnection, the collector resumes at the new EOF and reports
the skipped interval as unobserved; it never backfills historical bytes.
File replacement between metadata checks or truncate-and-regrow between polls
can escape filesystem detection; heartbeat checks reduce this uncertainty but
cannot eliminate it. `--poll-seconds` defaults to 0.5.

The game must emit `observation-heartbeat` only after successful real PostExecution
seal collection. A quiet log without live proof is incomplete even if the collector
ran for eight hours. Zero observed corrections are reported as a usable rate only
when observation and live advancement coverage are valid. No 8-hour production
run has been completed by the collector's unit tests.
