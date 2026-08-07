# 冻结：native producer registry 与 generation provider closure

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[批次：generation command-plane、native transport 与 control-input provider](../batches/02-generation-command-plane-providers.md) · 下一册：[批次：entity execution/lifecycle source contract、owner phase 与 authority egress](../batches/04-entity-execution-and-owner-phase.md)

## 下一批源码前的类设计冻结：native producer registry 与 generation provider closure

这份设计把当前两个结构性空洞写成可以直接实现和验收的类合同。它们分别解决 Native
原生调度布局的 producer provenance，以及 generation assembly 的 11 个 provider 是否由同一
个 root 一次性闭合。当前代码已经有 `NativeLayoutProducerTargetCatalog`、
`NativeLayoutProducerContext`、`NativeLayoutSinkGuards`、
`NativeLayoutProducerTransaction` 和 `NativeLayoutPort` 的数据结构，但没有已证明的
production ingress 把真实 Native registration 写入 transaction。当前代码也有
`ProductionGenerationAssemblyProviders` 和 `BindOperationalAssembly`，但没有 production caller
把真实 provider owner 组合成完整 bundle。下面的类型解决这两个缺口；在对应实现落地前，
`NativeLayoutProviderUnavailable` 和 `GenerationAssemblyProviderMissing` 继续是正确的终止状态。

### 1. 目录与唯一 owner

文件位置固定如下。实现批次不得把 producer registration 放回巨型
`DeterministicLoadBalancedRegistration.cs`，也不得让 generation root 直接知道 Native 的私有反射
字段。

| 文件 | 类 | owner 与边界 |
| --- | --- | --- |
| `Multiplayer/GameBridge/Native/Simulation/NativeLayoutProductionSession.cs` | `NativeLayoutProductionSession` | Native process-install 创建一次；拥有 target catalog、sink guards、fresh transaction 和当前 layout epoch；不拥有 generation/session/transport。 |
| `Multiplayer/GameBridge/Native/Simulation/NativeLayoutProducerIngress.cs` | `NativeLayoutProducerIngress`、`INativeLayoutProducerIngress` | 由三个明确的 Harmony registration seam 调用；把已观察的 native registration 转成 context，并按 permit 顺序写入当前 transaction。 |
| `Multiplayer/GameBridge/Native/Simulation/NativeLayoutProductionSession.cs` | `NativeLayoutProductionBinding` | 把 session 与 `NativeCanonicalSimulationStatePort` 的 cursor provider 绑定；只允许一次 fresh bind 和每个 successor epoch 一次 successor bind。 |
| `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs` | `ProductionGenerationProviderComposer`、`ProductionGenerationProviderInputs` | 唯一 generation provider composer；只接受 root 已经构造的 typed owners，不从 global/static lookup 猜对象。 |
| `HeadlessTests/NativeLayoutProducerContractTests.cs` | `NativeLayoutProducerContractTests` | source-backed contract；检查三类 ingress、permit 顺序、sealed epoch 和禁止的 fallback。 |
| `HeadlessTests/ProductionGenerationProviderClosureContractTests.cs` | `ProductionGenerationProviderClosureContractTests` | source-backed contract；检查 11 个 provider id 的完整、唯一、同代绑定。 |

`DeterministicLoadBalancedRegistration` 和 `DeterministicSimBucketPhasePatch` 只保留游戏 ABI
观察、native rollback 与 lifecycle admission。它们不再成为 layout manifest 的第二个 owner。
`NativeLayoutProductionSession` 通过三个小接口被 patch 调用，patch 不读取 transaction、
manifest 或 layout epoch 的私有字段。

### 2. `NativeLayoutProducerIngress`

该接口只允许三种 producer family，每一种都对应当前已经存在的真实 native registration seam：

```csharp
interface INativeLayoutProducerIngress
{
    void ObserveOrdinaryScheduler(
        MethodInfo target,
        Type updateInterface,
        Type updaterType,
        string name,
        int rate,
        int producerSlot,
        int groupIndex,
        int returnedFrame,
        int preCallFrameCount);

    void ObserveBatchScheduler(
        MethodInfo target,
        Type updateInterface,
        Type updateType,
        int rate,
        string bucketKey,
        int producerSlot,
        int groupIndex,
        int returnedFrame,
        int preCallFrameCount);

    void ObserveStateMachine(
        MethodInfo target,
        Type stateType,
        string baseStateLongName,
        int updateTableIndex,
        int actionOrdinal,
        int bucketCount,
        int producerSlot,
        int rate,
        string bucketName,
        int groupIndex,
        int returnedFrame,
        int preCallFrameCount);
}
```

