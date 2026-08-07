# 2-3. 领域语言、身份域与目录依赖方向

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[1. 已核对的真实边界与当前判定](02-verified-boundaries.md) · 下一册：[4. 同步注册与 typed execution seam](04-registration-and-execution-seam.md)

## 2. 领域语言与身份域

术语不可互换。所有 wire identity 都有稳定域和明确零值规则。

| 术语 / 类型 | 含义 | 约束 |
| --- | --- | --- |
| `ClientIntent` | typed UI 或 Harmony proposal source 提交的未授权提案。 | 不含 authority sequence、scheduled tick、transport identity 或可执行 game object。 |
| `ONIScheduledCommand` | host 已接受并安排到一个模拟 tick 的不可变命令。 | 不是 transport packet；一个 command 只描述一个 domain mutation。 |
| `AuthorityFrame` | journal 的一个带 ordinal 的 canonical wire envelope。 | bytes、frame digest 和 journal prefix 均不可变。 |
| `JournalPrefixCommitment` | authority 已发布的全局 frame-byte 前缀。 | 证明字节顺序；不证明任何 peer 已执行。 |
| `TailAcceptedCursor` | peer 的内部无回调 outbox 已接管 frame 的事实。 | 不等于 socket delivery、ACK 或 execution。 |
| `AppliedSimulationReceipt` | 一个 simulator 已在规定 tick phase 执行到的 command/tick frontier。 | 只在 semantic execution 和 state hash 成功后前进。 |
| `TickStartFrame` | host 冻结 tick `T` 的可执行 command prefix 与 versioned `CanonicalNativeStepPlan`。 | 必须在任何 peer 执行 `T` bucket/native phase 前收到并验证；不接受 local delta 或 default plan。 |
| `TickCompletionFrame` | host 完成 tick `T` 的声明。 | `LastExecutedSequence` 从 scheduler 派生；携带状态 hash/seal。 |
| `LogicalPeerId` | 跨 reconnect 保持的参与者身份。 | transport player id 和 connection generation 不可替代它。 |
| `ConnectionBinding` | 当前 transport connection、binding id、connection generation 的组合。 | 只由 session/reconnect transaction 写入。 |
| `HostPeerAuthorityLease` | Host 对一个 logical peer 的 generation-scoped 权威会话 aggregate。 | 绑定、credential verifier、tail/receipt、Ready proof 与 live ownership 由同一 Host ledger 原子写入；不能拆成 Integration 的 token/bool map。 |
| `ClientHello` | client 在获得 exact `TrustedTransportIdentity` 后提交的 Protocol 13 admission request。 | protocol/build/两份 registry fingerprint/mod-DLC manifest 必须等于 frozen configuration；optional reconnect proof 仍是 opaque value。P12 handshake、`ProtocolVerified`、legacy client id 与 packet metadata 不构成其字段来源。 |
| `ClientAdmission` | Host 对 one current logical peer/connection generation 的 immutable session session admission。 | 包含 exact binding、snapshot identity、initial receipt/prefix、capacities 与 Ready token；只能由 `ISessionAdmissionPort` 在 Host gate 内签发。 |
| `ReconnectCodec` | session reconnect request/response 的 canonical codec。 | 只传 opaque proof 和 verified session lineage；不升级 P12 credential、transport-local number 或 legacy barrier。 |
| `SessionControlResult` / `SessionFailure` | session handshake/control seam 的 structured outcome 和安全 failure detail。 | code/detail id 有界、无 secret；错误不会降级成 `bool`、log-only 或 generic packet error。 |
| `NativeMaterializationOutcome` | GameBridge execution 对 pre-native rejection 或 post-native failure 的 value-only outcome。 | 不携带 native object；post-native failure 必须关联 terminal/poison path，不能走 heuristic rollback。 |
| `ReconnectCredentialProof` / `ReconnectCredentialVerifier` | 客户端提交的 opaque reconnect proof 与 Host 持久化的不可重放 verifier/lineage。 | wire 不携带可复用 host secret；credential、connection generation、capability、barrier 和 tail owner 一次 rebind 同时轮换。 |
| `SessionRandomRoot` | 源于已加载 Native save 的 stable colony identity 的 session master seed 和 stream state。 | host 只在成功 load/worldgen 后捕获；client 只从 canonical snapshot 恢复，不能本地重推 seed。 |
| `ImmigrationOfferSnapshot` | 一个 Telepad 当前可交付 offer 的 host-owned immutable value projection。 | offer identity、option ordering、delivery shape 与 commitment 同时冻结；generation/reshuffle 的 random provenance 属于 offer commit，不属于 selection execution。它不保存 Unity/`ITelepadDeliverable`。 |
| `SyncCommandDescriptor` | 已排程 typed command 的稳定 handler identity、execution schema 和 binding fingerprint。 | 不含 declaring type、method name、native parameter 或 Harmony target id；只用于 authority execution registry。 |
| `HarmonyIngressDescriptor` | 已安装 native/Harmony interception 的精确方法身份。 | 以 `SyncMethodDescriptor` 表示；不作为 `ONIScheduledCommand` 的 execution descriptor。 |
| `CanonicalSessionArtifact` | post-reload seal 后才可读取的 native save、cut identity 和 exact legacy frame evidence。 | 它不是 Protocol 13 journal、receipt 或 seed；非空 legacy tail 不能靠 ordinal/sequence 转换为 session prefix。 |
| `CanonicalEpochGeneration` | journal、global cut、prefix anchor 与 reconnect lineage 的 generation。 | 不能与 snapshot/load generation 比较、派生、转换或共用 raw `long`。native artifact identity 从其 prefix anchor 派生。 |
| `SnapshotGeneration` | snapshot transfer 与 native load/restore operation 的 generation。 | `SnapshotManifestIdentity` 显式绑定该值和 canonical generation；load/restore 原样转发 exact typed value。 |
| `SnapshotManifestIdentity` | snapshot 的 canonical wire identity，绑定 snapshot/build、`SnapshotGeneration`、`CanonicalEpochGeneration`、prefix anchor、fingerprints 与 digest。 | 它不是 `CanonicalSnapshot` 内容；两个 generation 字段不可互相填充。 |
| `CanonicalNativeStepPlan` | host 对一次 canonical tick 的 versioned native execution plan。 | 进入 TickStart/lease/snapshot/hash；不从 `GameClock`、local `Time.deltaTime`、固定 delta 或零值生成。 |
| `WorldLoadOperationGeneration` / `ConnectionGeneration` / `CoordinatorProgressRevision` | native operation、transport binding 和 coordinator publication progress 的独立时间轴。 | 公共 seam 使用不同 value type；禁止 raw `long` 跨域比较或赋值。 |

