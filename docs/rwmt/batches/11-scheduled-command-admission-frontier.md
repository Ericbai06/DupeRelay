# 18.18 冻结：scheduled-command admission/execution frontier

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.17.9-18.17.13 client restore、activation terminal 与 Release ownership 迁移批次（2026-08-01）](../batches/10-p13-client-release-ownership-migrations.md) · 下一册：[18.19-18.21 Release DLL audit resolver、ElementResource native spawn 与 client checkpoint coordinator（2026-08-01）](../batches/12-release-audit-and-native-spawn.md)

### 18.18 下一批源码前的类设计冻结：scheduled-command admission/execution frontier

本节冻结下一批源码需要遵守的类合同。范围是客户端 scheduled command 的接收、排队、tick
admission、执行和 applied frontier；它连接已有的 `ONIScheduledCommand`、authority journal 和
client checkpoint。文档先于源码落地，当前只确认类职责和调用方向，不宣称本节已经实现。

#### 18.18.1 已核对的真实 caller 链

当前生产路径已经有一条可追踪的 typed 链：

```text
GenerationAssemblyCoordinator
  -> ClientSessionRuntimeFactory.CreateColdStart
  -> ClientCommandPlane
  -> AuthorityFrameDecoder
  -> AuthorityFrameReceiver
  -> JournalReceiveCursor.Receive
  -> ScheduledCommandBuffer.Add
  -> ClientSimulatorEngine.AdmitControl
  -> ClientPendingTickLedger
  -> ClientSimulationLoop / NativeSimulationLoopAdapter
  -> ClientSimulatorEngine.BeginTick
  -> ClientCommandExecutor.Execute
  -> SimulationApplyCursor / ClientAppliedCheckpointCoordinator
```

Host 的对应链是：

```text
Native typed proposal ingress
  -> HostAuthorityCoordinator.CommitProposal
  -> CommandAdmissionService.TryPrepare
  -> CommandSequencer.Preview/Commit
  -> AuthorityFrameFactory + AuthoritativeCommandJournal.Append
  -> HostTickScheduler
  -> HostAuthorityCoordinator.BeginTick
  -> TypedHostSimulatorPort.ExecuteCommands
  -> HostAuthorityCoordinator.CompleteTick
```

`JournalReceiveCursor` 负责 frame ordinal、journal commitment 和 published command sequence；
`ScheduledCommandBuffer` 负责尚未执行的 command；`ClientPendingTickLedger` 负责 tick start、
native lease 和 completion 的配对；`ClientAppliedCheckpointCoordinator` 负责把 applied receipt
和 pending journal tail 以 CAS 方式写入 durable store。四个类不能互相接管状态。

#### 18.18.2 分层和唯一 owner

