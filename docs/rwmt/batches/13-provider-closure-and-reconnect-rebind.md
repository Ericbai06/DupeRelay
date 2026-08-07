# 18.22-18.25 generation provider closure、root owner assembly、Native ingress wiring 与 reconnect rebind（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.19-18.21 Release DLL audit resolver、ElementResource native spawn 与 client checkpoint coordinator（2026-08-01）](../batches/12-release-audit-and-native-spawn.md) · 下一册：[18.26-18.28 native capture correlation、client applied frontier 与 transport sender fail-closed（2026-08-01）](../batches/14-native-capture-and-applied-frontier.md)

## 18.22 下一批类设计冻结：generation provider closure 与 production root owner assembly

这一批只冻结 generation provider 的 production owner 组合方式。当前源码已经有
`ProductionGenerationProviderInputs`、`ProductionGenerationProviderComposer`、
`ProductionGenerationAssemblyProviders` 和 `ProductionGenerationRootComposition`，但没有一条真实
production caller 构造输入并调用 composer。这个事实直接决定了本批文档的边界：不能把类型齐全写成
运行时已经闭合，也不能在 `PreRoot` 里临时创建 provider、random、state、transport 或 session。

### 18.22.1 当前真实调用链

当前 boot 顺序是：

```text
MultiplayerMod.OnLoad
  -> ProductionProcessTopology.CreateConfiguration(exact Harmony)
  -> ProcessCompositionGraph.Compose
  -> ProductionPreRootComposition.Compose
     -> ProductionProcessIdentityGraph.Create
     -> ProductionNativeRuntimeFactory.Create
     -> ProductionProtocolGraph.Freeze
     -> new ProductionGenerationSlots()
     -> ProductionGenerationRootComposition.Compose
  -> RequireNativeLayout
  -> RequireGenerationComposition
  -> ProductionPersistentRootComposition.Compose(preRoot)
```

`ProductionPreRootComposition.Compose` 只创建空的 `ProductionGenerationSlots`。当前工作树没有生产代码
中的以下调用：

```text
new ProductionGenerationProviderInputs(...)
new GenerationDependencies(...)
new ProductionGenerationProviderComposer(...)
```

因此 `ProductionGenerationSlots.HasOperationalAssembly` 仍为 `false`，七个强制 provider blocker
会在 persistent root 之前被 `ProductionProcessTopology` 转成 `RootCompositionIncomplete`。只有
`NativeLayout` 可以从 `ProductionProtocolGraph.NativeLayout` 得到条件满足；它不解除其余 provider
缺口。`ProductionSessionLifecycleBridge` 只在 provider binding 内创建，当前没有可达的 production
fresh-host、client activation 或 termination caller。

### 18.22.2 类和目录边界

下一批实现采用一个 root-owned provider assembly seam。目录按职责分为：

| 目录/类 | Module 职责 | 接口与不变量 |
| --- | --- | --- |
| `Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs` | 持有同一个 pre-root 下的 persistent owner graph，作为 provider 输入的唯一 owner 来源 | 不创建第二份 state、random、planes、transport 或 session；所有引用必须属于同一 `ProductionPreRootComposition`；不能从 static/global lookup 取对象。 |
| `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs` | 唯一的 production provider assembly seam；把已构造的 root owners 映射成 12 个 typed provider owner，再调用现有 `ProductionGenerationProviderComposer.Compose` 一次 | 只接收 `ProductionPreRootComposition` 和对应 `ProductionGenerationOwnerBundle`；先完成所有 owner 构造与一致性检查，再 one-shot bind；缺任一真实 owner 时抛 typed terminal，禁止 partial bind、default、fallback、reflection。 |
| `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs` | 已存在的深 module；负责 provider ID 闭合、owner reference 唯一、group binding 和 slot one-shot | 不负责查找或创建 production owner；只消费 `ProductionGenerationProviderInputs`；`BindOperationalAssembly` 仍是全仓唯一调用。 |
| `Multiplayer/Integration/Runtime/ProductionGenerationRootComposition.cs` | 只读取 root evidence 并返回 blocker 诊断 | 不创建 provider；空 blocker 只表示 slot 已绑定 operational assembly，不表示游戏已经运行。 |
| `Multiplayer/Integration/Bootstrap/ProductionProcessTopology.cs` | 控制 root 顺序、安装和 teardown | 先准备 persistent owners，再进行 provider composition，再检查 generation composition，最后构造 persistent root；generation failure 不能留下 partial root。 |
| `Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs` | 构造并消费唯一 owner bundle | `PrepareOwners` 只创建一次 owner graph；`Compose(preRoot, owners)` 只消费 exact references，并在 provider bind 成功后构造 root。 |

