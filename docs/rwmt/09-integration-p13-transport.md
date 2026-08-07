# 9. Integration：session transport 与历史协议删除边界

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[8. GameBridge：实体、物化、销毁和随机数](08-gamebridge-entity-random.md) · 下一册：[10-12. Debug/Release isolation、旧模块迁移与不变量](10-isolation-migration-invariants.md)

## 9. Integration：session transport 与历史协议删除边界

`IPacket` 是已退出 production authority path 的历史 representation。production 没有 P12 decoder
或 packet-to-intent compatibility seam；旧 packet callsite 必须
改为 typed proposal/observation/presentation source 或删除。P12 payload 由 session ingress 拒绝。

| 输入族 | `Integration` 输出 | 目标 command / 处理 | 必须保留的字段 |
| --- | --- | --- | --- |
| typed UI/native proposal source | `ClientIntent` | 对应 frozen typed proposal DTO。 | lifecycle target、desired intent、stable causal key、domain arguments；caller expected revision 不进入 proposal。 |
| build tool ingress | `BuildProposal` | host 生成 `BuildCommit` 和 planned lifecycle entries。 | world/cells/definition/materials；client 不分配 ID。 |
| copy-settings tool ingress | `CopySettingsProposal` | typed destination target 与 source target。 | 两个 lifecycle-bound ref；禁止 source cell/name fallback。 |
| cell-range tool ingress | `CellRangeProposal` | typed `SyncTargetId.Cells(world,start,end)`。 | explicit world 和 canonical bounds。 |
| Immigrant selection | `ImmigrantSelectionProposal` | host 从 `ImmigrationOfferLedger` 的 exact ordered snapshot 生成 `ImmigrantSelectionCommit`。 | offer identity/slot/commitment、delivery plan；selection/reject 不携带或消耗随机流。care package 可产生 0..N 个 lifecycle creates，不能假定一个 identity。 |
| native host event | `HostNativeObservationCapture` | Host 在 `AuthorityTransactionGate` 内验证 raw capture、构造 `HostNativeObservation`，再经 Host-side observation/admission port 进入独立 `NativeSpawnCommit`、`IncubationTransitionCommit` 等。 | raw capture 只含 receiver classification、canonical native parameters、world/prefab facts、ingress descriptor/fingerprint 和 local correlation；authority/gate proof、causal ticket、reservation/existing lifecycle target 与 random stream 由 Host 生成。 |
| schedule/research/speed/social mutation | explicit domain proposal | host planner 读取并预留当前 revision，再产生一个 revision-bound typed command。 | desired intent、world/entity lifecycle target；expected -> committed revision 只存在于 commit。 |
| `ClientHello` / `ClientAdmission` / session reconnect | dedicated session control DTO | `ISessionAdmissionPort`、`HostPeerAuthorityLeaseLedger`、`AuthenticatedClientSessionProjectionSlot` 与 host/client joining state machine。 | exact `TrustedTransportIdentity`、session binding/generation、two registry fingerprints、snapshot identity、receipt/prefix、capacity、opaque reconnect proof 与 Ready proof；P12 metadata、`ProtocolVerified`、legacy client id 或 packet registry fingerprint 不进入 authority state。 |
| historical P12 handshake/control/payload | rejected at session ingress | no production owner。 | P12 role/proof/token/metadata never supplies session logical identity、lease、snapshot、journal、receipt 或 Ready；Steam/Riptide carry session bytes only。 |
| cursor/chat/animation/after-Ready config | presentation DTO | resync 或 explicit drop policy。 | 不写 simulation、receipt 或 journal。 |

下列现有混合类型必须在 production catalog 中拆分，不再用一个 payload 在 execution 时猜 scope：

- `DeterministicGameplayEventPacket` 的 native spawn、incubation 和 global gameplay action；
- Outfit template/global mutation 与 minion outfit write；
- Consumable global default 与 minion permission；
- gameplay speed action 与 canonical cut/restore control；
- `CopySettingsToolPacket` 的 destination 和 source identity；
- 每个 cell-range action 的 world/cell bounds。

`ProposalRegistryBuilder` 与 `SyncRegistryBuilder` 都是 compile-time explicit catalog。前者包含
literal `ProposalRegistration<TProposal>` 和 allowed output manifest；后者包含 literal
`SyncRegistration<TPayload,TTarget>`、typed command codec、payload-aware target binding 和 executor。
`HostCommandPlannerRegistryBuilder` 以 proposal registry 为键冻结 planner。禁止 runtime scan、
packet type-name dispatch、generic reflection target extractor，以及“proposal route target 必须等于
command target”的隐藏规则。

