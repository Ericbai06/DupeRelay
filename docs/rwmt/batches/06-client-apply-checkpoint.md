# 18. 类设计冻结：client apply checkpoint 与恢复

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[冻结：command execution、entity lifecycle 与 native materialization](../batches/05-command-execution-and-materialization.md) · 下一册：[18.12-18.15 D19-D21 实现与分层验证记录（2026-08-01）](../batches/07-d19-d21-implementation-records.md)

## 18. 类设计冻结：client apply checkpoint 与恢复

### 18.1 触发问题与真实边界

当前 client 数据面已经有两条真实但分离的前沿：

```text
AuthorityFrameReceiver
  -> JournalReceiveCursor.Commitment
  -> ScheduledCommandBuffer / control queue

ClientSimulatorEngine
  -> SimulationApplyCursor.Receipt
  -> ClientPendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

`ClientSimulatorEngine.ApplyMatch` 当前先让 `SimulationApplyCursor` 更新内存中的
`AppliedSimulationReceipt`，然后提交 pending tick 并删除已完成 command；`JournalReceiveCursor`
则独立保留 received commitment 与 accepted frame。`ClientSessionFactory` 仍分别接收
`InitialReceipt`、`InitialJournalCommitment` 和 `TailReplayTarget`。`AuthorityLeasePersistence`
保存的是 host peer lease seed，并不是 client apply 成功后的持久化 writer。当前只读调用链没有找到
client 在 apply 成功后把 receipt 和 receive frontier 写入持久化介质的 production caller。

因此下一批源码不能只给 `AppliedSimulationReceipt` 增加一个 getter，也不能把当前 receive
commitment 直接写入文件后丢掉其间已经接收的 canonical envelope。若 receive frontier 超过
applied receipt，却没有保存中间 envelope 和 scheduled command，重连后无法从该 frontier 重建
client 的 command window。正确的设计必须把“应用前沿、接收前沿、前沿之间的精确 bytes”视为同一
checkpoint 事务。

本节是下一批源码迁移前的类设计冻结，不表示这些新类已经存在，也不表示 client checkpoint、
真实 reconnect 或完整存档已经完成。ProviderComposer 没有 production caller 的 root blocker
仍然独立存在；本设计不通过 client checkpoint 伪造 generation assembly。

### 18.2 目录、所有权和禁止依赖

```text
Multiplayer/Common/Persistence/
  ClientAppliedCheckpoint.cs       # immutable checkpoint 值对象
  IClientAppliedCheckpointStore.cs # typed storage boundary

Multiplayer/Client/Syncing/
  ClientSessionStateGate.cs        # 一个 client generation 的线性化边界
  ClientJournalCheckpointSource.cs # JournalReceiveCursor 的 checkpoint 视图
  ClientAppliedCheckpointCoordinator.cs

Multiplayer/Client/
  ClientSessionFactory.cs           # 唯一 client construction root
  ClientSessionRuntime.cs           # 安装同一个 gate/coordinator

Multiplayer/Client/Joining/
  ClientCheckpointRestoreValidator.cs # reconnect/snapshot 输入校验
```

依赖方向固定为：

```text
Common/Persistence value + store contract
              ^
              |
Client/Syncing coordinator -- JournalReceiveCursor view
              ^
              |
ClientSessionRuntime / ClientSessionFactory
              ^
              |