`ProductionGenerationProviderComposition` 是一个 deep module。它对 topology 暴露一个小接口，内部
承担 provider 依赖拼接、同代校验、引用唯一性和失败清理；测试通过这条 seam 检查组合顺序，不穿透到
Harmony 或 native transport 实现。

### 18.22.3 12 个 provider 的来源合同

`ProductionGenerationProviderInputs` 仍然保留 12 个 immutable property。provider ID 共有 11 个，
因为 `generation.client.session-start` 同时标识 preload 和 activation，但两个 owner 仍必须是不同
对象。下一批 assembly seam 只允许使用下列来源：

| Input | 真实 owner 来源 | 组合时必须验证的条件 |
| --- | --- | --- |
| `SimulationFactory` | `ProductionGenerationSimulationFactory`，由 `ProductionGenerationSimulationDependencies` 组装 | `NativeRuntime`、冻结 command catalogs、semantic seals、pending-command snapshot、fresh random source 和 exact native-step-plan source 全部来自同一 pre-root。 |
| `SessionControlFactory` | `ProductionSessionControlFactory(preRoot.Generation.Termination, native transport factory)` | native transport factory 是明确的 LAN/Steam adapter；不得在 session factory 内隐式选择 transport；termination slot 只绑定一次。 |
| `CommandPlaneFactory` | `ProductionGenerationCommandPlaneFactory` | `ProductionGenerationCommandPlaneDependencies` 中的 codecs、execution/proposal registries、planners、authority runtime ports、host session、typed simulator、world activation、native capture planner、lifecycle projection 和 role loop 必须来自同一 owner graph。 |
| `Publication` | `ProductionGenerationPublicationPort(preRoot.Generation.Artifacts, preRoot.Generation.Transport, preRoot.Generation.LocalAuthority)` | publication reservation、artifact lifecycle、transport binding 和 local authority 使用同一 generation slot；不能复制 artifact 或 transport owner。 |
| `GenesisExecutor` | `FreshHostGenesisBootstrapExecutor` | executor 只绑定 typed `FreshHostGenesisExecutionPorts`；artifact capture、snapshot transfer、entropy、control slot 和 tick transaction 必须是同一 fresh-host owner graph。 |
| `NativeLayout` | `preRoot.Protocol.NativeLayout` | 只能接受 `ICanonicalNativeLayoutPort` 的真实 native provider；缺失时保持 typed blocker。不能从 serializer、default layout 或测试 manifest 猜测。 |
| `FreshHostOrigins` | `FreshHostGenesisOriginSource`，底层为 `FreshHostGenesisOriginFactsSource` | origin facts 只能来自真实 world-load completion、build/catalog identity、cut tick、J0 commitment 和 pre-cut hash；不能由 generation number 或 local clock 生成。 |
| `FreshHostRandomFacts` | `BootstrapWorldLifecycleEventSink` 的 `IFreshHostWorldRandomFactSource` | 必须通过 exact `NativeWorldLoadCompletion` claim/commit；claim 失败、重复或 stale operation 直接拒绝。 |
| `FreshHostControlInputs` | `FreshHostControlInputsFactory(GenerationDependencies)` | `GenerationDependencies` 必须先由 root-owned host/client/boundary ports 组装；不允许传半成品或复用旧 generation。 |
| `ClientSessionPreload` | `ClientSessionStartSource` | preload 只能消费已认证的 session snapshot transfer；admission mode、manifest、registry fingerprints 和 restore descriptor 必须相等。 |
| `ClientControlInputs` | `ClientControlInputsSource(GenerationDependencies)` | client catalogs、session ports、capacities、wire ingress 和 termination port 必须与 preload/activation 属于同一 generation。 |
| `ClientActivation` | `ProductionClientSnapshotActivationFactory` | activation 只消费 verified snapshot material、simulation aggregate、native runtime、lifecycle/execution/proposal registries 和 world-load completion router；不能在 activation 内重新创建 checkpoint store 或 random。 |