production 删除 `IPacket`/`PacketRegistry` decoder、registry 和 composition path。Steam/Riptide
socket receive/send 只把 session bytes 与 `TrustedTransportIdentity` 交给 session decoder；P12 handshake、`GameStateRequestPacket`、
`ProtocolVerified`、`PacketHandler.CurrentContext`、legacy client id、packet registry metadata、Steam lobby
proof、legacy role/token/barrier 都不得创建、补全或验证 session logical peer、connection binding、credential
lineage、capability、snapshot identity、journal prefix、semantic receipt 或 Ready proof。

`HostNativeObservationCapture` 与 `IHostNativeObservationCapturePort` 位于 `GameBridge/World`，构成
Native/Harmony patch 唯一可调用的 value-only handoff。capture 的字段固定为 receiver classification、
canonical native parameters、world/prefab facts、ingress descriptor/fingerprint 和 local correlation。
它不接受或派生 authority/gate proof、causal ticket、`RandomStreamId`、reservation identity、sequence、
journal state 或 peer lease state；它也不分配 identity/RNG、不 reserve、不 journal、不 materialize、
不改变 lease、不发送。`ProductionProcessTopology` 显式注入一个 Host implementation；没有 static bridge、
compatibility bridge 或 historical decoder。

Host capture-port implementation 在 active `AuthorityTransactionGate` 内验证 raw receiver、descriptor/
fingerprint、canonical parameters 与 world/prefab facts。它在同一 Host authority transaction 中决定
existing lifecycle reference 或 reservation，签发 authority/gate proof、causal ticket 和
`RandomStreamId`，再构造 immutable `HostNativeObservation`。raw capture、Host authority context 和
native object 不能跨越这个顺序倒置。

`IHostNativeObservationPort` 保持 Host-side ingress：它只接受前一 Host capture step 创建的
`HostNativeObservation`，验证它与 active gate/authority context、causal ticket、`RandomStreamId`、
exact native parameter、world/prefab hash 和 reservation/existing lifecycle reference 的一致性，随后构造
一个 `PreparedCommand` 并交给 `IHostNativeAuthorityAdmissionPort`。它不分配 ID、推导 RNG、append
journal 或直接 materialize。spawn 的 reservation 必须恰好对应一个 `ElementResource` identity；
incubation Start 使用 child identity reservation，Complete 精确引用已 committed child identity，二者都
不能在 observation 时提前生成 creature。rocket、victory、warp 没有 typed commit 时继续拒绝，不借用
spawn/incubation registry。

capture 与 Host-side observation/admission seam 都不暴露 native object：

```csharp
public sealed class HostNativeObservationCapture
{
    public NativeReceiverClassification Receiver { get; }
    public CanonicalNativeParameters Parameters { get; }
    public NativeWorldPrefabFacts WorldPrefab { get; }
    public IngressDescriptorFingerprint Ingress { get; }
    public NativeIngressCorrelation Correlation { get; }
}

public interface IHostNativeObservationCapturePort
{
    void Capture(HostNativeObservationCapture capture);
}

public interface IHostNativeObservationPort
{
    HostNativeObservationOutcome Observe(HostNativeObservation observation);
}

public interface IHostNativeAuthorityAdmissionPort
{
    AuthorityCommitOutcome Admit(HostNativePreparedCommand command);
}
```

`HostNativeObservation` 是 Host-created immutable value input；`HostNativePreparedCommand` 只含已验证的
`PreparedCommand`、causal ticket 和 provenance。`IHostNativeAuthorityAdmissionPort` 的实现只能委托
`HostAuthorityCoordinator`，不创建并行 journal append 路径。

### 9.1 领域 module 与真实入口的映射

每个 module 同时声明 proposal、execution registration、host planner 和 exact Native ingress；不声明
historical packet decoder。一个类只拥有一个方向；不要让 `PacketHandler`、Harmony patch 或
DebugTools action 自行选择 executor。