Integration root / session reconnect admission
```

`Common/Persistence` 不引用 Unity、Harmony、`ClientSessionRuntime`、`ClientSimulatorEngine` 或
transport connection。`ClientAppliedCheckpointCoordinator` 不创建 `SyncRegistry`、
`LifecycleRegistry`、native handle 或新的 session；它只协调已有 generation 内的 apply cursor、
receive cursor 和一个 store。`ClientCheckpointRestoreValidator` 不接受旧 connection identity
替代 logical peer、generation、snapshot 和 registry fingerprint。

### 18.3 类职责与公共 seam

| 类/接口 | 唯一 owner | 公共 seam | 必须拒绝 |
| --- | --- | --- | --- |
| `ClientSessionStateGate` | `ClientSessionRuntime`，每个 generation 一个 | `EnterReceive`、`EnterApply`、`EnterRestore` | 同一 runtime 的 receive/apply/restore 并发交错；跨 generation 复用 gate |
| `ClientAppliedCheckpointIdentity` | Common/Persistence 值对象 | peer、canonical generation、snapshot id、proposal/execution registry fingerprint、snapshot commitment | 空 identity、generation 不一致、以 connection id 或 mutable capability 代替 logical identity |
| `ClientPendingJournalTail` | Common/Persistence 值对象 | `BaseCommitment`、`EndCommitment`、`ExactEnvelopeBytes` | 缺 envelope、bytes 被修改、base/end 不同 generation、bytes 重放后不能得到 end commitment |
| `ClientAppliedCheckpoint` | Common/Persistence immutable record | identity、`AppliedReceipt`、`ReceivedCommitment`、pending tail、monotonic `Revision` | receipt/received/tail 混 generation；received frontier 超过 end；tail 不覆盖 applied frontier；revision 回退 |
| `ClientCanonicalRecoveryArtifact` | Common/Persistence immutable record | exact `CanonicalSnapshot` + 与 snapshot cut 相连的 `ClientAppliedCheckpoint` | 只有 receipt 没有 deterministic/native snapshot；snapshot anchor 与 applied frontier 不同；用 session checkpoint 冒充冷启动恢复 |
| `IClientAppliedCheckpointStore` | 生产 root 注入的 durable storage owner | `Read(identity)`、`Commit(expectedRevision, checkpoint)`、`Clear(identity)` | default/no-op store、隐式覆盖、跨 generation 写入、部分成功后返回成功 |
| `IClientCanonicalRecoveryArtifactStore` | global cut / persistent-root owner | `Read`、`PublishAtCut`、`ClearGeneration` | 没有 native save 或 deterministic state 的 receipt-only artifact；非 cut 的临时文件被当成已发布 artifact |
| `ClientJournalCheckpointSource` | `JournalReceiveCursor` 的唯一 view | `CaptureAfter(appliedCommitment)`、`RestoreExact(tail)`、`CurrentCommitment` | 直接写 cursor commitment；绕过 decoder/command buffer；只恢复摘要不恢复 bytes |
| `ClientAppliedCheckpointCoordinator` | `ClientSessionRuntime` | `ApplyMatchedTick(matched)`、`Restore(checkpoint)` | 在 durable commit 前推进 receipt、pending ledger 或 command buffer；创建第二个 cursor/executor |
| `ClientCheckpointRestoreValidator` | Client/Joining | `ValidateForAdmission(checkpoint, epoch, target)` | 旧 snapshot、旧 registry fingerprint、旧 generation、target 落后或 tail anchor 不可覆盖 |

`ClientAppliedCheckpointIdentity` 不保存 `TrustedTransportIdentity`、连接对象、socket handle 或
当前 lease capability。reconnect 会旋转 transport/lease binding，但必须继续使用同一个 logical peer、
canonical generation、snapshot identity 和 registry fingerprints。连接身份只由 session admission/
lease owner 校验，不进入 client durable simulation checkpoint。

### 18.4 `ClientAppliedCheckpoint` 的数据不变量

checkpoint 必须是不可变对象，至少包含下面的字段：

```text
Identity
AppliedReceipt
ReceivedCommitment
PendingJournalTail
Revision
```

构造时一次性验证：

1. `Identity.CanonicalGeneration == AppliedReceipt.CanonicalGeneration == ReceivedCommitment.CanonicalGeneration`。
2. `AppliedReceipt.Peer == Identity.Peer`，且 `AppliedReceipt.RequiredJournalCommitment` 与
   `Identity` 的 generation 相同。
3. `ReceivedCommitment` 不得落后于 `AppliedReceipt.RequiredJournalCommitment`；同一
   `FrameOrdinal` 时必须是 exact commitment，不能只比较 ordinal。
4. `PendingJournalTail.BaseCommitment` 必须等于 `AppliedReceipt.RequiredJournalCommitment`，
   `PendingJournalTail.EndCommitment` 必须等于 `ReceivedCommitment`。若两者相等，tail 只能是
   exact empty tail。
5. 将 `ExactEnvelopeBytes` 依次通过 frozen authority decoder 和 `JournalCommitmentCodec.Append`
   重放，最终 commitment 必须等于 `EndCommitment`；不能只保存一个 prefix digest。
6. `Revision` 只由 store 分配并单调递增。checkpoint 值对象不提供自增、覆盖或就地修改方法。

这组不变量允许 receive cursor 领先 applied tick，同时保留重连所需的完整 canonical tail；也
允许在没有领先 frame 时使用 empty tail。不能把 `JournalPrefixCommitment` 当作 command buffer
快照，也不能把 `AppliedSimulationReceipt.RequiredJournalCommitment` 偷换成当前 receive
commitment。

`ClientAppliedCheckpoint` 本身不是 cold-start simulation snapshot。它只能证明在当前 native
world 仍然存在时，client 的 receive/apply frontier 和 pending canonical bytes；receipt、state hash
和 journal commitment 不能反推出 scheduler、random、lifecycle、allocator 或 native simulation
state。需要进程重启、完整存档或跨机器恢复时，必须使用另一个
`ClientCanonicalRecoveryArtifact`：它把 `CanonicalSnapshot` 的 native save artifact、完整
`CanonicalDeterministicSnapshotState`、manifest digests 和与 cut 相连的 checkpoint/tail 一起做
成一个 sealed artifact。没有这个 state payload 时，读取 receipt 后继续 native simulation 是
terminal，而不是“从最近 receipt 恢复”。

### 18.5 apply 的唯一线性化顺序

`ClientAppliedCheckpointCoordinator.ApplyMatchedTick` 是下一批唯一允许推进 applied frontier 的
入口。它必须在 `ClientSessionStateGate.EnterApply` 内完成下列顺序：

```text
ClientMatchedTick
  -> SimulationApplyCursor.PrepareCandidate
  -> ClientJournalCheckpointSource.CaptureAfter(candidate.RequiredJournalCommitment)
  -> ClientAppliedCheckpoint(candidate receipt + received commitment + exact tail)
  -> IClientAppliedCheckpointStore.Commit(expected revision, checkpoint)
  -> SimulationApplyCursor.CommitCandidate
  -> ClientPendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