| 层 | 当前类 | 下一批的唯一职责 | 禁止依赖 |
| --- | --- | --- | --- |
| Common/Protocol | `ONIScheduledCommand`、`CommandCodec`、`AuthorityFrame`、`TickStartFrame`、`TickCompletionFrame` | 定义带 generation、tick、sequence、kind、scope、target 和 payload 的 immutable wire value，并执行 bounded canonical codec | Unity、Harmony、socket、client buffer |
| Common/Syncing | `SyncRegistry`、`ISyncRegistration`、`CommandExecutionContext` | frozen registration、payload/target/executor binding、执行上下文和 contract fingerprint | host/client 私有状态、native 对象查找 |
| Host/Admission | `CommandAdmissionService`、`HostCommandPlannerRegistry`、`CommandSequencer` | 校验 proposal、产生 typed prepared command、分配唯一 sequence/tick | 直接调用 native 方法、直接发 socket |
| Host/Journal | `AuthoritativeCommandJournal`、`AuthorityFrameFactory` | 维护 authority frame 的连续 ordinal、prefix commitment 和 tail | client applied cursor、checkpoint store |
| Host/Simulation | `HostTickScheduler`、`HostTickExecution`、`TypedHostSimulatorPort` | 在 canonical native step plan 下冻结并按 sequence 执行 command，产生 host hash | 重新规划 proposal、跳过 tick start |
| Host/Authority | `HostAuthorityCoordinator` | 组合 admission、journal、tick、CUT、lease 和 egress transaction | 创建第二套 command registry 或 client runtime |
| Client/Syncing | `AuthorityFrameDecoder`、`AuthorityFrameReceiver`、`JournalReceiveCursor`、`ScheduledCommandBuffer`、`ClientPendingTickLedger`、`ClientSimulatorEngine`、`ClientCommandExecutor` | 按 receive/apply 两个 gate 管理 command 与 tick frontier，并在 tick 内执行 typed command | 在 receive callback 中执行 native、读取 host lease、创建 snapshot |
| Client/Joining | `ClientRestorePlan`、`ClientRestorePlanExecutor`、`ClientTailReplayer` | 选择 Fresh/Reconnect 的 restore mode 和 tail replay；向 syncing 提供初始 receipt | 把 reconnect 伪装成 cold load |
| GameBridge/Simulation | `NativeMutationGate`、`ISessionRandomStatePort`、`NativeSimulationLoopAdapter`、`StateHashCollector` | 把 exact native plan、deterministic random stream、native mutation 和 state hash 接到 typed seam | 通过日志或字符串猜测游戏方法 |
| Integration/Runtime | `ClientSessionRuntimeFactory`、`ProductionGenerationOwnerBundle`、`GenerationAssemblyCoordinator`、`ProductionPersistentRootComposition` | 只负责唯一构造、generation bind、release 和 port 注入 | default/no-op provider、service locator、第二个 random/store owner |

`ONIScheduledCommand` 是当前代码中的 wire command 名称。设计不新增第二个平行的
`ScheduledCommand` 类型；若以后需要改名，必须一次性迁移 codec、journal、host/client executor 和
测试，不能保留两套可互换 command 语义。

#### 18.18.3 frontier 状态和不变量

客户端 command 的状态沿以下顺序推进：

```text
wire-decoded
  -> journal-accepted
  -> command-buffered
  -> tick-admitted
  -> executing
  -> tick-hash-matched
  -> checkpoint-committed
  -> applied-and-removed
```

跨类不变量如下：

1. **Generation identity**：`JournalReceiveCursor`、`ScheduledCommandBuffer`、
   `ClientPendingTickLedger`、`SimulationApplyCursor` 和 `ClientAppliedCheckpoint` 必须绑定同一
   `CanonicalEpochGeneration`。活动 session 中的 generation mismatch 进入 terminal；session 边界
   之外的旧代 frame 由 transport/session owner 忽略，不能进入 buffer。
2. **Receive 不执行**：`AuthorityFrameDecoder`、`AuthorityFrameReceiver`、`JournalReceiveCursor`
   和 `ClientCommandPlane.TryReceiveAuthorityEnvelope` 只做解码、commitment、sequence 和排队。
   native mutation 只能发生在 `ClientSimulatorEngine.BeginTick` 持有 exact `SimulationTickLease`
   之后。
3. **Sequence frontier**：`JournalReceiveCursor` 只接受下一个 published sequence；
   `ScheduledCommandBuffer` 还必须拒绝已经低于或等于 applied sequence 的 command。活动 buffer
   内同 sequence 且 canonical bytes/value 完全相同返回 `Duplicate`；同 sequence 不同 bytes 直接
   terminal `ConflictingDuplicate`。
4. **Tick frontier**：未来 tick 的 command 可以先进入 bounded buffer，当前 tick 只允许由
   `TickStartFrame.ExecutableThroughSequence` 覆盖的连续 sequence 执行。command 的 tick 低于
   applied tick 或被错误的 tick start 覆盖，返回 terminal `TickRegression`/`TickStartMismatch`；
   缺少 sequence 时返回 terminal `SequenceGap`。
5. **Tick control order**：`ClientPendingTickLedger` 只接受
   `completedTick + 1` 的 start；completion 必须对应已经 armed 的同一 tick、generation、scheduler
   version、random algorithm version 和 executable sequence。重复 start/completion 不被当作幂等
   成功。
