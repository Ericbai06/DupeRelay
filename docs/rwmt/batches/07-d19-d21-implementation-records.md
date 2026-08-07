# 18.12-18.15 D19-D21 实现与分层验证记录（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18. 类设计冻结：client apply checkpoint 与恢复](../batches/06-client-apply-checkpoint.md) · 下一册：[18.16 D22 类设计冻结：session Admission Mode 与 Client Restore Plan](../batches/08-p13-admission-and-client-restore-plan.md)

### 18.12 D19 实现与验证记录（2026-08-01）

D19 已完成一批 session/rebind checkpoint 源码迁移，但只完成了本节设计中
明确允许的 native world 仍在内存时的边界，未完成 cold-start/restart artifact。
实际接入的 production owner graph 为：

```text
ClientSessionRuntimeFactory
  -> one ClientSessionStateGate
  -> JournalReceiveCursor / AuthorityFrameReceiver
  -> ClientJournalCheckpointSource
  -> SimulationApplyCursor
  -> ClientAppliedCheckpointCoordinator
  -> ClientSimulatorEngine / ClientCommandPlane / ClientTailReplayer
```

实际 apply 线性化顺序已经落在
`ClientAppliedCheckpointCoordinator.ApplyMatchedTick`：

```text
PrepareCandidate
  -> CaptureAfter(exact canonical envelope bytes)
  -> IClientAppliedCheckpointStore.Commit
  -> CommitCandidate
  -> PendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

store 异常、拒绝、空结果或不完全相等的 `AlreadyCommitted` 都以
`CheckpointPersistenceFailed` freeze；不会在 durable commit 前推进 receipt、pending
ledger 或 command buffer。`AuthorityFrameReceiver`、receive plane、apply、restore 和 tail
replay 现在共享同一个 `ClientSessionStateGate`，不再各自拥有 receive/apply 线性化锁。

本批新增或接线的主要 production 文件为：

- `Multiplayer/Common/Persistence/ClientAppliedCheckpoint.cs`；
- `Client/Syncing/ClientSessionStateGate.cs`、`ClientJournalCheckpointSource.cs`、
  `ClientAppliedCheckpointCoordinator.cs`、`SimulationApplyCursor.cs`、
  `JournalReceiveCursor.cs`、`AuthorityFrameReceiver.cs`、`ClientSimulatorEngine.cs`；
- `Client/ClientCommandPlane.cs`、`ClientSessionFactory.cs`、`ClientSessionSlot.cs`；
- `Client/Joining/ClientTailReplayer.cs`；
- `Integration/Transport/ProductionSessionFactory.cs`。

这批仍保留两个明确边界，不能写成已完成：

1. `ClientSimulationStart` 和 `AuthenticatedClientSessionProjection` 仍以
   `InitialReceipt`、`InitialJournalCommitment`、`TailReplayTarget` 三个 admission 输入
   传递；它们尚未整体收敛为一个 `InitialCheckpoint` value object，因此 18.8 的最终输入
   形状仍是下一批迁移项。
2. `IClientAppliedCheckpointStore` 已成为必填 typed injection，并由 session root 透传，
   但本批没有伪造 concrete/no-op store；staging、checksum、可恢复 backup、原子替换的
   durable writer 仍未被 `ProductionPersistentRootComposition` 构造。故本批不能声称
   “client checkpoint 已 durable 落盘”，只能声称 apply 前沿已经以明确 store contract
   和 fail-closed 顺序隔离出来。

独立 `client-applied-checkpoint-contract-red`、相邻 tick/journal/snapshot-tail/authority/
generation/entity contracts 均通过；mod Debug/Release 与 Headless Debug/Release 编译通过。
Release fixture、AgentBridge isolation、Workshop transaction contract 通过。默认 Headless
全套仍有退休文件、旧 catalog、旧 immigrant 和 root-resolver 失败；直接 Release DLL Cecil
audit 因缺少外部 `Assembly-CSharp-firstpass` resolver 未验证。没有双机 LAN、真实 reconnect
追赶、完整存档、两端 hash parity、Steam、Release UI、Workshop stage 或 candidate freeze
证据。当前状态保持 `PARTIAL / NO-GO`。

分层验证证据：
`.omo/evidence/client-applied-checkpoint-d19-layered-validation-20260801.md`；生产静态证据：
`.omo/evidence/client-applied-checkpoint-d19-20260801/static-validation.md`。

### 18.13 D20 类边界冻结：单一 session 输入与 durable store（2026-08-01）

D20 只收敛已经由真实调用链证明的两个源码断点，不把孤立 API 当成重连完成：

```text
session admission
  -> AuthenticatedClientSessionProjection
  -> ClientSimulationStart
       InitialCheckpoint = applied receipt + initial receive commitment
       TailReplayTarget  = admission 的独立 transient stop frontier
  -> ClientSessionRuntimeFactory
       one gate / one receiver / one cursor / one executor / one coordinator
