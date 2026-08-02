# Canonical join point design

This document is the normative synchronization target for ONI Together 1.10.0.
It is an implementation contract, not evidence that the current code or a
release candidate already satisfies the contract. Conformance is established
only by the invariant tests and the two-machine release gates at the end of
this document.

## Reference implementation

The design follows the join-point strategy in
[`rwmt/Multiplayer`](https://github.com/rwmt/Multiplayer/tree/4a3be276bbf90cc597abfa5b299935ca8eeeb285)
at commit `4a3be276bbf90cc597abfa5b299935ca8eeeb285`.

The relevant RWMT invariants are:

- Join-point creation inserts one ordered `CreateJoinPoint` command and starts
  the temporary command journal only after that marker has been sent
  ([`WorldData.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Common/WorldData.cs#L32-L46)).
- Every server-owned command after the cut is written to both the normal
  journal and the temporary join-point journal
  ([`CommandHandler.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Common/CommandHandler.cs#L40-L65)).
- Every simulator executes the marker and performs the same save/reload
  transition; the host/arbiter publishes the resulting world
  ([`AsyncWorldTimeComp.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/AsyncTime/AsyncWorldTimeComp.cs#L217-L220),
  [`AsyncWorldTimeComp.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/AsyncTime/AsyncWorldTimeComp.cs#L274-L280)).
- Local save/reload preserves the already-admitted per-map and global command
  queues instead of reconstructing authority from world objects
  ([`SaveLoad.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/Saving/SaveLoad.cs#L20-L104)).
- A joining client receives the saved world plus the authoritative commands
  after the cut, reloads, simulates to the moving server tick, and reports
  ready only after catch-up
  ([`ServerLoadingState.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Common/Networking/State/ServerLoadingState.cs#L30-L89),
  [`ClientLoadingState.cs`](https://github.com/rwmt/Multiplayer/blob/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/Networking/State/ClientLoadingState.cs#L63-L147)).

The core invariant is:

```text
baseline = authoritative state after exactly the command prefix through CUT
journal  = every authoritative frame after CUT, in server broadcast order
CUT      = present in the baseline and excluded from the replay journal
```

## ONI adaptation

ONI keeps the RWMT global-cut model and adds stronger protocol evidence:

- A cut is global, not per joining client. Concurrent joiners attach to the
  same in-progress or cached generation.
- The cut marker is one ordered deterministic `SpeedChangePacket` transition.
  Its exact tick and sequence are part of the canonical identity.
- Cut sequence and marker frame ordinal are strictly positive. Zero is the
  local "not yet assigned" sentinel and can never appear in a wire plan.
- The host owns the save bytes and stable baseline commitment.
- All peers that were `Ready` before the cut form the reload quorum. A new
  joiner is not part of that quorum.
- The post-cut journal contains only authoritative
  `DeterministicCommandPacket` and `DeterministicTickPacket` frames.
- `FrameOrdinal` records their actual interleaved broadcast order. Command
  sequence and tick-opinion `LastExecutedSequence` remain separate domains.
- A client may report ready only after native world load, fixed-seal
  validation, journal catch-up, tick convergence, and generation-bound Ready
  proof.
- Reconnect identity includes both canonical generation and transport
  connection generation. A stale callback cannot complete a newer operation.
- World replacement freezes the complete persistent world-data plane, not
  merely simulation ticks. The transport control plane remains live only
  through recipient-minted, generation-bound capabilities.

## Ordered transition

1. `PlanOrAttach` is observation-only. An unsupported plan performs no state
   mutation.
2. The joining client is registered as the owner of a sync barrier, without
   scheduling a pause.
3. For a new generation, the coordinator schedules one pause/cut command
   after all already-pending gameplay commands.
4. The host freezes the stable, sorted set of currently playing peer sockets,
   preconstructs every exact-peer lease offer, and installs the complete staged
   lease set locally as one transaction. It then reliably publishes the offers
   and exact marker to only those sockets. The client treats lease and marker
   as a two-input rendezvous: either may arrive first, but neither can advance
   reload until both carry the same complete plan and connection identity.
   This freezes the pre-cut peers but does not mark them unready yet.
5. The command-admission reservation remains held from planning through
   boundary capture. The global journal is structurally armed after marker
   publication, but opinions with `Tick < CutTick` remain baseline-prefix
   traffic: they are sent only to the frozen pre-cut peers and are never
   appended to either the global journal or a joining client's backlog.
6. Marker execution is checked against its outer deterministic tick and
   sequence. The host then publishes the cut-tick opinion to exactly the
   frozen peer sockets. This boundary opinion is part of the baseline, is
   excluded from replay, and is what lets every old simulator execute the
   future-tick marker.
7. Only after the boundary opinion was delivered are the frozen peers marked
   loading and added to the reload quorum. Capture runs after the cut tick,
   including its opinion, has fully committed. The scheduling reservation is
   released only after this exact capture succeeds or the generation
   terminates.
8. Every pre-cut simulator reloads from the cut. The host publishes the save,
   deterministic baseline, and post-load fixed seals.
9. Before any native reload starts, all frozen pre-cut peers subscribe
   atomically to one immutable copy of the post-cut prefix. Subscription,
   captured artifact, generation, and peer set are one compare-and-commit
   transaction. Either every peer owns the same prefix and the next live
   ordinal, or none does.
10. Existing peers rejoin the generation with rotated connection generations
    and satisfy generation/token-bound `ReloadValidated` proofs while remaining
    `Loading`. The reload lease and the cut marker both carry the complete
    immutable plan: generation, cut tick, cut sequence, marker frame ordinal,
    protocol version, and game build. The client accepts only an exact
    two-source match and builds its tail genesis from that frozen plan. This is
    a pre-restore quorum proof, not the final Ready proof.
11. The host must schedule one ordered restore command. It must be the first
    post-cut command and therefore the first journaled command. The first
    journaled opinion must be exactly `CutTick + 1`; duplicate, skipped, stale,
    or future opinion ticks terminate the generation. Applying Restore records
    an exact journal ordinal but does not release the client barrier.
12. New clients load the host snapshot and replay the journal independently.
    Existing peers acknowledge canonical-tail pages with a generation-bound
    rolling receipt. New joiners acknowledge generic replay pages with their
    exact generation/replay/batch proof. A page checkpoint only advances its
    corresponding replay cursor. Restore has separate admitted and executed
    proofs: the final-head commit may start deterministic catch-up after the
    unique Restore frame was admitted, but Ready handoff may commit only after
    that exact command executed and convergence completed.
13. Ready handoff has two phases. `Prepared` binds a typed, exact handoff proof
    and a monotonically increasing handoff revision while backlog routing and
    the client fence remain active. An existing peer's proof is its canonical
    tail receipt; a snapshot joiner's proof is its last-applied
    `ReadyReplayProof`, including exact canonical start and result receipts
    rooted at the frozen replay genesis. The client's
    `PreparedAck` echoes that proof but does not enter gameplay. Under the same
    canonical order gate, the host either revokes the preparation and resumes
    replay if the head advanced, or queues `Committed` and atomically transfers
    ownership from backlog routing to live routing. A later preparation may
    replace an earlier one only at a strictly higher revision and only after
    the new proof has been applied. A lower revision is stale; the same
    revision with a different proof is terminal. Revision ordering is checked
    before comparing the proof with current applied state, so a delayed lower
    revision remains a non-mutating discard and does not emit another ACK.
    The client enters gameplay only after receiving that exact `Committed`.
    Reliable connection order ensures it is observed before the first
    post-handoff live authority frame.
14. Existing peers and new clients report final Ready only after replay, tick
    catch-up, and the committed handoff. The ready peers do not remain paused
    for the duration of a slow new-client download.

## Persistent transport and dispatch ownership

The multiplayer root survives native world replacement. Therefore the load
fence applies to every persistent producer of world-derived work, including
simulation ticks, bulk-packet dispatch, animation scans, lobby/world-state
publication, and queued main-thread actions. A load-active generation may run
only work explicitly classified as reload control; unclassified or stale
queued work is rejected rather than deferred into the replacement world.

Transport callbacks also require ingress classification before they can reach
packet dispatch. Steam's game-owned callback pump may run independently of the
mod transport update, so every lobby callback that can mutate session or world
state is quarantined at its callback entry and replayed only when its captured
connection generation is still current. Riptide receive callbacks are guarded
before `Update` is pumped.

Reload control authorization is not based on either process's local load
counter. Before the cut, each receiver mints an unpredictable capability bound
to the canonical generation, immutable logical peer, reconnect token, and
current transport connection generation. The sender echoes that recipient
capability. Capabilities are single-generation, non-transferable, and invalid
after connection rotation or lifecycle completion.

A reload lease offer is a typed control message, not generic ready-status
state. It may bypass backlog routing only when its complete plan, recipient
capability, immutable peer, and current connection binding match the active
publication or rebind transaction. A send API returning success must mean the
offer reached the transport queue; classifying it as after-Ready state and
silently dropping it is a terminal publication failure.

Snapshot transfer negotiation is likewise an explicit loading-phase control
channel. `TcpTransferStartPacket` and `SecureTransferPacket` may cross a
committed sync barrier only for the exact pending snapshot generation,
recipient, token, and current connection. They cannot use a broad packet-type
bypass, fall through live routing, or be accepted before the corresponding
world-load transaction exists.

The host listener, authoritative journal, and immutable logical peer identities
remain owned by the persistent multiplayer root across native reload. A
transport-visible player id may change on reconnect and is only a current
binding; it never replaces the frozen pre-cut quorum identity.

Packets addressed to a loading client require an explicit policy at the
enqueue boundary:

- canonical world replay contains only the authoritative deterministic command
  and tick-opinion wrappers recorded by the canonical broadcast scope;
- ephemeral presentation traffic is deliberately dropped and rebuilt from
  current state after Ready;
- state that requires resynchronization uses an explicit generation/sequence
  snapshot after Ready, while terminal controls are delivered or acted on
  immediately.

Unknown reliable packets, including mod API packets without an explicit replay
policy, fail closed at enqueue. They are never stored in a generic byte queue
only to fail during client dispatch. Unreliable presentation packets are an
intentional drop, not evidence that backlog ownership was lost.

## Snapshot and validation boundary

The save file is the native-world snapshot. The protocol must not transmit a
second mutable copy of Grid cells or native object descriptors.

After reload, the host publishes fixed-size commitments for:

- save SHA-256;
- stable deterministic baseline;
- native Grid dimensions/count/hash;
- lifecycle count/revision/hash;
- deterministic registration manifest.

The host and a new joiner, which load the host artifact, must match its save
SHA-256. An existing pre-cut peer reloads its own cut save as RWMT does; it
proves that it loaded the bytes it captured locally, then compares the stable
baseline and all semantic seals with the host. Local save bytes are not assumed
to be cross-machine identical. A required mismatch freezes or terminates the
generation with structured diagnostics. Validation must not call
`Grid.ModifyCell`, instantiate or delete a native object, repair NetIds, or
silently reconcile a divergent lifecycle.

## Atomicity and failure rules

- Planning, actual command admission, marker broadcast, and journal arming
  must validate the same tick/sequence identity. A plan-to-enqueue race is a
  terminal failure, not an opportunity to rewrite the cut.
- Once any lease offer or marker becomes externally visible, a later partial
  offer/marker publication failure is terminal for the generation. Every peer
  that may have observed either input is disconnected or the session is torn
  down; clearing only the host's staged dictionaries is not a rollback.
- Lease/marker correctness cannot depend on transport timing or the marker
  being scheduled far enough into the future. Offer-before-marker and
  marker-before-offer both wait for the same immutable plan; a conflicting
  same-generation input is terminal.
- No command may be admitted between marker publication and cut capture.
  Marker publication is earlier than marker execution in ONI, so clearing the
  admission reservation at publication would allow a command to cross the
  baseline/journal boundary.
- Pre-cut opinions, the cut-tick boundary opinion, and post-cut opinions are
  three distinct routing classes. They must not share a fallback path that
  can place prefix traffic in a new joiner's replay backlog.
- Reload quorum and gameplay Ready are distinct protocol states. Making the
  restore command depend on a Ready proof which itself depends on replaying
  that restore command is a protocol deadlock.
- Local lifecycle operation counters are process-private and may differ on
  every endpoint. They must never be compared as a shared wire identity.
- During reload, persistent components must reject world-data dispatch before
  it reaches the transport. A single component-level early return is not a
  world fence.
- Global journal append and per-client live-tail publication share one order
  gate. Snapshot-prefix capture and subscription to the next frame have no
  gap.
- Every authority send reaches the transport through that order gate. Direct
  connection sends are rejected unless they belong to the exact active
  canonical broadcast, marker-publication, or boundary-opinion scope.
- The canonical order gate is the only outer authority-transaction lock.
  Timeline scheduling and coordinator state locks are short-lived leaf locks:
  neither may call packet senders, acquire the other leaf lock, or run
  disconnect callbacks. Publication is carried between them as an immutable,
  revision-bound ticket. Terminal intent is recorded under the coordinator
  lock, the scheduling fence is installed after that lock is released, and
  peer teardown runs after all state locks are released.
- A replay receipt advances only after semantic admission succeeds. An exact
  duplicate may retain the same semantic result; a gap, conflicting duplicate,
  stale/future opinion, desync, or rejected command leaves the receipt
  unchanged and terminates the generation.
- A canonical-backed replay round binds every ordered frame byte through a
  start receipt and result receipt. The result is recomputed by advancing the
  rolling canonical commitment once per frame; its ordinal delta equals the
  frame count. A later round is a valid successor only when its start exactly
  equals the previous result. Replay id and batch count alone are not evidence
  of the payload that was applied.
- Captured receipts and handoff proofs own immutable copies of every digest.
  Mutable byte arrays cannot be shared between backlog, packet, pending,
  committed-ledger, or reconnect state.
- Page checkpoints and the final tail-head commit are different wire states.
  A page boundary must not imply that Restore has been observed.
- A repeated wire envelope at the same ordinal is idempotent before dispatch.
  Restore admission is bound to generation, frame ordinal, command tick,
  sequence, and wire commitment. A second Restore at a different ordinal or
  command sequence is a protocol conflict, even when the serialized command
  bytes are otherwise identical.
- The generic new-joiner replay and the canonical old-peer tail retain backlog
  ownership through the same two-phase Ready handoff. A client inside a sync
  barrier without a matching backlog is a terminal invariant violation; a
  broadcast may never silently drop or fall through to a live targeted send.
- Rebinding a peer rotates its sync barrier, backlog owner, connection
  generation, capability, immutable plan, and retained receipt as one
  `CanonicalOrderGate` transaction. No authority broadcast may observe a new
  barrier binding with an old backlog key. All offer data is validated before
  mutation; a post-mutation failure is terminal unless it preserves exactly
  the documented one-step predecessor recovery state.
- `Prepared` Ready is revocable when a later journal frame advances the head.
  `Committed` Ready is irreversible and therefore must be queued before the
  host releases backlog ownership, in the same order-gate transaction.
- `PreparedAck` and an optional final `CommittedReceipt` are different
  messages. A duplicate `Committed` is idempotent and cannot generate an
  acknowledgement loop; receiving a final receipt cannot cause the host to
  send another `Committed`.
- Finalized client state retains the exact immutable
  `(token, generation, revision, handoff proof)` tuple. Only that byte-exact
  tuple is an idempotent duplicate. The same token and generation with a
  different revision or proof is terminal; a genuinely stale outer connection
  or generation is a non-mutating discard.
- The host applies the same classification to `PreparedAck`: an older
  revision is stale, the current exact envelope is accepted/idempotent, and a
  future revision or current revision with a different proof is terminal.
  Conflicts cannot be reduced to a warning while Prepared retransmission
  continues.
- Capture is read-only. Cleanup, registration rebuilding, lifecycle retirement,
  and command flushing must happen as explicit deterministic preparation
  before the cut or cause a fail-closed invariant error.
- A stale generation is non-mutating. A same-generation identity conflict,
  frame gap, byte conflict, journal overflow, or partial marker broadcast is
  terminal.
- Journal expiry or capacity exhaustion rotates to a new global cut. It never
  falls back to per-client world repair.

## Release gate

Code-level tests prove these invariants but cannot produce a release `GO`.
`GO` still requires the exact Debug LAN and Steam host/join/action/reconnect
flows on both machines, the exact Release candidate through the normal Steam
UI, matching DLL hashes, and a Workshop package with no AgentBridge or debug
artifacts.

## Development and version discipline

A detected failure is first generalized to its protocol class and impact
surface. Before editing, record which state transitions, packet producers,
reconnect paths, persistence boundaries, and Release isolation checks consume
the affected invariant. A fix is not complete when its original example
passes; it requires a negative test for the failure class, a direct test for
the changed path, and an order-dependent regression with the adjacent
transitions.

The feedback ladder is:

```text
static/compile check
-> exact invariant tests
-> adjacent ordered regression
-> complete offline Python and headless milestone
-> small-fixture Debug LAN
-> full-save Debug LAN
-> Debug Steam
-> exact frozen Release candidate through UI Steam
-> Workshop isolation audit
```

Local source changes never trigger repeated game restarts. The running Debug
game is controlled through the Debug-only command line while source-level
checks converge. A single uniquely frozen, repo-external candidate—with tree,
inputs, artifacts, audit result, and hashes bound by manifests—is deployed for
each live milestone. A new source change invalidates that candidate and
requires a new identity; it does not overwrite or silently reuse prior
evidence. Release actions never enable AgentBridge, and no commit, push, or
Workshop upload is implied by validation.

Release isolation covers metadata as well as code paths and string literals.
AgentBridge-, AgentControl-, or AgentJoin-derived type, member, property,
parameter, reference, resource, constant, or attribute names are forbidden in
the Release assembly even when their runtime value would always be false.
