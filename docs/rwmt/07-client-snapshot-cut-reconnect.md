# 7. Client simulator、snapshot、cut 与 reconnect

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[6. command、tick、journal 与 receipt 的正确关系](06-command-tick-journal-receipt.md) · 下一册：[8. GameBridge：实体、物化、销毁和随机数](08-gamebridge-entity-random.md)

## 7. Client simulator、snapshot、cut 与 reconnect

### 7.1 Client classes

| 类 | 责任 | 失败语义 |
| --- | --- | --- |
| `ClientEpochTransaction` | 原子绑定 generation、opaque reconnect proof、capability、connection/barrier/tail/world-fence identity、registry fingerprints、snapshot identity。 | stale input 无副作用；同 generation identity conflict terminal。 |
| `AuthenticatedClientSessionProjectionSlot` | topology 构造的 long-lived projection slot。它只安装 exact `ClientAdmission` + current `TrustedTransportIdentity`，并给 generation assembly coordinator 提供 immutable verified material。 | admission 不是 session、binding/generation/fingerprint/snapshot/receipt/prefix/capacity/Ready token 不精确，或 slot 已 rotation/terminal 时拒绝；disconnect/reconnect reservation 会 invalidate。 |
| `AuthorityFrameReceiver` | 验证 trusted host binding、transport envelope canonical bytes、frame ordinal、journal commitment。 | 不可信 sender、byte conflict、ordinal gap terminal。 |
| `JournalReceiveCursor` | 将通过验证的 command/tick frame 写入 immutable buffer。 | 不调用 native world mutation。 |
| `ScheduledCommandBuffer` | 以 `(tick, sequence)` 保存已 journal command。 | 同 identity 不同 bytes terminal；容量触发 cut rotation/terminal。 |
| `ClientSimulatorEngine` | arm tick-start、冻结/执行 command bucket、记录 local post-native hash、匹配 tick-completion、形成 `AppliedSimulationReceipt`。 | target missing/revision mismatch、handler failure、hash mismatch freeze/terminal。 |
| `ClientSimulationLoop` | 在由 `NativeHarmonyBootstrap` 唯一注册、`NativeSimulationLoopAdapter` 唯一执行的真实 native tick 内取得/完成 `ClientTickLease`。 | start 缺失、command prefix 缺失、前一 completion 缺失时返回 `Skip`，不偷偷运行原 tick。 |
| `NativeCanonicalSimulationStatePort` | 依 exact Native ABI capture/restore native accumulator、current plan 与 required `StateMachineUpdater` bucket cursors。 | 缺 field/fingerprint、计划外 local call、snapshot state 缺失或 cursor 未被 proof 排除时 terminal。 |
| `ClientPendingTickLedger` | 保存一个已 local-native-complete、等待 host completion 的 hash tuple。 | 同 tick/identity/hash conflict terminal；不能覆盖或跳过 pending tick。 |
| `ClientStateHashPort` | 绑定 exact `ClientEpochBinding`，只将真实 `(generation, tick, lastExecutedSequence)` 交给 shared `StateHashCollector`。 | binding/generation 不一致、负 tick 或 synthetic frontier 一律失败；不能用 snapshot prefix、0 或 lease metadata 填充 sequence。 |
| `SnapshotLoader` | 调用 `GameBridge/Loading/INativeWorldLoadPort` 加载 native artifact，随后恢复 allocator/RNG/scheduler state。 | 原生 load 成功不足以解除 fence。 |
| `SnapshotValidator` | 校验 save hash、grid、lifecycle、registry、RNG、scheduler seals。 | 只读；不得修复 Grid、NetId 或 GameObject。 |
| `ClientTailReplayer` | 校验每页 exact journal prefix，写入 receiver/buffer。 | page checkpoint 与 final head/Ready proof 分离。 |
| `ClientReadyHandoffService` | 处理 Prepared、PreparedAck、Committed。 | 只接受 exact immutable proof；无 ACK loop。 |

### 7.2 global cut