| module | proposal -> command | GameBridge/Native execution owner | 入口与边界 |
| --- | --- | --- | --- |
| `Tools/CellRangeToolModule` | `CellRangeProposal` -> one `CellRangeToolCommit` | `NativeToolCommandPorts` / `NativeCellRangeTargetPort` | Attack、Capture、Cancel、Clear、Dig、Disinfect、EmptyPipe、Harvest、Mop、Disconnect、cell-priority；所有 endpoints canonicalize world/start/end。 |
| `Tools/BuildModule` | `BuildProposal(CellRange)` -> N `BuildCommit(Building)` | `IBuildPlanningReadPort` + `IBuildingIdentityReservationPort` + `NativeBuildingNativeAdapter` | `BuildToolPatch` / `UtilityBuildToolPatch` 只发 proposal；host 生成每个 building identity。 |
| `Tools/BuildingInteractionModule` | `BuildingLifecycleProposal`、`CopySettingsProposal`、`MoveProposal`、`EntityPriorityProposal` -> corresponding commit | lifecycle/copy/move/priority Native ports | CopySettings 的 source/destination 都是 lifecycle-bound；source 是 payload ref，destination 是 execution target。 |
| `World/WorldStateModule` | assignment、building config、name、research/red-alert/speed proposal -> revision-bound command | `WorldExecutionCatalog` uses `SyncCommandDescriptor`; exact Native world ports | proposal 只带 intent 与 lifecycle target；host planner 读取并预留当前 revision，commit 才携带 expected -> committed transition。`IBuildingConfigurationAdmissionPort` 在 reservation/journal 前验证每个 exact configuration ID；speed gameplay 与 cut/restore control 不共用 command kind。 |
| `World/NativeEventModule` | `HostNativeObservationCapture` -> Host-gate-issued `HostNativeObservation` -> `NativeSpawnCommit` / `IncubationTransitionCommit` | `IHostNativeObservationCapturePort` + element/creature/incubation Native adapters | Native patch 只提交 raw capture。Host 在 gate 内创建 causal ticket、authority proof、random stream 与 lifecycle reference 后走 Host-side observation/admission chain；client 不能重放 Unity callback。 |
| `Social/ImmigrationModule` | selection/reshuffle proposal -> ordered delivery-plan commit | `NativeImmigrationOfferObservationPort` + `NativeImmigrationDeliveryMaterializer` | `ImmigrationOfferLedger` 固定 active offer order、commitment 与 delivery shape；initial generation/reshuffle commit 持有 `RandomPlanningProvenance`，selection/reject draw count 为零。缺少 exact Telepad offer source 或 delivery plan 时 module 不注册。 |
| `Social/ScheduleAndPolicyModule` | schedule/outfit/consumable policy proposal -> global/entity revision commit | `SocialExecutionCatalog`/`PolicyExecutionCatalog` use `SyncCommandDescriptor`; explicit schedule/policy adapters | proposal 不携带 expected revision，也不得为 validation 临时构造 `PolicyRevisionTransition(0,1)`；host planner 在同一 authority transaction 读取并预留 revision。global default、template mutation、minion permission 分开注册，commit 承载 revision transition。 |
| `Dlc/DlcStateModule` | typed proposal -> revision-bound/lifecycle-bound commit；`MinnowDiscoverCommit` host-only | `DlcExecutionCatalog` + per-domain `IDlcStateObservationPort` + exact DLC Native adapter | 每个 planner 先从 host observer 读取 actual state/revision 并预留 transition；缺一个 observation/revision source 的 route 不注册。`BionicAssignment` 只使用 canonical lifecycle target，不使用 bare NetId、slot id 或 native instance id。 |
| `Control/JoinModule` | handshake/reconnect/cut/Ready DTO | Host/Client joining state machine | 不经过 proposal/command registry；它们不能写 simulation。 |
| `Presentation/AfterReadyModule` | cursor/chat/animation/config snapshot | presentation-only adapter | 不进入 journal、不推进 receipt；loading policy 明确为 resync 或 drop。 |

`Integration/Bootstrap/ProductionProcessTopology` 以固定顺序构造 process module：pre-native identity
graph、`GenerationSimulationLoopBindingSlot`、exact Native runtime、`runtime.Install(loopSlot)`、world random
bind、runtime registration freeze、regular codecs、immutable policy、root/session graph、proposal ingress
bind、policy bind、install。host/client generation 只由
`Integration/Runtime/GenerationAssemblyCoordinator` 在 matching verified material 后组装；simulation
state 由 coordinator 调用 `ProductionGenerationSimulationFactory` 创建。
configuration 缺任一 module、planner、native port、transport identity resolver、codec/fingerprint、loop
slot、assembly coordinator 或 factory 都拒绝启动；不使用空 module、no-op simulator 或 packet fallback 补齐图。

### 9.2 process topology 与 generation assembly 的闭合图

`ProductionProcessTopology` 是 production process graph 的唯一构造。它没有 public leaf bag 或
interface；`CreateConfiguration(exact Harmony)` 一次性返回持有 topology 的 configuration。它不得从
static `Networking` state 偷读缺失字段：