```

`TailReplayTarget` 不能塞入 durable checkpoint。它属于本次 admission 的 immutable replay
边界；checkpoint 只保存当前 applied frontier、当前 received frontier 和两者之间的 exact
canonical envelope bytes。Fresh admission 的 `InitialCheckpoint` 是 revision `0`、空 tail，
由同一个 projection owner 根据 snapshot manifest、logical peer、generation、registry
fingerprints 和 snapshot prefix 一次构造。factory 不再从三份独立 getter 重新拼 checkpoint。

D20 的 Common persistence codec 只负责编码/解码结构化值和 exact bytes，不能引用 Client decoder、
Unity、Harmony 或 transport。production store 负责：

```text
encode -> unique staging -> Flush(true) -> decode/digest/identity/revision verify
       -> current/previous recoverable atomic replacement
```

`Read` 只接受 identity、generation、revision、完整 bytes digest 全部一致的 current 或 previous；
`Commit` 使用 expected-revision CAS；`AlreadyCommitted` 只有 exact checkpoint 才可继续；
`Clear(identity)` 的 generation 由 identity 自身绑定，不能清理另一代。此 store 只覆盖 native
world 仍在内存时的 session/rebind checkpoint，不替代 `ClientCanonicalRecoveryArtifactStore`
或 `SealedArtifactLifecycle` 的 cold-start/native save artifact。

静态审计已经确认当前真实 production 调用链仍没有 `IClientAppliedCheckpointStore.Read` 或
`ClientAppliedCheckpointCoordinator.Restore` caller，session admission wire 也没有 Fresh/Reconnect
mode；当前 reconnect 仍无条件走 native snapshot load。因此 D20 实现即使完成 codec/store 和
单一输入，也只能把这些边界实现为可注入、可审计的 typed owner，不能宣称 live reconnect、
完整存档、进程重启恢复或 deterministic native snapshot parity 已完成。下一批若要闭合重连，
必须新增显式 admission mode、唯一 root restore plan、live-native 与 cold-start 分流，并让
同一个 store 的 `Read` 在该边界发生；不得用 lease revision、日志或缺失值猜模式。

D20 的验收顺序固定为：

1. 编译 production Debug/Release 与 Headless Debug/Release；
2. `client-checkpoint-store-contract-red` 精确契约；
3. 相邻 tick/journal/snapshot-tail/authority contract；
4. 默认 Headless 离线全套，逐条记录既有失败；
5. Release fixture、Release source/binary marker、AgentBridge isolation、Workshop
   transaction；
6. 只有在 root caller、真实双机 LAN/reconnect、完整存档、两端 hash、Steam、Release UI 和
   Workshop stage 全部取得证据后，才允许把状态从 `PARTIAL / NO-GO` 改为 GO。

### 18.14 D20 实现与分层验证记录（2026-08-01）

D20 已把单一 session 输入和 production-safe checkpoint store 写入源码，但没有伪造尚不存在
的 reconnect caller。当前实现链为：

```text
AuthenticatedClientSessionProjectionMaterializer
  -> ClientAppliedCheckpoint (fresh revision 0, exact empty tail)
  -> AuthenticatedClientSessionProjection.InitialCheckpoint
  -> ClientSimulationStart.InitialCheckpoint + TailReplayTarget
  -> ClientSessionRuntimeFactory
       -> ClientCheckpointRestoreValidator
       -> SimulationApplyCursor / JournalReceiveCursor
       -> ClientAppliedCheckpointCoordinator

