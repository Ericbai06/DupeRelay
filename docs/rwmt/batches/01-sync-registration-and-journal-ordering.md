# 批次：SyncPatch registration、Native ingress、reservation 与 journal ordering

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[10-12. Debug/Release isolation、旧模块迁移与不变量](../10-isolation-migration-invariants.md) · 下一册：[批次：generation command-plane、native transport 与 control-input provider](../batches/02-generation-command-plane-providers.md)

## 本批次新增类：SyncPatch registration surface

本批次把 RWMT 的 `SyncMethod`、`SyncField`、`SyncDelegate` 对应的**注册/冻结层**写入 Common，文件为：

- `Multiplayer/Common/Syncing/SyncPatchRegistrations.cs`
- `Multiplayer/Common/Syncing/SyncPatchRegistry.cs`

新增类型及边界如下：

| 类 | 所有权 | 冻结内容 | 明确不负责的事情 |
|---|---|---|---|
| `SyncMethodRegistration` | Common/Syncing | `SyncMethodDescriptor`、唯一 `ProposalRegistryId`、规范排序的 output `RegistryId` 集合、canonical contract fingerprint | 不创建 `ONIScheduledCommand`，不执行 Harmony `MethodInfo`，不绕过 Host planner |
| `SyncFieldRegistration` | Common/Syncing | `SyncFieldDescriptor`、read/apply adapter identity、canonical contract fingerprint | 不读取或写入 native field，不把 field state 伪装成 snapshot 或 command |
| `SyncDelegateRegistration` | Common/Syncing | `SyncDelegateDescriptor`、capture codec identity、canonical contract fingerprint | 不缓存 delegate，不直接调用 callback，不接受开放泛型或未注册 capture codec |
| `SyncPatchRegistryBuilder` | Common/Syncing | 三类 registration 的一次性收集、重复 identity 拒绝、ordinal canonical sort | 不接受默认 registration、不在 freeze 后追加、不把 patch registration 合并到 command registry |
| `SyncPatchRegistry` | Common/Syncing | immutable `Registrations`、按 `BindingKey`/`SyncPatchKind` 查询、`SyncRegistryFingerprint` | 不提供 Host admission、Client tick execution、native ingress 或 transport |
| `SyncPatchRegistrationValidator` | Common/Syncing | descriptor-kind 对应、stable identity、关联 id、canonical identity 与 digest 一致性 | 不以默认分支放行未知 descriptor，不把 Harmony descriptor 当成 command execution descriptor |

该批次闭合的是“descriptor 不再只是孤立类型，而是有独立、可指纹验证的 frozen registration surface”这一类不变量；它没有宣称 method/field/delegate 已经进入统一的 scheduled command/tick executor。当前 production Native Harmony catalog 仍需后续以真实 ingress binding 接入该 registry，并补 Host/Client dispatcher；在此接入完成前，method/field/delegate 的运行时同步仍是 `NO-GO`，而现有 typed command execution 继续由 `SyncRegistry`、Host scheduler 和 Client executor 负责。

本轮已完成的验证只覆盖本批次的 Common/Syncing registration surface 与现有 fail-closed seams；它没有把
静态 closed target 枚举伪装成 Native Mono runtime proof。Debug/Release mod 和 HeadlessTests 均已编译成功：
Debug `4` MSBuild reference-conflict warnings/`0` errors、Release `4` MSBuild reference-conflict warnings/`0` errors，
Headless `0` warnings/`0` errors。精确测试结果为：新 patch registration contract `1/1`、Common/Syncing
`2/2`、Native `1/1`、production topology `1/1`、P14 `4/4`、Release audit fixture `10/10`，以及
`python3 -m unittest scripts.test_agent_bridge_release_isolation` `7/7`。

