# 18.17.9-18.17.13 client restore、activation terminal 与 Release ownership 迁移批次（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.17 当前源码基线的类设计冻结（implementation contract）](../batches/09-source-baseline-implementation-contract.md) · 下一册：[18.18 冻结：scheduled-command admission/execution frontier](../batches/11-scheduled-command-admission-frontier.md)

### 18.17.9 client restore execution 迁移批次（2026-08-01）

源码 caller 审计发现 `ClientRestorePlanExecutor` 之前没有进入真实生产入口。生产绑定的唯一 client
 runtime seam 是 `MultiplayerPersistentRoot.BindClientSession`，它通过
 `IClientSessionRuntimeFactory.Create` 创建 runtime。该入口此前直接按 `ExecutionKind` 分支，
 会让 `Read -> Validate -> CreateCursors -> execution` 只存在于孤立 executor 中。

本批只修复这一条 client restore execution 边界：

- `ClientSessionRuntimeFactory.Create` 委托给 `ClientRestorePlanExecutor.Execute`，传入同一个
  factory 实例和 root-owned `IClientAppliedCheckpointStore`。
- executor 对 `AppliedCheckpointStore` 只执行一次 exact `Read`，再创建 epoch、运行
  `ValidateForAdmission` 或 `ValidateForPlan`、调用 `CreateCursors`，最后 typed dispatch 到
  `CreateColdStart` 或 `CreateLiveRebind`。
- executor 不再递归调用 `runtimeFactory.Create`，也不重新构造 `ClientSessionRuntimeFactory`。
- Fresh 仍固定为 `AdmissionSnapshot + ColdNativeSnapshot + revision-0 checkpoint`；Reconnect
  仍要求 durable checkpoint 和 native-world rebind proof。仓库没有真实 Native rebind port 时，
  `CreateLiveRebind` 保持 terminal，不能回退到 `StartNativeLoad`。

独立 Headless 契约 `client-restore-execution-contract-red` 覆盖 factory delegation、single
checkpoint read、validation/cursor/dispatch 顺序、Fresh 矩阵、Reconnect terminal 和禁止递归。
该 route 的 Headless build 为 0 warnings/0 errors，CLI 为 PASS；这只证明源码契约，不证明真实
native-world rebind 或双机运行时验收。

本批没有解除 generation root 的 `IFreshGenesisNativeStepPlanSource` blocker，没有改变
Common/Host/Client/GameBridge/Native/Integration ownership，也没有生成候选、部署、commit、push 或
Workshop 包。源码变化使之前 candidate/hash 失效。

最终分层离线验证（同一源码批次，仓库根目录 `/Users/eric/OxygenNotIncludedMod/ONI_Together`）：

- production Debug：exit 0，0 errors，5 个既有 MSB3277/System.Net.Http 与 DebugConsole warnings；
- production Release：exit 0，0 errors，4 个既有 MSB3277 warnings；
- 实际 Release DLL audit：`release-audit` 返回 `success=true`、protocol `13`、5 个 session manifest
  types 齐全、legacy packet/非 embedded resource/forbidden marker/string/symbol 均为 0；该 audit
  在已安装 ONI Managed 程序集目录作为 resolver 工作目录运行；
- Headless build：exit 0，0 warnings，0 errors；
- 本批精确 route `client-restore-execution-contract-red`、相邻
  `p13-admission-mode-restore-plan-contract-red`、`ready-claim-send-linearization-contract-red`、
  `authority-delivery-receipt-contract-red`、`generation-command-plane-transport-contract-red`：全部 PASS；