ClientAppliedCheckpointCodec
  -> strict binary body + protocol/schema + field digests + trailing SHA-256
ProductionClientAppliedCheckpointStore
  -> expected-revision CAS
  -> staging Flush(true) + decode/exact verification
  -> current/previous atomic replacement and fail-closed reads
```

实际修改的 production owner 为：

- `Client/ClientSessionFactory.cs`：删除 `InitialReceipt`/`InitialJournalCommitment` split，改为
  `InitialCheckpoint` 与独立 `TailReplayTarget`；factory 从 checkpoint 初始化 apply/receive
  cursor，并调用 validator。
- `Client/Session/AuthenticatedClientSessionProjection.cs`：只保留 `InitialCheckpoint` 与
  target；fresh snapshot 校验要求 checkpoint 与 snapshot cut exact 相等。
- `Client/Joining/ClientCheckpointRestoreValidator.cs`：集中校验 generation、snapshot id、
  proposal/execution registry fingerprints、snapshot commitment、peer/receipt/frontier 和
  target extension。
- `Common/Persistence/ClientAppliedCheckpointCodec.cs`：纯 Common/BCL 编解码，拒绝版本、长度、
  checksum、字段 digest、trailing bytes 错误。
- `Integration/Runtime/ProductionClientAppliedCheckpointStore.cs`：显式路径注入，current/
  previous/staging 分离，CAS、`Flush(true)`、重新 decode/exact 比对和 `File.Replace`；不引用
  DebugTools、AgentBridge、Unity static 或 Headless writer。
- `Integration/Transport/ProductionSessionFactory.cs` 与
  `Integration/Runtime/ProductionGenerationControlInputProviders.cs`：将唯一 checkpoint 输入
  沿真实 materializer/projection/control-input 调用链传递。

独立测试 agent 新增 `client-checkpoint-store-contract-red`，并迁移相邻 generation-publication、
snapshot-tail、session-owner、tick contract 的 stale split 断言；所有这些 route 串行通过。Headless
测试项目没有引用 production assembly，因此 codec/store route 是 source-backed contract，不能
解释为文件系统 runtime durability 证明。

D20 的硬边界没有改变：只读审计仍证明 `IClientAppliedCheckpointStore.Read` 和
`ClientAppliedCheckpointCoordinator.Restore` 没有 production caller；session wire 没有显式
Fresh/Reconnect mode；当前 reconnect 仍无条件走 `StartNativeLoad()`。因此本批可以声称
“单一 checkpoint 输入、typed validator、可注入 durable store contract/实现和静态 Release-safe
边界已落地”，不能声称 live reconnect、完整存档、进程重启恢复、native deterministic snapshot
parity、双机 LAN、Steam、Release UI 或 Workshop GO。

分层证据：

- mod Debug/Release build：0 errors；既有程序集版本冲突 warnings 保留。
- Headless Debug build：0 warnings、0 errors；
  `client-checkpoint-store-contract-red`、`client-applied-checkpoint-contract-red`、
  `generation-publication-input-contract-red`、`client-snapshot-tail-contract-red`、
  `client-session-owner-closure-contract-red`、`tick-contract-red` 串行通过。
- 默认 Headless 全套、直接 Release Cecil audit、真实 LAN/reconnect、完整存档、两端 hash、Steam、
Release UI、Workshop stage 和 candidate freeze 未在 D20 重新验证，状态仍为 `PARTIAL / NO-GO`。

### 18.15 D21 EntityLifecycleCommand 实现与分层验证记录（2026-08-01）

D21 完成了第 17.9 节冻结的实体生命周期 command/data-plane 迁移。生产调用链现在是：

```text
NativeProductionNativeRuntime
  -> one EntityMaterializerRegistry
  -> NativeWorld/NativeTools native family routes
  -> EntityLifecycleExecutionCatalog
       -> frozen SyncRegistry registration
       -> EntityLifecycleCommandCodec
       -> exact EntityLifecycleTargetResolver
       -> NativeMutationCommandExecutor
       -> EntityMaterializerRegistry.Execute