下面这些类型不能充当 provider owner：`ProductionGenerationRootEvidence`、
`SealedCanonicalArtifact`、`HostAuthoritySeed`、`ClientSessionStart` 的临时局部变量、旧
`Networking` packet/session 类型、Headless fake、`DebugTools` adapter、serializer 或 default
implementation。它们分别是 evidence、published artifact、session material、legacy transport、测试
替身、Debug-only 面或编码器，不拥有 provider 生命周期。

### 18.22.4 root 顺序、持久化与 Release 边界

下一批的唯一允许顺序是：

```text
ComposePreRoot
  -> RequireNativeLayout
  -> PrepareOwners(preRoot)                 // 一次创建 exact owner bundle
  -> ProductionGenerationProviderComposition.Compose(preRoot, owners)
  -> RequireGenerationComposition(preRoot)  // typed blockers 为空才继续
  -> ProductionPersistentRootComposition.Compose(preRoot, owners)
  -> return ProcessCompositionGraph
```

`PrepareOwners` 产生的 checkpoint store、random、pending command、world activation、client session
ports、snapshot capture 和 transport slots 必须沿 provider inputs 透传。`Compose` 失败时只能释放当前
owner bundle 的未安装资源，不能清空旧 generation、写 checkpoint、发布 artifact 或触发 reconnect。
persistent root 安装成功后，session teardown 必须继续沿
`ProductionSessionLifecycleBridge -> GenerationAssemblyCoordinator -> loop/publication/session-factory/
simulation release` 的 exact 顺序执行。

Release 面只允许进入 `Multiplayer/Common`、`Multiplayer/Client`、`Multiplayer/Host`、
`Multiplayer/GameBridge`、`Multiplayer/Integration` 和明确的 LAN/Steam transport adapter。provider
composition 不得引用 `DebugTools`、AgentBridge、旧 `Networking` packet authority 或 Headless-only
路径。Workshop 包、Release DLL、调试字符串和 metadata 必须由冻结候选的独立 artifact audit 复核，
provider static contract 不能替代这个门禁。

### 18.22.5 当前不可实现项与下一批 GO/NO-GO

当前还缺少可以直接编写而不猜测的事实：

1. `GenerationDependencies` 的 host issuer、snapshot transfer verifier、client catalogs/ports、
   wire ingress 和 dispatch termination 的唯一生产 owner 仍没有构造调用方。
2. `ProductionAuthorityRuntimePorts` 需要 connection/carrier/sender/issuer 的 exact shared owner；
   这些对象目前由 generation session control 的运行期网络目录产生，不能提前用另一套目录替代。
3. `IFreshGenesisNativeStepPlanSource` 没有真实 production implementation。native runtime 的
   `NativeStepPlans` 只提供 arm/apply port，不证明 fresh genesis 的 schema/delta-time plan 来源。
4. `FreshHostGenesisBootstrapExecutionPorts` 所需的 tick transaction、control slot、artifact、transfer
   identity 和 entropy owner 尚未形成同一 root graph。
5. `ProductionClientSnapshotActivationFactory` 的 checkpoint store 与 restore/rebind owner 必须和
   persistent root 的 store owner 对齐，不能在 activation 内临时 new。

所以本节的状态是：

- **设计 GO**：provider ID、owner 唯一性、目录、root 顺序、持久化和 Release 边界已经冻结。
- **源码 GO 条件**：只能在上述五类真实 owner 都有唯一 caller 后，实现一个完整 provider assembly；
  该 assembly 必须一次构造 12 个 owner、一次调用 composer，并通过精确和相邻契约。
- **当前源码 NO-GO**：全仓没有 `new ProductionGenerationProviderInputs(...)`、
  `new GenerationDependencies(...)` 或 `new ProductionGenerationProviderComposer(...)` 的
  production caller；generation composition 仍应 terminal。
- **运行 NO-GO**：没有双机 LAN、Steam、重连 native-world rebind、snapshot/tail 追赶、两端 hash、
  完整存档、Release UI、Workshop 和 candidate freeze 证据。

下一批实现前必须先补齐五类 owner 的真实构造调用图，并由独立测试 owner 为 provider assembly seam
增加 source-backed contract。测试不得通过静态拼接、默认 provider、反射或旧 packet path 让
`GenerationProviderCompositionIntegrationContractTests` 从 `BLOCKED` 变成伪 GO。