- 默认 Headless：`99/113 passed`，14 failures；失败原因为已删除的
  `MinionMultiplayerInitializer.cs`/`DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle 与
  world-baseline root 假设、actual catalog/status/Debug UnitTest metadata、`CurrentContext` 和旧
  world/entity lifecycle contract。该 suite 没有被跳过，失败也没有被改成通过。

该结果只完成源码和离线契约门禁，不能替代真实游戏运行时验收；当前仍为 `PARTIAL / NO-GO`。

### 18.17.10 session client activation terminal/release 迁移批次（2026-08-01）

本批沿着真实生产 caller `ProductionSessionControl.TryActivateClient` 闭合 client activation
的 terminal 与 Release 边界。它不是新的 transport family，也不是对 native/provider 缺口的兼容层；
它只把已经构造的 typed client request、generation owner 和 activation slot 放进同一条一次性状态机。

源码 ownership 与调用顺序固定为：

```text
GenerationRuntime.TryActivateClient
  -> ProductionSessionControl.TryActivateClient
  -> NativeTransportActivationPort.TryActivateClient
  -> ClientSessionActivationSlot.TryArm
  -> SessionControlIngress.TryStartHello/TryStartReconnect
  -> ClientSessionActivationSlot.Advance
  -> carrier resolve
  -> typed Hello/Reconnect start
```

`ClientSessionActivationRequest` 只允许一个 external route：explicit native transport
configuration 加 `ClientHello` XOR `ClientReconnect`。`ClientSessionActivationSlot` 的状态
只有 `Unarmed -> HelloArmed|ReconnectArmed -> Starting -> Started`，或任意未完成路径进入
`Terminal`；重复 arm、无效 route、carrier lookup 异常、Hello/Reconnect start 异常和 start=false
均 terminalize。异常不会从 activation slot 逃逸为未清理的 `Starting`，并且
`ISessionControlIngress.TerminateClient` 通过 `_clientTerminationIssued` 最多发出一次。

generation control 同时拥有 activation 的 release 责任：

- `TryActivateClient` 在调用 native transport 前先取得 `_clientActivationOwned`，从而让并发
  `Terminate`/`Release` 不能跳过尚未 arm 的 client slot；
- `Terminate` 与 exact-owner `Release` 都经过 `TryCloseClientActivation`，用
  `_clientActivationCloseIssued` 线性化 `ClientActivation.Terminate()`，然后才结束 dispatch、
  native lifecycle 和 generation owner；
- `AdvanceClientAfterPump` 只允许 `Started`、`AlreadyStarted`、`AwaitingHostCarrier` 留在 live
  generation；slot 的 `Terminal` 结果回到 `TryPump` 后立即 terminalize，不能重试或回退到旧 packet。

独立 Headless source-backed contract 为 `p13-client-session-activation-contract-red`，覆盖
request XOR、carrier/start fail-closed、invalid/duplicate arm、slot terminal delegation、generation
activation ownership、terminate/release one-shot close 以及 pump result 白名单。该契约证明的是
类间顺序和源码不变量，不证明 native transport、ONI world carrier、双机 LAN/Steam 或完整存档。

本批未填补 `IFreshGenesisNativeStepPlanSource`、native-world reconnect rebind、checkpoint
durability、snapshot/tail execution 或 deterministic command/tick 全量接入；没有增加 default/no-op、
reflection、fallback、DebugTools/AgentBridge 生产依赖。源码变化使先前 candidate/hash 失效，未生成、
部署、commit、push 或上传 Workshop；当前仍为 `PARTIAL / NO-GO`。

最终分层离线验证（同一源码批次，最后一次运行）：

- production Debug build：exit 0，0 errors，5 个既有 reference-conflict/DebugConsole warnings；
- production Release build：exit 0，0 errors，4 个既有 MSB3277 warnings；
- Headless build：exit 0，0 warnings，0 errors；
- 精确 `p13-client-session-activation-contract-red` 与相邻
  `client-restore-execution-contract-red`、`p13-admission-mode-restore-plan-contract-red`、
  `ready-claim-send-linearization-contract-red`、`authority-delivery-receipt-contract-red`、
  `generation-command-plane-transport-contract-red`：全部 PASS；
- 默认 Headless 实际运行：`99/113 passed`，14 failures，日志为
  `/tmp/oni_together_activation_batch_final/full_headless.log`。失败集中在已删除的
  `MinionMultiplayerInitializer.cs`/`DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle、
  world baseline root 假设；没有跳过或削弱断言；
