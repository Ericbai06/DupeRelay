# 18.19-18.21 Release DLL audit resolver、ElementResource native spawn 与 client checkpoint coordinator（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.18 冻结：scheduled-command admission/execution frontier](../batches/11-scheduled-command-admission-frontier.md) · 下一册：[18.22-18.25 generation provider closure、root owner assembly、Native ingress wiring 与 reconnect rebind（2026-08-01）](../batches/13-provider-closure-and-reconnect-rebind.md)

## 18.19 Release DLL audit resolver 迁移批次（2026-08-01）

### 18.19.1 触发问题和边界

上一轮真实 Release DLL audit 在读取 custom attribute 时，因为 CLI 没有给 Mono.Cecil 配置 ONI
Managed assembly resolver 而抛出 `AssemblyResolutionException`。这个失败不能用 fixture 通过替代。边界
固定在 Headless audit tool：不改变 ONI production mod 的同步语义，不绕过 Release binary audit，不允许
用环境变量或默认目录猜测 Managed 路径。

### 18.19.2 typed CLI 和 resolver 合同

`ReleaseAssemblyAudit.RunCli` 现在只接受：

```text
release-audit --assembly <path> --marker-file <path> --managed-dir <path>
```

执行顺序固定为：

1. 验证参数顺序、目标 DLL、marker 文件和显式 Managed 目录；
2. 要求目录中存在 `Assembly-CSharp.dll` 与 `Assembly-CSharp-firstpass.dll`；
3. 创建 `DefaultAssemblyResolver`，只加入该显式目录；
4. 使用 `ReaderParameters { AssemblyResolver = resolver }` 读取 Release DLL；
5. 依赖解析失败返回 exit `2` 和结构化错误，不返回 fixture 结果，也不吞掉审计异常；
6. 保持 protocol、manifest、legacy packet、resource、type、string、symbol 和 marker digest 的既有
   断言不变。

fixture 也通过同一 typed CLI：每次创建临时 Managed 目录，放入两个明确命名的依赖文件；缺少参数、
目录不存在和缺少 `Assembly-CSharp-firstpass.dll` 都必须 fail closed。fixture 只验证 CLI contract，不能
代表 ONI production runtime 或 Workshop stage。

### 18.19.3 本批文件 ownership

审计实现只改动 `ONI_Together.HeadlessTests/ReleaseAssemblyAudit.cs`；独立测试只改动
`ONI_Together.HeadlessTests/ReleaseAssemblyAuditFixtureTests.cs`。没有改动 `Multiplayer` production
sync graph、Unity/Harmony ingress、Reconnect、EntityLifecycle producer 或 Native sub-tick callback。

### 18.19.4 最终离线证据

- production Debug build：exit `0`，4 个既有 reference warning；
- production Release build：exit `0`，4 个既有 reference warning；
- Headless Debug/Release build：均 exit `0`，0 warning、0 error；
- `release-audit-fixture` Debug/Release：均 `13/13 passed`；
- 精确 route：`p13-client-session-activation-contract-red`、
  `client-scheduled-command-frontier-contract-red` 均 PASS；
- 相邻 route：`tick-contract-red`、`journal-contract-red`、
  `client-applied-checkpoint-contract-red`、`client-restore-execution-contract-red`、
  `client-checkpoint-release-contract-red` 均 PASS；
- 真实 Release DLL audit 使用显式 ONI Managed 目录返回 JSON `success: true`，`protocolVersion: 13`，
  五个 session manifest type 全部存在，legacy packet、non-embedded resource、forbidden type/string/
  symbol 均为空；
- 默认 Headless 最终为 `101/116 passed`。15 项失败仍是工作树已有的 deleted source path、旧
  immigrant RNG/reshuffle、actual catalog/status/Debug UnitTest metadata、Roslyn fixture、
  `CurrentContext` 和 world/entity 旧 source-token 断言；没有删除、弱化或跳过断言。

### 18.19.5 GO/NO-GO

本批 Release audit tool boundary 为 GO，真实 Release DLL 的当前字节 audit 为 GO。整体项目仍为
`PARTIAL / NO-GO`：没有双机 LAN、Reconnect native-world rebind、两端 state hash、完整存档、Steam、
Release UI、Workshop stage byte audit、唯一 candidate freeze 或 candidate hash 一致性证据。源码变化使
旧 candidate/hash 失效；没有 commit、push、部署或 Workshop 上传。

## 18.20 下一批类设计冻结：ElementResource native spawn → EntityLifecycleCommand.Create