```text
ProductionLifecycleEventLedger -> EntityIdAllocator -> LifecycleRegistry
  -> ProductionNativeLifecycleObservationSink
BootstrapWorldLifecycleEventSink + HostAuthoritySessionSlot + RuntimeRoleSlot
  + NativeMutationGate + three ingress policies + revision planner
  + GenerationSimulationLoopBindingSlot(Detached)
  -> pre-native process identities
pre-native identities + exact Harmony -> ProductionNativeRuntimeFactory
  -> exact Native runtime
runtime.Install(GenerationSimulationLoopBindingSlot) exactly once
worldSink.Bind(runtime.FreshHostCanonicalRandom)
runtime.RegistrationSources -> frozen proposal/execution/planner catalog
ProductionProtocolCodecsFactory -> one regular codec aggregate
ordinary Schedule + batch RegisterBatchUpdate + state InternalUpdate candidate contexts
  -> context-bound ManifestEntry slot emission / two-stage AddBucket sink guards
  -> target NativeLayoutManifest(layout epoch) -> sealed digest
  (current production implementation BLOCKED / NO-GO)
pre-global-cut NativeLayoutTransition -> successor layout epoch -> same producer registration -> sealed successor digest
build/registry/codec/native descriptor/native-simulation schema facts + layout epoch/manifest schema/seal
  -> immutable FrozenBootstrapPolicy
process graph -> root/session composition
runtime.BindProposalIngress(frozen.Proposals, NativeProposalIntentSink(root.IntentPort))
policy bind -> MultiplayerBootstrapConfiguration(topology)
  -> MultiplayerRuntimeBootstrap.Configure -> topology.Install
sealed fresh origin OR verified CanonicalSnapshot + exact SnapshotGeneration
  -> GenerationAssemblyCoordinator
fresh: CreateFreshGenesis -> GenesisSimulationAggregate
  -> loop slot Genesis -> exact J0/J1/J2 only -> FreshHostGenesisResult
  -> local authority/admission facts -> ProductionSessionControlFactory.Create
  -> atomic Stage B: root/session + same driver Genesis-to-Bound + control slot
  -> private GenerationRuntime(same driver, one control)
client: verified material -> simulation factory + control factory
  -> atomic normal Bound/root/session/control bind -> private GenerationRuntime
terminal/reset -> clear loop slot -> terminate/release control -> dispose simulation
```

`MultiplayerMod.OnLoad` 只能调用一次 `CreateConfiguration(exact Harmony)`，再 `Configure -> Install`。
topology install 可以创建 persistent root、main-thread runner、loop slot 和 generation assembly coordinator；
它把 Native runtime 一次安装到 Detached slot，只接线 concrete process dependency，不能读取或
fabricate session artifact、host seed、peer lease、client projection、receipt/prefix 或 Ready state。fresh
host generation 只在 exact `Game.OnSpawn` completion/J0 后组装；client generation 只从 verified typed
snapshot 与 exact `SnapshotGeneration` 组装。fresh Stage A 只允许 Genesis ControlCut；Stage B 在 J2
result 与 authority/admission prerequisites 完整后以同一 driver 原子 promote/bind。client 仍在
driver/control/root prerequisites 完整后一次原子 bind；任何提前 session activation 都拒绝。
production 不构造任何 historical packet registry 或 P12 decoder。`StateHashCollector` 必须在
generation construction 时注册 deterministic/native contributor；
empty collector 不能代表 semantic hash。`HostPeerAuthorityLeaseLedger`、
`HostAuthorityLifecycleBindingSlot`、`HostBootstrapWorldLoadFence`、
`AuthenticatedClientSessionProjectionSlot`、`NativeWorldLoadOperationSlot`、
`ProductionSemanticSnapshotSealSource`、`ISessionAdmissionPort`、
`ISessionHandshakeTransportPort`、`ProductionSessionControlFactory`、
`SessionControlSlot`、`SessionTerminationSlot`、`ISessionTerminationPort`、
`GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、
`IAuthenticatedAuthorityTransportRegistry`、remote-only `IAuthorityTransportOutbox`、
`IHostAuthorityTerminalPort`、target-ownership projection、`IClientStateHashPortFactory`、
`IPresentationPlane`、`ILifecycleEventSink` 和 `INativeLifecycleObservationSink` 都必须有 concrete
implementation。slot 的 current session value 可以未 bind；empty/default/no-op implementation 不可返回
configuration。`LifecycleRegistry`/allocator 保持 process-long exact identity；generation restore/reset
不替换实例。`IHostLoopbackOutbox`、Integration-owned reconnect validator/peer map 和旧
`IClientFlowControlPortFactory` 不属于目标图。

`LegacyLifecycleBridge` 与任何历史 decoder 引用必须连同旧 production callsite 一起删除；没有声明的
symbol 不能靠 build-order、reflection 或 conditional branch 隐藏。