## 18.23 generation provider closure seam 实现与离线验收（2026-08-01）

本批按 18.22 的顺序实现了 root-owned provider assembly seam，但没有伪造当前缺失的生产 owner。
实际改动如下：

- 新增 `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposition.cs`。它只接受
  exact `ProductionPreRootComposition` 与对应的 `ProductionGenerationOwnerBundle`，先执行
  `RequireOwnerOf` 和当前 generation evidence 检查；缺少真实 owner 时抛出 typed terminal，禁止
  `default`、fallback、reflection、partial bind 和第二套 state/random/transport。
- `ProductionProcessTopology` 已固定为
  `ComposePreRoot -> RequireNativeLayout -> PrepareOwners(preRoot) ->
  ProductionGenerationProviderComposition.Compose(preRoot, owners) ->
  RequireGenerationComposition(preRoot) -> ProductionPersistentRootComposition.Compose(preRoot, owners)`。
  generation composition 不再读取 stale `preRoot.GenerationComposition`。
- `ProductionPersistentRootComposition` 删除 single-argument `Compose(preRoot)`；它只消费 exact owner
  bundle，并把 `PrepareOwners` 保留为唯一 owner graph 构造点。
- 独立 HeadlessTests 只更新了 provider root、assembly、integration、P14 顺序合同；断言明确要求
  typed blocker、root ownership、one-shot order 和无 partial provider bind。

这不是 operational provider assembly。当前 production 仍没有
`ProductionGenerationProviderInputs`、`GenerationDependencies` 或
`ProductionGenerationProviderComposer` 的真实 caller；因此新 seam 在真实 root 创建时仍然
fail-closed。未补齐的 blocker 仍是 simulation factory、command-plane factory、fresh-genesis
executor、fresh-host origins/control inputs、client session start/control inputs，以及 reconnect 的
native-world rebind port。不能把 provider closure contract 的 PASS 写成 RWMT deterministic
command/tick lockstep 已完成。

本批集中离线证据：

| Gate | 结果 |
| --- | --- |
| Headless Debug build | PASS，0 warning、0 error |
| 精确/相邻 provider、session、Native、generation closure contracts | 全部 PASS；integration contract 明确输出 `BLOCKED: typed root blocker remains fail-closed` |
| P14 filter | PASS，4/4 |
| 默认 Headless | `103/116 passed`；13 个失败仍来自工作树已有的删除源路径、旧 immigrant RNG/reshuffle/Harmony 断言、world baseline/source-token、actual catalog/status/Debug UnitTest metadata 和 `CurrentContext`，不是本批通过删断言隐藏 |
| Headless Release build | PASS，0 warning、0 error |
| production Release build | PASS，0 error，4 个既有 MSB3277 framework reference-conflict warnings；构建目标按仓库现有规则复制了 dev 目录产物，没有冻结候选或 Workshop 发布 |
| Release audit fixture | PASS，13/13，覆盖 session manifest、legacy packet、DebugTools 类型/成员/字符串/资源和 marker 重复拒绝 |
| 真实 Release DLL audit | NO-GO：显式 ONI Managed 目录缺少 `Assembly-CSharp.dll`，resolver 无法形成真实字节证明；不能用 fixture 代替 |
| AgentBridge Release isolation | PASS，脚本 7/7；Release 源/包边界仍需最终冻结候选审计 |

因此本节的状态是：类设计与 root seam **GO**；生产 provider assembly 与完整 RWMT 语义仍
**NO-GO**；项目整体保持 **PARTIAL / NO-GO**。本批没有启动或重启游戏，没有双机 LAN、Steam、
重连、snapshot/tail 追赶、两端 state hash、完整存档、Release UI、Workshop 或唯一 candidate
freeze 证据。任何源码变化都会使旧 hash/candidate 失效。

本批构建产物的可追溯字节 hash（不是冻结候选）：

```text
production Release DLL  0afecc9dce37be861d5f9e7a460ebbad283690e995a73671ad186b8a674e264e
Headless Debug DLL      d6ef37e7bc2c0275e95bf9fcce52a85c7275ec5353478bf90c6909fd5cfa4ee2
Headless Release DLL    cd010fc981b2b7792f520f2ec3a2a4e027143289a35aa3064da60fff1cd3a721
```