### 18.20.1 选择依据与严格边界

本批不是把所有实体、建筑和孵化路径一次性改名。真实调用链审计表明，只有
`Substance.SpawnResource` 已经具备完整的 native ingress witness：

```text
Substance.SpawnResource
  -> DeterministicNativeSpawnOrePatch
  -> NativeObservationIngress.Capture
  -> HostNativeAuthorityGateway.Capture
  -> ProductionHostNativeCommandPlanner.Prepare(ElementResourceSpawn)
  -> IEntityIdentityReservationPort.Reserve
  -> HostNativeObservationPort.Observe
  -> HostNativeAuthorityGateway.Admit
  -> AuthorityFrameFactory / AuthoritativeCommandJournal
  -> AuthorityFrameDecoder / ClientCommandExecutor
  -> EntityLifecycleExecutionCatalog
  -> ElementResourceMaterializer
```

因此本批只迁移 `HostNativeReceiverClassification.ElementResourceSpawn`，并固定以下停线范围：

- `IncubationTransitionCommit` 仍由独立的 incubation native-event route 承担；
- tools 侧 `BuildProposal → BuildCommit` 仍是独立的 proposal/command plane；
- `NativeSpawnCommit.GenericPrefab` 没有真实 producer，不得作为本批伪造覆盖；
- generation provider assembly、Reconnect native-world rebind、Native sub-tick producer 不在本批中
  通过静态注册或默认 provider 补齐。

### 18.20.2 唯一 command 形状与 producer 合同

ElementResource native spawn 的 authority payload 必须变为已有的：

```text
EntityLifecycleCommand(
    Operation = Create,
    Identity = reserved EntityFamily.ElementResource identity,
    DescriptorPayload = EntityLifecycleDescriptorPayloadCodec.EncodeElementResource(descriptor))
```

`descriptor.Identity`、`command.Identity`、`SyncTargetId` 和 reservation 中的 family/world/prefab
hash 必须逐字段一致。`CausalTicket` 和 `RandomStream` 仍由 host authority context 提供，但不再
进入第二个 spawn payload；它们只通过 scheduled-command 的 tick/sequence/random-scope 语义进入
执行上下文。

`ProductionHostNativeCommandPlanner` 的 spawn 分支必须返回上述 lifecycle command。不得在 planner
之后再把 lifecycle command 包装回 `NativeSpawnCommit`，也不得让 ingress 同时发布两种 command。
`HostNativeCaptureEvidence.ValidatePlan`、`HostNativeObservationPort`、`HostNativeAuthorityGateway`
必须共享同一 lifecycle registration、target 和 payload reference，防止 admission 检查与实际发布
之间出现 route split。

### 18.20.3 Common/Host/Client/GameBridge 分层

| 层 | 唯一 owner | 本批要求 | 禁止行为 |
| --- | --- | --- | --- |
| Common/GameBridge.Entity | `EntityLifecycleCommand`、`EntityLifecycleCommandCodec`、`EntityLifecycleDescriptorPayloadCodec` | 保持 schema、bounded bytes、identity 与 descriptor exact decode；Create 是 ElementResource 唯一 create operation | 新增第二个 `ElementSpawnCommand`，或把 descriptor bytes 当作不透明日志 |
| Host/Admission | `HostNativeCaptureEvidence`、`HostNativeObservationPort`、`HostNativeAuthorityGateway` | spawn route 只接受 lifecycle command，proof/ticket/random/generation/target 一次性校验 | 继续以 `NativeSpawnCommit` 作为真实 spawn 的发布类型；重用旧 route 字符串 |
| Host/Integration | `ProductionHostNativeCommandPlanner` | 从真实 capture 解码、reserve identity、创建 ElementResource descriptor 和 lifecycle payload | 读取 Unity 当前状态、日志或默认 identity 代替 capture facts |
| Client/Syncing | `AuthorityFrameDecoder`、`ClientCommandExecutor` | 通过 frozen lifecycle registration 解码、解析 creation target、调用 element lifecycle materializer | receive callback 直接 native mutate；另建 spawn executor |
| GameBridge/Native | `EntityMaterializerRegistry`、`NativeEventMaterializationPort` | ElementResource Create 经过已有 lifecycle materializer，并保留 observable-side-effect/poison 语义 | 用旧 `INativeSpawnMaterializationPort` 绕过 lifecycle registry |
| Persistence/Restore | `LifecycleRegistry`、canonical snapshot/hash/restore、journal/tail | command identity、lifecycle snapshot、journal tail 和 reconnect 前置校验保持同一 schema/fingerprint | 为 native spawn 增加第二套 checkpoint 或只存 target id |

