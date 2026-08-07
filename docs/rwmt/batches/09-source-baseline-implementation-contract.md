# 18.17 当前源码基线的类设计冻结（implementation contract）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.16 D22 类设计冻结：session Admission Mode 与 Client Restore Plan](../batches/08-p13-admission-and-client-restore-plan.md) · 下一册：[18.17.9-18.17.13 client restore、activation terminal 与 Release ownership 迁移批次（2026-08-01）](../batches/10-p13-client-release-ownership-migrations.md)

## 18.17 当前源码基线的类设计冻结（implementation contract）

本节是后续源码实现的唯一类设计入口。它以当前工作树中已经存在的真实类型和调用边界为
准，不把设计目标、source-backed contract 或构造器存在误写成 runtime 已闭合。任何新类都
必须先归入下表的一层和一个 owner；无法归属的类不得进入 production root。

### 18.17.1 分层、所有权和依赖方向

```text
Common
  Session / Syncing / Persistence
       ^                 ^
       | value-only      | codec/value-only
Host  |                 Client
  Authority / Joining   Session / Joining / Syncing
       ^                 ^
       | typed ports     | typed ports
GameBridge/Native ----------+
  native observation, ABI, lifecycle/materialization
       ^
       |
Integration
  Bootstrap / Runtime / Transport
  唯一 process root、generation assembly、transport binding
```

依赖方向是单向的：`Common` 不依赖 `Host`、`Client`、Unity 或 Native；`Host` 和 `Client` 不直接
读取 Unity/native 私有字段；`GameBridge/Native` 只通过 value-only observation、typed ingress 和
native port 把游戏边界交给上层；`Integration` 负责构造和生命周期，但不在构造器中猜测缺失的
authority、generation、snapshot、tick 或 peer identity。

### 18.17.2 规范类矩阵

| 层 | 类/接口 | 唯一 owner | 输入 -> 输出 | 私有可变状态 | 必须拒绝 |
| --- | --- | --- | --- | --- | --- |
| Common/Syncing | `SyncRegistryBuilder` -> `SyncRegistry` | frozen production catalog | typed registration -> immutable registry/fingerprint | freeze bit、registrations（freeze 后只读） | 重复 registry/binding/fingerprint、空 catalog、freeze 后追加 |
| Common/Syncing | `SyncRegistration<TPayload,TTarget>` | `SyncRegistry` | bounded payload + `CommandExecutionContext` -> typed target/execution | 无 | kind/scope/target/codec 不匹配、未注册 executor |
| Common/Session | `WorldLoadLifecycleStateMachine` | 一个 host/client load owner | typed begin/attach/complete/fail -> capability | operation generation、phase、capability | stale generation、跨 role、非法 phase、重复 completion |
| Common/Persistence | `CanonicalSnapshotCodec`、`ClientAppliedCheckpointCodec` | 对应 persistence owner | immutable snapshot/checkpoint -> bytes/value | 无 | schema、identity、digest、trailing bytes、revision 不一致 |
| Host/Authority | `HostAuthorityCoordinator` | canonical generation | validated intent -> scheduled command、journal、cut/Ready transition | sequence、tick reservation、journal publication | 未授权 intent、无效 plan、append-after failure、重复 commit |
| Host/Joining | `SessionAdmissionService` | host generation session | hello/reconnect + trusted transport -> `ClientAdmission` | admission transaction 委托给 lease ledger | 非 session、错误 mode、stale lease/receipt/lineage、未冻结 catalog |
| Host/Joining | `HostPeerAuthorityLeaseLedger` | host generation | attach/rebind/Ready/release -> immutable lease material | peer binding、credential lineage、tail/receipt、Ready proof | TOCTOU send、重复 lease、旧 binding、terminal lease 重用 |
| Client/Session | `AuthenticatedClientSessionProjection` | 一个 authenticated client session | verified admission + restore plan -> projection/session start | projection、invalidated generation | host/source/lease/generation 不一致、Fresh 带 reconnect lineage |
| Client/Joining | `ClientRestorePlan`、`ClientRestorePlanExecutor` | `ClientSessionRuntimeFactory` | admission + snapshot/checkpoint + native proof -> cold start/live-rebind dispatch | plan 只读；executor 是一次性执行边界 | Fresh 用 advanced checkpoint、Reconnect 伪造 cold load、缺 native rebind proof |
| Client/Syncing | `ClientSessionStateGate`、`ClientAppliedCheckpointCoordinator` | client runtime | receive/apply/checkpoint -> exact applied frontier | receive/apply cursor、pending tail、CAS revision | 越序 frame、receipt 不匹配、非原子 checkpoint、绕过 decoder |
| Client/Syncing | `ClientCommandExecutor`、`ClientSimulatorEngine` | client generation runtime | scheduled command + exact native plan -> local execution/hash/receipt | tick ledger、command window、simulation cursor | receive-time执行、无 plan tick、target unresolved、hash/frontier 漂移 |
| GameBridge/Entity | `LifecycleRegistry`、`EntityMaterializerRegistry` | 一个 `NativeProductionNativeRuntime` | lifecycle command/native spawn -> identity/native binding | allocator、lifecycle map、materializer routes | 重复 identity、无 native bind 直接执行、未知 family、destroy 后复用 |
| GameBridge/Native | `NativeHarmonyBootstrap`、`NativeSimulationLoopAdapter` | process install | exact Harmony callback + plan -> tick lease/observation | callback permit、active lease、install state | duplicate patch、unarmed native call、nested lease、stale completion |
| GameBridge/Native | `NativeCanonicalSimulationStatePort` | native runtime | capture/restore exact ABI state -> immutable native state | Native field handles、armed plan | ABI fingerprint mismatch、read-only seam、默认 `dt`/RNG |
| GameBridge/Native | `NativeLayoutProductionSession`、`NativeLayoutProducerIngress` | process install layout owner | ordinary/batch/state producer observation -> sealed layout epoch | producer transaction、permits、epoch | 未注册 target、permit 次序错误、重复 stable key、sealed 后追加 |
| Integration/Runtime | `ProductionGenerationSimulationFactory` | `GenerationAssemblyCoordinator` | sealed fresh origin 或 verified client material -> simulation aggregate | tick bridge、random/native/deterministic state、driver | OnLoad/GameClock tick、default plan、跨 generation 复用、创建 control |
| Integration/Runtime | `ProductionSessionControlFactory` | `GenerationAssemblyCoordinator` | complete generation inputs + native step plans -> one session control | session lifecycle、activation、transport | partial install、非 coordinator caller、generation mismatch |
| Integration/Runtime | `GenerationAssemblyCoordinator` | `ProductionProcessTopology` | fresh Stage A/B 或 client one-stage -> published generation runtime | unpublished aggregate/runtime、promotion state | pre-J2 publish、driver recreation、partial publication、错误 teardown 顺序 |
| Integration/Runtime | `ProductionGenerationRootComposition` | `ProductionProcessTopology` | `ProductionGenerationRootEvidence` -> blocker result / atomic bind permission | immutable blocker result | 缺 provider 仍继续 root、第二 composition root、默认 provider |
| Integration/Runtime | `ProductionPersistentRootComposition` | `ProductionProcessTopology` | process owners + checkpoint owner -> persistent root | one checkpoint store、world dispatch gate、persistent ports | 无 concrete store、static lookup、把 checkpoint 当 native save |