- Release DLL `release-audit`：exit 0、`success=true`、protocol 13，5 个 session manifest types 齐全，
  legacy packet、非 embedded resource、forbidden type/string/symbol 均为 0；`release-audit-fixture`
  为 `10/10 passed`；
- `git diff --check`：exit 0；本批 production 文件无 AgentBridge/DebugTools/Reflection/Fallback
  token。没有启动/重启游戏，没有部署、候选冻结、commit、push 或 Workshop 上传。

该结果只关闭本批的源码与离线契约门禁；双机 LAN、Reconnect native-world rebind、两端 hash、完整
存档、Steam、Release UI、Workshop stage 和唯一 candidate hash 仍未验证，状态保持 `PARTIAL / NO-GO`。

### 18.17.11 session client applied-checkpoint Release ownership 迁移批次（2026-08-01）

本批只处理 client applied-checkpoint 的生命周期边界。问题不是“某个 reset 少调用一次
`Clear`”，而是 transient transport fault、session reset、同身份 reconnect、异身份替换和
显式 Release 对同一个 durable checkpoint owner 的语义不同。若在 fault/reset 路径清理，重连
无法读取追赶依据；若永不清理，显式结束 session 后会留下可被下一代误读的 durable state。

#### 真实生产 caller 与类职责

```text
HandleTransportFault
  -> ResetSession
  -> ResetSessionCore
  -> ClientSessionSlot.Reset
       (detach active runtime, retain _checkpointOwner, terminate runtime)

explicit ReleaseSessionCheckpoint
  -> ClientSessionSlot.ReleaseCheckpoint
  -> ClientSessionRuntime.ReleaseCheckpoint
  -> ClientAppliedCheckpointCoordinator.ReleaseCheckpoint
  -> IClientAppliedCheckpointStore.Clear(checkpoint.Identity)
  -> ResetSessionCore
```

`MultiplayerPersistentRoot.ResetSession` 和 transport fault 只执行 transient reset，不触碰
store；`MultiplayerPersistentRoot.ReleaseSessionCheckpoint` 是唯一的 root-level Release 入口，
先让 client boundary 完成 checkpoint Release，再做 session reset。`MultiplayerRuntimeBootstrap`
只提供 typed route，不从 bootstrap 直接查找 store、Application 路径或持久化文件。

`ClientSessionSlot` 拥有 runtime 与 checkpoint owner 的边界：

| 场景 | `_runtime` | `_checkpointOwner` | durable store |
| --- | --- | --- | --- |
| active session | current runtime | current runtime | 保持当前 checkpoint |
| fault/reset | `null` | retired runtime | 保留，供 reconnect 读取 |
| same-identity Bind | new runtime | new runtime | 不 Clear，表示 owner adoption |
| different-identity Bind | new runtime only after old release | new runtime | 先 Clear old identity，失败则不发布新 runtime |
| explicit Release | detached | cleared after success | `Clear(identity)` exactly once |

`ClientSessionRuntime.CheckpointIdentity` 是从 coordinator checkpoint 派生的 typed identity，
用于 Bind 的 exact comparison，禁止用 peer、generation 或日志文本近似判断。不同 identity 的
替换在新 runtime 发布前调用旧 owner 的 Release；Clear 失败时旧 owner 仍可重试，且新 runtime
不会被部分发布。`ClientAppliedCheckpointCoordinator.ReleaseCheckpoint` 在 state gate 内以
`_checkpointReleased` 做 one-shot guard；只有 store Clear 成功后才置位。runtime 的
`ReleaseCheckpoint` 先 Clear，再在尚未 terminal 时终止 command plane，避免“先 terminal、后
无法清理”的失序。

#### 不变量与故障边界

- transient `ResetSession`、`ResetSessionCore`、`HandleTransportFault`、runtime `Terminate`
  和 slot `Reset` 都不得调用 store Clear；它们只断开运行时所有权并保留 durable checkpoint。
- explicit Release 对 active 或 retired owner 都有效；成功后 owner 被移除，重复 Release 不再
  发送第二个 Clear；Clear 抛错时 owner 保留，调用方可在同一边界重试，不能吞异常或回退为
  no-op。