顺序中的最后四步不是可交换操作：

- store `Commit` 失败时，`SimulationApplyCursor`、pending ledger 和 command buffer 都不能改变；
  coordinator 必须将 runtime 置为 `Frozen` 或 `Terminal`，使用独立的
  `ClientFailureCode.CheckpointPersistenceFailed`，不能静默重试或继续模拟。
- store 返回 `AlreadyCommitted` 只有在现有 checkpoint 与 candidate 的 identity、receipt、
  commitment、tail bytes 全部 exact 相等时才允许继续；任何同 revision 不同内容都为 terminal。
- store 成功后，内存 commit 只做不会失败的引用替换；若进程在 store 成功后退出，重启从 durable
  checkpoint 恢复，不把“内存还没更新”当作可继续运行的证据。
- `CommitMatch` 和 `RemoveCompleted` 必须在同一个 gate 内执行；二者任一尚未发生时不得发布
  Ready、发送 applied ACK 或释放 tail owner。

`ClientSimulatorEngine` 仍然是 tick orchestration owner，但不再直接把
`_applyCursor.Advance`、`_pendingTicks.CommitMatch` 和 `RemoveCompleted` 拼成一个没有持久化
边界的局部方法。它只把 matched tick 转给 coordinator；网络 receive 和 tick apply 通过同一个
`ClientSessionStateGate` 线性化，防止 checkpoint capture 与新 envelope append 之间出现 TOCTOU。

### 18.6 `ClientJournalCheckpointSource` 的 capture/restore