完整 Headless 离线套件也已执行一次，最终结果为 `83/96 passed`（13 项失败），当前仍为 `NO-GO`：其中失败项读取已经退休的
`Scripts/Duplicants/MinionMultiplayerInitializer.cs`、`Networking/Determinism/DeterministicSimulation.cs`，
依赖旧 catalog kind/status，或在工作树运行根目录下无法定位 repository root。这些是测试与当前
Common/Client/Server source boundary 尚未迁移的旧契约，不通过恢复旧 production 文件或放宽新不变量处理。
`ProductionProcessTopology`、`GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、
`ProductionGenerationSimulationFactory`、`CanonicalNativeStepPlan`、native state port 与 adapter 虽已存在
source surfaces，`MultiplayerMod.OnLoad` 也确实调用 topology root，但
`ProductionProcessTopology.CreateConfiguration(Harmony)` 在 concrete native layout manifest/provider composition
未被证明时刻意 terminal，因而没有 production root/end-to-end composition。有效 tick-origin/bridge provider、
native accumulator/producer-owned layout-manifest/bucket-cursor persistence、cursor proof 与 native tail-catch-up
caller 仍未证明；target `NativeLayoutTransition` 与 `ICanonicalNativeLayoutPort` 仍未实现。ordinary
`Schedule<T>`、stock batch `RegisterBatchUpdate<UI,T>`、context-bound `ManifestEntry<UI>` 和 closed state
`InternalUpdate` 的 one-shot event-stream probe，以及 shared generic body 的 actual identity 与 exactly-one
wrapper hit，仍没有 runtime evidence。因此当前 acceptance 仍为 `PARTIAL / NO-GO`，没有 LAN、Steam、完整存档、
Release UI 或 Workshop runtime acceptance。源码冻结后测试只运行一次，顺序固定为：

```text
compile
-> exact protocol/registry/scheduler/materializer tests
-> adjacent ordered regression
-> complete offline headless/Python tests
-> small-save two-machine Debug LAN
-> full-save Debug LAN + reconnect + matching hashes
-> Debug Steam
-> one frozen Release candidate through normal Steam UI
-> Release isolation + Workshop staging audit
```

任何源码变化使之前的 candidate 失效。未获授权时不 commit、不 push、不部署、不上传 Workshop。

## 本批次源码迁移：Native Harmony ingress 接入冻结 patch registry

上一批只建立了 Common/Syncing 的 `SyncPatchRegistry`。本批次把它接到已有的 Native Harmony proposal ingress，闭合以下调用边界：

```text
NativeHarmonyTargetCatalog
  -> Tool/Social/WorldHarmonyIngressBindings
  -> NativeSyncPatchRegistryFactory
  -> SyncPatchRegistry (immutable)
  -> HarmonySyncBridge.SubmitProposal
  -> ProposalRegistry / Host planner
```

### 新增和调整的类

| 类/接口 | 所在层 | 本批次职责 | 边界 |
|---|---|---|---|
| `SyncMethodRoute` | Common/Syncing | 固定一条 `ProposalRegistryId -> ExecutionRegistrationId` route，并验证稳定 identity | 只描述 route，不创建 scheduled command，不执行 native 方法 |
| `SyncMethodRegistration` | Common/Syncing | 支持单 proposal 多 output 与多个 proposal route 两种显式形状；按 route pair canonical sort 并生成 fingerprint | 多 proposal route 要求 proposal、execution、pair 均唯一；旧单 proposal 形状不替代真实 route 语义 |
| `NativeSyncPatchRegistryFactory` | GameBridge/Native/Composition | 合并 Tool/Social/World binding 快照，冻结 proposal-mode method registrations；host-native observation 只验证 shape 后跳过 | observation 不会被伪装成 client proposal；空 registry、未知 mode、重复 target、非法 route 均拒绝 |
| `HarmonySyncBridge` | GameBridge/Harmony | proposal submit 前按 descriptor binding key/fingerprint/contract fingerprint 和 route pair 校验 frozen registry | host-native observation 沿独立 admission 路径，不读取 patch registry |
| `IProductionNativeRuntime.PatchRegistry` | GameBridge/Composition | 让 Native runtime 在构造期生成并持有 immutable registry | `BindProposalIngress` 不能改变 registry |
| `FrozenBootstrapPolicy.PatchRegistryFingerprint` | Integration/Bootstrap | 将 patch registry digest 写入 frozen manifest，顺序位于 proposal/execution fingerprint 之后、codec fingerprint 之前 | 不改变现有 execution registry fingerprint；仍需后续把该 digest纳入完整 session wire contract |
| `RegistryFingerprintSnapshotContributor` | GameBridge/Loading | 以 schema v2 同时写 execution、proposal、patch 三类 registry digest | 只提供语义 snapshot contributor，不证明 native state hash 已在真实双机运行时一致 |

Tool、Social、World binding 容器现在各自持有按 `TargetId` ordinal 排序的只读 `Bindings`/`Snapshot`。Social 的 `social.policy.consumable` 与 `social.policy.outfit-items` 每个包含两条合法 proposal route；factory 将每个 binding 聚合为一个 multi-route `SyncMethodRegistration`，保留 route pair 的唯一性约束。

这批源码已经把“Native descriptor 有 frozen registry 身份、proposal ingress 使用同一 descriptor 与 route 事实、snapshot/manifest 记录同一 patch digest”变成可静态检查的生产不变量。它没有把 Harmony method 变成 `ONIScheduledCommand` executor，也没有接通 method/field/delegate 的 Host/Client tick dispatcher、generation assembly provider、native layout provider 或真实重连 tail caller。当前状态仍为 `PARTIAL / NO-GO`。

## 本批次源码迁移：native cleanup 与实体生命周期闭环

本批次针对审计发现的真实不变量断点：native `KMonoBehaviour.OnCleanUp` 原来只记录 observation 并删除 Native handle，未推进 `LifecycleRegistry`，导致 registry 仍为 `Bound`、`IdentityLookup` 仍可能返回 `Found`，而 canonical lifecycle hash 继续纳入一个已不存在的 native entity。

### 类职责与调用边界

| 类 | 所在层 | 本批次职责 | 失败/Release 边界 |
|---|---|---|---|
| `LifecycleRegistry.BeginNativeCleanup` | GameBridge/Entity | exact admitted identity 的 `Bound -> Retired`，允许同一 cleanup 事务在 explicit destroy 与 native callback 之间重复观察但不重复写事件 | `Allocated`、restore-waiting、未知 identity 直接拒绝；不接受猜测 state |
| `LifecycleRegistry.CompleteNativeCleanup` | GameBridge/Entity | `Retired -> Tombstoned` 并记录 canonical lifecycle event；已经 Tombstoned 的同一事务幂等返回 | `Bound`/`Allocated` 不能直接完成；保持两阶段顺序断言 |
| `NativeLifecyclePatchAdapter` | GameBridge/Native | `OnCleanUpPrefix` 保存 native cleanup lease，按 exact descriptor 验证并先 Begin 再 Forget；postfix/finalizer 完成 tombstone | world/revision/prefab 不匹配、没有 admitted identity 或 handle 不匹配均 fail-closed；异常 finalizer 仍完成 terminal tombstone，同时保留原 exception |
| `DestructionCoordinator` | GameBridge/Entity | explicit destruction 与 native callback 共享 Begin/Complete seam，避免双写 Retire/Tombstone | 不再拥有第二套独立生命周期转换；native adapter 失败时保留 Retired，下一边界由 terminal/恢复策略处理 |
| `NativeHarmonyBootstrap` | GameBridge/Native/Harmony | 对 `lifecycle.on-clean-up` 同时安装 prefix、postfix、finalizer，保证真实 Harmony callback 具备两阶段边界 | 这只闭合 cleanup callback wiring；不绕过当前 sub-tick、SpawnResource、incubation、reverse patch 的既有 terminal seam |

### 关键不变量

```text
exact identity / observation
    -> BeginNativeCleanup (Bound -> Retired)
    -> native handle Forget
    -> original OnCleanUp
    -> CompleteNativeCleanup (Retired -> Tombstoned)