三个方法的 `target` 必须是已经由 `NativeLayoutProducerTargetCatalog` 注册过的 closed
`MethodInfo`。`rate`、group/frame/slot、state metadata 和 bucket identity 全部来自当前 native
call 的观察结果。调用方不能传 stable key、global order 或 manifest digest；这些值由
`NativeLayoutProducerContext` 和 transaction 生成。这样可以防止 patch 自己复制一份 layout
identity 算法，避免同一个 registration 在两个模块中出现不同排序。

每个 `Observe*` 的固定顺序是：

```text
RequireActiveGeneration
  -> catalog.RequireRegisteredTarget(target, family)
  -> transaction.Begin(context)
  -> EnterStateMachineSink(groupIndex)
  -> EnterBucketGroupSink(preCallFrameCount)
  -> 原生 Add 已经返回后 Complete(returnedFrame)
  -> 若任何步骤抛异常，Abort(permit) 后把 generation 标成 recovery-required
```

`Observe*` 不允许在 native `Add` 之前封存 manifest，也不允许对 sealed transaction 追加内容。
patch 的 finalizer 只负责把 native call 的异常和 producer abort 交给同一个 ingress；不能自行
rollback 一部分 registration 后继续运行。`Observe*` 观察到 render rate、unknown rate、空
target、重复 stable key、frame 越界或未注册 target 时直接 terminal，不能把 registration
丢到普通 scheduler 或设成默认 frame。

### 3. `NativeLayoutProductionSession` 状态机

该 session 的状态只有 `Detached`、`FreshCollecting`、`FreshSealed`、`SuccessorCollecting`、
`Terminating`、`Terminal`。它的构造器接受：

```csharp
NativeLayoutProductionSession(
    NativeLayoutProducerTargetCatalog targets,
    NativeLayoutSinkGuards guards,
    NativeLayoutPort layout,
    string assemblyFingerprint)
```

状态转换固定为：

```text
Detached
  --BeginFresh(generation)--> FreshCollecting
  --SealFresh(generation, cursorProvider)--> FreshSealed
  --BeginSuccessor(transition)--> SuccessorCollecting
  --SealSuccessor(scope, cursorProvider)--> FreshSealed
  --Terminate(exact generation)--> Terminating --> Detached
```

`BeginFresh` 才创建一个新的 `NativeLayoutProducerTransaction` 并调用
`layout.BindFreshTransaction`。`SealFresh` 只在至少一个真实 producer emission、cursor shape
与 assembly fingerprint 全部通过后调用 `layout.SealFresh`。`BeginSuccessor` 必须先验证 prior
manifest digest、prior epoch、successor epoch 和 generation；successor transaction 的 expected
provenance 固定为 prior manifest 的 producer key/family 序列，不能按当前进程重新排序。

`Terminate` 只接受 exact generation，并要求没有 active producer permit、没有 active native
lease、没有未消费的 transition scope。清理顺序是：停止 ingress、清 transaction 引用、清
transition scope、再清 layout owner。任何清理失败都会把 session 标成 `Terminal`，后续 root
必须走 world reload；不能重新利用旧 session。

`NativeCanonicalSimulationStatePort` 只通过 `INativeLayoutStateAccessor` 读取当前 manifest 和
验证 cursor shape。它不创建 producer transaction，也不调用 `RegisterClosedTarget`。这样 native
snapshot 的 `layoutState`、manifest digest 和 cursor proof 都来自同一个 session owner。

### 4. Native producer target 的注册合同

`NativeHarmonyTargetCatalog.Create()` 完成 Native ABI fingerprint 与 Harmony ingress target resolve。
producer target catalog 在同一 process-install 内按显式列表注册三类 closed target：

```text
ordinary scheduler: SimAndRenderScheduler.Add 的 exact MethodInfo
batch scheduler:    StateMachineUpdater.BucketGroup.AddBucket 的 exact MethodInfo
state machine:      StateMachineController.AddStateMachineInstance / Restore 的 exact MethodInfo
```