- same-identity reconnect 必须 adoption，不得 Clear 后重新创建空 checkpoint；different-identity
  replacement 必须先完成旧 identity 的 Release，避免两个身份同时拥有同一 slot 的 durable state。
- Release 与 `ResetSessionCore` 的顺序固定为 `Release -> Reset`；不把进程 Teardown、日志
  推断或下一次 Bind 当作 Release 的替代入口。
- 该批不改变 `ClientAppliedCheckpointCoordinator.Restore` 的 live rebind 事实：仓库仍没有真实
  native-world rebind port，Reconnect materialization 仍在该边界 terminal fail-closed。

独立 Headless 契约 `client-checkpoint-release-contract-red` 以 Roslyn source contract 覆盖：
typed root route、Clear-before-Terminate、one-shot guard、fault/reset 禁止 Clear、owner retention、
same-identity adoption、different-identity release-before-publish 以及 Clear 失败后的 owner
保留。它验证的是类间顺序和源码不变量，不等价于文件重启、native world rebind、双机 LAN、
Steam 或两端 hash 验收。

本批源码变化使所有先前 candidate/hash 失效；没有生成、冻结、部署、commit、push 或上传
Workshop。Release DLL、Workshop 包和运行时仍须独立验证 AgentBridge/DebugTools 类型、字符串、
元数据和调试产物的完全隔离。整体状态继续为 `PARTIAL / NO-GO`，因为真实 client reconnect
native-world rebind、完整存档、双机 LAN/Steam、Release UI、Workshop 和唯一 candidate hash
尚未通过门禁。

最终分层离线验证（同一源码批次，日志目录 `/tmp/oni_checkpoint_release_final_20260801`）：

- production Debug：exit 0，0 errors，4 个既有 MSB3277 warnings；
- production Release：exit 0，0 errors，4 个既有 MSB3277 warnings；
- Headless Debug/Release：均 exit 0，0 warnings，0 errors；
- 精确 `client-checkpoint-release-contract-red` 与相邻
  `client-restore-execution-contract-red`、`p13-admission-mode-restore-plan-contract-red`、
  `ready-claim-send-linearization-contract-red`、`authority-delivery-receipt-contract-red`、
  `generation-command-plane-transport-contract-red`：全部 PASS；
- 默认 Headless 实际运行：`100/114 passed`，14 failures，日志为
  `/tmp/oni_checkpoint_release_final_20260801/headless-full.log`。失败集中在已删除的
  `MinionMultiplayerInitializer.cs`/`DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle、
  world baseline root、actual catalog/status/Debug UnitTest metadata、`CurrentContext` 和旧
  world/entity lifecycle assertion；新增 checkpoint Release 契约通过，未跳过或削弱断言；
- 当前 Release DLL 的直接 `release-audit` 已尝试但 exit 134，Mono.Cecil 无法解析外部
  `Assembly-CSharp-firstpass`；本机没有可用 ONI Managed resolver，因此不把 Release 字节审计包装成
  GO。`release-audit-fixture` 独立 `10/10 passed`，但它不替代真实 DLL audit；
- `git diff --check`：exit 0。没有启动或重启游戏，没有部署、候选冻结、commit、push 或 Workshop
  上传。源码变化已使先前 candidate/hash 失效。

### 18.17.12 session Native building lifecycle native ingress 迁移批次（2026-08-01）

本批把 Native 建筑生命周期的三个真实 native 调用点从旧的 `Patches/ToolPatches` 组织迁入
production `Multiplayer/GameBridge/Native`，并接入同一条“提案 -> 权威命令 -> typed executor”路径。
这不是给单个报错加 Prefix；三个动作必须共享 target、binding、causal sequence、execution permit
和 Release/source-boundary 不变量。旧 patch 根目录仍不属于 production compile graph，因此不会
通过保留旧入口来掩盖新旧两套语义并存。

#### 真实 caller 与类职责

提案入口的生产调用链冻结为：

```text
NativeHarmonyTargetCatalog.Create
  -> NativeProductionIngressCatalog.BindTools
  -> NativeSyncPatchRegistryFactory / HarmonySyncBridge
  -> NativeHarmonyBootstrap.InstallPrepared
  -> PatchToolProposalIngress
  -> NativeToolProposalIngress Prefix
  -> NativeWorldProposalTargetCapture
  -> NativeProposal
  -> ProposalRegistry / host planner