类矩阵中的“唯一 owner”是 construction ownership，不是全局 service locator。类可以被多个
执行路径调用，但只能由列出的 owner 创建、绑定和释放。跨层调用必须经过表中列出的 typed
port；不得让 `ReadyManager`、`ReliableSyncBacklog`、旧 packet handler 或新的聚合巨型类重新
吸收这些责任。

### 18.17.3 唯一构造图

```mermaid
flowchart TD
  OnLoad["MultiplayerMod.OnLoad"] --> Topology["ProductionProcessTopology"]
  Topology --> Id["ProductionProcessIdentityGraph"]
  Topology --> NativeFactory["ProductionNativeRuntimeFactory"]
  NativeFactory --> Native["NativeProductionNativeRuntime"]
  Native --> Lifecycle["LifecycleRegistry + EntityMaterializerRegistry"]
  Native --> Native["NativeHarmonyBootstrap + NativeSimulationLoopAdapter"]
  Native --> Layout["NativeLayoutProductionSession"]
  Topology --> Persistent["ProductionPersistentRootComposition"]
  Persistent --> Checkpoint["ProductionClientCheckpointStoreOwner"]
  Topology --> ProviderEvidence["ProductionGenerationRootEvidence"]
  ProviderEvidence --> Requirements["ProductionGenerationProviderRequirements"]
  Requirements --> Gate["Root blocker result"]
  Gate -->|all blockers satisfied| Assembly["GenerationAssemblyCoordinator"]
  Assembly --> Simulation["ProductionGenerationSimulationFactory"]
  Assembly --> Genesis["FreshHostGenesisBootstrapExecutor"]
  Assembly --> Control["ProductionSessionControlFactory"]
  Assembly --> CommandPlane["generation command-plane factory"]
  Assembly --> Publish["generation publication"]
```