```

explicit `DestructionCoordinator.Destroy` 复用同一个 Begin/Complete seam，因此不会因为 `KDestroyGameObject` 触发 OnCleanUp callback 而产生第二次 lifecycle event。`LifecycleRegistry.Lookup` 对 Tombstoned identity 保持 `IdentityLookupStatus.Tombstoned`，`LifecycleStateHashContributor` 继续把 state 写入 canonical snapshot；这使两端在 cleanup 后对同一 tombstone 事实进行 hash，而不是把缺失 native handle 误当作 Bound。

snapshot restore 的 `Bound` entry 仍由 `RestoreSnapshot` 转成 `Allocated + RequiresNativeRestoreBinding`；没有经过 `BindAfterNativeRestore` 的实体不能进入 cleanup transition。reservation observer 已在后续批次接入 lifecycle-created production reservation port；因此新的 reservation publication 会先建立 `Allocated` entry，再进入 materialization binding。

### 本批次测试与状态

新增 `ONI_Together.HeadlessTests/LifecycleCleanupContractTests.cs`，以 Roslyn source-backed contract 检查：

- registry 的 Bound→Retired→Tombstoned 两阶段顺序、事件和重复行为；
- restore waiting / Allocated 不能直接 cleanup；
- Native exact identity、observation、Begin→Forget 顺序、postfix/finalizer wiring；
- explicit destruction 只使用同一 lifecycle seam；
- tombstone lookup 与 lifecycle state hash 仍然可见。

该测试已注册到 `ONI_Together.HeadlessTests/Program.cs`，精确执行结果为 `1/1 passed`。它是源码/契约门，不是 Unity native runtime 或双机验收。

本批次完成后的统一离线 Headless 运行结果为 `85/98 passed`、`13` 项失败，原始日志为
`/tmp/oni_final_validation_lifecycle/full-headless.log`。失败项仍是已退休的
`Scripts/Duplicants/MinionMultiplayerInitializer.cs` 与
`Networking/Determinism/DeterministicSimulation.cs` 读取、旧 immigrant RNG/reshuffle 反射形状、旧
world-baseline 根目录探测、旧 catalog/status/Debug UnitTest metadata，以及旧
`PacketHandler.CurrentContext` 断言；本批次 lifecycle contract 未引入新的失败。不能恢复退休 source
或降低新不变量来消除这些失败。

本批次没有改变 `NativeHarmonyBootstrap` 中尚未具备真实实现的 `RequireCurrentIngressBridge`、`ReverseSimEveryTick`、sub-tick producer、SpawnResource callsite 和 incubation ingress 终止边界；因此整体同步架构仍为 `PARTIAL / NO-GO`，不能据此宣称 RWMT 完整 lockstep、双机 hash、重连、Steam、Release UI 或 Workshop 已验收。

## 追加批次：reservation publication 与 LifecycleRegistry admission

### 当前目标

将实体 reservation 的 publication 边界接入生命周期注册表。reservation 不再只是 allocator 的临时 frontier：journal append 成功后，reservation 必须把同一组 immutable identity 以 `Allocated` 状态交给 `LifecycleRegistry`；append 前 abort 不得提前 admission；append 后 publication 失败必须让 registry 与 allocator 一起终止当前 generation。

### 类职责与调用边界

| 类/接口 | 所在层 | 本批次职责 | 失败边界 |
|---|---|---|---|
| `IEntityIdentityReservationLifecycleObserver` | GameBridge/Entity | 定义 abort、journal-commit、publication-poison 三个 typed callback | 不接受无 observer 或 nullable/no-op observer |
| `EntityIdentityReservationPort` | GameBridge/Entity | 由 `LifecycleRegistry` 创建时强制绑定 registry observer；普通 `Reserve` 将该 observer 传入 allocator | 不提供未绑定 observer 的 reservation 路径；删除未被生产调用的 `ReserveObserved`/`ReserveCore` 绕路 |
| `EntityIdentityReservation` | GameBridge/Entity | 保持 `Pending -> Aborted/Committed/Poisoned` 顺序；allocator transition 完成后才通知 observer | callback 失败不回滚已发布 journal；由 host authority terminalize 当前 generation |
| `LifecycleRegistry.OnCommitAfterJournalAppend` | GameBridge/Entity | 对 reservation 的 exact identities 做冲突检查，再逐个 `AdmitCreation` | 任一 identity 冲突或 event sink 失败立即 `_poisoned`；部分 admission 不继续运行 |
| `LifecycleRegistry.OnAbortBeforePublication` | GameBridge/Entity | 只证明 reservation identities 尚未进入 registry | 发现提前 admission 立即 poison；abort 本身不创建 entry |
| `LifecycleRegistry.OnPoisonAfterPublicationFailure` | GameBridge/Entity | 将 registry 标记为 terminal；allocator poison 只由 reservation control 执行一次 | 不再次调用 `PoisonAfterNativeSideEffect`，避免重复 poison 或伪造 native side effect |

### 统一调用顺序

```text
Reserve(descriptors, planReservations)
  -> EntityIdAllocator.Pending
  -> journal append / sequencer commit / command schedule
  -> EntityIdentityReservation.CommitAfterJournalAppend
  -> LifecycleRegistry.AdmitCreation(exact identities)
  -> EntityCreationMaterialization.AdmitCreation (idempotent)
  -> native side effect
  -> LifecycleRegistry.Bind