```

权威命令执行链冻结为：

```text
NativeToolExecutionCatalog
  -> NativeToolCommandPorts
  -> IHarmonyExecutionPermitIssuer.PermitExecution
  -> exact native method / Trigger
```

三个 ingress 的精确接口、proposal route 和 native seam 如下：

| 用户动作 | Native exact target | proposal / commit route | typed capture 与执行 |
| --- | --- | --- | --- |
| queue deconstruction | `Deconstructable.QueueDeconstruction(bool)` | `BuildingLifecycleProposal` / `BuildingQueueDeconstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.QueueDeconstruction`；permit 内调用 `QueueDeconstruction(true)` |
| cancel deconstruction | `Deconstructable.CancelDeconstruction()` | `BuildingLifecycleProposal` / `BuildingCancelDeconstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.CancelDeconstruction`；permit 内调用 `CancelDeconstruction()` |
| cancel construction | `Constructable.OnCancel(object)` | `BuildingLifecycleProposal` / `BuildingCancelConstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.CancelConstruction`；permit 内调用 `gameObject.Trigger(2127324410)` |

`NativeToolProposalIngress` 只接受 catalog 已注册的三个 Prefix。`QueueDeconstruction` 的
`userTriggered == false` 是游戏内部调用，直接保留原生内部路径；只有用户触发路径构造提案。
三个 Prefix 都先通过 `ToolHarmonyIngressBindings.BuildingLifecycle(action)` 取得冻结 binding，
再由 `HarmonySyncBridge.Enter` 统一决定“提案并转入 host authority”或“在已授权执行 permit
内让原生调用继续”。它不创建旧 packet、不查字符串类型、不从日志推断 target，也不创建
default/no-op proposal route。

#### 跨 caller 的不变量

- **Exact native ingress**：catalog 同时冻结 declaring type、方法名、返回值和完整参数；
  `NativeWorldProposalTargetCapture` 必须返回精确 `CommandScope.Building` 的 `SyncTargetId`，
  捕获失败立即抛出，禁止把没有 target 的提案发布给 host。
- **Binding 一致性**：Prefix、proposal route、commit route 和 executor 只能由同一组 typed
  `ToolHarmonyIngressBindings` 提供；Bootstrap 只按三个稳定 target id 调用 `PatchPrefix`，不允许
  额外 reflection-by-name 或隐藏旧入口。
- **Causal sequence**：每个 native proposal 都带 `BuildingLifecycleProposal` codec 编码的
  payload 和单调 `NextCausalKey()`；sequence 溢出直接 fail-closed，不回绕、不复用旧 key。
- **Permit 覆盖**：queue、cancel-deconstruction、cancel-construction 三个 mutation case
  全部在 `_permits.PermitExecution(_ingress.BuildingLifecycle(commit.Action))` 内调用原生方法。
  不能只保护前两个动作，否则 host commit 可绕过 Harmony recursion guard 造成重复提案。
- **Ingress 边界**：bridge 或 typed runtime 尚未安装时，Prefix 不宣称同步成功，只保留游戏原生
  调用；runtime 已安装但 target、binding 或 codec 不满足时直接失败，禁止 fallback、重试或
  旧 `Networking` packet 旁路。
- **Source ownership**：production graph 继续只包含 `Configuration.cs`、`Diagnostics/**/*.cs`、
  `Multiplayer/**/*.cs`、`MultiplayerMod.cs` 和 `STRINGS.cs`；旧 `Patches/`、`Networking/`、
  `Scripts/`、测试源不会重新进入 production。DebugTools 仍由 Debug-only item group 管理。

这批没有把“有三个 Harmony Prefix”包装成完整 RWMT lockstep。native producer/layout callback
仍由 `UnavailableNoSafeHarmonyCallback` 保持 terminal，generation root 的
`IFreshGenesisNativeStepPlanSource`/native layout closure 仍未 operational；snapshot/tail 的
语义执行、Reconnect native-world rebind、全量 tick command stream、RNG/state hash 也未因此批
自动成立。该批只证明建筑生命周期这一条真实可达 ingress/executor seam 已按类设计接入。

#### 本批代码与测试文件

- production：`Multiplayer/GameBridge/Native/Harmony/NativeToolProposalIngress.cs`、
  `Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs`、
  `Multiplayer/GameBridge/Native/NativeToolCommandPorts.cs`；
- contract test：`ONI_Together.HeadlessTests/NativeBuildingLifecycleIngressContractTests.cs`，
  通过 Roslyn AST 检查三种 Prefix 的签名、typed capture、三次 exact `PatchPrefix`、三种
  permit/native call、catalog route、binding route 和 source ownership；
- CLI route：`native-building-lifecycle-ingress-contract-red`；
- `.codex_handoff.md` 记录本批 ownership、失败过的测试断言修正、验证命令和恢复入口。

#### 最终离线验证与剩余门禁

同一源码批次最后一次验证得到：

- production Debug build：exit 0，0 errors；保留既有 reference-conflict warnings；
- production Release build：exit 0，0 errors；保留既有 MSB3277 warnings；
- Headless Debug/Release build：均 exit 0，0 warnings，0 errors；
- 精确 `native-building-lifecycle-ingress-contract-red`：PASS；相邻
  `client-checkpoint-release-contract-red`、`client-restore-execution-contract-red`、
  `p13-admission-mode-restore-plan-contract-red`、`ready-claim-send-linearization-contract-red`、
  `authority-delivery-receipt-contract-red`、`generation-command-plane-transport-contract-red`：
  全部 PASS；
- 默认 Headless 全套：`101/115 passed`，14 个既有失败，日志为
  `/tmp/oni_native_full_headless_20260801_final.log`。失败集中在 retired source 路径、旧 immigrant
  RNG/reshuffle、actual catalog/status/Debug UnitTest metadata、`CurrentContext` 和既有
  world/entity lifecycle assertion；没有跳过或降低断言；
- `release-audit-fixture`：`10/10 passed`。真实 Release DLL `release-audit` 已尝试但被本机
  缺少 `Assembly-CSharp-firstpass` 的 Mono.Cecil resolver 阻塞（exit 134），所以不能把 fixture
  结果包装成真实 Release GO；
- `git diff --check`：exit 0；新增生产入口不含 AgentBridge/DebugTools 字符串或调试产物依赖，
  只有既有 Bootstrap 的 `System.Reflection.MethodInfo` catalog plumbing；文件行数保持在仓库
  上限内。没有启动/重启游戏，也没有部署、候选冻结、commit、push 或 Workshop 上传。

源码变化已使所有旧 candidate/hash 失效。本批状态仍为 **`PARTIAL / NO-GO`**：真实双机 LAN、
Reconnect native-world rebind、两端 state hash、完整存档、Steam、Release UI、最终 Workshop
包和唯一 candidate hash 均未验收；native producer/layout 与完整 deterministic command/tick
lockstep 仍是后续必须单独闭合的架构边界。

### 18.17.13 EntityLifecycleCommand 四态执行迁移批次（2026-08-01）

本批沿着已经存在的 Native production registration caller，把 `EntityLifecycleCommand` 从只执行
`Create` 推进到四态协议中的三个可验证执行态：`Create`、`BindExisting` 和 `Tombstone`。
`ApplyState` 保留显式 terminal，因为当前 GenericPrefab、ElementResource 和 Building 都没有真实
native state-application seam。这里的状态是代码和离线契约的状态，不能推导出完整 RWMT
deterministic tick lockstep。

#### 真实构造链与文件边界

本批的唯一 production owner 链冻结为：

```text
NativeProductionNativeRuntime
  -> NativeProductionBoundary.NativeTargets
  -> NativeDestructionNativeAdapter
  -> DestructionCoordinator
  -> NativeToolsRegistrationSource
  -> EntityLifecycleExecutionCatalog
  -> SyncRegistryBuilder / NativeMutationCommandExecutor