### 2.1 Protocol 值对象

`Common/Protocol` 不依赖 Unity、Harmony、Riptide、Steam、`Networking` 或 `DebugTools`。

| 类 | 字段 / 接口 | 不变量 |
| --- | --- | --- |
| `CommandKind` | 正数 `int` value object。 | 不是 enum；值一旦发布不可重排。每个值恰好对应一个 frozen `RegistryId`。 |
| `CommandScope` | `Global`、`World`、`Entity`、`Building`、`CellRange`。 | scope 与 `SyncTargetId` 的字段组合严格匹配。 |
| `RegistryId` | stable canonical string。 | 绑定 descriptor、payload schema、target resolver、executor 和 fingerprint。 |
| `SyncTargetId` | scope、world、net id、lifecycle revision、**`int PrefabHash`**、cell range。 | entity/building 使用正 net id、revision、非零 prefab hash；cell range 显式带 world 和有序 cell；不得传 bare net id。 |
| `ImmutablePayload` / `ImmutableDigest` | owned bytes、SHA-256。 | constructor deep-copy；外部无法修改内部 bytes。 |
| `ONIScheduledCommand` | protocol version、generation、scheduled tick、sequence、kind、scope、target、source peer、causal key、typed command bytes、registry id。 | generation/sequence/kind 为正；scope 等于 target scope；causal key 有界且不可变；source peer 来自 trusted ingress。 |
| `CanonicalAuthorityEnvelope` | protocol/schema version、generation、frame ordinal、frame kind、exact body bytes、prior-prefix identity、resulting last-command sequence。 | frame identity、body 与 prefix derivation carrier 全部进入 canonical envelope bytes 和 frame digest；接收端不接受 envelope 外的 prefix proof。 |
| `AuthorityFrame` | generation、ordinal、kind、canonical bytes、frame digest、`JournalPrefixCommitment`。 | ordinal 连续；同 ordinal 只能重复相同 bytes；它没有 peer execution 语义。 |
| `TickStartFrame` | tick、`ExecutableThroughSequence`、scheduler/RNG version、`CanonicalNativeStepPlan`。 | tick bucket 与 native plan 已冻结；所有 sequence `<= ExecutableThroughSequence` 的 command schedule 不晚于 `T`。 |
| `TickCompletionFrame` | tick、`LastExecutedSequence`、state hash、scheduler/RNG state version、required journal prefix identity。 | 仅由 host execution 完成后产生；required prefix 是已从更早 canonical envelope bytes 推导出的完整 identity，不接受 ordinal 或 side-channel digest 替代。 |
| `JournalPrefixCommitment` | generation、frame ordinal、last published command sequence、prefix digest。 | 每个 authority frame append 一次；不称为 `CommandReceipt`。 |
| `TailAcceptedCursor` | peer、binding revision、journal commitment。 | 只在 internal outbox reservation commit 后写入。 |
| `AppliedSimulationReceipt` | peer、generation、completed tick、last executed sequence、state hash、required journal commitment。 | 只在 target resolution、registered execution、native phase 与 state hash 都成功后前进。 |