由于源码、测试和文档仍在工作树中，以上 hash 只能绑定本批离线证据；源码再次变化即全部
失效，不能用于 Steam、Workshop 或两端一致性声明。

## 18.24 native observation ingress wiring：目录、注册表、命令执行与实体生命周期边界（2026-08-01）

本批选择了一个能闭合的源码迁移边界：native target catalog 已有精确 ABI，host observation capture、
host planner、`EntityLifecycleCommand.Create`、客户端 materializer 与 lifecycle registry 也已存在；
唯一缺口是 `NativeHarmonyBootstrap` 的两个安装函数仍然是 `NotSupportedException`。因此本批没有实现
尚无安全 Harmony callback 证明的 sub-tick producer 家族，也没有伪造 generation provider owner。

### 18.24.1 生产目录迁移

旧的 `Patches/GamePatches` 不属于 session production compile root（`ProductionSourceBoundary.props` 明确排除
整个 `Patches/`）。若只在 bootstrap 中引用旧 namespace，Headless source contract 会通过，但 production
Release 会在 `CS0234 ONI_Together.Patches` 失败。这暴露了一个真实边界不变量：**已选中的 native ingress
bridge 必须和 bootstrap、catalog、capture 一起位于 `Multiplayer/GameBridge` production graph，不能
依赖 retired P12 patch 目录。**

本批新增：

- `Multiplayer/GameBridge/Native/Harmony/NativeSpawnOrePatches.cs`
  - 从 exact `substance.spawn-resource` ABI 出发，保留 42 次调用、20 个 discarded-result callsite、
    20 个目标方法的 catalog-drift 审计；transpiler 只替换“结果被 `Pop` 丢弃”的调用，不能替换有返回值
    语义的调用。
  - host-live 路径只创建 `NativeSpawnCaptureParameters` 和 `HostNativeObservationCapture`；
    command-execution/no-session 路径继续调用原生 `Substance.SpawnResource`。
- `Multiplayer/GameBridge/Native/Harmony/NativeIncubationIngressPatches.cs`
  - `StateMachine.Instance.GoTo` 只捕获精确 hatching transition；`IncubationMonitor.SpawnBaby` 同时
    保留 host observation prefix 和 exact SaveLoader unregister chain transpiler。
  - creature prefab identity 使用生产侧 `PrefabID().GetHashCode()`，不再引用 retired `Networking`
    entity registry。
- `Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs`
  - `PatchNativeSpawnOreCallsites` 通过 catalog 获取 `substance.spawn-resource`，调用 callsite audit，
    对返回目标安装 production bridge transpiler。
  - `PatchIncubationIngress` 通过 catalog 获取 `world.incubation.go-to` 与
    `world.incubation.spawn-baby`，安装 exact prefix/transpiler。
  - `RequireCurrentIngressBridge` 与 `PatchSubTickCallbacks` 仍保留
    `RequireNativeProducerIngressAvailable()` 的 typed fail-closed guard；本批没有降低 producer blocker。

### 18.24.2 端到端不变量

```text
NativeHarmonyTargetCatalog exact ABI
  -> NativeHarmonyBootstrap Harmony patch
  -> NativeObservationIngress
  -> HostNativeObservationCapture
  -> HostNativeCommandPlanner
  -> EntityLifecycleCommand.Create
  -> EntityLifecycleExecutionCatalog / client materializer
  -> LifecycleRegistry bind / tombstone
```

这个批次证明的是“入口已进入 session production graph，并沿现有 typed command/lifecycle seam 传递”；它不
证明 generation provider assembly、完整 deterministic command/tick lockstep、native-world reconnect rebind
或运行时双机一致性。

### 18.24.3 集中验证与状态

- Headless Debug build：PASS，0 warning、0 error。
- 精确 `native-native-ingress-patch-contract-red`：PASS。
- 相邻 Native producer runtime、building lifecycle、host-native ElementResource lifecycle、entity materializer
  registry contracts：全部 PASS。
- production Debug build：PASS，0 error；5 个 warning（4 个既有 framework reference conflict，1 个
  DebugConsole unused-field warning）。