```

职责边界如下：

| 类 | 责任 | 明确禁止 |
| --- | --- | --- |
| `IEntityLifecycleOperationLookup` | 按 operation、target 和 exact identity 查询允许的生命周期状态 | 把普通 `IIdentityLookup.Lookup` 改成对 restore-pending 实体可见，扩大其他命令的可见范围 |
| `LifecycleRegistry` | 持有 generation 内 identity、状态和 `RequiresNativeRestoreBinding`；提供 operation-aware lookup 和 poison | 返回模糊 identity、把 `Allocated` 当作已绑定、在 poison 后继续接受命令 |
| `EntityLifecycleTargetResolver` | 验证 family、scope、identity、operation 状态和 native handle；产出 typed existing/creation target | 通过日志、字符串或反射猜测 native target |
| `EntityLifecycleCommandExecutor` | 把 `BindExisting` 和 `Tombstone` 接到真实生命周期 owner；把 `Create`/`ApplyState` 交给 materializer registry | 自己创建第二份 registry、绕过 `NativeMutationCommandExecutor` 或把 unsupported state 当成功 |
| `DestructionCoordinator` | 线性化 `BeginNativeCleanup -> native Destroy -> CompleteNativeCleanup`；失败后 poison | native side effect 后返回成功、吞掉 completion 异常、重试已污染 generation |
| `NativeProductionNativeRuntime` | 唯一构造 `DestructionCoordinator`，使用 `NativeDestructionNativeAdapter` 和共享 mutation gate | static/default/no-op destruction owner，或在 registration source 内重复构造 |
| `NativeToolsRegistrationSource` | 沿现有 production composition 注入同一个 destruction owner | 通过全局查找、隐式默认参数或独立生命周期 registry 连接 catalog |

#### operation-aware 状态矩阵

`LifecycleRegistry.Lookup(EntityLifecycleOperation, SyncTargetId)` 先检查 scope、net id、revision、
world、prefab hash 和 tombstone，再按 operation 判断状态：

| operation | 允许状态 | native handle 要求 | executor 动作 |
| --- | --- | --- | --- |
| `Create` | planned creation target，不走 existing lookup | 由 materializer 在创建过程中绑定 | family materializer 创建，返回 exact `ExpectedBindingDescriptor` |
| `BindExisting` | `Allocated` 且 `RequiresNativeRestoreBinding == true` | `ValidateBoundTarget` 必须成功，表示 restore patch 已绑定 exact native object | `BindAfterNativeRestore(identity, ExpectedBindingDescriptor)` |
| `ApplyState` | `Bound` | `ValidateBoundTarget` 必须成功 | 进入 materializer `ApplyState`；当前三类 materializer 直接 terminal |
| `Tombstone` | `Bound` | `ValidateBoundTarget` 必须成功 | `DestructionCoordinator.Destroy(identity, existingTarget)` |

`BindExisting` 不接受普通 `Allocated`，防止未完成 native restore 的对象被命令面伪装成已存在实体。
`Tombstone` 不接受 `Retired` 或 `Tombstoned`，避免重复发布 native destroy。`Tombstoned` 始终
映射为 terminal target failure。

#### 原生销毁和 poison 边界

`DestructionCoordinator` 在同一个 mutation gate 作用域内执行：

```text
BeginNativeCleanup(identity)
  -> NativeDestructionNativeAdapter.Destroy(existingTarget)
  -> CompleteNativeCleanup(identity)
