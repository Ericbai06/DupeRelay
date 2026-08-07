# 批次：session canonical wire、entity lifecycle 审计、reconnect carrier 与 activation close（2026-08-01/02）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.29-18.33 entity materialization composition、authority egress 与 typed registration source graph（2026-08-01）](../batches/15-entity-materialization-and-source-graph.md) · 下一册：[18.40-18.42 ABI 收敛、reconnect terminal gate、merged-DLL resolver 与 bucket 布局观察（2026-08-02）](../batches/17-abi-convergence-and-terminal-gate.md)

## 当前批次：session canonical wire 与 dispatch termination owner（2026-08-01）

本批关闭了 generation owner audit 中已经能够从现有生产对象证明的两个边界缺口：canonical wire ingress 不再只有接口声明，
session dispatch termination 也不再只有未实现的 contract。其余 generation provider 依赖没有被默认值、空 adapter 或 no-op
替代，仍由 root composition fail-closed。

### 18.34.1 真实 owner 图

```text
ProductionPreRootComposition.Compose
  -> ProductionGenerationSlots.CanonicalWire
  -> CanonicalWire.BindSessionControl(Generation.Control)
  -> ProductionSessionControlFactory
       -> NativeIngress(inputs.WireIngress)
  -> ProductionPersistentRootComposition.Compose
       -> MultiplayerPersistentRoot implements ICanonicalWireIngress
       -> CanonicalWire.BindRoot(root)

ProductionGenerationOwnerBundle.WorldDispatch
  -> WorldLoadDispatchGate
       -> ISessionDispatchTerminationPort.TerminateDispatch()
       -> FailClosed()
```

`CanonicalWireIngressSlot` 只允许一次 session-control owner 和一次 root fallback owner。收到 canonical bytes 后，先按
`SessionControlIngressStatus` 处理 session-control；只有 `Notsession` 才转交已绑定的 persistent root，root 尚未绑定时直接
terminal。这样 authority、client-intent 和 Ready ingress 不能绕过 root，也不能在 root 创建前被丢到未定义的默认路径。

`MultiplayerPersistentRoot.ReceiveWire` 将 session-control 与非 session wire 处理拆开；slot 的 root fallback 只调用非 session
分支，避免 root→slot→root 递归。输入长度、source identity 和 persistent ingress status 在转换到
`CanonicalWireIngressResult` 前保持 fail-closed 映射。`WorldLoadDispatchGate.TerminateDispatch` 只进入既有 terminal
phase，不重置 generation、transport 或 session owner；`ProductionSessionControl.Terminate/Release` 仍按
dispatch → transport stop → session termination 的顺序执行。

### 18.34.2 类职责与禁止事项

| 类型 | 本批唯一职责 | 禁止承担 |
| --- | --- | --- |
| `CanonicalWireIngressSlot` | pre-root session-control 与 post-root canonical fallback 的一次性 typed binding | 不解析 payload，不持有 authority/client state，不创建 session |
| `MultiplayerPersistentRoot` | authority、client-intent、Ready 等非 session wire 的真实 root ingress | 不反向调用 canonical wire slot，不伪造 session-control status |
| `WorldLoadDispatchGate` | 现有 dispatch phase 的 terminal owner，并实现 `ISessionDispatchTerminationPort` | 不释放 transport，不清除 generation，不冒充 native-world rebind |
| `ProductionGenerationSlots` | 只持有一个 canonical wire slot、一个 session control slot 和既有 termination slot | 不在 pre-root 生成 genesis tick、client capacities 或 snapshot artifact |
| `ProductionPersistentRootComposition` | root 完成后绑定 exact fallback，再绑定 world activation/native proposal ingress | 不以 fixture 或 root 代理补齐未存在的 provider owner |

### 18.34.3 持久化、重连、generation 与 Release 不变量

- generation reset 不创建第二个 `CanonicalWireIngressSlot`，旧 slot 不能重新绑定另一个 session-control 或 root。
- canonical wire slot 只负责 transport ingress routing；它不改变 snapshot、journal、tail、checkpoint 或 reconnect proof 的
  identity，因此不能被误读成已经闭合 native-world rebind。
- dispatch termination 进入 `WorldLoadDispatchPhase.Terminal`，不会清空 durable checkpoint、重写 canonical cut 或替换
  session transport；具体 cleanup 仍由既有 coordinator/lifecycle owner 完成。