```

失败分支保持单向：

```text
before journal append:  Abort allocator -> Aborted -> verify no admission
after journal append:   Poison allocator -> Poisoned -> registry terminal
```

`AdmitCreation` 的幂等性是必要的边界：publication callback 先建立 `Allocated` lifecycle entry，command materialization 随后再次确认同一 exact identity 并继续 native binding；不同 revision/world/prefab 或 restore-waiting entry 仍然 fail closed。这样 reservation、journal、materialization 和 lifecycle hash 使用同一 identity，而不是各自生成或推断对象。

### 测试与状态

新增 `ONI_Together.HeadlessTests/EntityReservationLifecycleContractTests.cs`，并在 `Program.cs` 注册 `entity reservations publish through lifecycle admission`。契约覆盖：registry observer 注入、普通 `Reserve` 的绑定 observer、abort 无 admission、commit 后逐个 `AdmitCreation`、poison terminal、production building/world planner 继续使用 lifecycle-created port。

本批次源码已改变，上一候选及其 hash 全部失效。generation assembly provider、真实 native ingress、host/client tick executor、reconnect tail、双机 hash、Steam、Release UI 和 Workshop 仍未闭合，因此整体状态继续为 `PARTIAL / NO-GO`。本批次源码落定后已执行一次新的 Debug/Release/Headless 分层验证；未授权时不 commit、不 push、不部署、不上传 Workshop。

### 本批次一次性验证证据

- `git diff --check`：通过。
- Debug mod build：`Build succeeded`，`0` errors，`5` warnings（既有 MSB3277/DebugConsole 警告）。
- Release mod build：`Build succeeded`，`0` errors，`4` warnings（既有 MSB3277）。
- Headless build：`Build succeeded`，`0` warnings，`0` errors。
- 精确 reservation contract：`1/1 passed`。
- 相邻 lifecycle：`1/1 passed`；Common/Syncing：`2/2 passed`；Native：`2/2 passed`。
- native cleanup exact regression：`1/1 passed`。
- Release audit fixture：`10/10 passed`。
- AgentBridge release isolation：`7/7`（Python unittest）。
- 完整离线 Headless：`86/99 passed`，`13` failures，日志为 `/tmp/oni_final_validation_reservation/full-headless.log`。失败集合仍是退休 source/catalog/status/Debug metadata、world baseline 根目录探测，以及旧 `PacketHandler.CurrentContext` 契约；reservation contract 本身通过，未恢复退休 source 或降低断言。

本批次没有启动游戏、双机 LAN、Steam、Release UI 或 Workshop；没有形成可部署 candidate。上述源码变化使所有旧 candidate/hash 失效，整体仍为 `PARTIAL / NO-GO`。

## 追加批次：HostTickScheduler 全局 command sequence frontier

### 触发问题

审计 `ONIScheduledCommand -> HostTickScheduler -> HostAuthorityTickLifecycle -> ClientPendingTickLedger` 时发现，scheduler 原来只在单个 tick bucket 内检查 `Sequence` 递增。跨 tick 的倒序、重复 sequence，以及 restore 时乱序的 pending command 可能绕过这一层检查；这会让同一 authority generation 的 command stream 失去全局顺序。

### 本批次源码边界

- `ONI_Together/Multiplayer/Host/Simulation/TickAuthority.cs`
  - `HostTickScheduler` 新增 `_scheduledSequenceFrontier`，由 `LastExecutedSequence` 初始化。
  - `Schedule` 在创建/查找 bucket 之前拒绝不同 generation、过期 tick 和 `command.Sequence <= _scheduledSequenceFrontier`；合法 command 才推进 frontier，再写入对应 tick bucket。
  - restore constructor 先检查 pending command 的 `(tick, sequence)` canonical 顺序，再逐项复用 `Schedule`，禁止恢复路径绕过同一 guard。
  - `CommitCompletion` 继续只推进 current tick、last executed sequence 并移除完成 bucket；frontier 保持单调，不回退到已执行 sequence，因此无需维护一个会无限增长的 per-sequence index。

这条边界只约束已存在的 typed scheduled command/tick 执行链。它没有实现或放宽 `NativeHarmonyBootstrap` 的 reverse patch、sub-tick producer、SpawnResource callsite、incubation ingress 或 native layout provider，也没有把 receive/control handler 变成 native executor。

### 独立契约

新增 `ONI_Together.HeadlessTests/TickLifecycleContractTests.cs`，并在 `Program.cs` 注册默认测试和 `tick-contract-red` typed CLI。契约覆盖：

- fresh scheduler 从已执行 frontier 建立 scheduled frontier；
- 跨 tick duplicate/倒序 sequence 在 bucket 写入前 fail-closed；
- restore pending command 复用同一 guard，不能直接向 `_buckets` 注入；
- host tick 的 start publish、native typed execution、state hash、completion publish 顺序；
- client pending start/completion、hash match、apply cursor 和已完成 command 移除顺序。

### 本批次一次性验证证据

- `git -C ONI_Together diff --check` 与新增文件尾随空白检查：通过。
- Debug mod build：成功，`0` errors，`5` warnings（既有 `MSB3277` 与 `DebugConsole.scrollPos`）。日志：`/tmp/oni_tick_scheduler_validation/debug-build.log`。
- Release mod build：成功，`0` errors，`4` warnings（既有 `MSB3277`）。日志：`/tmp/oni_tick_scheduler_validation/release-build.log`。
- Headless build：成功，`0` warnings，`0` errors。日志：`/tmp/oni_tick_scheduler_validation/headless-build.log`。
- 精确 `tick-contract-red`：通过。日志：`/tmp/oni_tick_scheduler_validation/tick-contract.log`。
- 相邻 Common/Syncing：`2/2 passed`。日志：`/tmp/oni_tick_scheduler_validation/adjacent-common-syncing.log`。
- 相邻 deterministic bucket ownership：`0/1`，失败原因是旧契约仍读取已退休的 `Networking/Determinism/DeterministicSimulation.cs`；没有恢复该 source。日志：`/tmp/oni_tick_scheduler_validation/adjacent-bucket.log`。
- Release audit fixture：`10/10 passed`。日志：`/tmp/oni_tick_scheduler_validation/release-audit-fixture.log`。
- AgentBridge release isolation：`7/7 passed`。日志：`/tmp/oni_tick_scheduler_validation/agentbridge-isolation.log`。
- 完整离线 Headless：`87/100 passed`，`13` failures。日志：`/tmp/oni_tick_scheduler_validation/full-headless.log`。失败仍是退休 initializer/determinism source、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根目录、catalog kind/status、Debug UnitTest metadata 和旧 `PacketHandler.CurrentContext` 契约；本批次 tick contract 通过。

源码变化已经使上一候选及其 hash 失效。当前整体状态仍为 `PARTIAL / NO-GO`：没有真实 native ingress、generation assembly provider、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 或 Workshop 验收证据。未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：authoritative journal ordering 与 exclusive cut-tail

### 目标与边界

这一批次把 Host 侧 command/frame/journal 的顺序不变量收敛到同一个 `JournalHead`。它覆盖的是命令准备、frame 构造、journal append、CUT restore 和 seed lineage；没有把接收 handler 伪装成 native executor，也没有扩大到尚未具备真实 ingress 的游戏实体方法。

### 类职责与真实调用链

```text
HostAuthorityCoordinator.CommitProposalLocked
  -> HostAuthorityCommandCommit.PrepareCommandFrames
  -> CommandSequencer.Preview
  -> AuthorityFrameFactory.PreviewCommand
  -> virtual JournalHead commitment chain
  -> HostAuthorityCommandCommit.PublishCommandPlan
  -> AuthoritativeCommandJournal.Append
  -> CommandSequencer.Commit
  -> HostTickScheduler.Schedule
  -> egress handoff