`CanonicalCutCoordinator` 仍是 host-side state machine，使用与 command commit 相同的
`AuthorityTransactionGate`。它只处理 global cut，不生成 per-client repair snapshot。

```text
prefix through CUT(G)  -> immutable native snapshot + semantic seals
post-CUT authority frames -> one global AuthoritativeCommandJournal
```

cut marker 是 `CommandKind.ControlCut` 的 scheduled command；restore 是唯一的
`CommandKind.ControlRestore`，并且是 cut 后第一个 execution command。snapshot 包含：

- native save artifact 和 SHA-256；
- cut generation、tick、sequence、marker ordinal、`JournalPrefixCommitment`；
- frozen `SyncRegistryFingerprint`、scheduler、RNG、`EntityIdAllocator`、lifecycle/tombstone state；
- versioned `CanonicalNativeStepPlan`、private `simDt`/`simSubTick`/`hasFirstSimTickRun` projection，以及
  sealed `NativeLayoutManifest`（Native fingerprint、canonical epoch、layout epoch、only-sim global
  order、producer stable keys、producer slot、sink-assigned frame/frame-local slot、cursor state 与 digest）。未经 explicit irrelevance
  proof 排除的 cursor 不得省略；restore 先 validate manifest 再按其 global order restore；successor
  layout 只由 pre-global-cut `NativeLayoutTransition` 形成新的 snapshot/hash lineage；
- read-only grid/lifecycle/registration semantic seals；
- 已经 authority-committed 但尚未执行的 future tick buckets、其 exact command bytes 和
  已提交 allocation frontier。

snapshot 不保存任何 append 前 `IAuthorityPlanReservation`，因为那类 reservation 没有 canonical
publication。已经 append 的 `BuildCommit`/creation command 会在 scheduler state 或 post-cut
journal 中保留 exact planned identity；因此 restore 后 allocator 不会重用 ID，且 command 在自己
的 tick 执行 `LifecycleRegistry.Admit`。已 `Bound` 的 lifecycle entry 在 restore 后恢复为
`Allocated + RequiresNativeRestoreBinding`，只允许 `BindAfterNativeRestore` 校验同一 immutable
descriptor。snapshot 不允许根据 Grid、name、position 或遗留 `NetworkIdentity` 猜回 lifecycle。

客户端可见的 `CanonicalSnapshot` 不保存 reconnect credential verifier 或 host peer ownership。
Host 在同一 cut 的私有 persistence section 另保存 `HostPeerAuthorityLeaseSeed[]`，并仅在 host
恢复 authority 时交给 `HostPeerAuthorityLeaseLedger`。这份 seed 与 snapshot manifest 的 generation、
prefix、registry fingerprints 和 lifecycle binding 精确绑定；其缺失、版本不匹配或 secret/verifier
损坏使 host session bind 拒绝，不能退化为一个新 token 或默认 live peer。

`AuthoritativeCommandJournal` 保存 exact `AuthorityFrame` bytes。旧
`ReliableSyncBacklog` 的 arbitrary reliable packet queue 不再作为权威来源；它拆分为
global journal、peer tail cursor、after-Ready resync queue 和 explicit ephemeral drop policy。
持久化保存 snapshot/cut commitment、commitment codec version、next expected ordinal 和 post-cut
exact canonical envelope bytes。restore/tail replay 从持久化 commitment 开始，逐 frame 重新验证
prior identity 并推导 resulting commitment；page checkpoint 只索引 exact bytes，不能保存或生成
一份脱离 envelope 的替代 prefix proof。

### 7.3 reconnect 和 load fence

> **本小节的 reconnect 半边已废止（2026-08）。** reconnect 整棵子树（约 8,100 行）已从源码
> 删除：`ReconnectTransaction` 在树里 grep 为零，`ClientReconnect` 是 contract test 明令禁止
> 出现的 token。今天每次 join 都是一次全新 admission——host 先释放被顶替的 lease
> （`HostPeerAuthorityLeaseLedger.ReleasePeer`）再 attach 新的，客户端不携带、也不校验任何
> reconnect proof。下面这段保留为设计记录：**它描述的是一个被推翻的方向，不是待实现的目标**。
> 本小节后半的 load fence 拆分仍然有效。