6. **Plan identity**：`TickStartFrame.NativeStepPlan` 经过 `AdmitControl -> BeginTick` 必须保持
   同一对象和值；`NativeSimulationLoopAdapter` 不得自行重建 plan、补 default `dt` 或从当前游戏时钟
   读取替代值。
7. **Apply 顺序**：tick hash 和 authority completion 匹配后，顺序固定为
   `PrepareCandidate -> CaptureAfter -> Store.Commit(CAS) -> CommitCandidate -> CommitMatch ->
   RemoveCompleted`。持久化失败返回 `CheckpointPersistenceFailed` 并冻结 session；command 不能在
   store commit 前被移除。
8. **Capacity**：journal frames、scheduled commands 和 pending ticks 各自有容量；任一容量耗尽
   进入 terminal `BufferCapacityExceeded`，不能静默丢弃、覆盖旧 entry 或按日志重试。
9. **Release**：`ClientSessionSlot` 和 `MultiplayerPersistentRoot` 仍是 session/store owner；
   release 必须走 `ReleaseSessionCheckpoint -> ClientSessionRuntime.ReleaseCheckpoint ->
   ClientAppliedCheckpointCoordinator.ReleaseCheckpoint -> IClientAppliedCheckpointStore.Clear`。
   reset/transport fault 不得把 Clear 失败当作 release 成功。

#### 18.18.4 各类的构造与方法合同

`JournalReceiveCursor`：

- 构造时接收初始 `JournalPrefixCommitment`、同代 `ScheduledCommandBuffer`、frame capacity 和
  `ClientSessionStateGate`。
- `Receive` 完成 frame commitment 和 published sequence 校验后，才调用
  `ScheduledCommandBuffer.Add`；`Add` 失败时 cursor 不推进 commitment。
- `CaptureFramesAfter` 只在 apply gate 中为 checkpoint capture 提供 exact frame tail；它不推进
  receive frontier，也不执行 command。
- cursor 负责 frame ordinal 的 canonical duplicate/conflict；buffer 负责 command 的活动窗口，
  两者不复制彼此的 persistence owner。`CommitApplied` 在 checkpoint commit 成功后回收活动 tail，
  但保留永久 frame lineage 用于旧 ordinal 的 duplicate/conflict 判定；因此 frame capacity 约束活动
  tail，而不是把整个 session 的历史帧永久计入容量。

`ScheduledCommandBuffer`：

- 构造参数必须包含 generation、command capacity 和 initial applied frontier（当前可由
  `AppliedSimulationReceipt` 提供）；没有 applied frontier 的 buffer 不得进入 production runtime。
- `Add` 先检查 generation、tick 非回退、sequence 高于 applied frontier，再做活动 duplicate 和
  capacity 检查。未来 tick 只进入 bounded pending set，不产生 native side effect。
- `FreezeTick` 只返回 exact tick、`LastExecutedSequence` 之后、`ExecutableThroughSequence` 以内的
  sequence，并检查连续性；任何被过滤掉的旧 command 都必须先在 `Add` 失败，而不能依赖 LINQ 过滤
  后继续运行。
- `RemoveCompleted` 应改成携带 exact applied receipt 的确认入口，验证 generation/tick/sequence
  后只移除本次已执行 prefix；移除后仍由 cursor 保留永久 frame lineage，避免用 buffer 的删除动作
  重新允许旧 sequence。`ClientAppliedCheckpointCoordinator` 只有在
  `CommitCandidate -> CommitMatch -> RemoveCompleted` 成功后才调用 journal 的 `CommitApplied`。

`ClientPendingTickLedger`：

- 只保存 start、completion、active lease 和 local hash；不保存 command payload，也不调用
  `ClientCommandExecutor`。
- `PreviewArm` 只读验证，`Admit` 写入 control ledger，`TryOpen` 创建唯一 lease，
  `RecordLocalCompletion` 写入本地 hash，`CommitMatch` 在 checkpoint 成功后删除已配对的 start/
  completion。