`EntityLifecycleExecutionCatalog` 是本批唯一 production registration。它必须继续是 HostOnly、
`CommandScope.Entity`、`entity.lifecycle.command.v1`，并通过 `EntityLifecycleTargetResolver`
解析 creation target。`WorldExecutionCatalog` 不得把真实 ElementResource producer 继续登记为
`world.native-spawn.commit.v1`；任何仍保留的 GenericPrefab 静态类型都不能成为本批的 production
caller。

### 18.20.4 admission、journal、replay 和 Release 不变量

1. **Reservation symmetry**：planner 取得的 identity 只能在 lifecycle command 发布后提交；planner、
   evidence validation、admission rejection 和 dispatch failure 必须沿既有
   `AbortBeforePublication`/published terminal 边界处理，不能因为 payload 类型迁移而改变回滚语义。
2. **Exact route identity**：HostNative gateway 的 registration、target、payload 三者必须同时由
   lifecycle command 推导；`PreparedCommand.Command.Payload` 必须与 active capture plan 的
   payload reference 相同。
3. **Tick/sequence parity**：lifecycle command 通过原有 `AuthorityFrameFactory` 和
   `AuthoritativeCommandJournal` 写入同一 generation/tick/sequence；client receive、buffer、tick
   executor 和 checkpoint frontier 不得为 spawn 增加旁路。
4. **Native side-effect poison**：ElementResource materializer 继续使用
   `EntityCreationMaterialization` 的 observable-side-effect witness；native 返回后 binding
   冲突或异常必须 poison lifecycle identity，不能重试或回退到旧 spawn materializer。
5. **Snapshot/hash/restore**：`LifecycleRegistry` 的 capture、canonical deterministic state、
   restore 和 state-hash 输入保持原有 identity/family/world/prefab/revision 语义；本批不改变
   snapshot schema，不增加兼容读法。
6. **Tail/reconnect**：journal tail 中只能出现 lifecycle registration；Reconnect 仍因缺少真实
   native-world rebind 保持 terminal，不能用 cold load 或旧 NativeSpawn route 代替。
7. **Release isolation**：production source、Release DLL、Workshop stage 不能依赖 DebugTools、
   AgentBridge、日志字符串或调试 metadata。旧 NativeSpawn 类型若仅为未接入静态代码而存在，必须
   在本批报告中明确其未被真实 producer 调用，不得把静态遗留宣称为运行时双路兼容。

### 18.20.5 本批源码与测试 ownership

生产 ownership 仅覆盖以下文件，允许为 lifecycle route 迁移做最小修改：

```text
ONI_Together/Multiplayer/Integration/Modules/World/ProductionHostNativeCommandPlanner.cs
ONI_Together/Multiplayer/Host/Admission/HostNativeAuthorityAdmission.cs
ONI_Together/Multiplayer/GameBridge/World/HostNativeObservation.cs
ONI_Together/Multiplayer/Host/HostNativeAuthorityGateway.cs
ONI_Together/Multiplayer/GameBridge/World/WorldExecutionCatalog.cs
ONI_Together/Multiplayer/GameBridge/World/WorldPlanning.cs
ONI_Together/Multiplayer/GameBridge/Native/World/NativeEventMaterializationPort.cs
ONI_Together/Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs
```

若编译器证明旧 `INativeSpawnMaterializationPort` 只服务于被本批替换的 ElementResource route，
才可在上述 owner 内删除该旧 seam；不得为保留 GenericPrefab 而把两条真实 producer route 并存。

测试 ownership 与 production 完全分离，只允许修改：

```text
ONI_Together.HeadlessTests/WorldEntityExecutionLifecycleContractTests.cs
ONI_Together.HeadlessTests/EntityMaterializerRegistryContractTests.cs
ONI_Together.HeadlessTests/HostNativeAuthorityContractTests.cs
ONI_Together.HeadlessTests/Program.cs
```

测试必须锁定真实 source-backed 不变量：spawn planner 返回 lifecycle Create、evidence/admission
拒绝 NativeSpawn payload、host gateway 选择 lifecycle registration、descriptor codec 使用同一
identity、client materializer 走 lifecycle registry、incubation/build 路径不被误改。测试不能因旧
字符串变化而删除断言，也不能把 fixture 通过写成 native runtime 通过。