- Release 构建仍排除 `DebugTools` 根目录；本批没有新增 debug type、字符串、metadata 或调试产物。
- `GenerationDependencies`、fresh genesis plan/tick/state-hash、host admission facts、client catalogs/capacities、
  initial artifact capture 仍没有 production caller，不能因为 wire/dispatch owner 已存在就声明 generation assembly operational。

### 18.34.4 ownership 与验证

production ownership：

- `ONI_Together/Multiplayer/Integration/Transport/GenerationControl.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/WorldLoadDispatchGate.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/MultiplayerPersistentRoot.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs`

test ownership：

- `ONI_Together.HeadlessTests/GenerationProviderRootCompositionContractTests.cs`
- `ONI_Together.HeadlessTests/Program.cs`

本批集中验证：

- Production Debug build：exit 0；0 errors；仅既有 framework reference-conflict 与 Debug-only unused-field warnings。
- Production Release build：exit 0；0 errors；仅既有 framework reference-conflict warnings；ILRepack 生成 Release DLL。
- Headless Debug build：exit 0；0 warnings；0 errors。
- Headless Release build：exit 0；0 warnings；0 errors。
- `generation-provider-root-wire-termination-contract-red`：PASS；外层和内层工作目录均可执行。
- 相邻 `generation-provider-root-contract-red`、`generation-provider-closure-contract-red`、
  `generation-provider-composition-integration-contract-red`、Native layout/producer/building ingress routes：PASS；
  composition integration 明确输出 `BLOCKED: typed root blocker remains fail-closed`。
- `generation-provider-operational-owner-contract-red`：按预期 RED，明确证明当前 production 没有唯一
  `ProductionGenerationProviderInputs` caller；这不是测试削弱，而是保留核心 blocker 证据。
- `release-audit-fixture`：13/13 passed；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7 OK。
- 真实 Release merged-DLL audit：NO-GO。resolver 目标
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在，
  audit 以 exit 2 拒绝；没有使用其它 Steam DLL 替代，也没有生成 ABI/字节证据。
- 默认 Headless 有界运行没有形成全量完成证据；此前观察到基础 surface checks 后无进一步输出并被有界终止，保留为
  `UNKNOWN`，不替代全量离线测试。

### 18.34.5 当前状态

本批已解决 canonical wire/dispatch termination 的真实 owner 缺口，generation owner audit 从“接口无生产实现”收敛为
“边界已绑定但 provider assembly 仍缺真实 owner”。generation provider 的 full operational composition、native
layout producer callback、Reconnect native-world carrier、真实 merged Release DLL、游戏启动、双机 LAN/Steam、完整
存档、snapshot/tail 追赶、两端 hash/RNG、Release UI、Workshop 和唯一冻结 candidate 仍未验证；项目整体继续
**`PARTIAL / NO-GO`**。本批源码、测试和文档变化使旧 candidate/hash 立即失效；没有 commit、push、部署或 Workshop 上传。

## 当前批次：entity lifecycle owner 审计与真实 Release 依赖门禁（2026-08-01）

本批对 entity lifecycle 的生产入口做了完整调用链审计，并把 Release merged-DLL 的证据边界固定为真实
ONI Managed 依赖闭包。没有为了让测试变绿而新增 lifecycle adapter，也没有用 Steam 安装目录中的其它
`Assembly-CSharp.dll` 替换当前 resolver 要求的精确布局。

### 18.35.1 entity lifecycle 的真实 owner 边界

```text
native producer callback
  -> HostNativeObservationCapture
  -> HostAuthoritySessionSlot.Capture
  -> HostNativeAuthorityGateway
  -> HostNativeAuthorityAdmission
  -> HostNativeObservationPort
  -> EntityLifecycleExecutionCatalog

KMonoBehaviour.OnSpawn/OnCleanUp postfix
  -> NativeLifecyclePatchAdapter
  -> LifecycleRegistry (materialization/cleanup confirmation only)
```

`NativeLifecyclePatchAdapter.NativeLifecycleObservation` 只有 `Kind`、`NetId`、`Revision`、`WorldId` 和
`PrefabHash`。它不是 proposal/admission ingress，不能推导 `HostNativeAuthorityProof`、`HostCausalTicket`、
`RandomStreamId`、producer descriptor payload 或 correlation。因而不能把 lifecycle postfix 直接接到
`HostAuthoritySessionSlot`，也不能在缺少 native owner 时构造 `EntityLifecycleCommand`。