- active lease、native plan、local hash 任一不匹配都返回 terminal，不允许创建第二个活动 tick。

`ClientSimulatorEngine`：

- `AdmitControl` 只调用 pending ledger、buffer freeze 和 native plan arm；它不解析 wire payload。
- `BeginTick` 在 apply gate 内取得 exact lease、冻结 command list、按 sequence 调用 executor；
  executor 失败后立即 terminal，不能执行列表中的后续 command。
- `CompleteTick` 只负责 local state hash、pending completion match 和
  `ClientAppliedCheckpointCoordinator.ApplyMatchedTick`；它不直接操作 store 或删除 buffer entry。

`ClientCommandExecutor`：

- 构造时接收 frozen `SyncRegistry` 和 generation-bound command random port；registry 为空或
  random port 未绑定时立即拒绝。
- 执行顺序固定为 `ResolveBinding -> DecodePayload -> ResolveTarget -> CreateCommandRandomStream
  -> CommandExecutionContext -> ISyncRegistration.Execute`。payload/target 失败保持现有
  `PayloadDecodeFailed`、`Target*` 映射；handler throw 进入 terminal；handler 返回 rejected
  进入 frozen。
- command executor 不拥有 registry、lifecycle registry、checkpoint store 或 transport；它只执行一
  个已经进入 exact tick window 的 command。

#### 18.18.5 Host 与 Client 的对称执行

Host 和 client 共享 `ONIScheduledCommand`、registry identity、payload codec、target identity、tick、
sequence、native plan version 和 random stream identity。Host 与 client 现在都在
`TypedHostSimulatorPort.ExecuteCommand` / `ClientCommandExecutor.ExecuteRegistered` 内按
`RandomStreamId.Command(generation, worldId, sequence)` 创建同一 value-only stream scope；context
携带的是可 draw 的 `ICommandRandomScope`，不再只有 seed/identity metadata。

本批设计采用 value-only random scope：

```text
Common/Syncing/ICommandRandomScope
  -> RandomStreamId StreamId
  -> ulong NextUInt64()

GameBridge/Simulation/IDeterministicRandomStream
  -> ICommandRandomScope

Host TypedHostSimulatorPort / ClientCommandExecutor
  -> ISessionRandomStatePort.Create(RandomStreamId.Command(...))
  -> CommandExecutionContext(command, randomScope, mode)
```

`ICommandRandomScope` 只能暴露 command stream identity 和 deterministic draw；它不能暴露
`RandomStateBridge` 的 dictionary、session seed 或 snapshot codec。`SessionRandomStateSlot` 是
唯一 generation-bound random owner，`ProductionGenerationOwnerBundle.Random` 和 client
`ClientSessionPorts` 共享同一引用。command stream 创建失败、重复创建或 draw overflow 都进入
terminal；不回退到 Unity `Random`、全局静态 RNG 或 seed-only metadata。

这个 random scope 设计仍不能关闭 Native 原生代码是否消费该 stream 的问题。Harmony permit、native
target adapter 和 `NativeSimulationLoopAdapter` 必须把 context 传到实际方法；只增加 `Create` 调用不
足以证明 deterministic simulation。

#### 18.18.6 persistence、Reconnect 和 Release 边界

scheduled-command frontier 不取代 snapshot/tail 或 checkpoint：

- `ClientAppliedCheckpointCoordinator` 继续拥有 applied receipt、pending journal tail 和 CAS
  revision；buffer 只提供当前活动 command window 和 exact removal。
- Fresh 路径仍由 `ClientRestorePlanFactory.CreateFresh`、`ClientSessionRuntimeFactory.CreateColdStart`
  和 `StartNativeLoad` 构造。初始 checkpoint 必须是 revision zero、empty pending tail。
- Reconnect 路径仍由 `ClientRestorePlanFactory.CreateReconnect`、store `Read`、native-world
  rebind proof、`CreateLiveRebind` 和一次 `RestoreExact` 组成。当前 production 没有这条 caller；
  `CreateLiveRebind` 继续 terminal，带 non-empty pending tail 的 advanced checkpoint 不能进入
  cold-start constructor。