```

原生 destroy 或完成事件任一步抛异常，都会调用
`LifecycleRegistry.PoisonAfterNativeSideEffect(identity)`，随后抛出 terminal
`InvalidOperationException`。`PoisonAfterNativeSideEffect` 使用 `try/finally` 强制写入
`_poisoned = true`，即使 allocator 的 poison 过程本身失败，当前 generation 也不会继续接受命令。
原生回调已经自行推进到 `Retired/Tombstoned` 时，coordinator 的状态转移保持幂等检查；它不把
重复完成当成新的成功执行。

#### 跨调用方不变量

- **Exact identity**：resolver 先比较 command identity 与 target identity，再调用 native handle port；
  operation-aware lookup 不能只按 net id 命中。
- **Restore 顺序**：snapshot restore 将原来的 `Bound` 转成
  `Allocated + RequiresNativeRestoreBinding`；Native lifecycle patch 先绑定 exact native object，
  `BindExisting` 才能把状态推进回 `Bound`。
- **Tombstone 顺序**：命令执行不会直接写 `Tombstoned`；必须经过 native cleanup 和 lifecycle
  completion，原生失败时转入 poisoned generation。
- **唯一 owner**：`NativeProductionNativeRuntime` 是全生产图中唯一 `new DestructionCoordinator(...)`
  位置；registration source 只传递引用。
- **Unsupported state**：没有 `ApplyState` native adapter 时，materializer 统一抛出 terminal
  exception；不生成空 patch、不复制 snapshot 字段、不猜测游戏方法。
- **Release 边界**：本批新增文件只在 `Multiplayer/**/*.cs` production graph 内；没有引入
  `DebugTools`、AgentBridge、调试字符串或 Workshop 元数据。

#### 本批源码与契约测试

生产改动：

- `Multiplayer/GameBridge/Entity/IdentityLookup.cs`：新增 typed operation-aware lookup contract；
- `Multiplayer/GameBridge/Entity/LifecycleRegistry.cs`：实现四态 operation lookup 和强制 poison；
- `Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs`：resolver/executor 接入
  `BindExisting`、`Tombstone` 和统一 destruction owner；文件 physical lines 480；
- `Multiplayer/GameBridge/Entity/NativeMaterializers.cs`：销毁两阶段事务和 failure poison；
- `Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs`：唯一构造 destruction
  owner；
- `Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs`：沿真实 caller
  注入 shared owner。

测试改动：

- `ONI_Together.HeadlessTests/EntityLifecycleCommandContractTests.cs`：迁移旧契约以匹配 typed
  operation lookup，同时保留 codec、scope、materializer 和 fail-closed 断言；
- `ONI_Together.HeadlessTests/EntityLifecycleExecutionContractTests.cs`：Roslyn AST 锁定状态矩阵、
  executor seam、destruction poison、唯一 owner 和 `ApplyState` terminal；
- `ONI_Together.HeadlessTests/Program.cs`：新增
  `entity-lifecycle-execution-contract-red` route。

#### 离线结果与未关闭门禁

本批源码完成后，精确契约、production build 和 HeadlessTests build 均已执行。结果、完整日志路径和
默认全套离线测试结果记录在 `.codex_handoff.md`。本批没有启动或重启游戏，也没有进行双机 LAN、
Reconnect native-world rebind、两端 hash、完整存档、Steam、Release UI、Workshop 或 candidate
freeze 验收。真实 native producer/layout callback、generation provider root 和完整
deterministic command/tick lockstep 继续保持 `PARTIAL / NO-GO`。

最终分层验证补充如下：Headless Debug build 为 0 warnings、0 errors；
`entity-lifecycle-command-contract-red`、`entity-lifecycle-execution-contract-red` 和
`native entity cleanup` 均通过。新增 operation-aware `Lookup` overload 后，两个旧 Roslyn
selector 曾因只按方法名取 `Single` 而失败；测试端已增加按首参数类型选择的通用 selector，明确选择
`Lookup(SyncTargetId)`，没有改动 production API，也没有删除或降低断言。修正后的默认 Headless
全套为 `101/115 passed`，14 个失败与本批无关，仍集中在 retired source 路径、旧 immigrant
RNG/reshuffle、actual catalog/status/Debug UnitTest metadata、`CurrentContext` 和既有
`world/entity` lifecycle source-token 断言。该结果仍不能替代真实双机、Reconnect、hash、完整
存档、Steam、Release UI 或 Workshop 验收。