cleanup 的 owner 已经闭合为 `OnCleanUpPrefix -> LifecycleRegistry.BeginNativeCleanup ->
NativeTargetHandlePort.Forget -> native cleanup -> postfix/finalizer -> LifecycleRegistry.CompleteNativeCleanup`。
`HostAuthoritySessionSlot.Reset()` 只终止 session-scoped coordinator/observation route；`LifecycleRegistry` 是
process identity graph 的 canonical owner，不得在 session reset 中清空或重建。process teardown 由
`NativeProductionNativeRuntime.Teardown -> NativeProductionBoundary.Teardown -> NativeHarmonyBootstrap.Teardown` 完成，
当前 topology 是 one-shot，不能据此臆造可复用的静态 callback ingress。

因此本批的正确结果是保持生产边界不变，并以显式 RED/BLOCKED contract 记录缺失 owner，而不是加入伪 authority
adapter。测试 route `entity-lifecycle-owner-graph-contract-red` 会在
`NativeLifecyclePatchAdapter.Observe` 对未被 admitted 的 native entity 静默返回时明确输出 `BLOCKED`；该结果
不是放宽断言，也不是运行时通过。

### 18.35.2 Release merged-DLL 审计边界

`ReleaseAssemblyAudit` 的唯一有效输入是冻结候选产生的合并 DLL，以及 resolver 要求的当前 ONI Managed
目录和对应 `Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll`。审计依次校验参数、目标 DLL、显式
Managed 目录、两个游戏程序集和 resolver 依赖，再扫描合并 DLL 的 defined/nested types、members、type/member
references、`ldstr`、资源名称与资源 bytes、完整 assembly bytes。禁止 marker 集来自
`scripts/release_forbidden_markers.txt`，其中包含通用 `DebugTools`，因此 fixture 与真实 audit 共享同一 marker
策略，不是 fixture-only 分支。

当前精确 resolver 目标
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
不存在，真实 merged-DLL audit 以 exit 2 fail-closed。Steam 目录中的 DLL 即使可读，也不能证明当前候选的
PublicizedAssembly、版本指纹、ABI layout 与 resolver 依赖闭合，不能作为替代输入。

### 18.35.3 本批验证与状态

- Production Debug/Release build：exit 0；Release 仍有既有 framework reference-conflict warnings，未出现
  新的 compile error；ILRepack 生成 Release DLL。
- Headless Debug/Release build：exit 0，0 warning，0 error。
- `generation-provider-root-wire-termination-contract-red`：PASS，证明 canonical wire 与 dispatch termination
  的 owner 绑定保持成立。
- `entity-lifecycle-owner-graph-contract-red`：明确 `BLOCKED`，证明 lifecycle native owner 缺口仍 fail-closed。
- `release-audit-fixture`：13/13 passed，包含 generic `DebugTools` type/member/string/resource 四类拒绝；
  `scripts/test_agent_bridge_release_isolation.py`：7/7 OK。
- `git diff --check`：通过。

本批没有关闭 generation provider、native layout producer 或 reconnect native-world carrier；也没有获得真实
merged DLL ABI 证据。双机 LAN/Steam、重连运行时、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release UI、
Workshop 与唯一冻结 candidate 仍未验证，项目整体继续 **`PARTIAL / NO-GO`**。源码、测试或文档的任何变化
都会使旧 candidate/hash 失效；没有 commit、push、部署或 Workshop 上传。

## 当前批次：Reconnect native-world carrier 与 existing-world runtime seam（2026-08-02）

本批只收口一个可由现有生产观察源证明的重连边界：客户端已有世界的认证、状态校验、epoch 状态推进和 tail
replay 入口。该边界不负责生成 fresh genesis、重建 deterministic simulation，也不负责把 reconnect admission
接入游戏启动流程。

### 18.36.1 类型设计与真实 owner 图

```text
ProductionPersistentRootComposition.PrepareOwners
  -> one root-owned ClientSessionPorts
       -> ProductionClientNativeWorldRebindPort
            -> ICanonicalNativeSaveObservationSource
            -> IActiveSimulationWorldSource
            -> IClientStateHashPortFactory

ClientRestorePlanExecutor.Execute
  -> ClientSessionRuntimeFactory.CreateLiveRebind
       -> ClientNativeWorldRebindRequest
       -> IClientNativeWorldRebindPort.ValidateExistingWorld
       -> ClientSessionRuntime.StartExistingWorldRebind
            -> ClientWorldLoadFence.BeginExistingWorld
            -> ClientEpochTransaction.CompleteExistingWorldRebind
            -> ClientTailReplayer.BeginReplay
            -> ClientTailBuffer.TryBind
```