- Release 继续由 session slot/root 线性化 clear-before-terminate 和 same-identity adoption。新
  command frontier 类不能创建第二个 store、第二个 random slot 或第二个 runtime。

#### 18.18.7 Entity、native sub-tick 和 Release 审计的停线条件

这批类设计不会扩大 EntityLifecycle registration 的声明范围。`EntityLifecycleCommand` 当前有
codec、resolver、materializer 和 destruction poison，但 production graph 没有 proposal/planner/
native ingress 产生它；Minion/Creature/ApplyState 的真实 native seam 也未闭合。没有 producer 和
native state port 时，registration 仍标记为 static contract，不能写成 runtime entity sync。

`NativeHarmonyBootstrap.PatchSubTickCallbacks` 当前只要求
`RequireNativeProducerIngressAvailable()`，没有安全的 native sub-tick producer callback。外层
`SimEveryTick` wrapper、tick class 和 command buffer 完整存在，也不能替代这个 callback。没有 exact
native producer/layout witness，`ProductionGenerationRootComposition` 继续返回 blocker，不能发布
operational generation。

Release 审计继续检查 production graph 不包含 AgentBridge、DebugTools 类型、字符串、metadata 和
调试产物。类设计文档不改变 Debug-only item group，也不授权部署、candidate freeze、commit、push
或 Workshop 上传。

#### 18.18.8 下一批实现和测试 ownership

源码 agent 只拥有以下 production 文件，允许为上述合同做最小修改：

```text
ONI_Together/Multiplayer/Client/Syncing/ScheduledCommandBuffer.cs
ONI_Together/Multiplayer/Client/Syncing/JournalReceiveCursor.cs
ONI_Together/Multiplayer/Client/Syncing/ClientJournalCheckpointSource.cs
ONI_Together/Multiplayer/Client/Syncing/ClientPendingTickLedger.cs
ONI_Together/Multiplayer/Client/Syncing/ClientSimulatorEngine.cs
ONI_Together/Multiplayer/Client/Syncing/ClientCommandExecutor.cs
ONI_Together/Multiplayer/Client/ClientCommandPlane.cs
ONI_Together/Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs
ONI_Together/Multiplayer/Client/ClientSessionFactory.cs
ONI_Together/Multiplayer/Common/Syncing/SyncContracts.cs
ONI_Together/Multiplayer/Common/Syncing/CommandExecutionContext.cs
ONI_Together/Multiplayer/GameBridge/Simulation/RandomStateBridge.cs
ONI_Together/Multiplayer/Integration/Bootstrap/TypedHostSimulatorPort.cs
ONI_Together/Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs
ONI_Together/Multiplayer/Integration/Transport/ProductionSessionFactory.cs
```

测试 agent 独立拥有以下 Headless 文件和 CLI route，不改 production：

```text
ONI_Together.HeadlessTests/ClientScheduledCommandFrontierContractTests.cs
ONI_Together.HeadlessTests/Program.cs
```

本批 source-backed contract 覆盖 stale tick/sequence、future admission 的 buffer 边界、同 bytes
duplicate、conflicting duplicate、capacity、exact receipt removal、receive ordering 和 host/client
random scope wiring。Headless 项目当前没有 Unity production assembly 的 project reference，因此本批
没有把 source contract 冒充直接 typed native behavior；payload codec、target resolution、handler
rejection/throw 和双机行为继续是后续独立测试 ownership，不能由本 route 推断通过。

#### 18.18.9 本批源码的交付门禁

本批源码完成后，以下条件决定当前状态：

- **设计 GO**：类属于明确 layer/owner，构造图只有一套 buffer/cursor/ledger/random/store，Fresh/
  Reconnect/Release 边界没有跨越；
- **源码局部 GO**：生产 Debug/Release 编译、Headless Debug/Release 编译、精确 frontier 契约和
  相邻顺序回归均有日志；失败断言不降低。默认 Headless 套件仍有仓库既有失败，不能升格为全套 GO；