```

恢复路径从持久化 seed 进入同一个边界：

```text
HostAuthorityCoordinator.RestoreRuntimeLocked
  -> AuthoritativeCommandJournal(seed prefix, position, scheduler, cut, tail)
  -> InitializeFromTailAnchor
  -> RestoreSubmission / ValidateRestoredVersions
  -> PrepareFirstRestoredFrame (仅 fresh-genesis completion-after-anchor)
  -> Append
  -> ValidateRestoredHead / ValidateRestoredCutState
```

| 类 | 层级 | 责任 | 失败边界 |
|---|---|---|---|
| `CommandSequencer` | Host/Admission | 只为当前 sequencer 实例预览和签发连续 `SequenceAllocation`，绑定 generation、owner 和单调 tick | 跨 owner、跨 generation、重复/跳号 sequence、tick 回退和溢出均 `SequenceConflict` |
| `AuthorityFrameFactory` | Host/Journal | 从 supplied `JournalHead` 派生下一 `FrameOrdinal`、command sequence、prior commitment 和 envelope commitment | 不接受调用方伪造 published sequence；typed value 重新编码后的 body 必须与 canonical bytes 精确相等 |
| `AuthoritativeCommandJournal` | Host/Journal | 在任何状态写入前检查 frame shape、generation、ordinal、prior commitment、派生 sequence 和重算 commitment | validation 失败不改变 `_frames`、`_head`、pending command 或 open tick |
| `AuthoritativeCommandJournal.RestoreValidation` | Host/Journal | 对 `Published`、`RestoreScheduled`、`Live` 分别验证 CUT tail 的动态索引、scheduler pending、admission floor 和 receipt | 不接受 `RestoreExecuting` 作为可持久化 replay 状态，也不以放宽计数兼容非法 tail |
| `HostAuthoritySeed` | Host/Persistence | 从 anchor commitment 逐 envelope 重算 post-cut lineage，支持 exact empty tail | empty tail 只有在 candidate/head 与 anchor 相同才成立；marker 不重复进入 tail |
| `FreshGenesisTickTransaction` | Host/Simulation | 对 fresh genesis 保存 J1 marker 后的 exclusive tail | retained tail 必须只含 J2 completion；J1 不能再次序列化为 tail frame |

### 全局顺序不变量

- `FrameOrdinal` 由当前 `JournalHead.FrameOrdinal + 1` 派生，不能由调用方传入；`long.MaxValue` 时终止。
- command frame 的 `LastPublishedCommandSequence` 必须是 `head.LastCommandSequence + 1`，并且 typed `ONIScheduledCommand.Sequence` 命中该值。
- tick-start 与 tick-completion frame 不推进 published command sequence；它们保留当前 journal head 的 command frontier。
- 每个 envelope 的 `PriorJournalCommitment` 必须等于当前 head；commitment 使用 frame identity、body 和派生 sequence 重新计算并 exact match。
- 多命令 proposal 先沿 virtual `JournalHead` 完成完整链，publication 才按 `Journal.Append -> Sequencer.Commit -> Scheduler.Schedule` 落地。append 前失败 abort，append 后失败 poison 当前 generation 并 terminalize，不能回滚已发布 journal。
- restore 后 journal head、host position、scheduler last scheduled tick、scheduler pending sequence frontier、open tick 和 applied receipt 必须全部相等或满足同一 typed transition。

### CUT 与 retained tail 的独占边界

`CommandPrefixAnchor.PrefixCommitment` 已经包含 marker frame。`CaptureExactEnvelopeTail` 只保留 `frame.FrameOrdinal > anchor.MarkerOrdinal` 的 frame，因此 marker 不能在 post-cut tail 中重复出现。

| 场景 | anchor | retained tail | restore 入口 |
|---|---|---|---|
| 普通 CUT | CUT tick-start marker 的 commitment | `[tick-start, tick-completion, ...]` | 正常 `AppendTickStart -> AppendTickCompletion` |
| fresh genesis | J1 tick-start marker 的 commitment | `[J2 tick-completion]` | 首帧进入 `PrepareFirstRestoredFrame`，验证 anchor 后临时 arm open tick，再交给 `AppendTickCompletion` |

fresh-genesis 特殊分支只允许首帧为 anchored completion，并精确验证 generation、cut tick、cut sequence、required prefix commitment 和 frame published sequence。它不构成第二套 append 语义，验证后仍由正常 completion append 完成 journal frontier 更新。

### typed body parity

`AuthorityFrameFactory` 持有真实 `CommandCodec`、`TickStartFrameCodec`、`TickCompletionFrameCodec` 和 `SyncRegistry`。command/start/completion typed value 在形成 submission 前必须用同一生产 codec 重编码，再与调用方的 `ImmutablePayload` 做精确相等比较；body 不一致直接报告 `FrameConflict`。这条边界阻止调用方只伪造 envelope bytes 而绕过 typed command/state 的注册表和 wire schema。

### 独立契约与验证状态

新增 `ONI_Together.HeadlessTests/JournalContractTests.cs`，并注册默认测试与 `journal-contract-red` typed CLI。Roslyn source-backed contract 覆盖：sequencer preview/commit owner binding、factory 三参数 virtual-head create、typed body parity、journal append-before-mutation、restore 首帧分支、normal/genesis CUT shape、exclusive tail、empty-tail causal coverage，以及 command publication 的 abort/poison 边界。

本批次源码已改变，前一候选及其 hash 失效。本批次一次性离线验证记录在 `/tmp/oni_journal_validation.ptEw58/`：

- `git diff --check`、批次文件尾随空白扫描和 `ast-grep --lang csharp` 解析通过；`JournalContractTests.cs` 保持 500 行上限。
- Debug mod build：exit `0`，`0` errors，`5` warnings；Release mod build：exit `0`，`0` errors，`4` warnings。日志分别为 `debug-build.log`、`release-build.log`。
- Headless build：exit `0`，`0` warnings，`0` errors；日志为 `headless-build.log`。
- 精确 `journal-contract-red`：`PASS`；精确 `tick-contract-red`：`PASS`。
- 完整离线 Headless：`88/101 passed`，`13` failures；日志为 `full-headless.log`。失败仍是退休 initializer/determinism source、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根目录、旧 catalog kind/status、旧 Debug UnitTest metadata 和旧 `PacketHandler.CurrentContext` 契约；journal、tick、Common/Syncing、lifecycle reservation/cleanup、Native ingress、P14 contract 均通过。
- Release audit fixture：`10/10 passed`；AgentBridge release isolation：`7/7 passed`。日志分别为 `release-audit-fixture.log`、`agentbridge-isolation.log`。

这些结果只证明源码、编译和离线契约边界。真实 native ingress、generation assembly、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 和 Workshop 仍是未验证门禁，整体保持 `PARTIAL / NO-GO`。未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：generation assembly provider boundary

### 本批次的设计决策

generation assembly 的 provider 依赖现在使用一个 typed bundle 表达。bundle 只有在所有必需 provider 都已通过构造器检查后才能创建；production root 不从 slot 中猜测缺失对象，也不使用空实现补齐依赖。

```text
ProductionGenerationAssemblyProviders
  ├─ ProductionGenerationFactoryProviders
  │    ├─ ProductionGenerationSimulationFactory
  │    ├─ ProductionSessionControlFactory
  │    └─ IGenerationCommandPlaneFactory
  ├─ ProductionGenerationRuntimeProviders
  │    ├─ IGenerationPublicationPort
  │    ├─ FreshHostGenesisBootstrapExecutor
  │    └─ ICanonicalNativeLayoutPort
  └─ ProductionGenerationActivationProviders
       ├─ FreshHostActivationPorts
       └─ SessionActivationSources