`ReconnectTransaction` 在一个 authority transaction 内替换：logical peer 的 current
transport binding、connection generation、capability、sync barrier owner、tail cursor、
`AppliedSimulationReceipt`、lease/plan。旧 callback 在 transport ingress 按 captured
connection generation 丢弃。任何 binding 与 cursor 的混合可见状态 terminal。
reconnect 保留同一 generation 的 exact receive/apply commitment lineage，并从新 binding 重发
原始 canonical envelope bytes。新连接携带的 cursor/proof 只能与 snapshot、journal replay 已推导
或持久化的完整 commitment 做 equality check；它不能成为 commitment 字段的来源。缺少 derivation
carrier、codec version 不匹配、prior identity conflict 或 TickCompletion required-prefix conflict
一律 terminal，不能通过重新计算 side-channel metadata 修复。

当前 `WorldLoadLifecycleFence` 不是 final owner。它在 cutover 前拆为
`Common/Session/WorldLoadLifecycleStateMachine`（value-only phase/generation/capability transition
owner）、`Integration/Bootstrap/MultiplayerPersistentRoot` 内唯一的 `WorldLoadDispatchGate`
（persistent producer quarantine owner）、`Client/Session/ClientWorldLoadFence`（client typed
transition port）、`Host/Joining/HostBootstrapWorldLoadFence`（fresh-host typed transition owner）与
`Host/Joining/HostWorldReloadFence`（cut/reload quorum typed transition owner）。host/client 只能提交
typed transition request，不能直接改变 shared phase。

host UI 在 native `LoadGame`/`NewGame` 前只能调用 `HostBootstrapWorldLoadFence.BeginHostBootstrap`。
该调用 arm exact `WorldLoadOperationGeneration`/`WorldLoadCapability`，不发布 transport-host role，
不启动 `GameServer.Start()`，也不 bind authority。`GameBridge/Native/NativeWorldLoadOperationSlot` 保存该
pre-armed operation；Native load prefix 只 attach matching operation，postfix 只记录其 load success，
`Game.OnSpawn` 只 complete 同一个 operation。它不能从 `ShouldHostAfterLoad`、`IsHostInSession`、
transport id 或 callback ordering 推断 role。`NativeWorldLoadOperationSlot` 的 client/canonical reload path
复用同一个 exact operation-slot contract，overlap 和 generation conflict terminal。

`GameBridge/Native/NativeWorldLifecycleAdapter` 只把 slot 验证后的 native load/`Game.OnSpawn` callback 转为
带 generation/capability 的 value event，不能改变 fence phase。`WorldLoadDispatchGate` 隔离 tick
pump、packet dispatch into world、animation scan、bulk aggregation、main-thread actions 和 session
callbacks；只有 generation/capability 精确匹配的 loading control、snapshot/tail transfer、Ready 和
terminal message 可以穿过。它不通过“packet type 相同”做宽松 bypass。

### 7.4 canonical session artifact 与 typed session start

`CanonicalJoinPointCoordinator` 当前同时拥有 plan、marker、capture、reload、quorum、artifact
publication 和 terminal teardown，不能继续充当每个 consumer 的直接依赖。目标拆出一个
`CanonicalArtifactLifecycle` deep module：它拥有 staged/captured/published artifact state 和
publication revision；`CanonicalJoinPointCore` 只拥有 cut state transition，
`CanonicalPostCutJournal` 只拥有 exact ordered frame retention，`CanonicalReloadController` 只驱动
native reload saga，`ReadyManager` 只拥有 peer proof/quorum ledger。