### 2.2 canonical envelope 的 prefix 证明

`CanonicalAuthorityEnvelope` 采用非循环的 `JournalPrefixDerivationCarrier`。carrier 在 wire 上包含
完整 `PriorPrefixIdentity(generation, frame ordinal, last published command sequence, prefix digest)`
和 `ResultingLastPublishedCommandSequence`。当前 frame 的 protocol/schema version、generation、
ordinal、kind、body length 与 exact body bytes 同样属于 canonical envelope bytes。它们共同进入
frame digest，并由 trusted host binding 的 transport provenance 覆盖。

发送端和接收端只能用 frozen `JournalCommitmentCodec.Append(prior, authenticated frame identity,
exact body bytes, resulting last-command sequence)` 推导当前 `JournalPrefixCommitment`。发送端 append
前要求 `prior` 等于 journal head；接收端要求它等于本地 `JournalReceiveCursor` 的 exact commitment，
再验证 ordinal 连续、frame-kind 对 resulting sequence 的规则和 full-envelope frame digest。全部通过后
才能把 frame 写入 immutable buffer 并推进 receive cursor。genesis frame 的 `prior` 来自 snapshot/cut
manifest 中的 exact commitment，不使用零值猜测。

任何 frame body 引用更早的 authority prefix，都要携带该 prefix 的完整 identity。典型例子是
`TickCompletionFrame.RequiredJournalPrefix`：它必须与接收端先前从 canonical envelope bytes 推导并
保存的 commitment byte-exact 相等。实现不得从 ordinal、当前 journal head、page metadata、ACK、
transport connection 或另一条 control message 合成缺失字段；也不得用 envelope 外的 side-channel
proof 推进 receive cursor、`AppliedSimulationReceipt` 或 Ready。

`ProtocolCompatibility` 在新数据面 cutover 时升为 **Protocol 13**。Protocol 12 是非权威历史协议；
其 handshake/admission/payload 在 session decoder 阶段拒绝，不存在 production P12 decoder path。
Steam/Riptide 是 session byte carrier，不是“P12 transport”；P12 field、proof、role、token 或 metadata
不能填充 session state。
Release candidate 的 packet count、registry fingerprint、wire manifest 和 protocol version 从同一 frozen
catalog 生成，不保留旧的常量计数假设。

## 3. 目录与依赖方向

目录镜像 RWMT 的责任分离：`Common` 保持纯 protocol/registry，`Host` 承担 RWMT server analogue，
`Client` 负责接收/执行，`GameBridge/Native` 是真实 external adapter，`Integration/Bootstrap` 只组装
process graph，`Integration/Runtime` 只创建 generation graph，`Transport` 只承载 authenticated bytes。
ONI 的 host authority 与游戏同进程运行，不添加一个假的 network `Server` project。