`IClientNativeWorldRebindPort` 是客户端 runtime 与 ONI native world 观察层之间唯一的 typed seam。它只暴露
`ValidateExistingWorld(ClientNativeWorldRebindRequest)`，验证失败通过异常进入 terminal/fail-closed 路径，调用方
不能忽略一个布尔结果继续运行。

`ClientNativeWorldRebindRequest` 固定绑定三份同一 epoch 的不可变输入：

- `ClientEpochBinding`；
- `CanonicalSnapshot`；
- `ClientAppliedCheckpoint`。

构造函数同时校验 canonical generation、snapshot id、snapshot commitment 和 checkpoint identity。请求对象不允许
跨 generation、跨 snapshot 或跨 applied checkpoint 组合。

`ProductionClientNativeWorldRebindPort` 由 `ProductionPersistentRootComposition` 唯一创建。它读取当前 native save
digest、active world ids 和 epoch-bound state-hash port，并要求：native digest 精确等于 snapshot manifest，active
world 集合非空、唯一且非负，在 checkpoint 的 `CompletedTick` 与 `LastExecutedSequence` frontier 上计算出的 hash
精确等于 `AppliedReceipt.StateHash`。这些值来自真实 `NativeProductionNativeRuntime` 观察源；没有 default、no-op、
fixture 或 Steam DLL 代理。

`ClientSessionPorts` 继续由 root 持有唯一实例。`ProductionSessionControlFactory` 直接消费它；generation-scoped
`IGenerationNativeStepPlanPort` 单独作为同一实例传给 runtime factory 和 generation components，避免通过第二份
session ports 绕过 generation owner。

`ClientRuntimeStatus` 已从 `ClientSessionSlot.cs` 拆到独立的 `ClientRuntimeStatus.cs`，只保留 status value object 的
职责；`ClientSessionSlot.cs` 保持在 500 行硬上限以内，runtime、slot 和 status 没有新增第二份状态 owner。

### 18.36.2 existing-world 状态机和禁止路径

`ClientSessionRuntimeFactory.CreateLiveRebind` 先校验 admission mode、restore source、execution kind、checkpoint
identity、tail target、generation、registry fingerprints 和 `IClientNativeWorldRebindProof`，再构造
`ClientNativeWorldRebindRequest` 并调用 typed port。观察通过后，`StartExistingWorldRebind` 按以下顺序推进：

1. `ClientWorldLoadFence.BeginExistingWorld` 开始 client snapshot lifecycle；
2. lifecycle 进入 `MarkWorldLoaded(generatedWorld: false)` 和 `BeginContinuation`；
3. `ClientEpochTransaction.CompleteExistingWorldRebind` 只接受 exact binding，并把 `Loading` 推进到
   `SnapshotValidated`；
4. world-load fence 进入 tail-replay phase，epoch 进入 `ReplayingTail`；
5. `ClientTailReplayer.BeginReplay` 和 `ClientTailBuffer.TryBind` 接管 canonical tail。

existing-world 路径禁止调用 `BeginNativeLoad`、`SaveLoader` load、deterministic restore、fresh cold-start factory
或任何 fallback。cold snapshot admission 仍沿用已有 native load/restore 路径。这个 seam 只证明当前世界与认证
snapshot/checkpoint 相符，并推进统一 replay 状态机；checkpoint 本身不携带 native scheduler、RNG 或完整 lifecycle，
因此它不能被解释成 native-world restore 工件。

### 18.36.3 持久化、重连、generation 与 Release 不变量

- native-world rebind request 的三份 identity 必须属于同一个 canonical generation；任一 commitment 不一致立即拒绝。
- state hash 只能在 request binding 上创建，hash frontier 固定来自 applied receipt，不能使用当前 tick、默认 tick 或
  本地随机值。
- active world ids 只是当前 native world 的完整性观察，不得被转换成新的 world seed、snapshot 或 entity manifest。
- existing-world rebind 不触发第二次 native load，不替换 checkpoint store，不创建第二份 lifecycle registry，也不重建
  generation-scoped native step plan。
- Release 生产树没有新增 `DebugTools`、`AgentBridge`、调试字符串、调试 metadata 或调试产物；rebind port 只引用
  Common/GameBridge/Integration 的生产类型。
- 任何 source、test 或文档变化都会使旧 candidate/hash 失效。本批没有 commit、push、部署或 Workshop 上传。

### 18.36.4 验证证据与未闭合边界

本批集中验证结果：