```text
CanonicalJoinPointCore + CanonicalPostCutJournal
  -> CanonicalArtifactLifecycle.PublishAfterPostReloadSeal
  -> CanonicalSessionArtifactSource
  -> host: sealed FreshHostGenesisOrigin -> GenerationAssemblyCoordinator Stage A
             -> CreateFreshGenesis -> GenesisSimulationAggregate
             -> J0/J1/J2 -> FreshHostGenesisResult
             -> Stage B -> same driver + one control -> complete runtime
  -> client: verified CanonicalSnapshot + exact SnapshotGeneration
             -> GenerationAssemblyCoordinator
             -> simulation factory + control factory -> atomic normal bind
```

`CanonicalArtifactLifecycle` 的外部 seam 只表达 artifact 生命周期，不暴露 coordinator 的 transport
或 Ready side effect：

```csharp
public interface ICanonicalArtifactLifecycle
{
    CanonicalCaptureTicket Stage(CanonicalCaptureInput input);
    void CommitCapture(CanonicalCaptureTicket ticket);
    void PublishAfterPostReloadSeal(CanonicalPublicationTicket ticket);
    bool TryReadPublished(out CanonicalSessionArtifact artifact);
    void Invalidate(CanonicalEpochGeneration generation);
}
```

所有 ticket 只能由 coordinator 的 authority gate 创建；`Stage` 未经 `CommitCapture` 不可读取，
`PublishAfterPostReloadSeal` 只能接收 matching generation 的 post-reload semantic seal，`Invalidate`
使同一 generation 的后续读失败。network I/O、world load、Ready quorum 和 packet callback 留在
各自 orchestration module，不能借这个 interface 写 artifact state。

`CanonicalSessionArtifactSource.TryReadPublished` 在同一 coordinator gate 内只能返回已 published 且
exact plan/identity 匹配的 immutable snapshot。normal cut/client consumer 还要求 matching Ready；fresh
host 的 `FreshHostGenesisBootstrapExecutor` 在 exact `HostBootstrapWorldLoadFence` capability 已由
`Game.OnSpawn` complete 后，使用同一 gate 的 genesis publication 与相同 snapshot reference/manifest
构造 `FreshHostGenesisResult`，再交给 normal host coordinator 和
`HostAuthorityLifecycleBindingSlot`。此时不存在 peer Ready，也不能向 client
或 presentation consumer 暴露 artifact。consumer materialize 前后都必须以
`CanonicalEpochGeneration`、cut tick/sequence、marker ordinal、publication revision、journal frontier
和 published identity 复核 currentness；reload、rotation、journal append 或 reset 中任何一个进度变化
都令结果无效。

artifact 可以保存 native save bytes/SHA-256、stable baseline commitment、post-reload grid/lifecycle
seal 和 `ExactLegacyJournalFrames`。后者的字段必须明确标成 legacy bytes：它既不是
`CanonicalAuthorityEnvelope`，也不含 `JournalPrefixCommitment`、`AppliedSimulationReceipt` 或
Protocol 13 frame digest。不得以 legacy frame ordinal、command sequence 或任意 digest 合成 session
lineage。

typed snapshot material 与 canonical transfer identity 分开传播：

```text
SealedCanonicalArtifact -> CanonicalSnapshot -> host seed / generation assembly coordinator
CanonicalSnapshotTransferVerifier(artifact)
  -> SnapshotTransferIdentity -> admission wire
  -> AuthenticatedClientSessionProjection
transferred CanonicalSnapshot + exact SnapshotGeneration
  -> verify manifest identity against admission
  -> client generation assembly coordinator -> load/restore
```

admission wire 不携带 `CanonicalSnapshot` object；`SnapshotTransferIdentity` 也不能代替 native
artifact bytes 或 deterministic snapshot sections。host 以同一次 capture/publish 的 typed identity 和
canonical manifest/digest 交叉验证。client 独立取得 typed `CanonicalSnapshot` 后，逐项验证 snapshot
id、build、两个 typed generation、prefix anchor、proposal/execution fingerprint、manifest/transfer
digest，再把 exact `SnapshotGeneration` 原样传给 world load/restore。

两个 source wrapper 都依赖显式 provider，不读取 legacy session fields：