```

`ProductionGenerationAssemblyProviderIds` 固定 provider 身份，当前缺失项通过 `ProductionGenerationSlots.MissingOperationalProviderIds` 暴露给 root composition。`ProductionGenerationAssemblyCompositionException` 保留 `generation.assembly.providers` seam，并携带缺失 provider ID 列表。root 只有在 `HasOperationalAssembly` 为真时才会进入 `Prepare`；未绑定状态继续 terminal。

### 类职责

| 类 | 所在层 | 责任 | 禁止行为 |
|---|---|---|---|
| `ProductionGenerationAssemblyProviders` | Integration/Runtime | 聚合 factory、runtime、activation 三组 immutable provider | 不接受 nullable provider，不携带 default/no-op/fallback |
| `ProductionGenerationFactoryProviders` | Integration/Runtime | 约束 simulation、session-control、command-plane 三个 factory 的同一 assembly 依赖 | 不创建 control，不复用上一 generation 的 factory |
| `ProductionGenerationRuntimeProviders` | Integration/Runtime | 约束 publication、Genesis executor、native layout 三个 runtime seam | 不绕过 native layout gate，不把 transport 缺失转成空 transport |
| `ProductionGenerationActivationProviders` | Integration/Runtime | 约束 fresh-host 与 client activation source 的长期输入边界 | 不从 legacy session fields 推导 generation material |
| `ProductionGenerationAssemblyProviderBinding` | Integration/Runtime | 将 coordinator 与 lifecycle bridge 作为一个不可拆分的已绑定结果保存 | 不允许只绑定 coordinator 或只绑定 lifecycle |
| `ProductionGenerationSlots` | Integration/Runtime | 在同一锁内一次性构造 coordinator、process slots、assembly services 与 lifecycle bridge，并完成一次性绑定 | 重复绑定、半绑定和跨 generation 替换均 terminal |

### 绑定顺序

```text
typed provider bundle
  -> GenerationAssemblyFactories
  -> GenerationProcessSlots
  -> GenerationAssemblyServices
  -> GenerationAssemblyCoordinator
  -> ProductionSessionLifecycleBridge
  -> ProductionGenerationAssemblyProviderBinding
  -> HasOperationalAssembly
  -> ProductionPersistentRootComposition.Prepare