这里的列表是 source-owned 的 typed registration，不是 assembly scan。每个 target 必须有稳定
的 producer family 和固定 target id；重复 target id、同一 MethodInfo 跨 family 注册、generic
open method、declaring type fingerprint 不匹配都会在 `Freeze` 前失败。catalog 冻结后不能新增
target。Harmony 安装使用的 MethodInfo 必须与 producer catalog 返回的 `Target` 逐项
`ReferenceEquals`，否则 installation 终止。

当前 `NativeHarmonyTargetCatalog.Native.cs` 中的 native target 仍只描述方法签名；下一批实现需要
把 producer target registration 单独加入 `NativeLayoutProducerTargetCatalog`，保持 ingress
target 与 producer target 的 namespace/职责分离。`SyncMethodDescriptor` 不能承担 native
layout producer identity。

### 5. `ProductionGenerationProviderComposer`

generation root 需要一个显式输入值对象，字段与 provider id 一一对应：

```csharp
internal sealed class ProductionGenerationProviderInputs
{
    internal IGenerationSimulationFactory SimulationFactory { get; }
    internal ISessionControlFactory SessionControlFactory { get; }
    internal IGenerationCommandPlaneFactory CommandPlaneFactory { get; }
    internal IGenerationPublicationPort Publication { get; }
    internal IFreshHostGenesisBootstrapExecutor GenesisExecutor { get; }
    internal ICanonicalNativeLayoutPort NativeLayout { get; }
    internal IFreshHostGenerationOriginSource FreshHostOrigins { get; }
    internal IFreshHostGenerationRandomStateSource FreshHostRandomFacts { get; }
    internal IFreshHostControlInputsFactory FreshHostControlInputs { get; }
    internal IClientSessionStartSource ClientSessionStart { get; }
    internal IClientControlInputsSource ClientControlInputs { get; }
}
```

`ProductionGenerationProviderComposer.Compose(inputs)` 只做四件事：

1. 检查 11 个值全部 non-null，并检查每个 owner 的 generation/lifecycle owner 与 root 的
   process identity graph 是同一组对象。
2. 检查 provider id 集合恰好等于
   `ProductionGenerationAssemblyProviderIds.All`，没有重复 owner、没有 extra provider、没有
   debug-only provider。
3. 构造现有 `ProductionGenerationAssemblyProviders`，再调用一次
   `ProductionGenerationSlots.BindOperationalAssembly`。
4. 返回不可变 `ProductionGenerationAssemblyProviderBinding`，由
   `ProcessCompositionGraph` 保存；composer 自己不保存第二份 provider 引用。

composer 不创建 simulation、session control、transport、authority issuer、genesis executor 或
native runtime。上述对象必须由唯一 `ProductionProcessTopology` 按目标顺序先构造并作为 typed
inputs 传入。composer 不从 `ProductionProtocolGraph` 猜缺失的 issuer/facts，不把
`NativeSimulationState as ICanonicalNativeLayoutPort` 当作已完成的 producer binding，不用
`Activator`、reflection、default/null provider 或静态安装表补全缺口。

成功条件是 provider bundle、`ProductionGenerationAssemblyProviderBinding`、
`GenerationSimulationLoopBindingSlot` 和 process identity graph 全部挂在同一个 root object graph
上；失败条件必须包含精确缺失 provider id，并在 root compose 前终止。`BindOperationalAssembly`
仍是一锤定音的 one-shot seam：composer 调用失败后不能重试、替换、部分绑定或让 root 继续。

### 6. 真实构造顺序与禁止跨越

下一批实现的 construction graph 固定为：

```text
NativeHarmonyBootstrap
  -> NativeHarmonyTargetCatalog
  -> NativeLayoutProducerTargetCatalog.Freeze
  -> NativeLayoutProductionSession
  -> NativeLayoutProducerIngress
  -> NativeCanonicalSimulationStatePort(layout session)

ProductionProcessTopology
  -> process identity graph
  -> native runtime + layout session
  -> fresh/client origin, random, control-input sources
  -> genesis executor + authority admission material issuer
  -> session-control / command-plane / publication providers
  -> ProductionGenerationProviderComposer.Compose
  -> ProductionPersistentRootComposition.Compose
```

`NativeLayoutProductionSession` 不知道 `CanonicalAuthorityEnvelope`、peer、Ready、transport
或 persistence；`ProductionGenerationProviderComposer` 不知道 `StateMachineUpdater` 的私有
field、Harmony callback 或 Native assembly ABI。两个模块之间只能通过
`ICanonicalNativeLayoutPort`、provider typed interfaces 和 immutable policy 连接。