### 18.20.6 本批 GO/NO-GO

- **设计 GO**：真实 native ingress、唯一 lifecycle command、Host/Client/Journal/GameBridge owner
  和持久化边界已列明；没有把 generation provider 或 reconnect blocker 隐去。
- **源码局部 GO**：production Debug/Release 与 Headless Debug/Release 编译成功，精确 lifecycle
  route 与相邻 journal/entity/materializer contracts 通过，且 Release audit 仍拒绝 DebugTools /
  AgentBridge 残留。
- **架构 NO-GO**：仍有真实 ElementResource producer 生成 `NativeSpawnCommit`、HostNative gateway
  允许 spawn 双 route、lifecycle materializer 被旁路、或 snapshot/hash/replay identity 不一致。
- **运行 NO-GO**：没有双机 LAN、tail replay、Reconnect native-world rebind、两端 state hash、完整
  存档、Steam、Release UI、Workshop stage 和唯一 candidate hash 证据时，项目整体继续保持
  `PARTIAL / NO-GO`。

本节是源码迁移前的 design freeze。任何实际 constructor、caller、native signature 与本节不一致，
必须先修订本节并重新审计，不能在单个报错处增加兼容分支。

### 18.20.7 本批源码迁移与集中验证（2026-08-01）

本批已经按 18.20 的 ownership 完成源码迁移。ElementResource 的真实 native producer 现在只生成
`EntityLifecycleCommand.Create`：`ProductionHostNativeCommandPlanner` 创建生命周期 descriptor，
`HostNativeObservationPort`、`HostNativeAuthorityAdmission` 和 `HostNativeAuthorityGateway` 共享同一
command、identity、target、payload reference 和 authority proof；`WorldExecutionCatalog` 不再把
2107 `world.native-spawn.commit.v1` 登记为真实执行路由；`EntityMaterializerRegistry` 和 Native
materialization 继续走已有 ElementResource lifecycle materializer。Incubation 2108、tools build
proposal/commit 和 static-only `NativeSpawnCommit` 定义没有被伪装成同一条 producer route。

测试侧新增并独立验证了以下 source-backed 合同：planner 返回 lifecycle Create、spawn evidence/admission
拒绝旧 `NativeSpawnCommit` payload、gateway 选择 lifecycle registration、descriptor 与 identity exact
decode、client materializer 走 lifecycle registry，以及 incubation/build 路径未被误改。没有删除、降低
或跳过原有断言；`NativeSpawnCommit` 仍仅在未接入的静态 legacy contracts 文件中出现，不能解释成运行时
双路兼容。

### 18.20.8 集中验证结果、失败边界与候选失效

本批只做一轮源码阶段的分层验证，证据位于
`.omo/evidence/element-spawn-lifecycle-final-20260801/` 和
`.omo/evidence/element-resource-lifecycle-20260801-stop-verification-2/`：

| 门禁 | 结果 | 证据边界 |
| --- | --- | --- |
| production Debug/Release build | PASS，均 0 error；Debug 保留 5 个、Release 保留 4 个既有 reference/unused-field warnings | 仅说明编译/ILRepack 完成；集中脚本第一次 Release 因临时 ILRepack 目录错误 exit 1，未改源立即单独重跑成功，故不把 transient failure 隐去 |
| Headless Debug/Release build | PASS，均 0 warning、0 error | 只覆盖 headless 程序编译 |
| 精确 ElementResource route | PASS：`host-native-element-resource-lifecycle-contract-red`、`entity-lifecycle-command-contract-red`、`entity-lifecycle-execution-contract-red` | source-backed contract，不是 native runtime |
| 相邻顺序回归 | PASS：materializer、journal、scheduled frontier、applied checkpoint、restore、checkpoint release、tick | world/entity execution adjacent contract 仍因既有旧 source-token `ClientStepResult applied = _applyCursor.Advance(matched);` exit 134；未为本批改写该断言 |
| Release audit fixture | PASS，Debug/Release 均通过 | fixture 只验证 CLI/manifest contract |
| 真实 Release DLL audit | PASS，JSON `success:true`；protocol 13，5 个 session manifest type 齐全，legacy packet、non-embedded resource、forbidden type/string/symbol 均为空 | 使用显式 ONI Managed 目录；不等同于 Release UI 或 Workshop stage |
| 默认 Headless Debug | NO-GO，当前 `102/116 passed`，14 项失败 | 失败属于工作树已有的 deleted source path、旧 immigrant RNG/reshuffle、实际 catalog/status/Debug UnitTest metadata、`CurrentContext` 和 world/entity 旧 source-token；没有把这些失败归因于本批或删掉断言 |