- production Release build：PASS，0 error；4 个既有 MSB3277 framework reference-conflict warnings。
- Release audit fixture：PASS，13/13。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：PASS，7/7。
- targeted whitespace scan 与 `git diff --check`：PASS。
- 默认 Headless 仍未全绿：本轮集中执行中保留工作树已有的 deleted source path 与旧 immigrant RNG/reshuffle、
  actual catalog/status/Debug UnitTest metadata 等失败；它们不是本批 ingress wiring 失败，也没有删断言。

本批实际 Release DLL hash（不是冻结候选）：

```text
production Release DLL  4360d358112067dab899762a2aa9ef23fb6a3549e5d3fc64121002adc80c24ea
production Debug DLL    1a8e0f27b8c2326e9fa043af5ffeff9e2bd9367ff26a1dece0b4b4245451228d
Headless Debug DLL      3345bc43ee165203aa1ed559572101704a5d2fd5f2951f186ece03baacec9ab7
Headless Release DLL    cd010fc981b2b7792f520f2ec3a2a4e027143289a35aa3064da60fff1cd3a721
```

真实 Release assembly audit 仍未形成：当前可发现的 ONI Managed 目录没有 `Assembly-CSharp.dll`，所以
resolver 无法做最终 merged-DLL 语义证明。双机 LAN、Steam、Reconnect、snapshot/tail 追赶、两端 hash、
完整存档、Release UI、Workshop 和唯一 candidate freeze 仍全部未验证。项目整体继续标记为
**PARTIAL / NO-GO**；源码变化已使上一节所有 hash/candidate 失效。本批未 commit、push、部署或上传 Workshop。

## 18.25 Reconnect native-world rebind：proof、checkpoint、generation 与 Release terminal 边界（2026-08-01）

本批重新核对了 Reconnect 的真实生产链，并把当前缺口固定成一个可审计的 typed terminal seam。仓库
没有 concrete `IClientNativeWorldRebindProof` 实现，也没有能把既有 native world 绑定到客户端 runtime
的生产 port。`CreateLiveRebind` 不能构造一个看似可运行的 runtime，也不能把 advanced checkpoint 当作
Fresh snapshot load。

### 18.25.1 当前真实调用链

Host 侧 Reconnect admission 已经闭合：

```text
SessionControlIngress.HandleReconnect
  -> SessionAdmissionService.Reconnect
  -> HostPeerAuthorityLeaseLedger reserve/commit
  -> ClientAdmission(Reconnect, AppliedCheckpointStore, LiveNativeRebind)
  -> AuthenticatedClientSessionProjectionSlot
```

客户端的已存在但尚未可达的 restore 链是：

```text
AuthenticatedClientSessionProjection.CreateReconnectRebindStart
  -> ClientRestorePlanFactory.CreateReconnect
  -> IClientAppliedCheckpointStore.Read(expected identity)
  -> ClientEpochTransaction.Prepare
  -> ClientCheckpointRestoreValidator.ValidateForPlan
  -> ClientSessionStart
  -> ClientRestorePlanExecutor.Execute
  -> ClientSessionRuntimeFactory.CreateLiveRebind
```

真实 production 目前在 `SessionMaterializationSources.ClientSessionStartSource` 的 Fresh-only
preload 边界终止；`ProductionClientSnapshotActivationFactory` 和 `AuthenticatedClientSessionPreload`
也只接受 Fresh。`CreateReconnectRebindStart` 没有 production caller，`ClientAppliedCheckpointCoordinator.Restore`
也没有外部 caller。这个事实保持为架构状态，不能通过增加静态 proof 类型改变。

### 18.25.2 类职责与依赖方向