```text
ONI_Together/
  Multiplayer/
    Common/
      Protocol/         # 纯值对象、canonical codec、fingerprint
      Syncing/          # proposal/execution descriptor、typed registration、execution contracts
      Session/          # logical peer、session hello/admission/reconnect codec、connection-independent identities、WorldLoadLifecycleStateMachine
      Persistence/      # snapshot manifest、commitment、semantic seals
      Control/          # IIntentPort / IReadOnlyQueryPort，禁止 debug types
    Host/
      Authority/        # HostAuthorityCoordinator、gate-owned commit、authority lifecycle binding slot
      Genesis/          # FreshHostGenesisBootstrapExecutor + Origin/Preparation/Result/ExecutionPorts；pre-host-authority，无 transport/UI
      Scheduling/       # HostTickScheduler、tick buckets、host simulator drive
      Joining/          # session admission、peer lease ledger、HostBootstrapWorldLoadFence、cut、tail/receipt、reconnect、Ready host state、HostWorldReloadFence
      Transport/        # internal outbox reservation；不做 network I/O callback
    Client/
      Receiving/        # JournalReceiveCursor、buffer、transport provenance
      Simulation/       # client simulator drive、apply cursor、epoch-bound hash、receipt
      Joining/          # snapshot load、tail replay、Ready client state
      Session/          # client epoch、AuthenticatedClientSessionProjectionSlot、ClientWorldLoadFence、world-load binding
    GameBridge/
      Composition/      # ProductionNativeRuntimeFactory；唯一 Native runtime-bundle creator
      Entity/           # value-only lifecycle、identity、materializer policy、tombstone
      Build/            # 无 Unity 类型的 building policy/materializer contract
      World/            # value-only native capture facts、receiver classification、ingress handoff contract
      Simulation/       # mutation gate、RNG、state hash、simulation contract
      Loading/          # INativeWorldLoadPort、snapshot/load policy and artifact contract
      Native/              # 唯一同步权威 Native/Unity/Harmony 调用：catalog、patch、native adapter
        Entity/         # instantiate/resource/destroy/lifecycle patch adapter
        Build/          # BuildingDef adapter
        Simulation/     # SimEveryTick patch、CanonicalNativeStepPlan executor、Native accumulator state port
        Loading/        # SaveLoader/artifact adapter、NativeWorldLoadOperationSlot、semantic snapshot seal source
        Harmony/        # exact Native method catalog and ingress patch registration
        World/          # world-state/native-event adapters
        Social/         # immigration/schedule/policy adapters
        Dlc/            # DLC object adapters
    Integration/
      Transport/        # session envelope、trusted carrier mapping、per-generation control factory/lifecycle/activation/termination
      Presentation/     # after-Ready resync / ephemeral classification
      Runtime/          # GenerationAssemblyCoordinator、ProductionGenerationSimulationFactory、GenerationRuntime
      Bootstrap/        # ProductionProcessTopology、GenerationSimulationLoopBindingSlot、persistent root、process install/teardown
    DebugTools/         # Debug build only; typed mailbox/CLI/query adapter
```

允许的方向：

```mermaid
flowchart LR
  Common["Common"]
  GameBridge["GameBridge"] --> Common
  Host["Host"] --> Common
  Host --> GameBridge
  Client["Client"] --> Common
  Client --> GameBridge
  Integration["Integration"] --> Common
  Integration --> Host
  Integration --> Client
  Integration --> GameBridge
  Debug["Debug only"] --> Common
  Debug --> Integration
  Release["Release DLL"] -. excludes .-> Debug
```

禁止的方向：

- `Common` 引用 Unity、Harmony、Riptide、Steam、legacy `IPacket` 或 `DebugTools` namespace；
- `GameBridge` 引用 transport、Ready、journal、`PacketSender` 或 legacy timeline；
- `Host` 与 `Client` 相互引用；
- `Command executor` 调用 `PacketSender`、journal、Ready、reconnect 或 scheduler；
- transport callback 直接写 world、identity、Ready 或 canonical state；
- Release 源码或 metadata 引用 `Debug`、`DebugTools`、`AgentBridge`、`AgentControl`。