本批产物 hash 为：production Debug
`3ae291592a82790f60a781c50915babd2edad30ee6b2faa913b88889895817a2`、production Release
`fc07558c7c59eacb9cf509cd6c9d68c83168eb06df24f1008feaa50077e7a792`、Headless Debug
`08574bd391327725cf736e9cf25c28abaf97c303cb3db61c5611ce5a460531d9`、Headless Release
`c3259bb9e42cbeecea9a29a02eb70c633cb40d2468abc637b5b93002bb52e08b`。这些 hash 只绑定本次工作树
源码状态，源码继续变化即全部失效；没有冻结唯一 candidate，也没有 commit、push、部署或 Workshop 上传。

### 18.20.9 本批结论

ElementResource native spawn → lifecycle Create 的离线局部边界为 **GO**：真实 producer 不再发布
旧 spawn command，authority admission、journal、client execution 和 materializer 使用同一 lifecycle
schema，Release DLL audit 没有发现 DebugTools、AgentBridge 或 forbidden release artifact。

项目整体仍为 **PARTIAL / NO-GO**。尚未验证双机 LAN、snapshot/tail 追赶、Reconnect native-world
rebind、generation provider closure、两端 state hash、完整存档、Steam、Release UI、Workshop stage
字节和唯一 candidate hash 一致性；本批不允许用离线合同或 Release JSON 把这些运行门禁升格为完成。

## 18.21 下一批类设计冻结：world/entity execution → client checkpoint coordinator

### 18.21.1 触发事实与真实调用链

当前 production client 已经完成 18.18 的 durable apply 顺序，但旧的
`WorldEntityExecutionLifecycleContractTests` 仍按迁移前的直连路径断言：

```text
ClientSimulatorEngine
  -> SimulationApplyCursor.Advance
  -> ClientPendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

这条路径在当前源码中已经不存在。真实调用链是：

```text
ClientSimulatorEngine.CompleteTick
  -> ClientPendingTickLedger.RecordLocalCompletion
  -> ClientSimulatorEngine.ApplyMatch
  -> ClientAppliedCheckpointCoordinator.ApplyMatchedTick
       -> SimulationApplyCursor.PrepareCandidate
       -> ClientJournalCheckpointSource.CaptureAfter
       -> ClientAppliedCheckpoint construction
       -> IClientAppliedCheckpointStore.Commit(expectedRevision, checkpoint)
       -> SimulationApplyCursor.CommitCandidate
       -> ClientPendingTickLedger.CommitMatch
       -> ScheduledCommandBuffer.RemoveCompleted
       -> ClientJournalCheckpointSource.CommitApplied
```

因此本批只迁移 source-backed test contract，使它锁定当前真实类边界和线性化顺序；不能恢复
`ClientSimulatorEngine` 对 apply cursor、pending ledger、command buffer 或 journal 的旁路调用。

### 18.21.2 类职责与不变量

- `ClientSimulatorEngine` 只负责 tick arm、native command execution、state hash 和把 matched tick
  交给 coordinator；它不能在 durable commit 前推进任何 applied frontier。
- `ClientAppliedCheckpointCoordinator` 是 applied frontier 的唯一 owner；只有它能把 candidate
  receipt、received commitment 和 exact pending envelope bytes 组装成 checkpoint。
- `ClientJournalCheckpointSource` 必须使用 frozen decoder 和原始 canonical envelope bytes 产生
  pending tail；不能只保存 digest 或直接写 cursor commitment。
- `IClientAppliedCheckpointStore.Commit` 成功且返回 exact `Committed`/`AlreadyCommitted` 之前，
  `SimulationApplyCursor`、`ClientPendingTickLedger`、`ScheduledCommandBuffer` 和
  `JournalReceiveCursor` 都不得变更。
- store commit 成功后，内存更新顺序必须仍然是
  `CommitCandidate → _checkpoint update → CommitMatch → RemoveCompleted → CommitApplied`；任一
  非持久化步骤失败都必须保持 terminal/fail-closed，不能回退到旧 direct path。
- `WorldEntityExecutionLifecycleContractTests` 只验证跨类顺序和旁路消失；checkpoint codec/store
  的字段、CAS、staging、backup 和 checksum 由 `ClientAppliedCheckpointContractTests` 独立验证，
  不重复吸收 storage 责任。

### 18.21.3 ownership 与验证边界

本批 production ownership 为空：当前 production 顺序已经在 18.18/D19-D20 落地，本批不改
`ClientSimulatorEngine`、`ClientAppliedCheckpointCoordinator` 或 persistence implementation。

测试 ownership 仅为：

```text
ONI_Together.HeadlessTests/WorldEntityExecutionLifecycleContractTests.cs
```

测试必须把旧 `ApplyCursor.Advance` 断言迁移为 coordinator 入口，并显式锁定以下顺序：

```text
ClientSimulatorEngine.CompleteTick
  -> RecordLocalCompletion
  -> ApplyMatch
  -> _checkpointCoordinator.ApplyMatchedTick