| source | required provider | 必须给出的真实值 | 拒绝条件 |
| --- | --- | --- | --- |
| `HostAuthoritySeedSource` | `IHostAuthoritySeedInputsSource` | canonical snapshot、host authority position/receipt、peer binding/tail/apply replay seed、pending command set。 | snapshot/cut/fingerprint/receipt 不同；provider 缺失；legacy post-cut journal 非空但没有逐帧 session envelope lineage。 |
| `ClientSessionStartSource` | `IClientSessionStartInputsSource` | authenticated lease/capability、verified typed `CanonicalSnapshot`、exact manifest `SnapshotGeneration`、绑定 frozen catalog/ports 的 loader、semantic receipt、explicit capacities。 | 两个 generation 混用、snapshot/transfer identity、registry、receipt 或 fence 不匹配；loader/catalog/port 由 default/legacy state 伪造。 |

generation assembly coordinator 只消费 sealed `FreshHostGenesisOrigin` 或这两个 source 的 verified output，
并作为两个 factory 的唯一 caller。fresh Stage A 消费 origin，但不构造 session；host Stage B 只能在
exact genesis result/seed/transfer publication 之后、且 source 能证明 session start window 时绑定。client
只能在 authenticated lease 与完整 loader ready 后 one-stage bind。没有 concrete provider/wiring 时不构造 session，
不把 legacy tail replay 解释成 new authority plane。

`OnLoad` 构造的 source/slot 是 long-lived real provider，不是已完成 session 的 wrapper。
`HostAuthorityLifecycleBindingSlot`、`AuthenticatedClientSessionProjectionSlot`、
`CanonicalSessionArtifactSource` 与 `NativeWorldLoadOperationSlot` 可以在 persistent root 安装时保持
unbound；它们只有在 exact host bootstrap 或 exact client session admission 产生 real immutable value 后才
readable。`TryReadPublished` 在 artifact 未发布时保持失败，slot 未 bind 时拒绝 capture；root 不能以
empty snapshot、default receipt/prefix、legacy packet tail 或 fabricated seed 让 session start。

### 7.5 fresh-host 与 client 的 exact bind event sequence

fresh host 的 event order 固定如下：

```text
ProductionProcessTopology configuration installed with session slots unbound
-> host UI calls HostBootstrapWorldLoadFence.BeginHostBootstrap before native LoadGame/NewGame
-> Native load prefix attaches the exact armed NativeWorldLoadOperationSlot operation
-> Native load postfix records success for that operation
-> exact Game.OnSpawn completes the same host-bootstrap operation
-> bind exact fresh-world random fact
-> seal typed CanonicalEpochGeneration + SnapshotGeneration allocation for that exact completion
-> derive explicit genesis origin and J0 root commitment; no OnLoad/GameClock tick source
-> construct FreshHostGenesisOrigin from exact completion, J0, root digest, pre-CUT hash and snapshot id
-> GenerationAssemblyCoordinator Stage A accepts sealed FreshHostGenesisOrigin
-> ProductionGenerationSimulationFactory.CreateFreshGenesis creates only
   GenesisSimulationAggregate(driver/state/observer/native-plan state/temporary execution ports)
-> no session control, host authority session, admission fact, peer lease or transport exists
-> coordinator binds the aggregate's exact driver to GenerationSimulationLoopBindingSlot.Genesis
-> FreshHostGenesisBootstrapExecutor creates opaque FreshHostGenesisPreparation
-> bind a temporary CanonicalControlExecutionSlot sink from FreshHostGenesisExecutionPorts
-> publish J1 TickStart carrying exactly one registered global ControlCut and CanonicalNativeStepPlan;
   J1 is CutAnchor and there is no separate ControlCut frame
-> execute that CUT through the generation driver and controlled native adapter
-> publish J2 TickCompletion with prior=J1, required prefix=J1,
   state hash=post-genesis/post-native cut state and journal head=J2
-> capture and publish the exact artifact
-> re-read the same snapshot reference + manifest and return FreshHostGenesisResult:
   HostAuthoritySeed + sealed entropy + J2 post-native cut-state hash
   + validated retained session tail [J2]
-> coordinator Stage B validates exact HostAuthoritySeed/snapshot-transfer identity
-> construct and bind local authority, admission facts and HostAuthorityLifecycleBindingSlot
-> ProductionSessionControlFactory creates exactly one control
-> coordinator atomically binds root/session facts, promotes the same exact driver
   GenerationSimulationLoopBindingSlot.Genesis -> Bound, and installs SessionControlSlot
-> publish private GenerationRuntime(same driver, one control); no driver recreation/rebind
-> explicit host activation port starts selected Steam/Riptide lifecycle from explicit config
-> reserve and publish world activation
-> world activation publishes and exact Game.SimEveryTick lease lifecycle may begin
```