- **架构 NO-GO**：client RNG 只存在于 context metadata、native sub-tick callback 缺失、
  EntityLifecycle 只有 registration 没有 producer、Reconnect 没有 native rebind、或 buffer 能让
  stale command 通过；
- **运行 NO-GO**：未完成双机 LAN、重连、两端 state hash、完整存档、Steam、Release UI、真实
  Release DLL/Workshop 字节审计和候选 hash 一致性时，整体仍为 `PARTIAL / NO-GO`。

后续任何 constructor、caller 或 native method 与本节不一致，都必须先更新这一节并重新审计调用链；
不允许在单个测试或单个报错处加特例。

#### 18.18.10 本批实现记录与验收结论（2026-08-01）

本批按冻结 ownership 完成了一次源码迁移，并在最后源码收敛后执行最终分层验证。实际改动如下：

- `ScheduledCommandBuffer` 接收初始 `AppliedSimulationReceipt`，在 Add/FreezeTick 阶段拒绝
  stale generation/tick/sequence；`RemoveCompleted` 改为 exact receipt 确认，并在 receipt 提交后
  更新 applied frontier。
- `JournalReceiveCursor` 增加 active-tail 回收与永久 `_lineage`，`ClientJournalCheckpointSource`
  与 `ClientAppliedCheckpointCoordinator` 按 checkpoint commit 顺序回收活动 frame；receive 仍在
  buffer acceptance 前不推进 commitment。
- `Common/Syncing` 增加 `ICommandRandomScope`；`CommandExecutionContext` 携带 value-only scope；
  `IDeterministicRandomStream` 实现该接口；Host/Client executor 通过同一 `SessionRandomStateSlot`
  创建 `RandomStreamId.Command`。
- `ClientSessionPorts`、`ProductionPersistentRootComposition` 和
  `ProductionSessionFactory` 透传唯一 session random owner；没有新增第二个 random/store/runtime
  owner，也没有触碰 Reconnect native-world rebind、EntityLifecycle producer 或 Native sub-tick callback。
- Headless 增加 `ClientScheduledCommandFrontierContractTests` 与 route
  `client-scheduled-command-frontier-contract-red`，锁定 stale frontier、exact removal、receive
  ordering、random-scope wiring 和 Release-independent source boundary。由于 Headless 项目当前不引用
  Unity production assembly，这个 route 是 source-backed contract，不冒充双机或直接 native behavior
  evidence；真实 behavior/runtime 仍是后续门禁。

最终离线证据：

| 层级 | 结果 |
| --- | --- |
| production Debug build | 0 errors；5 个既有 reference/unused-field warnings |
| production Release build | 0 errors；4 个既有 reference warnings；未发现本批新增 Release warning |
| Headless Debug/Release build | 两者均 0 warnings、0 errors |
| 精确 route | `client-scheduled-command-frontier-contract-red` PASS |
| 相邻顺序回归 | `tick-contract-red`、`journal-contract-red`、`client-applied-checkpoint-contract-red`、`client-restore-execution-contract-red`、`client-checkpoint-release-contract-red` 全部 PASS |
| Release audit fixture | 10/10 PASS |
| 默认离线 Headless | 102/116 PASS；14 项失败均为工作树已有 source-path/catalog metadata、旧 immigrant RNG/reshuffle、`CurrentContext` 或 world/entity 旧 source-token 断言 |

实际 Release DLL 的 Cecil audit 已尝试，但当前 CLI resolver 缺少 `Assembly-CSharp-firstpass`，在读取
custom attribute 时以 `AssemblyResolutionException` 终止；因此不能把真实 Release DLL/Workshop 字节审计
写成通过。没有启动或重启游戏，没有双机 LAN、Reconnect、两端 state hash、完整存档、Steam、Release UI、
candidate freeze 或 Workshop 上传。源码变化使旧 candidate/hash 失效；当前结论仍为 **PARTIAL / NO-GO**。
