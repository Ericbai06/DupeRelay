# 18.16 D22 类设计冻结：session Admission Mode 与 Client Restore Plan

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.12-18.15 D19-D21 实现与分层验证记录（2026-08-01）](../batches/07-d19-d21-implementation-records.md) · 下一册：[18.17 当前源码基线的类设计冻结（implementation contract）](../batches/09-source-baseline-implementation-contract.md)

### 18.16 D22 类设计冻结：session Admission Mode 与 Client Restore Plan（源码迁移已落地）

这次已经按冻结设计迁移生产 C#。只读调用链确认 Fresh 与 Reconnect 在 host 入口处分开，
此前两条路径收敛成同一个无 mode 的 `ClientAdmission`，客户端最终都进入
`AuthenticatedClientSessionProjection.CreateStart` 和 `ClientSessionRuntime.StartNativeLoad()`。
当前源码已经把 admission mode、restore descriptor、checkpoint read/validation 和 cold/live
execution dispatch 接入这条调用链；live-native rebind 仍在没有真实 native port 时 fail closed。

当前真实链路是：

```text
TryStartHello / TryStartReconnect
  -> SessionAdmissionService.Admit / Reconnect
  -> CreateAdmission(material, authority, token)
  -> ClientAdmission (Mode + RestoreDescriptor)
  -> ClientAdmissionCodec
  -> ClientHandshakeDriver.TryAcceptAdmission
  -> AuthenticatedClientSessionProjectionMaterializer
  -> AuthenticatedClientSessionProjection.CreateStart
  -> ClientSessionRuntimeFactory.Create
  -> ClientSessionRuntime.StartNativeLoad
```

`CanonicalCutCoordinator.RestorePlan` 属于 host cut 恢复状态，描述 cut identity、frozen peers 和
capture request。客户端计划不能复用它。客户端计划必须绑定 peer、generation、snapshot manifest、
lease revision、credential lineage、checkpoint identity、tail target 和 native world 路径。

#### 18.16.1 Common/Session 的 wire 类

Common 只保存不可变协议值和编解码，不引用 Unity、Harmony、native handle 或 transport implementation。
当前 admission 协议固定为 `SessionControlProtocol.CurrentSchemaVersion = 3`；schema 2
不按兼容分支解码，双方 schema 不一致直接拒绝。

```text
AdmissionMode
  Fresh = 1
  Reconnect = 2

ClientRestoreSourceKind
  AdmissionSnapshot = 1
  AppliedCheckpointStore = 2

ClientRestoreExecutionKind
  ColdNativeSnapshot = 1
  LiveNativeRebind = 2

ClientRestoreDescriptor
  Mode
  SourceKind
  ExecutionKind
  ExpectedCheckpointIdentity
  TailReplayTarget
  ReconnectCredentialLineage (仅 Reconnect 有值)

ClientAdmission
  现有 peer / generation / lease / ready / snapshot / receipt / prefix / tail 字段
  + Mode
  + RestoreDescriptor
```

`ClientRestoreDescriptor` 是 admission 的 wire 语义，不能从 pending handshake 状态、旧 lease、
缺失文件或日志推断。构造器必须验证下列矩阵：

| Mode | SourceKind | ExecutionKind | 允许的状态 |
| --- | --- | --- | --- |
| Fresh | AdmissionSnapshot | ColdNativeSnapshot | 初次 admission；checkpoint revision 必须为 0，pending tail 必须为空，并且 receipt 必须精确等于 snapshot cut |
| Reconnect | AppliedCheckpointStore | LiveNativeRebind | 同一 generation 的 native world 仍可证明；从 durable checkpoint 初始化 apply frontier，不启动第二个 snapshot load |
| Reconnect | AdmissionSnapshot | ColdNativeSnapshot | 明确选择冷启动；checkpoint 必须重新与 admission snapshot cut 精确相等 |
| Fresh | AppliedCheckpointStore | 任意 | terminal 拒绝 |
| 任意 | AppliedCheckpointStore | ColdNativeSnapshot | terminal 拒绝；session checkpoint 不能充当 native snapshot |
| 任意 | AdmissionSnapshot | LiveNativeRebind | terminal 拒绝；缺少 live-native identity proof |

`ClientAdmission` 构造器要把 descriptor 的 peer、generation、lease revision、manifest fingerprint、
initial prefix 和 tail target 与既有字段逐项对齐。Reconnect lineage 只允许在 `Mode == Reconnect`
时出现，Fresh 带 lineage 直接拒绝。`ClientAdmissionCodec` 按固定字段顺序写入 mode、source、
execution、checkpoint identity、tail target 和 lineage；长度、enum、generation、digest、trailing
bytes 任一失败都 terminal。`SessionControlIngress` 和 host/client transport 不增加第二套 admission
消息。