ClientAppliedCheckpointCoordinator.ApplyMatchedTick
  -> PrepareCandidate
  -> CaptureAfter
  -> _store.Commit
  -> CommitCandidate
  -> CommitMatch
  -> RemoveCompleted
  -> CommitApplied
```

测试不得修改 production、不得删除失败断言、不得把 source-backed route 通过解释为 native runtime、
双机或 reconnect 通过。精确 route 继续使用现有
`world-entity-execution-lifecycle-contract-red`；相邻 `client-applied-checkpoint-contract-red`、
`client-checkpoint-release-contract-red`、`client-restore-execution-contract-red` 和 journal/tick
routes 作为同一轮回归，验证不重复、不相互覆盖。

### 18.21.4 GO/NO-GO

- **设计 GO**：当前真实 caller、coordinator、store 和 journal 边界已经明确，旧 direct path 已从
  production 删除。
- **局部源码 GO 条件**：world/entity contract 精确 route、checkpoint coordinator contract 和
  相邻 tick/journal/release routes 全部通过，且没有修改 production semantics。
- **整体 NO-GO**：generation provider closure、Reconnect native-world rebind、snapshot/tail
  runtime、双机 LAN、两端 hash、完整存档、Steam、Release UI、Workshop 和 candidate freeze 仍然
  是独立门禁；本批不能用测试合同通过替代这些证据。

### 18.21.5 本批集中验证记录（2026-08-01）

测试 owner 修改后只执行了一轮集中验证，证据位于
`.omo/evidence/world-entity-checkpoint-contract-final-20260801/`，精确 route 的独立 evidence
位于 `.omo/evidence/world-entity-execution-lifecycle-contract-red.txt`：

| 门禁 | 结果 | 证据边界 |
| --- | --- | --- |
| `git diff --check` | PASS | 设计文档和唯一测试 owner 文件无 whitespace 错误 |
| Headless Debug/Release build | PASS，均 0 warning、0 error | 本批只改测试；production mod DLL 不需重编 |
| 精确 world/entity route | PASS：`world-entity-execution-lifecycle-contract-red` | 新合同验证 coordinator 顺序和旧 direct path 消失 |
| 相邻 checkpoint/restore/release/journal/tick/frontier/activation routes | 全部 PASS | 这些 route 保持各自 ownership，不由 world/entity 合同重复实现 |
| generation provider closure source contract | PASS | 仅证明 typed provider graph 的静态封闭约束，不证明存在真实 production caller |
| 真实 Release DLL audit | PASS，`success:true` | 本批未改 production DLL；仍不等同于 Release UI 或 Workshop stage |
| 默认 Headless Debug | `103/116 passed`，13 项失败 | 失败为既有 deleted source path、旧 immigrant RNG/reshuffle、actual catalog/status/Debug UnitTest metadata、root resolver 和 `CurrentContext`；本批 world/entity route 已不再失败 |

本批 Headless 产物 hash 为 Debug
`25f9a29eda7327b33e3a04dcc82dab752aabee4e2bea276e6a66b8217941697a`、Release
`f3e4f516915e709ff3393dde9da9fe02c9af9446fdfeac1dcda946af46fb8610`；production Release DLL
仍为 `fc07558c7c59eacb9cf509cd6c9d68c83168eb06df24f1008feaa50077e7a792`。测试源码变化使旧
Headless hash/candidate 失效；没有冻结 candidate、commit、push、部署或 Workshop 上传。

本批局部测试-contract 边界为 **GO**；项目整体继续 **PARTIAL / NO-GO**。真实 generation provider
assembly caller、Reconnect native-world rebind、snapshot/tail runtime、双机 LAN、两端 state hash、
完整存档、Steam、Release UI 和 Workshop 仍未验证。