`JournalReceiveCursor` 继续拥有 receive commitment、accepted frame ordinal map、control queue 和
scheduled command buffer；`ClientJournalCheckpointSource` 只是它在 gate 内暴露的 typed view，不
另建第二份 map。

`CaptureAfter(appliedCommitment)`：

1. 验证 `appliedCommitment` 与 cursor generation 相同，且不超过 `CurrentCommitment`。
2. 按 frame ordinal 取出 `appliedCommitment.FrameOrdinal + 1 .. CurrentCommitment.FrameOrdinal`
   的 exact canonical envelope bytes。
3. 用 frozen `AuthorityFrameDecoder` 和 `JournalCommitmentCodec` 重算 end commitment。
4. 返回 immutable `ClientPendingJournalTail`；任何缺 ordinal、重复 ordinal、bytes mismatch 或
   capacity overflow 都 terminal。

`RestoreExact(tail)`：

1. 只允许在 `ClientSessionRuntime` 尚未开始 live receive/apply、且 snapshot generation 已验证时
   调用。
2. 从 `BaseCommitment` 开始逐 envelope decode/receive，重新填充
   `ScheduledCommandBuffer` 和 control queue；禁止直接赋值 `_commitment`。
3. 最终 cursor commitment、buffer command frontier 和 tail `EndCommitment` 必须同时 exact。
4. 任何失败都清空本次新建 session 的 cursor/buffer 并返回 terminal；不得以空 tail 或仅摘要
   commitment 继续。

这使 snapshot + checkpoint + tail replay 仍然只有一条 client execution path：恢复的 command 继续
经过同一个 frozen `SyncRegistry`、`ClientCommandExecutor`、target resolver 和
`ClientSimulatorEngine`，不会因为重连产生第二份执行器。

### 18.7 store 的持久化合同与崩溃恢复边界

> 2026-08-16 修订：本节原先规定生产实现必须落盘（staging + flush + 原子替换）。已改为进程内
> 存储，理由与改法见 [18.49](25-client-checkpoint-store-in-memory.md)。

`IClientAppliedCheckpointStore` 是 typed boundary，不规定使用文件、游戏存档或 SQLite；它只用于
“当前 native world 仍在内存中的 session/reconnect checkpoint”。生产实现必须提供以下语义：

```csharp
ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity);
ClientCheckpointCommitResult Commit(
    long expectedRevision,
    ClientAppliedCheckpoint checkpoint);
void Clear(ClientAppliedCheckpointIdentity identity);
void DiscardForeign(ClientAppliedCheckpointIdentity identity);
```

**为什么不落盘。** 这个 store 的唯一读者是 live-native rebind：`Restore` 要求 checkpoint 的
receipt 与活着的 `_applyCursor.Receipt` 逐字段相等，所以只有同一进程、native world 未卸载时产
生的 checkpoint 才可能被接受。进程崩溃后重进走 Fresh（`AdmissionSnapshot` +
`ColdNativeSnapshot`），一个字节都不会 `Read`。真正的 cold-start/restart 持久化必须由
`IClientCanonicalRecoveryArtifactStore` 完成：它只能接收已经由 canonical cut/native save/
deterministic state capture 产生的 `ClientCanonicalRecoveryArtifact`，并对同一 manifest、native
save digest、deterministic state digests、prefix anchor 和 pending tail 做原子发布。
`ClientAppliedCheckpointStore` 与 recovery artifact store 不得共用一个“最后 receipt”字段，也不
能以 checkpoint store 的成功替代 `SealedArtifactLifecycle` 的 publish proof。当前代码只证明
host/persistent-root 有 `ICanonicalSnapshotCaptureSource` 方向，尚未证明 client recovery
artifact 的 production caller。也就是说：checkpoint store 落盘既不被任何路径消费，也不构成
restart 恢复；把 `fsync` 加回来不会让“进程重启后继续这局”成立。

**内存合同。** 生产实现由 persistent root 持有，生命周期是进程，跨 session/generation 拆建存
活；它持有至多一个 checkpoint，不做防御性拷贝（`ClientAppliedCheckpoint` 及其成员不可变）。
CAS 阶梯必须逐条保持：