#### 18.16.2 Host/Joining 的显式构造

`SessionAdmissionService` 仍保留 `Admit(ClientHello, ...)` 与 `Reconnect(ClientReconnect, ...)`
两个入口，区别进入 `CreateAdmission` 时必须显式传入 mode：

```text
Admit
  -> ValidateHello
  -> TryIssueInitial
  -> AttachInitial
  -> CreateAdmission(Fresh, ...)

Reconnect
  -> ValidateReconnectRequest
  -> ReserveReconnect
  -> TryIssueReconnect
  -> ReconnectReserved
  -> CreateAdmission(Reconnect, ...)
```

`CreateAdmission` 不读取旧 lease 来猜 mode，也不把 `ReconnectCredentialLineage` 从缺失值补出来。
Reconnect descriptor 的 lineage、replacement lease revision、applied receipt、tail accepted cursor
必须和 reservation 的 immutable material exact match；任何一个字段不同都拒绝并回滚 reservation。

`ClientHandshakeDriver` 需要增加 pending-state 与 admission-mode 的交叉校验：

```text
HelloPending     -> 只接受 Fresh
ReconnectPending -> 只接受 Reconnect
其他状态        -> Terminal
```

这个检查发生在 projection materializer 前。materializer、trusted host binding、promotion 任一失败
仍沿用现有 Terminal 语义。

#### 18.16.3 Client/Session 与 Client/Joining 的运行时类

wire descriptor 到达客户端后，由唯一的 plan factory 生成运行时 `ClientRestorePlan`。它不能复制
registry、executor、state-hash port 或 checkpoint store；这些 owner 继续由既有
`ClientSessionRuntimeFactory` 注入。

```text
ClientRestorePlan
  Admission
  AdmissionMode
  SourceKind
  ExecutionKind
  ExpectedCheckpointIdentity
  InitialCheckpoint (仅 FreshSnapshot 直接提供；Reconnect 从 store 读取)
  TailReplayTarget
  ReconnectCredentialLineage (仅 Reconnect)
  Snapshot (用于 epoch identity validation)

IClientRestorePlanFactory
  CreateFresh(admission, snapshot)
  CreateReconnect(admission, snapshot, nativeWorldProof)

ClientRestorePlanExecutor
  Read exact checkpoint when SourceKind == AppliedCheckpointStore
  Validate checkpoint identity / epoch / registry / receipt / tail
  Construct one ClientSessionRuntime for the selected execution path
  Continue tail replay and Ready proof through the same receiver/executor
```

`ClientRestorePlanExecutor` 的执行顺序是一个线性化事务：

```text
plan admission
  -> exact Read(identity)                 # 仅 durable checkpoint path
  -> ClientCheckpointRestoreValidator
  -> construct cursors/coordinator from the selected checkpoint
  -> native path proof
       ColdNativeSnapshot: BeginSnapshot once
       LiveNativeRebind: bind existing native world, never BeginSnapshot
  -> ClientTailReplayer.BeginReplay
  -> Ready proof
```

这里必须区分两个容易混淆的接口：

1. `ClientAppliedCheckpointCoordinator.Restore` 当前要求 live apply receipt 与 checkpoint receipt
   相等，它只适合在同一 native world 上恢复 exact pending journal tail。它不能把一个比当前
   `SimulationApplyCursor` 更靠后的 durable checkpoint 事后塞进 fresh runtime。
2. Reconnect 的 durable checkpoint 若已经推进到 snapshot cut 之后，必须在 runtime construction
   前成为 `SimulationApplyCursor`、`JournalReceiveCursor` 和 `ClientPendingJournalTail` 的初始值。
   `ClientSessionRuntimeFactory` 因此需要显式的 `CreateColdStart` 与 `CreateLiveRebind` 入口，
   或一个等价的 typed plan dispatch；不能调用现有 `Create` 后再用 `Restore` 伪造重连恢复。

`AuthenticatedClientSessionProjection` 也要按 plan 分叉验证：

- `CreateStart` 验证 snapshot cut 与 revision-0 empty-tail checkpoint exact match；
- `CreateReconnectRebindStart` 验证 native world proof、generation、registry fingerprint、lease
  lineage 和 persisted checkpoint，不要求 checkpoint 等于 snapshot cut；
- `CreateStart` 不再接收无法表达路径的三份独立 getter，最终只接收一个 `ClientRestorePlan`。