以下路径保持明确关闭：

- 没有 producer target registration 时，native layout provider 返回
  `NativeLayoutProviderUnavailable`。
- 没有 fresh-host genesis facts source 时，generation composer 返回精确
  `fresh_host_origins`/`fresh_host_random_facts`/`genesis_executor` 缺失。
- 没有 authority material issuer 的真实 fresh-genesis bind 时，不创建 host control/session。
- 只有部分 provider 时，不创建 persistent root，不安装新的 generation callback。
- Debug-only diagnostic 或 AgentBridge 类型不得进入 `ProductionGenerationProviderInputs`。

### 7. 独立契约与实现批次验收

下一次源码批次必须由两个独立 agent 分工：production agent 只改
`Multiplayer/GameBridge/Native/Simulation/NativeLayoutProductionSession.cs`、
`NativeLayoutProducerIngress.cs`、`ProductionGenerationProviderComposer.cs` 以及对应真实
Harmony call-site；test agent 只改两个 `HeadlessTests/*ContractTests.cs` 与 CLI registration。
两个 agent 不共享测试实现上下文，也不修改同一文件。

source-backed contract 至少检查以下事实：

- 三个 producer family 只能经对应 `Observe*` ingress 进入 transaction；
- `Begin -> EnterStateMachineSink -> EnterBucketGroupSink -> Complete` 顺序和 abort/terminal
  语义不可绕过；
- render/unknown rate、未注册 closed target、重复 stable key、successor provenance 漂移均
  fail-closed；
- fresh/successor 的 epoch、generation、prior digest 与 cursor provider 都经过 exact identity
  校验；
- provider composer 的 11 个 id 恰好闭合，root 只调用一次 `BindOperationalAssembly`；
- 缺失 provider 在 root compose 前失败，禁止 default/no-op/reflection/second composition root；
- Release source/IL 审计继续证明 DebugTools、AgentBridge、相关字符串、metadata 和调试产物
  不进入 Release DLL/Workshop stage。

源码批次完成后只做一轮验证：Debug/Release mod build、Headless build、两个精确 contract CLI、
相邻 generation/journal/tick/snapshot-tail contract、Release fixture 和 AgentBridge isolation，
再跑一次全套离线 Headless。双机 LAN、重连追赶、双端 state hash、完整存档、Steam、Release UI
和 Workshop 仍是独立 GO/NO-GO 门禁，不能由 source contract 或 build 结果替代。

### 8. 当前状态

本节是下一批实现的 design freeze，不表示类型已经落地，也不表示真实 Native producer 已经被
绑定。当前工作树仍标记 `PARTIAL / NO-GO`。在这两个 seam 的 production caller、source-backed
contract 和统一离线验证都完成前，不更新为 `GO`，不冻结 candidate，不 commit、不 push、不
部署、不上传 Workshop。

### 9. 本批源码迁移结果与边界

本批已按上述 class contract 落地，但只完成 source seam，不宣称 production root 或真实 native
ingress 已经闭合：

- `Multiplayer/GameBridge/Native/Simulation/NativeLayoutProductionSession.cs`
  - 实现六态 session、fresh/successor epoch 与 manifest identity 校验、producer permit 边界、
    terminal/recovery 语义，以及 `NativeLayoutProductionBinding` 的同一 layout owner 和
    one-shot fresh/successor bind。
- `Multiplayer/GameBridge/Native/Simulation/NativeLayoutProducerIngress.cs`
  - 实现三个 typed `Observe*` 入口；每个入口按
    `RequireActiveGeneration → RequireRegisteredTarget → Begin → EnterStateMachineSink →
    EnterBucketGroupSink → Complete` 执行，异常尝试 abort 并 terminalize。没有复制 stable key、
    global order、manifest digest 或 layout epoch。
- `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs`
  - 以 11 个现有 typed provider owner 构造三个 provider group；输入 non-null、owner reference
    uniqueness、provider ID 闭合和 composer one-shot 均 fail-closed；只调用一次
    `ProductionGenerationSlots.BindOperationalAssembly`。
- `HeadlessTests/NativeLayoutProducerContractTests.cs` 与
  `HeadlessTests/ProductionGenerationProviderClosureContractTests.cs`
  - 独立 source-backed contract，覆盖三类 ingress、permit 顺序、sealed epoch/scope、11 个
    provider ID/owner、single bind、禁止 reflection/default/no-op/fallback。