| 类/目录 | 本批职责 | 禁止依赖 |
| --- | --- | --- |
| `ClientRestorePlan` | 保留 Reconnect mode、`AppliedCheckpointStore`、`LiveNativeRebind`、expected identity、tail target、credential lineage 和 native proof | cold-start constructor、默认 proof、日志推断 |
| `AuthenticatedClientSessionProjection` | 校验 snapshot identity，读取一次 admitted checkpoint，完成 epoch prepare 和 plan validation，产生 `ClientSessionStart` | 在没有 proof 时创建 runtime；重新规划 admission |
| `ClientRestorePlanExecutor` | 统一 checkpoint 读取线性化；已携带 checkpoint 的 plan 只做 exact identity 校验，缺失时才由 executor 唯一读取 | 对已读取 checkpoint 再次 `Read`；把不同 identity 注入 plan |
| `ClientSessionRuntimeFactory` | 在 live rebind 入口验证 mode/source/execution、checkpoint、generation、registry fingerprint 和 proof；当前没有 concrete port 时抛 typed unavailable terminal | `StartNativeLoad`、`CreateColdStart`、默认/空 runtime、旧 packet/session |
| `ClientNativeWorldRebindUnavailableException` | 携带 exact canonical generation 和 checkpoint identity 的 terminal 结果 | fake binder、fallback message、DebugTools |
| `ClientAppliedCheckpointCoordinator` | 继续拥有 applied frontier 的 Restore/Commit 顺序；本批不让它承担 native world binding | 以 receipt/hash 反推 native simulation state |

依赖方向固定为：

```text
admission/projection
  -> restore plan
  -> exact checkpoint read/validation
  -> runtime factory
  -> concrete native-world rebind port (尚不存在)
  -> RestoreExact + tail replay + Ready
```

在 concrete port 到位前，最后三步不会被执行。terminal 结果保留 checkpoint，不清理 store，也不调用
`StartNativeLoad`。

### 18.25.3 本批生产迁移

- `ClientSessionRuntimeFactory.CreateLiveRebind` 新增 `ValidateLiveRebind`，统一检查：
  - `AdmissionMode.Reconnect`；
  - `ClientRestoreSourceKind.AppliedCheckpointStore`；
  - `ClientRestoreExecutionKind.LiveNativeRebind`；
  - checkpoint identity 与 restore plan expected identity；
  - tail target 与 restore plan target；
  - snapshot、receipt、received commitment 的同一 `CanonicalEpochGeneration`；
  - lease 与 snapshot 的 proposal/execution registry fingerprint；
  - `IClientNativeWorldRebindProof.Matches(lease, snapshot)`。
- 校验通过后抛出 `ClientNativeWorldRebindUnavailableException`，携带 generation 和 checkpoint identity。
  这条路径不构造 `ClientSessionRuntime`，不调用 `StartNativeLoad`，不调用 `CreateColdStart`，不清除 durable
  checkpoint。
- 新增 `ClientNativeWorldRebindPort.cs` 只定义 typed unavailable terminal 类型；它没有伪造 concrete binder。
- `ClientRestorePlanExecutor` 增加 `ResolveCheckpoint`：
  - `plan.InitialCheckpoint` 已存在时，先 `ExactlyEquals(ExpectedCheckpointIdentity)`，随后直接消费；
  - `plan.InitialCheckpoint` 缺失时，由 executor 唯一执行 `checkpointStore.Read`，再做 exact identity 校验和
    `WithCheckpoint`；
  - 这消除了 projection 已读 checkpoint 后 executor 重复读取带来的 TOCTOU。

### 18.25.4 跨模块不变量

1. Reconnect 只能消费同一 generation、snapshot id、proposal registry、execution registry 和 snapshot
   commitment 的 checkpoint。任一 identity mismatch 都在 native binding 前 terminal。
2. `ClientAppliedCheckpoint` 只描述 receive/apply frontier 和 canonical tail，不包含 native scheduler、RNG、
   lifecycle allocator 或游戏对象状态。它不能单独恢复一个既有 ONI world。
3. `IClientNativeWorldRebindProof` 必须来自真实 world/carrier owner，并且和 lease、snapshot 属于同一 generation。
   没有 concrete implementation 时，production root 不得创建 `ProductionClientSnapshotActivation`。
4. Reconnect Read 只有一个线性化 owner。projection 传入已验证 checkpoint 时，executor 不得再次访问 store；
   executor 负责补读时，返回 bytes 必须再次 exact-match expected identity。
5. Rebind 失败不调用 `IClientAppliedCheckpointStore.Clear`。Clear 只属于显式 Release；transient fault 和
   reconnect retry 仍需保留追赶依据。
6. `RestoreExact`、tail replay 和 Ready proof 只有在 concrete native rebind 成功后才可进入；不能用 cold load、
   host snapshot 或旧 `Networking` packet 作为替代路径。
7. 新增 production 类型位于 `Multiplayer/Client`，进入 Release 编译；不得依赖 `DebugTools`、AgentBridge、
   debug 字符串或测试 fake。