#### 18.16.4 Client/Syncing 的持久化与失败边界

`ClientSessionStateGate` 仍是 receive、apply、checkpoint read、restore、tail replay 的唯一线性化
边界。`ClientAppliedCheckpointCoordinator.ApplyMatchedTick` 的事务保持不变：

```text
PrepareCandidate
  -> CaptureAfter(exact envelope bytes)
  -> Store.Commit(expectedRevision, checkpoint)
  -> CommitCandidate
  -> PendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

Reconnect path 新增的读恢复必须满足：

- `Read` 只接受 peer、generation、snapshot id、proposal/execution registry fingerprint、prefix
  commitment 和 bytes digest 全部 exact 的 current/previous 文件；
- store 读到的 revision 可以领先 admission snapshot cut，但必须通过 `ClientCheckpointRestoreValidator`
  和 native world proof；
- `Clear(identity)` 只在 generation rotation、reconnect terminal failure 或确认的 session close
  事务中执行；它不清除 `ClientSnapshotActivation.ClearExact` 所管理的 world-load router；
- 任意 read、decode、identity、native rebind、tail replay 或 Ready proof 失败都进入 terminal/freeze，
  不回退到 snapshot、旧命令文本或默认 state。

#### 18.16.5 Integration/Runtime 的 production root owner

当前 `ProductionClientAppliedCheckpointStore` 有完整 constructor 和 staging/atomic replacement
实现；本批已在唯一 root owner 中接入这个 caller：

```text
MultiplayerMod.OnLoad
  -> ProductionProcessTopology.CreateConfiguration
  -> ProductionPersistentRootComposition.PrepareOwners
       -> ProductionClientCheckpointStoreOwner
            -> one ProductionClientAppliedCheckpointStore
  -> ClientSessionPorts.CheckpointStore
  -> ProductionSessionFactory
  -> ClientSessionRuntimeFactory
```

`ProductionClientCheckpointStoreOwner` 的接口只有一个稳定的 `IClientAppliedCheckpointStore Store`
输出；它在 root lifetime 内持有 install-scoped path 和 Common codec，
以及 immutable identity policy。它不能创建 default/no-op store，不能从 session 名字拼路径，不能复用 host lease ledger，
不能把 checkpoint 文件当作 native save。

`ProductionGenerationRootComposition` 当前仍缺少 simulation factory、command-plane factory、genesis
executor、fresh-host origins、fresh-host control inputs、client-session start、client control inputs
以及 native layout provider。任何 blocker 未完成时，`ProductionProcessTopology.Install` 继续
terminal fail-closed。`IClientCanonicalRecoveryArtifactStore`、native save、deterministic snapshot
和完整存档另属 recovery-artifact owner；它们尚未有源码接口、constructor 或 caller，本设计不把
checkpoint store 改名代替。

#### 18.16.6 目录与文件所有权

实现时按 RWMT 的职责分层维持 owner：

```text
Multiplayer/Common/Session/
  AdmissionMode.cs / ClientRestoreDescriptor.cs
  SessionControlContracts.cs / SessionControlCodecs.cs

Multiplayer/Host/Joining/
  SessionAdmissionService.cs / SessionAdmissionContracts.cs

Multiplayer/Client/Session/
  AuthenticatedClientSessionProjection.cs / ClientRestorePlan.cs

Multiplayer/Client/Joining/
  ClientCheckpointRestoreValidator.cs / ClientRestorePlanExecutor.cs

Multiplayer/Client/Syncing/
  ClientAppliedCheckpointCoordinator.cs / ClientSessionStateGate.cs

Multiplayer/Integration/Transport/
  ClientHandshakeDriver.cs / ProductionSessionFactory.cs

Multiplayer/Integration/Runtime/
  ProductionClientCheckpointStoreOwner.cs / ProductionPersistentRootComposition.cs