```text
expectedRevision == long.MaxValue                 -> Rejected
current != null 且 identity 不等                   -> Rejected（identity CAS failed）
current 与入参逐字节相等                            -> AlreadyCommitted
current != null 且 current.Revision != expected    -> Rejected（revision CAS failed）
current == null 且 expectedRevision != 0           -> Rejected（missing for the requested revision）
checkpoint.Revision != expectedRevision + 1        -> Rejected（must advance exactly once）
```

`Read` 在 identity 不匹配时是 terminal，**不**降级为 `Missing`：不得“选一个能读的旧状态”继续，
不得通过日志猜测最后成功 tick，不得把 `Read` 缺失当作初始空 receipt。`Clear` 拒绝清除外来
identity（抛出）；`DiscardForeign` 相反——它是唯一允许丢弃外来 checkpoint 的入口，因为 identity
里的 SnapshotId/SnapshotCommitment 每次 join 都会被 host 重切，没有它第二次 join 会在第一 tick
死于 identity CAS。store 不持有网络发送职责，也不发送 ACK；它只提供一个 session-checkpoint
commit result，这个 result 不能被解释为 native simulation 已落盘。

### 18.8 session construction、snapshot 与 reconnect

`ClientSessionFactory` 是唯一 production construction root。下一批改造后，
`ClientSimulationStart` 不再把 receipt 和 journal commitment 作为两个可独立变动的输入，而是
接收 `ClientAppliedCheckpoint InitialCheckpoint` 与 immutable `TailReplayTarget`。factory 一次
创建并注入：

```text
one ClientSessionStateGate
one JournalReceiveCursor
one ClientJournalCheckpointSource (the cursor view)
one SimulationApplyCursor
one ClientAppliedCheckpointCoordinator
one ClientAppliedCheckpointStore
one ClientCommandExecutor
one ClientSimulatorEngine
```

factory 必须验证 checkpoint identity 与 `ClientEpochBinding` 的 generation、snapshot id、snapshot
prefix commitment、proposal/execution registry fingerprints 完全相等；再验证 target 不早于
`ReceivedCommitment`。factory 不从 static/global lookup 猜 store，不创建 default/no-op store，
也不在 reconnect 时重新构造 registry、executor 或 lifecycle owner。

live reconnect（native world 未被销毁）的顺序固定为：

```text
read exact checkpoint
  -> validate identity + snapshot + registry fingerprints
  -> restore native deterministic snapshot
  -> RestoreExact(pending journal tail)
  -> validate TailReplayTarget extension
  -> continue one ClientTailReplayer path
  -> PrepareReady only from final TailReplayCheckpoint
```

如果 checkpoint 是 applied frontier 的 durable state 而不是最新 receive frontier，则它必须明确
保存 empty tail，并让 authority 从该 applied commitment 重新提供缺失 tail；不能声称已经保留了
更高的 receive commitment。若 checkpoint 带有领先 receive frontier，就必须带齐 exact pending
tail；二者不能拆成两个独立 persistence record。

cold-start/restart 不是上面流程的别名，而是另一条严格路径：

```text
read ClientCanonicalRecoveryArtifact
  -> verify sealed snapshot manifest/native save/deterministic digests
  -> load CanonicalSnapshot through existing native-load transaction
  -> restore lifecycle/native state and exact pending journal tail
  -> create ClientAppliedCheckpoint view from artifact
  -> only then enter ClientSessionRuntime / ClientTailReplayer
```

若没有 `ClientCanonicalRecoveryArtifact`，只能报告“session checkpoint 可供同一 native world 的
rebind/reconnect 使用”；不能报告完整存档、进程重启恢复或跨机器 snapshot GO。

### 18.9 旧类的迁移边界