```

本批 production 文件为：

- `Multiplayer/GameBridge/Entity/EntityLifecycleCommandCodec.cs`：schema 1 的有界 binary codec，
  固定字段顺序、enum/identity constructor 校验、最大 65536 bytes 和 trailing bytes 拒绝。
- `Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs`：typed target、resolver、
  executor、contract id、descriptor payload decoder 和 `SyncRegistration<EntityLifecycleCommand,
  EntityLifecycleTarget>`。
- `Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs`：保持 native route 与显式
  `IEntityMaterializer` 扩展分离，在所有 route 完成后由 lifecycle catalog 注册 GenericPrefab、
  ElementResource、Building 的 registry-owned lifecycle materializer。
- `Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs`：Native tools source
  持有 lifecycle execution catalog，并在同一个 frozen builder 中先注册 lifecycle command 再注册
  tools executions。

`Create` 已经有 GenericPrefab、ElementResource、Building 的显式 descriptor/native materializer
路径；`ApplyState`、`BindExisting`、`Tombstone`、Creature incubation 的完整 lifecycle command
路径以及 Minion native adapter仍未存在，相关 operation 会 terminal fail-closed。现有
`BuildCommit` 继续拥有 `CommandScope.Building`；D21 的 `CommandKind.EntityLifecycle` 只有一条
`CommandScope.Entity` registration，building family 若通过该命令出现，必须使用 entity target
精确表达相同 identity，不能混用两个 scope。

独立测试 agent 新增 `ONI_Together.HeadlessTests/EntityLifecycleCommandContractTests.cs`，并在
`Program.cs` 添加 `entity-lifecycle-command-contract-red` route。该契约覆盖 codec schema/size/
trailing/enum 边界、frozen registration、exact identity/native handle、Minion 拒绝、registry-owned
executor 以及 Activator/reflection/default/no-op/fallback 禁止项。精确 route 通过：

```text
entity-lifecycle-command-contract-red                  PASS
entity-materializer-registry-contract-red              PASS
tick-contract-red                                       PASS
journal-contract-red                                    PASS
client-snapshot-tail-contract-red                       PASS
client-session-owner-closure-contract-red               PASS
client-applied-checkpoint-contract-red                  PASS
client-checkpoint-store-contract-red                    PASS
generation-publication-input-contract-red               PASS
authority-delivery-receipt-contract-red                 PASS
generation-assembly-contract-red                        PASS
generation-command-plane-transport-contract-red        PASS
generation-provider-closure-contract-red                PASS
native-native-producer-runtime-ingress-contract-red         PASS
```

其中 `world-entity-execution-lifecycle-contract-red` 仍失败于既有 stale assertion：测试期待
`ClientSimulatorEngine` 直接调用 `_applyCursor.Advance(matched)`，当前 D19/D20 已经由
`_checkpointCoordinator.ApplyMatchedTick(matched)` 接管该边界；本批没有删除或放宽这个断言。

本批一次性分层验证结果：

- mod Debug/Release build：均 `0 error`；保留既有 assembly version conflict warnings，Debug 保留
  `DebugConsole.scrollPos` unused warning。
- Headless Debug/Release build：均 `0 warning / 0 error`。
- 默认 Headless 全套：`96/110 passed`。剩余失败来自缺失 Minion initializer、旧 immigrant
  RNG/reshuffle、deterministic/catalog/root-resolver、Debug UnitTest metadata、build-authority
  `CurrentContext` 旧断言，以及上面的 world/entity stale assertion；没有为本批降低断言。
- Release fixture：`10/10`；AgentBridge isolation：`7/7`；Workshop transaction：`8/8`。
- D21 production 文件 `git diff --check` 无输出；静态扫描未发现 AgentBridge、AgentControl、
  AgentJoin、DebugTools、System.Reflection、Activator、NoOp、Fallback 或 `.Invoke(`。

直接对最终 Release merged DLL 的 Cecil audit 仍受本地缺少外部
`Assembly-CSharp-firstpass` resolver 阻塞；没有真实双机 LAN、重连追赶、完整存档、两端 hash
parity、Steam、Release UI、Workshop stage 或 candidate freeze 证据。D21 状态保持
`PARTIAL / NO-GO`，没有 commit、push、部署或 Workshop 上传。