`ProductionGenerationRootEvidence` 只是 root 已有事实的 immutable view，不负责构造 provider。
`ProductionGenerationProviderRequirements.All` 是 root blocker 的闭合集合；它当前包含 8 个
阻塞项（7 个无条件项和一个可由非空 `Protocol.NativeLayout` 满足的 native-layout 项）。
`ProductionGenerationAssemblyProviderIds.All` 仍然是完整的 11 个 provider id 集合，不能用
root blocker 数量替代完整 assembly closure。只有真实 provider owner 全部存在时，才允许构造
`ProductionGenerationAssemblyProviderBinding` 并把 coordinator/lifecycle bridge 绑定到
`ProductionGenerationSlots`。

### 18.17.4 Command -> tick -> entity 的运行时顺序

```text
Native/Harmony ingress
  -> bounded ClientIntent / NativeObservation
  -> HostAuthorityCoordinator.CommitProposal
  -> ONIScheduledCommand(command type, tick, scope, target, payload)
  -> AuthoritativeCommandJournal append + prefix commitment
  -> host TickStart / CanonicalNativeStepPlan
  -> client receive cursor + bounded decode
  -> SyncRegistry.Resolve + EntityLifecycleTargetResolver
  -> ClientCommandExecutor.Execute
  -> NativeSimulationLoopAdapter executes the same plan
  -> state hash + completion receipt
  -> ClientAppliedCheckpointCoordinator CAS commit
```

命令 payload 只在 `SyncRegistry` 的 typed registration 中解码；实体 target 只在
`LifecycleRegistry` 已完成 native restore/bind 后解析。命令执行不创建 identity、不发送网络帧、
不修改 peer lease。peer lease、snapshot/tail 和 Ready proof 只在 Host/Joining 与 Client/Joining
的 typed session owner 中推进。这样可以把 RWMT 的 `ScheduledCommand`/tick 执行语义与 ONI 的
canonical journal、snapshot/tail、generation fence 放在同一个顺序模型中，而不是把 host snapshot
复制误称为 lockstep。

### 18.17.5 Fresh、Reconnect 和 persistence 的 class boundary

```text
Fresh:
  SessionAdmissionService.Admit
    -> Admission(Fresh, AdmissionSnapshot, ColdNativeSnapshot)
    -> ClientRestorePlanFactory.CreateFresh
    -> ClientSessionRuntimeFactory.Create
    -> ClientRestorePlanExecutor.Execute
    -> ClientSessionRuntimeFactory.CreateColdStart
    -> StartNativeLoad (exactly once)
    -> ClientTailReplayer
    -> Ready proof

Reconnect:
  SessionAdmissionService.Reconnect
    -> Admission(Reconnect, AppliedCheckpointStore, LiveNativeRebind)
    -> ClientRestorePlanFactory.CreateReconnect
    -> ClientSessionRuntimeFactory.Create
    -> ClientAppliedCheckpointStore.Read(exact identity)
    -> ClientRestorePlanExecutor.Execute
    -> ClientRestorePlanExecutor.ValidateForPlan
    -> native-world rebind proof
    -> ClientSessionRuntimeFactory.CreateLiveRebind
    -> ClientTailReplayer
    -> Ready proof
```

`ProductionClientCheckpointStoreOwner` 只拥有 client applied checkpoint 的 concrete store；它不
拥有 native save、canonical snapshot artifact、host peer lease 或完整存档。store 的 commit 必须
是 staging -> flush -> decode/re-encode validation -> atomic replace -> recoverable previous
backup；read 必须验证 peer、generation、snapshot、registry fingerprints、prefix commitment、
bytes digest、revision 和 tail commitment。当前仓库没有真实 native-world rebind port，故
`Reconnect + AppliedCheckpointStore + LiveNativeRebind` 在 materialization 边界 terminal，不能
用第二次 `StartNativeLoad` 冒充成功。

### 18.17.6 当前源码 caller 事实与实现顺序