- Production Debug build：exit 0；Production Release build：exit 0；Release 保留既有
  `System.IO.Compression`、`System.Net.Http` reference-conflict warnings；无新的 compile error。
- Headless Debug/Release build：均 exit 0，0 warning，0 error。
- `client-restore-execution-contract-red`：Debug/Release 均 PASS，fresh cold path 与 checkpoint resolver contract
  保持成立。
- 相邻 `client snapshot/tail pipeline`、`session admission mode and restore plan` 和 `client restore execution` filters：
  Debug/Release 均 exit 0，均为 1/1 passed；旧的 terminal-unavailable 断言已迁移为 typed existing-world path 断言。
- `client-native-world-rebind-contract-red`：Debug/Release 均 exit 1，最终断言精确报告
  `BLOCKED: typed rebind seam exists but no production activation calls CreateReconnectRebindStart`。在该最终断言前，
  typed request、root injection、native observation、state-hash frontier、existing-world fence/epoch/tail 顺序和
  forbidden load/fallback 检查均已通过；该 route 保留 RED 以阻止把 carrier/runtime seam 包装成可达的 reconnect。
- `generation-provider-root-wire-termination-contract-red`：PASS；`release-audit-fixture`：13/13 passed；
  `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7 OK；`git diff --check`：通过。
- 真实 Release merged-DLL audit：exit 2。resolver 要求的
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在；
  没有使用 Steam 安装目录 DLL 替代，也没有形成当前候选的真实 ABI/字节证据。
- 默认 Headless 全套离线入口做了 45 秒有界运行；在超时前暴露既有 immigrant RNG、deterministic bucket 和 world
  baseline root failures，未形成全量完成证据，状态保持 `UNKNOWN`，没有把局部输出包装成全套通过。

生产 reconnect activation/assembly caller 仍未闭合：`ClientSessionStartSource` 保持 Fresh-only preload 入口，
`ClientSnapshotAssemblyMaterial` 与 `ProductionClientSnapshotActivationFactory` 仍没有可达的 reconnect
existing-world materialization。generation provider full assembly、native layout producer callback、真实
Reconnect 运行、双机 LAN/Steam、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release UI、Workshop 和唯一冻结
candidate 仍未验证。项目整体继续 **`PARTIAL / NO-GO`**。

## 当前批次：Reconnect activation owner graph 与 session activation close（2026-08-02）

本批把 reconnect 的 production caller、root publication 和 generation control 连接成一条 typed owner graph，并修正
client activation 在 carrier 缺失、native start 异常、Terminate 与 Release 时的状态边界。production source boundary
仍拒绝未解析 ABI 的旧 native transport 实现；该实现保持 fail-closed，不能被解读成 LAN/Steam 已可用。

### 18.37.1 真实 production owner 图

```text
ProductionPersistentRootComposition.PrepareOwners
  -> ClientSessionPorts.NativeWorldRebind
  -> ProductionClientReconnectActivationInputsFactory
       -> SealedArtifactLifecycle
       -> IProductionNativeRuntime
       -> LifecycleRegistry
       -> ICanonicalDeterministicStatePort
       -> SyncRegistry / ProposalRegistry
       -> IClientNativeWorldRebindProof
       -> IClientAppliedCheckpointStore
  -> ProductionSessionControlFactory
       -> ProductionClientReconnectActivationSlot
       -> ProductionClientSessionRuntimePublicationSlot
  -> GenerationControl.AdvanceClientAfterPump
     or ProductionSessionLifecycleBridge.TryActivateClient
  -> ProductionClientReconnectActivation.TryActivate
  -> AuthenticatedClientSessionProjection.CreateReconnectRebindStart
  -> IClientLiveRebindFactory.CreateLiveRebind
  -> MultiplayerPersistentRoot.Publish