### 18.25.5 独立契约与当前证据

新增 `ClientNativeWorldRebindContractTests` 和 CLI route
`client-native-world-rebind-contract-red`，覆盖：

- plan proof、mode/source/execution 和 generation identity；
- projection 的 exact checkpoint Read、epoch prepare 和 `ValidateForPlan`；
- executor 的单一 Read owner 与已携带 checkpoint 的 no-second-Read 规则；
- `CreateLiveRebind` 的 typed unavailable exception、无 `StartNativeLoad` 和无 cold fallback；
- unavailable exception 对 generation/checkpoint identity 的保留；
- production source 的 Release 边界。

该 route 当前输出：

```text
RED client native-world rebind contract
(NO-GO: no concrete native-world proof/caller; CreateLiveRebind remains terminal)
```

`RED` 是预期的架构证据，不是测试失败被软化。它明确证明当前 runtime 没有合法 native rebind owner。

### 18.25.6 GO/NO-GO

- 类设计和 checkpoint Read 线性化：**GO**。
- 当前源码 terminal 边界：**GO**，没有 cold-start fallback、默认实现、反射或旧 packet 旁路。
- concrete native-world rebind owner、Reconnect session materialization caller、RestoreExact/tail/Ready
  runtime：**NO-GO**。
- 双机 LAN、Reconnect、两端 state hash、完整存档、Steam、Release UI、Workshop 和 candidate hash：**未验证**。

后续实现必须先提供真实 native-world carrier proof、existing-world restore transaction 和 generation owner
注入点，再将 `CreateLiveRebind` 从 typed terminal 推进到 operational runtime。没有这些接口，继续添加
projection、snapshot loader 或 static registration 只会扩大未闭合的架构表面。

### 18.25.7 集中验证结果（2026-08-01）

- Headless Debug build：`0 warning / 0 error`。
- Production Debug build：`0 error`，5 个既有 warning（4 个 framework reference conflict，1 个
  `DebugConsole` unused-field warning）。
- Production Release build：`0 error`，4 个既有 MSB3277 framework reference-conflict warnings。
- Headless Release build：`0 warning / 0 error`。
- `client-native-world-rebind-contract-red`：按预期输出 `RED ... NO-GO`，证明 concrete native-world
  proof/caller 仍缺失；该 route 没有把 terminal 缺口转成 operational PASS。
- `client-restore-execution-contract-red`、`p13-admission-mode-restore-plan-contract-red`：PASS。
- 相邻 `client-checkpoint-release-contract-red`、`ready-claim-send-linearization-contract-red`、
  `authority-delivery-receipt-contract-red`、`client-scheduled-command-frontier-contract-red`、
  `world-entity-execution-lifecycle-contract-red`、`native-native-ingress-patch-contract-red`、
  `generation-provider-closure-contract-red`：全部 PASS。
- `release-audit-fixture`：13/13 PASS；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：
  `OK`。
- 默认 Headless：`104/117 passed`。13 个失败来自工作树既有的 deleted source path、immigrant
  RNG/Harmony、world baseline、actual catalog/status、Debug UnitTest metadata 和 `CurrentContext`；本批
  Reconnect route 与相邻 restore contract 已通过。
- 真实 Release assembly audit：NO-GO。当前 ONI Managed 目录缺少
  `Assembly-CSharp.dll`，resolver 无法形成 merged-DLL 语义证明。

本批 hash 仅用于可追溯离线工件，不构成冻结候选：

```text
production Debug DLL    e2865dab24b1536e881f50506fd7a2150664c0036f827fb5e6335143cd199ad
production Release DLL  4f0ef639744dd74765275ce70f580a06439e0c1d59d04fce9196c87a1204983d
Headless Debug DLL      23b29e8b4699d19cf83148f8fdb1bde2f603893dbcdef622b61930bc4385ac8c
Headless Release DLL    7a82a95d18a5d4c1f45f7a6395f5f700b0cd15309159fe3c09210f348eb2e48d
```

源码、测试或文档继续变化会使这些 hash 失效。没有启动游戏、双机 LAN、Steam、完整存档、Release UI 或
Workshop，也没有 commit、push、部署或上传 Workshop；项目整体仍为 **`PARTIAL / NO-GO`**。