`HostBootstrapWorldLoadCompletion` 在 `HostAuthorityLifecycleBindingSlot.BindFreshGenesis` 成功前保持
未消费；executor 或 capture 失败不能烧掉 completion。任一步失败都按相反顺序撤销已发布的 world
activation reservation、local authority、admission facts、lifecycle binding、artifact/preparation、temporary
control sink 与 random binding。Stage A/B failure clear exact loop state、dispose unpublished aggregate，且不
发布 control/driver/session fact。terminal/reset 先 clear loop slot，再 terminate/release control，最后
dispose driver/aggregate。transport activation 不能早于 Stage B complete bind。UI、CLI、`DebugTools/**`
不能构造 origin/preparation，也不能提供 empty/default
generation、J0/root digest、pre-CUT hash、snapshot id、build、fingerprint、cut codec、native plan 或 tail。
host seed receipt causally covers J1；它不与 CutAnchor 混作同一个 receipt/prefix 语义。

client 的 event order 固定如下：

```text
external request supplies exact ClientHello XOR ClientReconnect plus explicit native client config
-> process-owned handshake port requires the exact host carrier and current TrustedTransportIdentity
-> ClientHandshakeDriver advances the external request
-> Host ISessionAdmissionPort creates/rebinds the peer lease under AuthorityTransactionGate
   and atomically freezes TailReplayTarget as an exact JournalPrefixCommitment
-> ClientAdmission arrives on the exact host connection generation
   with same-generation TailReplayTarget equal to or descendant of InitialPrefix;
   the target contains no AuthorityFrame bytes or legacy metadata
-> AuthenticatedClientSessionProjectionSlot validates and installs the immutable projection
-> AuthorityFrameReceiver receives and buffers ordinary exact canonical session envelopes
-> canonical transfer yields typed CanonicalSnapshot and exact SnapshotGeneration
-> verify manifest identity including both generation domains; no raw-long conversion
-> GenerationAssemblyCoordinator accepts verified client material
-> ProductionGenerationSimulationFactory restores exact serialized scheduler/native state
   and creates the exact client generation driver
-> coordinator constructs one ProductionSessionControl
-> coordinator atomically binds root/session facts,
   GenerationSimulationLoopBindingSlot and SessionControlSlot
-> publish one private GenerationRuntime(driver, control); no partial publication
-> explicit client activation starts the bound generation lifecycle; only Started arms generation traffic
-> NativeWorldLoadOperationSlot loads the typed snapshot using exact SnapshotGeneration
-> Game.OnSpawn completes that operation
-> ClientTailReplayer replays buffered session envelopes only through TailReplayTarget;
   later envelopes remain buffered for live (TailReplayTarget == InitialPrefix means zero tail)
-> catch-up tick plans execute through the same generation driver/NativeSimulationLoopAdapter;
   replay without native plan execution cannot advance semantic receipt
-> semantic receipt and Ready handoff
-> client role/world activation publishes
-> exact Game.SimEveryTick lease lifecycle may begin
```

`ClientHello`/`ClientAdmission` never transit through `GameStateRequestPacket` or historical
`ProtocolVerified`. P12 is rejected historical protocol state. Only session bytes cross Steam/Riptide carriers;
P12 cannot create logical identity, connection binding, credential lineage, capability, snapshot identity,
journal commitment, receipt or Ready proof.