- `HeadlessTests/Program.cs`
  - 新增 `native-native-layout-producer-contract-red` 和
    `generation-provider-closure-contract-red` CLI，并加入默认测试集合。

明确未做的跨边界动作：

- 没有修改 `NativeHarmonyBootstrap.PatchSubTickCallbacks`；当前 production bootstrap 仍没有可证明
  的 sub-tick producer bridge，旧 `Patches/**` 也被 production compile boundary 排除，不能把
  旧 patch 当作真实 native ingress。
- 没有把 provider composer 接入 `ProductionProcessTopology`。目前仍缺少可由 source-backed
  typed owner 证明的 native layout session、fresh-host genesis authority/material issuer、完整
  client/host activation graph、transport/lifecycle identity witness；因此保留
  `RequireOperationalAssemblyBinding()` 的 fail-closed root gate。
- `NativeLayoutPort` 仍没有 clear/reset owner API；绑定 transaction/manifest 后的 session
  `Terminate` 会 terminalize，而不是伪造 Detached reset。

本节只记录源码结构已落地，不提升验收等级。一次统一离线验证完成前，状态仍为
`PARTIAL / NO-GO`；即使 Debug/Release/Headless 构建和 source contract 通过，也不能替代双机
LAN、重连追赶、双端 hash、完整存档、Steam、Release UI、Workshop 和 candidate hash 验收。

### 10. 最终离线验证记录

源码冻结后的最后一轮增量验证证据目录为：
`/tmp/oni_native_provider_final_last.hNUyP3/`。

- Headless build：exit `0`，`0 warning / 0 error`。
- 新 contract：`native-native-layout-producer-contract-red`、
  `generation-provider-closure-contract-red` 均 PASS。
- 相邻 contract：generation assembly、generation command-plane/native transport、generation
  publication/input、journal、tick、client snapshot/tail 均 PASS。
- Release fixture：`10/10 passed`。
- AgentBridge release isolation：`7/7 passed`。
- 直接对本地 Release DLL 运行 `release-audit --assembly ... --marker-file ...` 未形成有效证明：
  exit `134`，Mono.Cecil 无法解析外部 `Assembly-CSharp-firstpass`。这是审计工具的 resolver/外部
  game assembly 环境缺口，不归因于本批生产代码；没有把该失败包装成 Release binary GO。
- 全套 Headless：`94/107 passed`，剩余 `13` 项均为既有 retired/legacy expectation：缺失已退休的
  Minion initializer 与 DeterministicSimulation 源、旧 immigrant RNG/reshuffle 反射路径、旧
  world-baseline root discovery、旧 catalog kind/status、旧 Debug UnitTest metadata，以及旧
  `PacketHandler.CurrentContext` 符号。没有恢复 retired source，也没有降低断言。

第一轮同一源码批次还完成了 Debug mod build exit `0`（5 个现有 warning）和 Release mod build
exit `0`（4 个现有 reference-conflict warning）；两者均为当前共享工作树的本地构建证明，不是
candidate 或 Workshop 产物证明。最终 source hash 绑定于上述最后一轮日志：

- `NativeLayoutProductionSession.cs`: `0fed84c1d7ec76958a8d663427fed9f20eaba8f0bea56f0d6cb5f07e391286a2`
- `NativeLayoutProducerIngress.cs`: `b068ce1539b53f9290854e7b0f8765cd68b81ab7378481b2f8dbe9731e3f3287`
- `ProductionGenerationProviderComposer.cs`: `d6860528d8f64baf2999713a11f4909be539c8e58b2fd025e17174c8a439b9db`
- `NativeLayoutProducerContractTests.cs`: `d51043e224c95921e5d34d997129c1474fe2ab8f67f2c996dc2f2b200cd490db`
- `ProductionGenerationProviderClosureContractTests.cs`: `7b8cf29ed13068e38e9d5ba52073f53de5c1a174ec33101402bee0e59f83a59c`
- `Program.cs`: `8b5675e8c52a354ed788c7241290243805b9b6565ee4a4a1934d86caaa6343db`

这些结果只把本批源码和离线 contract 标记为 compile/source-level GO；production root、Harmony
native producer call-site、真实双机 LAN、Steam、重连追赶、双端 hash、完整存档、Release UI、
Workshop 和 candidate hash 仍是未验证的独立 GO/NO-GO 门禁。整体状态继续为 `PARTIAL / NO-GO`。