```

`ProductionClientReconnectActivation` 是唯一的 production reconnect execution caller。它在同一个 lock 内读取
当前 projection、已发布 artifact、native proof、checkpoint store 和 runtime factory；所有 reconnect identity 通过
`CreateReconnectRebindStart` 组合后才进入 `CreateLiveRebind`，最后由 root-owned publication slot 调用
`MultiplayerPersistentRoot.Publish`。publication 失败会终止尚未发布的 runtime，不留下半绑定的 root state。

`ProductionSessionControlFactory` 不再临时创建 reconnect source。它只接收 root composition 已构造的
`ProductionClientReconnectActivationSlot`、`IClientReconnectActivationInputsFactory` 和
`IClientSessionRuntimePublication`，按 generation 绑定一个 activation instance。`ProductionGenerationOwnerBundle`
保存同一组 slot、factory 和 publication owner；`BindRoot` 将 publication slot 绑定到唯一的
`MultiplayerPersistentRoot`。generation Release 要求 exact activation instance，并在 control owner release 后清除
activation slot，禁止旧 generation 的 reconnect caller 继续发布。

### 18.37.2 session client activation 的状态不变量

`ClientSessionActivationSlot` 现在把 carrier 缺失和 carrier 查询异常分开处理。carrier 暂不可用时恢复
`HelloArmed` 或 `ReconnectArmed`，下一次 pump 可以继续等待；查询抛出异常、native start 抛出异常、start 返回失败或
重复/非法 arm 时进入 `Terminal`，并通过 `Terminalize` 关闭 control。activation close 由
`ProductionSessionControl.TryCloseClientActivation` 统一执行，`Terminate` 和 `Release` 共用
`_clientActivationOwned` 与 `_clientActivationCloseIssued` 的 one-shot gate。

`AdvanceClientAfterPump` 只接受 `Started`、`AlreadyStarted` 和 `AwaitingHostCarrier`，然后触发 reconnect activation。
`Terminal`、`StartInFlight` 和 `Unarmed` 不会进入 reconnect publication。fresh preload 仍是 lifecycle bridge 的后续路径，
它不能绕过 reconnect slot，也不能把缺失 reconnect proof 转成 cold-start。

### 18.37.3 source boundary、持久化与 Release 约束

旧的 `Networking/Transport/NativeTransportFactory.cs` 位于 production compile exclusion 目录，其中引用的
Riptide/Steam lifecycle 不能形成当前 Release 的真实依赖闭包。production graph 使用
`Multiplayer/Integration/Transport/NativeTransportFactory.cs` 的 typed fail-closed implementation；在 exact
game ABI、PublicizedAssembly 和 native transport lifecycle 被证明前，它不会创建虚假的 lifecycle。这个选择保留真实
阻塞，不能作为 Steam/Riptide runtime evidence。

reconnect activation 不写入新的 durable credential、snapshot 或 journal；它只消费当前已发布 session artifact 与
checkpoint，并把 exact checkpoint identity 传入 existing-world runtime。generation、snapshot、binding、checkpoint
不允许交叉组合。任何 source、test 或文档变化都会令旧 candidate/hash 失效；本批没有 commit、push、部署或 Workshop
上传。

### 18.37.4 集中验证结果与状态

- Production Debug build：exit 0；5 warnings、0 errors。警告仍是既有 framework reference conflict 和 Debug-only
  unused field。
- Production Release build：exit 0；4 warnings、0 errors；ILRepack 生成 Release merged DLL。
- Headless Debug/Release build：均 exit 0，0 warnings，0 errors。
- `client-native-world-rebind-contract-red`、`client-session-owner-closure-contract-red`、
  `p13-client-session-activation-contract-red`、`client-snapshot-tail-contract-red`、
  `client-restore-execution-contract-red`、`generation-provider-root-wire-termination-contract-red`、
  `generation-command-plane-transport-contract-red`：Release 均 exit 0，全部 PASS；Debug native-world route 也 PASS。
- production 静态计数：`CreateReconnectRebindStart` 在 production reconnect caller 中唯一；
  `ProductionClientReconnectActivationInputsFactory` 和 `ProductionSessionControlFactory` 各有一个 production
  construction site；caller 由 root owner graph 提供。
- `release-audit-fixture`：13/13；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7。两者只
  证明 marker/source isolation，不替代真实 merged-DLL ABI 审计。
- 当前 Headless 全套 Release 入口做了一次 60 秒有界运行；在超时前观察到 immigrant RNG/reshuffle、retired
  deterministic bucket source 和 world-baseline root 四类既有失败，未形成全套通过证据，状态为 `UNKNOWN`。
- 真实 Release merged-DLL audit：exit 2，严格 resolver 需要的
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在。
  没有使用其它 Steam DLL 替代，也没有形成当前候选的真实 ABI/字节证据。

本批闭合了 reconnect activation 的 production owner/caller seam，并修正了 session activation close 的错误状态转移。
generation provider full composition、native producer ingress、旧 native transport 的真实 ABI、真实 reconnect
游戏运行、双机 LAN/Steam、完整存档、两端 hash/RNG、Release UI、Workshop 与唯一冻结 candidate 仍未验证。项目
整体继续 **`PARTIAL / NO-GO`**。