| 现有类 | 本批之后的唯一职责 | 不允许继续承担 |
| --- | --- | --- |
| `SimulationApplyCursor` | 计算并提交 candidate receipt | 自己猜 receive commitment、直接落盘、跨 gate 改 pending state |
| `JournalReceiveCursor` | 接收、验证、保存 in-memory frame 与 command frontier | 暴露可写 commitment、绕过 decoder 的 restore |
| `ClientSimulatorEngine` | tick arm/execute/hash，并把 matched tick 交 coordinator | 在 durable commit 前推进 receipt/remove command |
| `ClientCommandPlane` | 在同一 `ClientSessionStateGate` 下 receive + drain control | 与 apply 使用另一把锁或另一份 cursor |
| `ClientSessionFactory` | 组合一个完整 client owner graph，并区分 session checkpoint 与 cold recovery artifact | 为 reconnect 创建第二个 registry/executor/store，或把 receipt-only checkpoint 当成 native snapshot |
| `ClientTailReplayer` | 消费 checkpoint 恢复后的同一 receiver/simulator，生成 final checkpoint | 直接读取三份 getter 拼 Ready proof |
| `AuthorityLeasePersistence` | 保持 host peer lease seed 语义 | 伪装成 client durable checkpoint store |

### 18.10 独立契约与一次性源码批次

源码实现必须作为一个完整批次落地，文件所有权先固定为：

- production owner：`Common/Persistence/ClientAppliedCheckpoint*.cs`、
  `Client/Syncing/ClientSessionStateGate.cs`、`Client/Syncing/ClientJournalCheckpointSource.cs`、
  `Client/Syncing/ClientAppliedCheckpointCoordinator.cs`，以及 `ClientSessionFactory`、
  `ClientSessionRuntime`、`ClientCommandPlane`、`ClientSimulatorEngine` 的接线；
- test owner：只修改 `ONI_Together.HeadlessTests/ClientAppliedCheckpointContractTests.cs` 和
  `HeadlessTests/Program.cs`，验证 source-backed contract，不修改 production；
- docs/evidence owner：主 agent 在实现完成后更新本节、handoff 和一次性分层证据。

独立 CLI 固定为 `client-applied-checkpoint-contract-red`，至少覆盖：

1. checkpoint 不能拆出独立 receipt/commitment 输入；
2. generation、peer、snapshot、registry fingerprint 和 tail commitment 必须 exact；
3. receive frontier 领先时 exact pending envelope bytes 必须存在；
4. persistence commit 失败时 apply cursor、pending ledger、command buffer 均不改变；
5. `AlreadyCommitted` 只接受 exact checkpoint；同 revision 不同 bytes terminal；
6. restore 只能经过 frozen decoder/registry/executor，不能直接写 cursor 或创建第二份 owner；
7. receipt-only checkpoint 不能通过 cold-start/restart contract；recovery artifact 必须携带
   canonical native save 和 deterministic state digests；
8. Release source 不含 AgentBridge、DebugTools、调试字符串和 conditional fallback。

实现完成后只执行一轮分层验证：mod Debug/Release 编译、Headless Debug/Release 编译、新 CLI、
相邻 tick/journal/snapshot-tail/authority/generation contracts、全套离线 Headless、Release
fixture、AgentBridge isolation 和 Workshop transaction。直接 Release DLL audit 仍需真实外部
game assemblies；双机 LAN、重连追赶、完整存档、两端 hash、Steam、Release UI、Workshop stage
和 candidate freeze 不能由这组 contracts 推断为 GO。

### 18.11 当前状态

本节冻结的是“应用前沿 + 接收前沿 + 精确 pending tail + session checkpoint commit”的类边界，
以及“canonical snapshot + deterministic/native state + tail”的 cold recovery 边界，尚未新增
生产类、测试、持久化文件或 reconnect caller。当前仍没有证据证明真实 client checkpoint writer
或 `ClientCanonicalRecoveryArtifactStore` 已被 `ProductionPersistentRootComposition` 构造，也
没有证据证明 native `SimEveryTick` 已绑定到该 coordinator。状态保持 `PARTIAL / NO-GO`；源码
实现下一批必须一次性闭合对应 owner，不能只添加 `AppliedReceipt` 持久化字段或局部 getter，
更不能用 receipt-only checkpoint 宣称完整存档/冷启动恢复。