```

`Common` 不依赖 `Client`、`Host`、Unity 或 native；`Host/Joining` 只负责 authority admission 和
lease reservation；`Client/Session` 只负责 authenticated projection 和 plan materialization；
`Client/Joining` 只负责 checkpoint/native proof 验证与恢复编排；`Integration/Runtime` 只负责 production
owner construction。任何跨层调用必须经过上述 typed seam，不能把逻辑重新堆进
`ReadyManager`、`ReliableSyncBacklog` 或一个新的聚合巨型文件。

#### 18.16.7 精确测试设计与 GO/NO-GO

源码实现前先冻结以下独立契约名和 ownership，测试 agent 与 production agent 分开：

| 契约 | 验证内容 | 证据边界 |
| --- | --- | --- |
| `p13-admission-mode-restore-plan-contract-red` | schema 3、mode/descriptor matrix、pending state 交叉校验、Fresh/Reconnect explicit construction | source-backed contract，不等于双机 handshake |
| `client-restore-plan-contract-red` | Read→Validate→construct cursor→native path→tail→Ready 顺序；禁止 fresh `Restore` 冒充 advanced checkpoint bootstrap | source-backed contract，不等于 native world proof |
| `client-checkpoint-root-owner-contract-red` | 唯一 concrete store owner、path injection、无 default/no-op、`ClientSessionPorts` 注入 | root composition contract，不等于文件系统重连 |
| `client-applied-checkpoint-contract-red` | codec、CAS、atomic replacement、identity/revision fail-closed | source-backed contract，仍需真实文件/runtime |

分层验收顺序保持：编译 → 精确契约 → 相邻顺序回归 → 默认 Headless 全套 → Release fixture/静态
隔离 → 小存档双机 → 完整存档 → Steam → Release UI → Workshop。未取得双机 LAN/reconnect、两端
state hash、完整存档、Steam、Release UI、Workshop 和唯一候选 hash 证据前，状态固定为
`PARTIAL / NO-GO`。

本节是 D22 的设计冻结与源码迁移记录。源码和离线证据已经确认：session wire schema 已升级到 3，
Fresh/Reconnect mode 已进入 admission 与 handshake，durable checkpoint read/validation 已由
`ClientRestorePlanExecutor` 和 `CreateReconnectRebindStart` 接入，production root 已构造唯一
`ProductionClientCheckpointStoreOwner` 并沿 `ClientSessionPorts` 注入。`ClientAppliedCheckpointCoordinator.Restore`
仍保持同一 live frontier 的 exact-receipt 语义，没有被用来冒充 advanced checkpoint bootstrap。

当前源码验证结果：production Debug/Release 均编译成功，Headless Debug/Release 编译和 D22
admission/restore 契约均通过；保留既有 reference-conflict warnings。默认 Headless 全套本轮实际执行
为 `97/111 passed`，剩余 14 项是既有/仓库级失败：已删除 Minion initializer 与 DeterministicSimulation
源文件契约、旧 immigrant RNG/reshuffle、world baseline root、实际 ONI catalog/status、Debug UnitTest
metadata、build-authority `CurrentContext` 和旧 world/entity lifecycle assertion。由于仓库没有真实 native-world rebind port，
`Reconnect + AppliedCheckpointStore + LiveNativeRebind` 在 client runtime 与 materialization 边界终止，
不会启动第二次 snapshot load，也不会伪造成功。真实双机 LAN、重连追赶、两端 state hash、完整存档、
Steam、Release UI、Workshop 和唯一 candidate hash 仍未验证，整体状态固定为
`PARTIAL / NO-GO`。本批源码变化已使旧 candidate/hash 失效；未授权时不 commit、不 push、不部署、不上传 Workshop。

#### 18.16.8 本批源码落地清单

以下文件已按 Common/Host/Client/Integration ownership 落地：

```text
Multiplayer/Common/Session/AdmissionMode.cs
Multiplayer/Common/Session/ClientRestoreDescriptor.cs
Multiplayer/Common/Session/SessionControlContracts.cs
Multiplayer/Common/Session/SessionControlCodecs.cs
Multiplayer/Host/Joining/SessionAdmissionService.cs
Multiplayer/Integration/Transport/ClientHandshakeDriver.cs
Multiplayer/Integration/Transport/ProductionSessionFactory.cs
Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs
Multiplayer/Client/Session/ClientRestorePlan.cs
Multiplayer/Client/Joining/ClientCheckpointRestoreValidator.cs
Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs
Multiplayer/Client/ClientSessionFactory.cs
Multiplayer/Integration/Runtime/ProductionClientCheckpointStoreOwner.cs
Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs
Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs
Multiplayer/Integration/Runtime/SessionMaterializationSources.cs
Multiplayer/Integration/Runtime/ProductionClientSnapshotLoaderFactory.cs
```

测试入口是 `p13-admission-mode-restore-plan-contract-red`，并已接入默认 Headless 表；它验证
schema、descriptor matrix、pending mode cross-check、host explicit construction、Fresh revision-zero
checkpoint、executor ordering、runtime tail/Ready construction、Reconnect no-`StartNativeLoad` 和 root
唯一 store owner。这个测试是 source-backed contract，不等于 native world proof 或双机联机验收。
