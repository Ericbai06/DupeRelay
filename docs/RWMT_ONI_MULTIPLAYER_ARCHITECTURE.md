# ONI Together multiplayer architecture

This document is the normative top-level architecture for ONI Together 1.10.0.
It adapts the synchronization strategy of
[`rwmt/Multiplayer`](https://github.com/rwmt/Multiplayer/tree/4a3be276bbf90cc597abfa5b299935ca8eeeb285)
at commit `4a3be276bbf90cc597abfa5b299935ca8eeeb285`.

The companion
[`RWMT_CANONICAL_JOINPOINT_DESIGN.md`](RWMT_CANONICAL_JOINPOINT_DESIGN.md)
defines the detailed cut, reload, replay, reconnect, and Ready protocol. This
document defines the complete system around that protocol: ownership,
dependency direction, state machines, authority flow, transport boundaries,
determinism, persistence, observability, failure semantics, implementation
order, and release gates.

This is a target contract, not a claim that the current source tree or any
binary already conforms. Each implementation phase must be proven before the
next phase can rely on it.

## 1. Scope and success criteria

The architecture must support:

- one authoritative host and one or more deterministic simulators;
- LAN and Steam transports with identical protocol semantics;
- host-owned, totally ordered gameplay commands and tick frames;
- a global RWMT-style join point consisting of a cut baseline and a post-cut
  authoritative journal;
- late join, existing-peer reload, disconnect, and reconnect without
  reconstructing authority from mutable world objects;
- a persistent multiplayer root that survives ONI native world replacement;
- deterministic detection of divergence with fail-closed recovery;
- Debug-only external automation through AgentBridge;
- a Release assembly and Workshop package containing no AgentBridge or other
  debug control surface;
- target Protocol 13 compatibility for ONI build `Native-744825-S` (`744825`); Protocol 12 remains a legacy binary contract and is rejected once the one-way command-plane cutover occurs;
- a versioned, reproducible, repo-external release-candidate chain.

Release `GO` requires live two-machine evidence. Compiles, unit tests, headless
tests, and package audits are necessary but never sufficient.

## 2. Adopted RWMT model

RWMT provides the design center:

1. A server/arbiter accepts player intent and emits the only authoritative
   command order.
2. Simulators execute the same scheduled command stream against a deterministic
   clock.
3. Join-point creation inserts one ordered marker command.
4. The baseline contains the command prefix through that marker.
5. A temporary server journal records every authoritative command after it.
6. The host simulator saves/reloads at the marker and publishes the resulting
   world.
7. A new client loads that world, replays the suffix, catches the moving host,
   and becomes playing only afterward.
8. Already-admitted command queues survive local save/reload.

The governing equation is:

```text
baseline(G) = authoritative state after exactly prefix through CUT(G)
journal(G)  = every authoritative frame after CUT(G), exactly once, in order
live head   = JournalPrefixCommitment after the last authority-frame publication
```

ONI adds stronger evidence because its world replacement, entity lifecycle,
transport callbacks, and packet catalog have different failure modes:

- content-bound rolling receipts rather than count-only replay;
- canonical and transport generations;
- immutable logical peer identity across reconnect;
- capability-bound reload control;
- two-phase Ready handoff;
- fixed semantic seals after native load;
- explicit packet replay policy;
- one global authority-order lock with a proven lock hierarchy.

The design copies RWMT's synchronization strategy, not RimWorld-specific map,
faction, UI, or serialization assumptions.

## 3. System context and trust model

```text
player/UI or Debug AgentBridge
          |
          v
client intent packet
          |
          v
host admission policy
          |
          v
authoritative command scheduler
          |
          v
canonical authority transaction
     +----+------------------+
     |                       |
     v                       v
host local simulator     reliable transport fanout
                             |
                             v
                      remote simulators
```

Trust boundaries:

- The host is authoritative for admission, ordering, tick frames, canonical
  cuts, journals, and Ready handoff.
- A client is authoritative only for its local input proposal and for proofs of
  what it has semantically applied.
- A transport confirms delivery mechanics, not gameplay validity.
- Native save bytes are an artifact. They are not proof of semantic
  convergence.
- A packet's type does not grant loading-phase authority. Control bypasses
  require an exact capability and lifecycle binding.
- Debug automation is untrusted input to the same production admission paths.
  It never receives a second gameplay authority path.

## 4. Layer model and dependency direction

Dependencies point downward. A lower layer must not call a higher-layer
orchestrator or mutate its state indirectly.

| Layer | Responsibility | Principal ONI modules |
|---|---|---|
| L0 Build and compatibility | Version, protocol, game build, packet/resource identity, Debug/Release boundaries | `Directory.Build.props`, `ONI_Together.csproj`, `ProtocolCompatibility`, release-audit scripts |
| L1 Transport | LAN/Steam connections, reliable/unreliable bytes, connection generation, callbacks | `Transport/*`, `NetworkConfig` |
| L2 Wire and dispatch | Bounded serialization, packet registry, state-qualified ingress and egress | `Packets/Architecture/*`, packet catalog |
| L3 Session lifecycle | Host/client role, logical peer identity, connection binding, session reset | `MultiplayerSession`, `GameServer`, `GameClient`, `SessionStateReset` |
| L4 Authority transaction | One total order for accepted command/tick-frame publication and journal append | `Multiplayer/Host/Authority`, `Host/Scheduling`, `AuthoritativeCommandJournal` |
| L5 Deterministic simulation | Typed command execution, frozen tick buckets, RNG/baseline state, desync freeze | `Multiplayer/Common/Syncing`, `Host/Scheduling`, `Client/Simulation`, `GameBridge/Native` |
| L6 Canonical persistence | Global cut, save artifact, journal, immutable seals, subscription | `Multiplayer/Host/Joining`, `Common/Persistence`, `GameBridge/Loading` |
| L7 Replay and Ready | Flow control, semantic receipts, Prepared/Committed handoff | `Multiplayer/Host/Joining`, `Client/Joining`, `Client/Receiving`, `Client/Simulation` |
| L8 Presentation/resync | Cursor, chat, animation, viewport and derived state reconstruction | `Networking/Components/*`, non-authority packets |
| L9 Control and observability | Debug-only AgentBridge, CLI, metrics, tests | `DebugTools/AgentControl/*`, `scripts/oni_control.py` |
| L10 Candidate and release | Frozen source identity, exact artifacts, package isolation, live gates | freeze/build/package scripts and two-machine procedures |

Forbidden dependency examples:

- L1 transport must not decide Ready or mutate deterministic state.
- L2 packet send helpers must not invent an authority sequence.
- L5 simulation leaf locks must not send packets.
- L6 coordinator locks must not call simulation scheduling.
- L8 presentation traffic must not enter the canonical command journal.
- L9 AgentBridge must not bypass L3-L7 production state machines.
- Release L0-L8 must not reference L9 Agent symbols in metadata or literals.

## 5. Identity model

Every identity has one domain and must not substitute for another.

| Identity | Meaning | Lifetime |
|---|---|---|
| protocol version | Wire and semantic contract | Binary release |
| game build | Exact ONI executable contract | Installed game |
| mod build fingerprint | Exact product DLL identity | Candidate DLL |
| packet registry fingerprint | Exact production wire catalog | Candidate DLL |
| logical peer key | Stable participant identity | Logical multiplayer session |
| transport player id | Current addressable transport binding | One connection |
| connection generation | Rejects stale transport callbacks | One binding |
| reconnect token | Authorizes continuation of a logical peer | One reconnect lineage |
| canonical generation | Identifies one global cut and journal | One join point |
| cut tick | Last deterministic tick included in baseline | Canonical generation |
| cut sequence | Ordered marker command identity | Canonical generation |
| marker frame ordinal | Boundary in authority broadcast order | Canonical generation |
| journal frame ordinal | Interleaved command/tick broadcast order | Canonical generation |
| snapshot generation | Identifies one immutable transfer artifact | World-load transaction |
| replay id | Identifies one paged delivery attempt | Replay round |
| handoff revision | Orders Prepared replacements | Ready transaction |
| capability | Authorizes exact loading control | Generation and binding |

Rules:

- Wire-visible assigned numeric identities are strictly positive. Zero is an
  unassigned local sentinel.
- Identity structs own immutable copies of all byte digests.
- Equality used for idempotence is byte-exact across the complete identity.
- A lower generation is stale and non-mutating.
- A current-generation identity conflict is terminal.
- A future generation is accepted only through an explicit rotation
  transaction.

## 6. Session and connection state machines

### 6.1 Host

```text
Stopped
  -> Preparing
  -> Starting
  -> Started
  -> Stopped

Any partial-start/runtime invariant failure -> Error -> explicit teardown
```

`Preparing` allocates a start-attempt generation. Every asynchronous callback
must present that generation before it can mutate the session. `Started` means
the transport and deterministic host authority both exist; it does not mean a
remote peer is Ready.

### 6.2 Client

```text
Disconnected
  -> Connecting
  -> Connected
  -> LoadingWorld
  -> AwaitingReadyAck
  -> InGame

Any terminal protocol/world failure -> Error -> explicit leave/reset
```

Definitions:

- `Connected` means only that transport and handshake succeeded.
- `LoadingWorld` owns an exact world-load transaction and sync barrier.
- `AwaitingReadyAck` means replay/convergence produced a Prepared proof but
  live routing is still fenced.
- `InGame` begins only after the exact Committed envelope.

`query.session` and CLI completion must use these semantic states. A transport
connection is never reported as completed multiplayer admission.

### 6.3 Per-peer host state

Each logical peer has one explicit server-side phase:

```text
Handshaking
-> LoadingSnapshot | ReloadingAtCut
-> Replaying
-> Prepared
-> Playing
-> Reconnecting
-> Terminated
```

The peer record binds logical identity, current transport binding, connection
generation, reconnect token, canonical generation, barrier, backlog owner,
receipt, and Ready envelope. Rebind rotates them atomically.

## 7. Compatibility and admission

Before gameplay data, both endpoints exchange and validate:

- target Protocol `13` after the one-way command-plane cutover; the current legacy Protocol `12` contract cannot join that session;
- exactly registered production packet catalog and fingerprint;
- mod version `1.10.0`;
- exact mod assembly fingerprint;
- game build `744825`;
- active DLC set;
- canonical feature requirements.

Admission is symmetric and fail closed. A mismatch produces one bounded,
structured rejection and no partial session ownership. Debug fixtures do not
enter the production packet catalog.

After compatibility:

1. host resolves or creates the immutable logical peer;
2. host allocates connection generation and reconnect token lineage;
3. host decides fresh snapshot join, current-generation attach, or reconnect;
4. host installs the sync barrier before any world-derived packet can route;
5. only then may the canonical coordinator plan/attach the peer.

## 8. Authoritative command architecture

### 8.1 Intent and command separation

Client packets are proposals. The host validates scene, role, object
generation, bounds, preconditions, and current deterministic phase. Accepted
intent becomes exactly one immutable `ONIScheduledCommand`.

The command identity binds:

- tick;
- monotonically increasing command sequence;
- command kind;
- bounded payload bytes;
- authority/source identity where semantically required.

Invalid intent returns a typed failure such as `InvalidRequest`; it does not
reserve a sequence, journal an entry, or partially mutate the world.

### 8.2 Single executor

Each deterministic action has one production executor and one lifecycle path.
Legacy parallel publishers/executors are forbidden. Harmony patches intercept
the exact Native method signature and either:

- convert local host/player intent into a proposal; or
- execute an already-admitted deterministic command under replay/execution
  ownership.

Command execution may not emit a duplicate proposal. Suppression state is
scoped, restored in `finally`, and included in test isolation.

### 8.3 Tick and sequence domains

Command sequence orders admitted actions. A `TickStartFrame` freezes the
command prefix executable for a tick; a `TickCompletionFrame` carries the
host-derived last executed sequence and state seal after that tick. Journal
frame ordinal records the actual interleaving of commands and tick frames.

These domains are related but not interchangeable:

```text
command sequence:  40, 41, 42
scheduled tick:    900, 900, 901
frame ordinal:     cmd40, cmd41, start900, complete900, cmd42
```

Receivers reject:

- a command sequence gap or conflicting duplicate;
- a stale/future tick frame outside the active policy;
- a decreasing last-executed sequence;
- a frame ordinal gap or byte conflict.

## 9. Canonical authority transaction and lock hierarchy

There is one outer authority-order gate, `AuthorityTransactionGate` (`O`),
owned exclusively by `HostAuthorityCoordinator`. It is the sole linearization
point for command/tick allocation, frame ordinal allocation, journal-prefix
append, outbox responsibility, global-cut/reconnect state and Ready publication.
`CommandSequencer`, `HostTickScheduler`, `AuthoritativeCommandJournal`,
`PeerTailStore` and the cut/Ready collaborators have no separately callable
publication APIs.

Ordinary command publication under `O` performs, as one state transition:

1. validate a trusted proposal without state mutation;
2. allocate command sequence and a nondecreasing scheduled tick;
3. canonicalize the typed command bytes and allocate the frame ordinal;
4. reserve non-visible host-loopback and frozen-peer internal outboxes;
5. append the exact authority frame and derive `JournalPrefixCommitment`;
6. record `TailAcceptedCursor` and commit the reservations.

Global cut, reconnect and Ready follow the same gate and use immutable request
and outcome values. The gate never runs transport I/O, disconnect callbacks or
arbitrary delegates. A native tick phase runs outside `O` only after the tick
bucket is frozen and its `TickStartFrame` is committed; re-entrant proposals
can therefore be admitted only for future ticks. Completion reacquires `O` to
derive and publish the immutable `TickCompletionFrame`.

Reservations contain exact immutable bytes but have no external visibility. A
reserve or journal-append failure releases every reservation without changing
the journal head. A successful journal append is canonical publication; any
subsequent tail-record or reservation-commit failure is terminal and never
rolls the journal back. Partial external visibility is therefore irreversible;
the coordinator records terminal intent, installs a scheduling fence and tears
down every potentially exposed peer outside the gate.

## 10. Global join point and persistence

The complete protocol is defined in
[`RWMT_CANONICAL_JOINPOINT_DESIGN.md`](RWMT_CANONICAL_JOINPOINT_DESIGN.md).
Its architectural role is:

```text
authoritative prefix -- CUT -- authoritative suffix
        |                         |
        v                         v
  immutable baseline       canonical journal
```

One active or cached global generation serves concurrent joiners. There is no
per-client repair snapshot. Existing Ready peers form the reload quorum; new
joiners do not.

The cut marker is a deterministic, ordered transition. All existing simulators
observe the same full plan, execute the marker, and reload. The host owns the
published artifact. Each peer preserves already-admitted deterministic queues
across its local save/reload, following RWMT.

The baseline includes the marker and the cut tick's exact completion seal. The
journal excludes every frame through that cut-tick `TickCompletionFrame`. Its
first executable control item is the unique Restore command; all later command
execution proceeds only under the exact `TickStartFrame`/
`TickCompletionFrame` sequence for `CutTick + 1` and later ticks, in canonical
frame order.

Journal expiry, overflow, or loss of required proof rotates to a new global
cut. It never invokes world-object repair.

## 11. World-load transaction and persistent-root fence

ONI replaces native world objects while the mod's multiplayer root may survive.
Therefore `LoadingWorld` is a whole-system fence, not a pause flag.

Before native load:

- allocate the world-load/snapshot generation;
- bind it to peer, token, capability, connection generation, and canonical
  plan;
- quiesce every world-derived producer;
- capture and preserve deterministic queues and required persistent state;
- reject stale queued main-thread actions.

While fenced, only exact loading controls may run:

- lease/marker rendezvous;
- typed snapshot-transfer negotiation;
- bounded transfer progress/ACK;
- canonical replay pages and receipts;
- ReloadValidated and Ready handoff;
- keepalive, rejection, and terminal controls.

The fence covers:

- deterministic tick pump;
- packet dispatch into world objects;
- animation and state scanners;
- bulk packet aggregation;
- cursor and viewport work;
- lobby callbacks that mutate session/world state;
- queued coroutines and main-thread actions.

Native load success is not convergence. The endpoint validates fixed semantic
seals without mutating the loaded world:

- save SHA-256 where byte equality is required;
- deterministic baseline;
- grid dimensions/count/hash;
- lifecycle count/revision/hash;
- deterministic registration manifest;
- RNG and persisted scheduler state.

Any required mismatch freezes or terminates the generation with structured
diagnostics.

## 12. Replay, flow control, and semantic receipts

### 12.1 Replay classes

Every packet has exactly one loading-client policy at the enqueue boundary:

| Class | Behavior |
|---|---|
| `AuthoritativeJournal` | Content-bound command/tick frame in canonical order |
| `StateResyncAfterReady` | Drop transitional messages; send one versioned current-state snapshot after Ready |
| `EphemeralDropped` | Intentionally discard presentation-only traffic |
| `LoadingControlImmediate` | Deliver only through exact generation/capability validation |
| `TerminalImmediate` | Reject/terminate now |

Unknown reliable packets fail closed. Unreliable presentation packets are
explicitly classified drops.

### 12.2 Content-bound journal commitments and semantic receipts

Each replay round carries:

- immutable canonical start `JournalPrefixCommitment`;
- exact batch/page sequence;
- rolling `JournalPrefixCommitment` advanced once per exact wire frame;
- immutable final journal commitment;
- ordinal delta equal to frame count.

`JournalPrefixCommitment` proves only exact authority bytes and their order.
`AppliedSimulationReceipt` advances only after typed target resolution,
registered execution, the permitted tick phase and state-hash validation all
succeed. Deserialization, dispatch, journal append, page checkpoint, transport
queue acceptance and socket ACK never advance it.

### 12.3 Flow control

Snapshot and replay transport use bounded windows and monotonic progress:

- `sentThrough`, `receivedThrough`, `appliedThrough`, `ackedThrough`;
- bounded `inFlight`;
- idempotent page retry;
- ACK reason and retry count;
- progress-based stall lease.

`sentThrough`/internal queue responsibility maps to `TailAcceptedCursor`,
`receivedThrough` maps to `JournalReceiveCursor`, and `appliedThrough` maps to
`AppliedSimulationReceipt`; they are never aliases for one mutable receipt.
Transport `ackedThrough` remains a delivery signal only.

Timeouts are separate:

- transport connect timeout;
- native world-load timeout;
- progress-stall timeout reset by monotonic applied progress;
- total safety ceiling.

The sender pump is event/progress driven. A periodic retry timer is a recovery
path, not the normal 20-second batching clock.

## 13. Two-phase Ready handoff

Replay ownership cannot be transferred with one optimistic Ready flag.

### Prepared

The host sends an immutable envelope containing:

```text
(reconnect token, canonical generation, handoff revision, handoff proof)
```

The client accepts it only after the exact replay proof was applied and
Restore executed. It responds with `PreparedAck` but remains fenced.

If the journal head advances, the host revokes/replaces Prepared at a strictly
higher revision and resumes replay.

### Committed

Under the same `AuthorityTransactionGate`, the host:

1. verifies the PreparedAck against the current head;
2. queues the exact Committed envelope;
3. atomically transfers backlog ownership to live routing.

The client enters `InGame` only after the exact Committed envelope. Reliable
ordering places it before later live authority frames.

The finalized client and host ledger retain the exact immutable envelope:

- exact duplicate: idempotent;
- lower revision/outer generation: stale, non-mutating;
- same token/generation with different revision or proof: terminal;
- future revision not issued by the current transaction: terminal.

Committed never creates an ACK loop. A distinct final receipt, if retained, is
one-way evidence and cannot trigger another Committed.

## 14. Disconnect and reconnect

Reconnect continues a logical peer; it does not reuse a transport callback or
silently create a new identity.

The host validates the reconnect token and current canonical lineage, then
performs one `AuthorityTransactionGate`-gated rotation:

1. validate all offered data without mutation;
2. allocate the next connection generation and capability;
3. bind the new transport connection;
4. rotate sync barrier ownership;
5. rotate backlog key while preserving the exact `AppliedSimulationReceipt`;
6. rotate immutable plan/lease data;
7. publish the new binding atomically.

No authority broadcast may observe a new connection with the old backlog.
Stale callbacks are discarded by captured connection generation.

Reconnect modes:

- before gameplay, Debug automation may retry only through the Debug-only
  pre-game control flag;
- in gameplay, a trusted world may reconnect and resume the canonical tail;
- during native load or after a terminal world fault, automatic reconnect is
  forbidden;
- journal expiry or missing proof requires a new global cut, not a guessed
  continuation.

Successful reconnect must increase `connectionGeneration` and converge to the
same semantic head.

## 15. Desync and failure semantics

Failures are classified before cleanup:

| Class | Examples | Required response |
|---|---|---|
| stale input | old generation/callback/revision | discard without mutation |
| invalid request | bounds, role, scene, port, lobby code | typed rejection |
| transient transport | loss before external protocol visibility | bounded retry |
| semantic conflict | same identity/different bytes, gap, future revision | terminate generation |
| world divergence | baseline/seal/hash mismatch | freeze simulation and terminate |
| partial publication | some peers saw marker/offer | terminal teardown of exposed set |
| capacity failure | journal/backlog limit | rotate cut or terminate; never drop silently |
| compatibility failure | protocol/build/catalog/DLC mismatch | reject before world ownership |

Terminal diagnostics are structured and bounded:

- stage and invariant;
- all relevant identities;
- prefab/object identity when applicable;
- expected and actual values;
- candidate set and exclusion reasons;
- last successful ordinal/sequence/tick;
- connection/canonical/snapshot generations.

Cleanup is idempotent and restores a non-session state. It clears test-owned
and session-owned deterministic queues, barriers, replay assemblies, Ready
state, building/immigration/coroutine work, callbacks, and presentation data.

## 16. Presentation and state-resync plane

Presentation is downstream of deterministic truth:

- cursor position, pings, trails, and transient notifications are ephemeral;
- chat history is persistent social state with an explicit replay/resync path;
- animation state, ready-status UI, building configuration views, and other
  derived state use versioned generation/sequence snapshots after Ready;
- no presentation packet can mutate deterministic authority, advance a
  `JournalPrefixCommitment`, or advance an `AppliedSimulationReceipt`.

Viewport culling applies only to presentation traffic. Canonical command/tick
fanout always uses the exact frozen authority target rules.

## 17. Transport abstraction

LAN and Steam implement the same semantic interface:

- start/stop and connection lifecycle;
- reliable ordered and unreliable send;
- exact send success meaning "accepted by the transport queue";
- current connection generation;
- close/kick with a bounded reason;
- callback ingress quarantine;
- metrics for bytes, queue, retry, ACK, and last progress.

Transport-specific lobby codes or addresses end at session setup. No canonical
algorithm branches on `steam` versus `lan`.

Large world transfer is a typed transaction with bounds, integrity proof, and
resume/retry semantics. Generic bulk aggregation cannot expose a direct
reliable authority-send surface outside `AuthorityTransactionGate`.

## 18. Debug control and observability

AgentBridge is compiled only in Debug and invokes the same session methods as
the UI:

- `session.host`;
- `session.join`;
- `session.leave`;
- `query.session`;
- `test.run`;
- named suites.

Session actions are non-replay-safe. CLI code polls semantic state until
completion or a structured timeout. It never parses logs as the primary
protocol.

The target shape for `query.session` is:

- transport and lobby/address identity;
- host/client role;
- client/server state;
- canonical, snapshot, and connection generations;
- `syncPhase`;
- `sentThrough`, `receivedThrough`, `appliedThrough`, `ackedThrough`;
- total parts and in-flight window;
- last progress age and retry count;
- Ready phase/revision;
- remote player count;
- protocol/game/mod fingerprints;
- terminal diagnostic.

**This list is the design target, not the shipped surface.** The build
exposes a strict subset of it, and `session.leave` and `test.run` above are
not registered at all. Most of the sync-progress fields -- `syncPhase`,
`snapshotGeneration`, `appliedThrough`, `progressRevision`, `transportConnected`
-- went away with the reconnect subtree and are not emitted today. Read
`docs/agent_control_cli.md` for what the running build actually returns; it
is written against live `capabilities` output and is the authority for tools.

That distinction has already cost once: the CLI's join gate was written
against this list, consumed fields the game had stopped sending, and so never
observed a single unit of progress -- degenerating into a wall clock that
failed every healthy Steam join at 30 seconds.

Game shutdown used for the final deployment is also a Debug-only, typed CLI
operation. Source-level iterations do not repeatedly restart either machine.

## 19. Build, Release, and Workshop isolation

Debug and Release are separate products:

- Debug may contain AgentBridge, test catalog, and diagnostics.
- Release must contain none of their types, members, parameter names,
  references, resources, string literals, constants, or attributes.
- Release retains only production code, the exact production packet catalog,
  and the exact approved embedded resources.

The Release assembly audit requires:

- version `1.10.0`;
- target Protocol `13`;
- target build `744825`;
- the exact frozen production registry and wire-catalog fingerprint generated with the candidate; no historical packet-count constant is a compatibility proof;
- exact packet/type digests;
- exact embedded-resource allowlist;
- zero forbidden Debug/Agent symbols or content.

Workshop packaging consumes only an already frozen candidate and includes:

- Release DLL;
- required mod metadata;
- formal assets;
- translations;
- licenses/notices;
- preview/description inputs where the packaging contract requires them.

It excludes PDBs, Python, Debug DLLs, AgentBridge strings, test artifacts, and
unmanaged staging content.

## 20. Top-down implementation program

Implementation follows architecture dependencies, not the order in which bugs
were observed.

### Phase A: freeze contracts

Deliver:

- this architecture and the detailed join-point contract;
- identity/value types with deep immutability;
- explicit client/server/per-peer state transition tables;
- packet replay-policy catalog;
- failure taxonomy and typed results.

Exit proof:

- static contract tests;
- zero-sentinel and immutable-digest mutation tests;
- no production behavior depends on AgentBridge.

### Phase B: authority kernel

Deliver:

- `AuthorityTransactionGate` as the sole outer authority transaction;
- private immutable authority collaborators, not separately callable leaf
  publication locks;
- immutable request/outcome values;
- exact target freeze;
- no direct authority send outside the order scope;
- terminal intent/fence/lock-free teardown.

Exit proof:

- IL lock-order contract;
- deterministic concurrent deadlock reproduction;
- schedule/publish failure matrix;
- exact ordered authority regression.

### Phase C: deterministic command plane

Deliver:

- one executor/lifecycle per command;
- exact Native Harmony signatures;
- monotonic command/tick/frame identities;
- baseline/RNG/scheduler persistence;
- fail-closed lifecycle and entity registration.

Exit proof:

- exact command tests;
- adjacent ordered regressions;
- full deterministic headless suite.

### Phase D: canonical cut and artifact

Deliver:

- one global marker and generation;
- lease/marker two-input rendezvous;
- full-plan and target binding;
- cut-tick completion seal and outbox reservation;
- host artifact and fixed seals;
- atomic old-peer subscription.

Exit proof:

- offer-before-marker and marker-before-offer;
- concurrent join/rotation;
- partial publication terminal tests;
- cut inclusion/journal exclusion proof.

### Phase E: replay and Ready

Deliver:

- canonical journal and per-peer tails;
- explicit replay policy for every packet;
- content-bound paged receipts;
- Restore admitted/executed separation;
- Prepared/Committed handoff;
- exact finalized envelope classifier.

Exit proof:

- mutated digest/jagged-array tests;
- gap/conflicting duplicate/stale/future tests;
- page versus final-head tests;
- head-advanced Prepared revocation;
- no ACK loop.

### Phase F: reconnect and persistent-root fence

Deliver:

- atomic connection rotation;
- capability-bound control;
- persistent producer quarantine;
- typed snapshot transfer;
- stale callback rejection;
- idempotent full session reset.

Exit proof:

- disconnect at every phase;
- reconnect generation increase;
- `AuthorityTransactionGate`-gated broadcast/rebind concurrency;
- no old-world action survives replacement.

### Phase G: control, diagnostics, and fast loop

Deliver:

- Debug-only CLI host/join/leave/quit/test/query;
- progress lease and structured metrics;
- small canonical fixture with element, mergeable Pickupable, egg, building,
  persistent root, tombstone, Ready replay, and reconnect;
- one-shot generalized diagnostics.

Exit proof:

- CLI and capability tests;
- Release metadata isolation;
- small-fixture LAN target of one to two minutes without per-edit restart.

### Phase H: frozen-candidate release chain

Deliver:

- repo-external source freeze;
- input-bound Debug/Release builds;
- strict Release assembly audit;
- content-addressed Workshop staging;
- exact hash and manifest verification.

Exit proof:

- all offline suites and builds;
- adversarial package/audit fixtures;
- no real package or upload until explicitly authorized.

### Phase I: live gates

Run exactly one deployment per frozen live milestone:

1. small-fixture Debug LAN;
2. full-save Debug LAN;
3. Debug Steam;
4. exact Release candidate through normal Steam UI;
5. Workshop audit.

Both endpoints perform a deterministic action, compare
`AppliedSimulationReceipt`/state hashes,
and prove reconnect generation growth. Any failure invalidates the candidate
and returns to the earliest affected phase.

## 21. Change and test discipline

For each failure:

1. classify the failed invariant;
2. enumerate every producer, consumer, persistence boundary, reconnect path,
   and Release surface affected by that invariant;
3. decide associated changes before editing;
4. implement the smallest architecture-consistent fix for the entire class;
5. add a negative test for the class, a direct path test, and an adjacent
   ordered regression;
6. run the narrow tests;
7. run full offline gates only at a phase checkpoint;
8. deploy only a uniquely frozen candidate.

Required feedback ladder:

```text
static/compile
-> exact invariant tests
-> adjacent ordered regression
-> phase-complete Python/headless gates
-> small Debug LAN
-> full-save Debug LAN
-> Debug Steam
-> exact Release UI Steam
-> Workshop isolation audit
```

No commit, push, Workshop upload, or release publication is part of this
architecture work without separate explicit authorization.

## 22. GO/NO-GO decision

`GO` requires all of the following for one exact candidate:

- clean Debug and Release builds with no new warnings;
- all Python, headless, and applicable in-game tests at `failed=0`;
- Debug LAN host/join, two-sided deterministic actions, matching
  `AppliedSimulationReceipt` values and
  hashes, disconnect/reconnect, and connection-generation increase;
- Debug Steam equivalent;
- Release UI Steam host/join/sync/action/reconnect;
- no resource error, protocol rejection, deserialization exception, desync, or
  residual multiplayer session;
- identical Release DLL SHA-256 on both machines;
- exact version/build/protocol/packet/resource audit;
- Workshop package with zero AgentBridge/debug artifacts.

If any item is missing or fails, status remains `NO-GO`.