| 设计类 | 当前源码事实 | 下一步实现要求 |
| --- | --- | --- |
| `ProductionGenerationProviderRequirements` | 已有 immutable 8 项 blocker registry；唯一性和 root-blocker 闭合由静态初始化验证 | 保持 blocker registry；只在真实 provider owner 完成后解除 root gate |
| `ProductionGenerationRootComposition` | 已按 requirement registry 生成 unique blocker；operational assembly 存在时返回空 blocker | 不允许在此处创建 provider 或 fallback；最终只消费 root evidence |
| `ProductionGenerationAssemblyProviderBinding` | 可由完整 `ProductionGenerationAssemblyProviders` 构造 coordinator/lifecycle bridge | 必须由唯一 topology caller 传入完整 typed owners，失败不得 partial bind |
| `ProductionGenerationSimulationFactory` | 真实类型存在；fresh/client factory 内部可创建 generation simulation | 先补真实 tick/plan/random owner，再接入 root；不得用 default plan |
| `FreshHostGenesisBootstrapExecutor` | 真实执行 J0/J1/J2、artifact capture 和 seed | 只能消费 exact host-bootstrap completion 与 typed control slot |
| `ProductionSessionControlFactory` | 真实构造 session session control 所需 transport/handshake/activation | 只能由 assembly coordinator 在 generation facts 完整后调用 |
| `ProductionClientSnapshotActivationFactory` | Fresh snapshot activation 具备 typed world-load fence；Reconnect live rebind 明确 terminal | 不得伪造 rebind；缺 native port 时保持 terminal |
| `ClientAppliedCheckpointStore` | contract、coordinator commit seam、concrete owner 和 client restore executor 的 Read caller 已存在；Reconnect 仍在无 native rebind port 时 terminal | 继续保持 concrete owner、CAS、staging/backup 和 exact read；不能复用 host lease/snapshot |
| `NativeLayoutProductionSession` | producer/session 类型存在，但真实 Native registration ingress 尚未被证明接入 | 仅允许三类 closed target 通过 typed `Observe*` 进入 transaction |

实现顺序固定为：

1. 先完成真实 native plan/layout witness 和 generation state owner；
2. 再构造 fresh genesis、control-input、client-start 的 typed provider bundle；
3. 用 `ProductionGenerationProviderComposer` 一次性闭合 11 个 provider；
4. 由 `GenerationAssemblyCoordinator` 完成 Fresh Stage A/B 和 client one-stage；
5. 再接 socket delivery/apply、reconnect tail 和真实 native-world rebind；
6. 最后才进行双机 LAN、完整存档、Steam、Release UI、Workshop 和 candidate freeze。

任何一步缺少真实游戏接口或 owner witness，都维持 `PARTIAL / NO-GO`，不增加兼容构造器、
default/no-op provider、reflection scan、日志猜测或旧文本命令。

### 18.17.7 本冻结文档的验收边界

本节只冻结类设计、ownership、依赖方向、状态和阻塞条件。它不宣称：

- `ProductionProcessTopology.Install` 已经能在真实 ONI 中发布一个 operational generation；
- 所有实体构造、方法、字段、delegate、RNG 和副作用已经进入统一 scheduled command/tick；
- client reconnect 已完成 native-world rebind、tail catch-up 或双端 hash parity；
- Release DLL、Workshop stage 或 candidate hash 已完成最终字节审计；
- LAN、Steam、完整存档、Release UI 或 Workshop 已取得 GO。

文档冻结后的源码实现必须以此节为接口清单；若真实代码无法满足某个 constructor 或调用边界，
应修改本节并重新审计全链路，不能在代码中加一个局部特例掩盖不一致。

### 18.17.8 本批源码迁移与证据状态

本批只闭合一个真实可达的边界：`logical peer`、`trusted transport sender`、lease binding 和
handshake Pending 状态必须在 admission reservation、admission publication、实际 carrier send
以及客户端同步回调之间保持同一不变量。实现落在：

- `SessionAdmissionService`：Fresh 与 Reconnect material 都拒绝 peer 与 binding sender 不一致；Reconnect 在 reserve 前还必须匹配旧 lease binding 和 credential lineage。
- `HostPeerAuthorityLeaseLedger`：Persisted attach、Reconnect reserve/commit 和 `HasExactBinding` 统一二次校验 peer↔sender、generation 严格递增和 lineage rotation。
- `NetworkHostSessionControlTransportPort`、`SessionControlIngress`：解码、carrier resolve、wire send 和 host promotion 前拒绝错 peer admission。
- `ClientHandshakeDriver`：先线性化为 `HelloPending`/`ReconnectPending`；只有 transport 仍保持对应 Pending 时，失败或异常才回滚为 `Unbound`，同步 admission 已安装时不覆盖其状态。

独立 Headless 契约位于 `ReadyClaimSendLinearizationContractTests`，覆盖 claim 验证顺序、
reserve 前的 lineage 检查、send-before-promotion、以及客户端 pending state 线性化。该批没有
解除 `ProductionGenerationRootComposition` 的 native plan/provider blocker，也没有把没有真实
Native rebind witness 的路径伪装成成功。

本批证据：production Debug/Release build 均为 0 errors；Headless build 为 0 warnings/0 errors；
claim/send、authority receipt、admission/restore、generation transport 四个精确/相邻契约均 PASS；
该 claim/send 批次当时的完整离线 Headless 实际为 `98/112`，14 个失败属于现有删除后的旧 source/catalog/metadata/restore
契约缺口，未被本批弱化或隐藏。双机 LAN、完整存档、Steam、最终 Release DLL 字节、Workshop、
candidate hash 和真实 native-world rebind 仍是 NO-GO 门禁。