```

coordinator 构造时先取得 `ICanonicalNativeLayoutPort` 和 exact termination slot，再绑定 termination callback。fresh host 仍执行 `SealFresh -> Genesis simulation -> J0/J1/J2 -> Stage B control -> command plane -> publication -> loop promotion -> slot install -> commit`；client 仍执行 `RequireClientLayout -> verified material -> control -> command plane -> publication -> loaded loop -> slot install -> commit`。任意失败都会清理 unpublished loop、factory、control 和 simulation，publication reservation 在 `finally` 释放。

### exclusive retained tail 一致性

fresh genesis 的 `CommandPrefixAnchor` 已经包含 J1 marker。`FreshHostGenesisBootstrapExecutor`、`FreshHostGenesisContracts`、`FreshGenesisTickTransaction` 和 generation assembly coordinator 现在统一要求 marker-excluded tail 只有 J2 completion 一帧：

```text
J0 root -> J1 TickStart[ControlCut marker] -> J2 TickCompletion
anchor = J1 commitment
retained tail = [J2]
head = J2 commitment
```

恢复首帧仍必须经过 `PrepareFirstRestoredFrame` 的 anchor 校验，不能把 J1 再序列化进 tail，也不能用放宽计数接受两种 tail 形状。

### 当前边界与状态

本批次完成了 provider identity、atomic binding、缺失诊断和 exclusive tail 的源码边界。当时记录的 command-plane/native-transport provider 缺口已在后续批次补上具体 class；`IGenerationPublicationPort`、`IFreshHostControlInputsFactory`、`IClientControlInputsSource` 和 native layout provider 仍没有 production 实例。因此 bundle 当前保持未绑定，`ProductionProcessTopology` 继续在 native layout 或 operational generation assembly 缺失时 terminal。

本批次源码改变后，之前的 candidate 与 hash 全部失效。该批次不产生可部署 candidate，也没有双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 或 Workshop 验收证据。整体状态保持 `PARTIAL / NO-GO`，未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：client tail convergence checkpoint

### 本批次的设计决策

客户端尾部追赶不再在 `PrepareReady` 内分别读取 receive cursor、simulator receipt 和 admission target。`ClientTailReplayer` 现在是这一段数据面的唯一状态 owner，并在 snapshot validated、每次成功 tail frame replay 后生成不可变 `TailReplayCheckpoint`。checkpoint 同时绑定：

```text
ClientEpochBinding
  + received JournalPrefixCommitment
  + AppliedSimulationReceipt
  + immutable TailReplayTarget
  + TargetReached
```

checkpoint 构造时拒绝混用 canonical generation；标记为 final 时必须满足 `received commitment == immutable target`。`ClientSessionRuntime.PrepareReady` 只能消费 `TryCaptureFinalCheckpoint` 返回的 final checkpoint；未达到 target 时直接返回 `TailPageMismatch`，不进入 Prepared proof 或 Ready。这样把 RWMT 风格的“同一有序 command/tick stream 收敛到同一前缀后再放行”落实为一个可审计的 typed 边界，而不是通过多个 getter 的瞬时组合推断成功。

### 类职责

| 类 | 所在层 | 责任 | 禁止行为 |
|---|---|---|---|
| `TailReplayCheckpoint` | Client/Joining | 保存一个 generation-bound、target-bound、可用于 Ready proof 的尾部收敛值 | 混 generation、final checkpoint 不等于 target、携带可变队列或 transport 状态 |
| `ClientTailReplayer` | Client/Joining | 在 `SnapshotValidated -> ReplayingTail` 后接收连续 authority frame，更新 checkpoint，并唯一决定 target 是否已到达 | 超 target、target 后继续收帧、未 final 时导出 Ready proof |
| `ClientSessionRuntime.PrepareReady` | Client | 读取 final checkpoint，构造 `ClientPreparedProof` 并交给 handoff | 直接拼接 cursor/simulator/target 的散落状态，绕过 checkpoint |
| `ClientReadyHandoffService` | Client/Joining | 继续校验 checkpoint 派生 proof 与 Ready token/binding/receipt 的 exact equality | host-only 接受不完整 receipt、漂移 target 或不同 generation |

### 迁移后的链路

```text
published sealed artifact/currentness
  -> native load + deterministic restore + semantic validation
  -> SnapshotValidated
  -> ReplayingTail
  -> TailReplayCheckpoint (target exact)
  -> ClientPreparedProof
  -> ReadyCommitted
  -> Gameplay
```

### 验证状态

新增 `ONI_Together.HeadlessTests/ClientSnapshotTailContractTests.cs`，并注册 `client-snapshot-tail-contract-red` typed CLI 与默认测试。source-backed contract 覆盖 snapshot identity/observation ordering、epoch monotonic admission、world-load one-shot fence、tail checkpoint/overshoot、tail buffer queue/release、exact envelope decode 与 trusted binding、runtime snapshot/tail/Ready 顺序和 Prepared/ReadyCommitted proof equality。

本批次源码改变后，provider-boundary 批次之前的 candidate/hash 全部失效。下一次统一验证后，仅记录编译与离线契约结果；真实 native carrier、generation provider wiring、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 和 Workshop 仍不得由静态 contract 推断为通过。整体状态保持 `PARTIAL / NO-GO`，未授权时不 commit、不 push、不部署、不上传 Workshop。
