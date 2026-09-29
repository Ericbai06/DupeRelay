# 0. 类设计冻结：module、interface、seam 与实例生命周期

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 下一册：[1. 已核对的真实边界与当前判定](02-verified-boundaries.md)

## 0. 类设计冻结：module、interface、seam 与实例生命周期

本节是实现前的类设计冻结。后续实现只能填充这里定义的 module；不能用一个新 static
helper、旧 packet adapter、默认 provider 或额外的 Harmony callback 绕过既有 seam。这里的
`interface` 包含类型形状、调用顺序、失败语义、所需 configuration 和 lifetime，不等同于 C# 的
`interface` 关键字。每个 deep module 向调用方隐藏复杂性，调用方和测试穿过同一个 seam。

当前共享工作树中的类只能作为现实核对输入。某个类已经存在、可被构造，或一个静态扫描没有
报错，都不表示它满足本节合同。当前 `ProductionComposition` 的 constructor graph、codec 集合和
command-plane 调用形状已经互相错配；generation tick origin/observer、canonical native step plan 与
native tail catch-up 也没有 production producer。这使当前 runtime construction graph 仍为
`PARTIAL / NO-GO`。在 design freeze 后，新增或改名一个
production class、公开方法、wire value 或 ownership 关系，都必须先更新本节及后文对应合同。

### 0.1 RWMT 参照的精确范围

RWMT 提供了 command scheduling 与 registered sync 的成熟形状；ONI 的 session 不应把 RWMT 的
RimWorld-specific 或较弱的 persistence/reconnect 语义直接搬进来。下表固定“借什么”和“不借
什么”，避免后续把名称相似误写成语义一致。

| RWMT fixed revision `4a3be276…` | ONI target module | 保留的范式 | session/ONI 的必要差异 |
| --- | --- | --- | --- |
| `Common/ScheduledCommand.cs` 的 `type/ticks/factionId/mapId/playerId/data` 顺序编码 | `Common/Protocol/ONIScheduledCommand`、`CanonicalAuthorityEnvelope`、`AuthorityFrame` | host 对命令指定模拟 tick，命令作为可序列化值传递 | 以 typed scope/target、canonical generation、sequence、causal identity、full prefix derivation carrier 替代 RimWorld faction/map/player sentinel；frame bytes 和 commitment 必须可复算。 |
| `Common/CommandHandler.Send` 的 policy -> schedule -> append -> broadcast 集中路径 | `Host/Authority/HostAuthorityCoordinator` | 单一 host admission seam | 计划 reservation、journal append、peer outbox responsibility 和 terminal fence 同一 transaction；不在 gate 内执行网络 I/O。 |
| `Client/Syncing/Sync.cs`、`SyncMethod`、`SyncField`、`SyncDelegate` | `Common/Syncing/ProposalRegistry`、`SyncRegistry`、`SyncCommandDescriptor`、`SyncMethodDescriptor` | registry 先定义可同步行为，再让网络/执行消费 registration | ONI catalog 只接受显式、frozen typed registration；不能 assembly scan 暴露任意游戏方法，也不能用 generic reflection field/delegate write。proposal 与 execution registry 必须分开。 |
| `Common/WorldData` 的 world artifact、command lists、temporary join-point list | `Common/Persistence/CanonicalSnapshot`、`Host/Joining/CanonicalCutCoordinator`、`AuthoritativeCommandJournal` | snapshot 加后续 command history 的追赶模型 | 一个 global cut、semantic seals、session exact envelope tail、generation-scoped receipt/lease；legacy serialized frame list 不可伪装成 session lineage。 |
| server joining/loading 与 client `Rejoiner` | `Host/Joining/ISessionAdmissionPort`、`HostPeerAuthorityLeaseLedger`、`Client/Session/AuthenticatedClientSessionProjectionSlot` | session admission 与 load/rejoin 是显式状态机 | logical peer、connection generation、opaque credential lineage、snapshot anchor、finite tail target 与 Ready proof 必须由 typed values 表达；不能退化为 transient player id 或重新 load 后的默认 session。 |

RWMT 并未提供 canonical session envelope、content-bound semantic receipt/hash、generation-scoped
credential verifier、ONI native world replacement lifecycle、deterministic RNG persistence，或
proposal/execution registry 分离。这些是 ONI 自己的类设计约束，不应标为“RWMT 已实现”。

### 0.2 唯一 construction graph

`Integration/Bootstrap/ProductionProcessTopology` 是唯一 process-composition deep module。
`MultiplayerMod.OnLoad` 只调用一次
`ProductionProcessTopology.CreateConfiguration(exactHarmony)`，随后执行
`MultiplayerRuntimeBootstrap.Configure(configuration) -> Install()`。没有公开 leaf bag、
`IProductionProcessTopology`、兼容 overload 或第二个 composition root。configuration 持有 topology，
install/teardown 均委托给同一个 topology owner。

下图描述目标 object graph，而非当前已成功安装的 runtime。箭头表示 construction-time dependency；
authority data 与 native object 不沿箭头反向泄漏。`OnLoad` 可构造 process-long identity graph 和尚未
bind 的 slot，不能构造伪造的 epoch、snapshot、peer、tick 或 Ready value。

```mermaid
flowchart TD
  Mod["MultiplayerMod.OnLoad"] --> Topology["ProductionProcessTopology.CreateConfiguration\nexact Harmony; one shot"]
  Topology --> Identities["process identity graph\nLifecycleEventLedger -> EntityIdAllocator\n-> LifecycleRegistry -> NativeLifecycleObservationSink"]
  Identities --> LoopSlot["GenerationSimulationLoopBindingSlot\nprocess-owned; initially Detached"]
  LoopSlot --> Native["ProductionNativeRuntimeFactory\nexact Native runtime"]
  Native --> InstallNative["runtime.Install(loop slot)\nexactly once"]
  InstallNative --> BindWorld["worldSink.Bind\nruntime.FreshHostCanonicalRandom"]
  BindWorld --> Catalog["freeze runtime registration sources"]
  Catalog --> Policy["immutable FrozenBootstrapPolicy\nfingerprints, capacities and versions only"]
  Policy --> Root["root/session composition\nprocess slots remain unbound"]
  Root --> BindIngress["runtime.BindProposalIngress\nfrozen.Proposals + NativeProposalIntentSink(root.IntentPort)"]
  BindIngress --> BindPolicy["bind immutable policy"]
  BindPolicy --> Configuration["MultiplayerBootstrapConfiguration\nholds ProductionProcessTopology"]
  Configuration --> Bootstrap["MultiplayerRuntimeBootstrap.Configure -> Install"]
  Bootstrap --> Install["topology.Install\nNative/Harmony + persistent root"]
  Topology --> Assembly["GenerationAssemblyCoordinator\nsole generation assembly and teardown"]
  Root --> Assembly
  Assembly --> FreshStage["fresh Stage A\nCreateFreshGenesis -> GenesisSimulationAggregate"]
  FreshStage --> GenesisBind["loop slot Genesis\nexact ControlCut J1 only"]
  GenesisBind --> GenesisResult["J0 -> J1 -> J2\nFreshHostGenesisResult"]
  Assembly --> NativeLayout["target NativeLayoutManifest\nproducer-owned provenance -> sealed digest\ncurrent implementation: NO-GO"]
  NativeLayout --> ActiveGeneration
  GenesisResult --> FreshStageB["fresh Stage B\nconstruct one session control"]
  Assembly --> ClientStage["client one stage\nverified snapshot material"]
  ClientStage --> GenerationFactory["ProductionGenerationSimulationFactory\nsimulation state only"]
  FreshStageB --> ActiveGeneration["private GenerationRuntime\nsame driver + one control"]
  GenerationFactory --> ActiveGeneration
  Assembly --> ControlFactory["ProductionSessionControlFactory"]
  ActiveGeneration --> LoopSlot
```

topology 内部按固定顺序创建 exactly one process identity graph：
`ProductionLifecycleEventLedger -> EntityIdAllocator -> LifecycleRegistry ->
ProductionNativeLifecycleObservationSink`，以及 `BootstrapWorldLifecycleEventSink`、
`HostAuthoritySessionSlot`、`RuntimeRoleSlot`、`NativeMutationGate`、三种 ingress policy、revision
planner、`GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、exact Native runtime、
frozen registration catalog 和 regular codec aggregate。随后依次完成 pre-native identities、loop slot、
native runtime construction、`runtime.Install(loopSlot)` exactly once、
`worldSink.Bind(runtime.FreshHostCanonicalRandom)`、registration freeze、immutable policy、root/session
composition、`runtime.BindProposalIngress(frozen.Proposals,
NativeProposalIntentSink(root.IntentPort))`、policy bind 和 install。任何调序、重复实例或未 bind leaf
都拒绝 configuration。

`LifecycleRegistry`、`EntityIdAllocator` 和 lifecycle event ledger 保持 process-long identity，因为
native callback 持有这组 exact object。generation bind/reset 只在同一实例上 restore/reset 内容；不得
创建第二个 allocator、registry 或 callback identity map。

`FrozenBootstrapPolicy` 是 immutable facts。它只保留 build facts、frozen registry/regular-codec
fingerprint、capacities、random/scheduler/native-simulation schema/version 与 native runtime
descriptor/fingerprint。它不保留 live `IProductionNativeRuntime`、`SimulationTickBridge`、semantic
snapshot seal、random state、current tick 或任何 generic deferred-native catalog。

`ProductionGenerationSimulationFactory` 是每个 canonical generation simulation state 的唯一 creator。
它只接受 sealed fresh-host generation origin，或 verified
`CanonicalSnapshot + SnapshotGeneration`；它创建 simulation tick bridge、generation deterministic/
native state/seal 与 host/client simulation driver，并把这些对象作为一个
disposable simulation aggregate 返回。coordinator 在 terminal/reset 的最后一步 dispose 该
aggregate。factory 不创建、持有或发布 `ProductionSessionControl`。

`Integration/Bootstrap/GenerationSimulationLoopBindingSlot` 是 process-owned internal deep module。
topology 创建它一次，并把它作为 non-null `ISimulationLoopSink` 传给唯一一次
`IProductionNativeRuntime.Install`。slot 不公开 leaf、不提供 compatibility interface，也不拥有 tick state。
其状态合同固定为 `Detached / Binding / Loading / Genesis / Bound / Terminating`。`Detached` 在 runtime
已安装但尚无 session generation 时，仅对普通 single-player、no-session-active native execution 返回
`PassThrough`，且不创建 lease 或推进 authority；`Binding`、`Loading` 和 `Terminating` 一律返回 `Skip`。
`Genesis(generation, exact GenesisSimulationAggregate.Driver)` 只接受一个 exact registered global
ControlCut J1 plan 和 temporary driver，ordinary host/client tick、unarmed local call 与其他 plan 全部拒绝。
`Bound(generation, exact GenerationSimulationDriver)` 只向当前 exact driver 委托 normal
begin/complete/abort，并校验每个返回或完成 lease 的 generation 和 object reference。fresh-host promotion
只允许 `Genesis -> Bound`，保留同一 exact driver，并要求 Stage B prerequisites 完整；duplicate 或
cross-generation promotion terminal。clear 只接受 exact generation，并在 terminal release 前执行。
stale callback/lease、duplicate bind、cross-generation rebind 或 active lease 期间 clear 都 terminal。
两个 factory 都不直接 rebind raw Native adapter；所有 generation 共用 process install 的同一个 adapter。

`Integration/Runtime/GenerationAssemblyCoordinator` 由 topology 创建一次。它是
`ProductionSessionControlFactory` 和 `ProductionGenerationSimulationFactory` 的唯一 caller，也是唯一
完整 generation assembly/teardown path。fresh host 使用两个 private、non-public stage。Stage A 在 exact
`Game.OnSpawn` completion 后把 sealed `FreshHostGenesisOrigin` 交给
`ProductionGenerationSimulationFactory.CreateFreshGenesis`，只创建 `GenesisSimulationAggregate`：generation
simulation driver/state/observer/native-plan state 和 temporary genesis execution ports。它不创建或发布
`ProductionSessionControl`、host authority session、admission facts、peer lease 或 transport。coordinator
把 aggregate 绑定到 loop slot 的 `Genesis` 状态，由 `FreshHostGenesisBootstrapExecutor` 通过 temporary
control execution slot 执行 `J0 -> J1 -> J2`、capture artifact，并取得 `FreshHostGenesisResult` 与
`HostAuthoritySeed`。Stage B 只在 exact seed/snapshot-transfer 与 local authority/admission facts 齐备后
调用 control factory 构造 one control，原子绑定 root/session facts，把同一 driver 从 `Genesis` promote
到 `Bound`，install control slot，再发布 private `GenerationRuntime(driver, control)`；禁止重建或重绑
driver。client 保持 one-stage verified-material flow：create simulation、construct one control、atomic normal
bind、publish runtime。任何 Stage A/B 或 client assembly failure 都不发布 control/driver/session fact，
clear exact loop state 并 dispose unpublished aggregate。terminal/reset 先 clear loop slot，再
terminate/release control，最后 dispose driver/aggregate。

`ProductionComposition`、`ProductionCompositionInputs` 和 `ProductionCompositionInputsFactory` 的旧
四字段 flow 是待删除的 stale implementation，不属于 target contract。

`MultiplayerRuntimeBootstrap` only accepts one
immutable configuration, installs one persistent root, and tears it down. It is not a global runtime
service locator. Target production code must delete `TryGetInstalledHarmonyBridge`,
`TryGetInstalled*IngressBindings`, `TryGetInstalledNativeTargets` and equivalent lookups from
`Networking/**` or patch code. Harmony callback state is an implementation detail wholly owned by
`GameBridge/Native/NativeHarmonyBootstrap`; no patch may query a static bootstrap for an authority object.

### 0.3 class inventory and public seams

The following table is the navigation index for the later detailed sections. A row names one module, its
single public interface, its state owner, and the condition under which it refuses work. Internal helpers
can split further, but they must not create an additional production entry point.

| layer | deep module / target class | public interface that callers learn | sole mutable state | refusal condition |
| --- | --- | --- | --- | --- |
| `Common/Syncing` | `ProposalRegistry` | decode a bounded `ClientIntent` by `ProposalRegistryId`; expose frozen fingerprint | none after freeze | unknown proposal, schema/size mismatch, unfrozen catalog |
| `Common/Syncing` | `SyncRegistry` | resolve one `RegistryId` to a typed command codec, target binding and executor registration | none after freeze | unknown descriptor, scope/codec/fingerprint mismatch |
| `Common/Session` | `WorldLoadLifecycleStateMachine` | typed begin/load/callback-complete/fail/reset transitions | operation generation, phase and capability | role/generation/capability mismatch or illegal phase transition |
| `Host/Authority` | `HostAuthorityCoordinator` | `CommitProposal`、tick begin/complete/abort、cut、admission/Ready transaction orchestration | command sequence, tick schedule, journal publication transaction；不保存 peer lease 字段 | untrusted ingress, empty/invalid plan, reservation failure, append-after failure |
| `Host/Joining` | `ISessionAdmissionPort` implemented by `SessionAdmissionService` | `Admit(ClientHello, TrustedTransportIdentity)` only. The reconnect subtree was deleted, so there is no `Reconnect(ClientReconnect, ...)` seam and `ClientReconnect` is a forbidden token; a returning peer is a fresh admission that releases the superseded lease first (see [05 §5.4](05-host-authority-commit.md)). | no independent state; delegates all peer state to ledger | anything other than exact session, frozen manifest/catalog, trusted current binding and retained snapshot/journal lineage |
| `Host/Joining` | `HostPeerAuthorityLeaseLedger` | attach/release, reserve Ready, freeze remote egress, capture/restore seed | logical peer binding, credential lineage, tail cursor, receipt, Ready record, lease stage | stale binding/proof/revision, non-exact receipt, duplicate or terminal lease |
| `Host/Authority` | `HostAuthorityLifecycleBindingSlot` | `BindFreshGenesis(seed, completion)` and generation-bound `Require` | one active host lifecycle binding | any seed not derived from the exact completed host-bootstrap world-load capability |
| `Client/Session` | `AuthenticatedClientSessionProjectionSlot` | bind verified `ClientAdmission`, capture projection, invalidate/terminate | one current immutable projection and invalidation generation | non-host source, lease binding mismatch, stale generation, duplicate bind or terminal state |
| `Client/Joining` | `ClientTailReplayer` | replay authenticated buffered envelopes through an exact target commitment | receive/apply cursor and finite tail progress | page/prefix discontinuity, frame conflict, replay past `TailReplayTarget` or missing target |
| `GameBridge/Native` | `NativeHarmonyBootstrap`、`NativeSimulationLoopAdapter`、`NativeCanonicalSimulationStatePort`、`NativeLayoutProducer*`、`NativeLayoutTransition`、`ICanonicalNativeLayoutPort` | 各自通过窄 seam 安装 patch、执行 exact tick lease、capture/restore native state、收集 producer context、封存/切换 layout epoch；`ProductionNativeRuntimeFactory` 只负责创建和注入这些 adapter | `NativeHarmonyBootstrap` 只拥有 patch install；loop adapter 只拥有 active plan/lease；state port 只拥有 accumulator projection；producer session 只拥有 in-flight permit；layout transition 只拥有 sealed epoch | duplicate patch install、缺 plan、read-only `dt` seam、ABI/state mismatch、lease mismatch、nested native tick、unknown/duplicate/unannotated registration、sink permit 次序错误，或试图原地修改 sealed epoch |
| `GameBridge/Native` | `NativeWorldLoadOperationSlot` | arm/attach/record/complete one `NativeWorldLoadRequest` | one armed or active generation-bound native load operation | overlap, wrong load kind/generation, load failure, or `Game.OnSpawn` before matching load success |
| `GameBridge/Loading` | `ProductionSemanticSnapshotSealSource` | capture sorted canonical contributor seals | frozen contributor set only | missing/duplicate contributor id or empty canonical contributor state |
| `Integration/Transport` | `SessionControlIngress` + `ClientHandshakeDriver` | encode/decode session control bytes after a trusted transport identity exists | handshake state, never peer authority state | P12 control, wrong discriminant/state/source or invalid admission projection |
| `Integration/Transport` | `ProductionSessionControlFactory` + `SessionControlSlot` | coordinator constructs one control and publishes it only in the complete generation bind transaction | generation-owned lifecycle, activation, client activation, host admission slot and exact issuer | non-coordinator caller、partial install、generation mismatch、lifecycle rebind、transport-family switch in place |
| `Integration/Bootstrap` | `GenerationSimulationLoopBindingSlot` | process-installed `ISimulationLoopSink`；Detached/Binding/Loading/Genesis/Bound/Terminating exact state machine | phase、generation/driver reference、active lease reference；无 tick state | non-ControlCut genesis call、stale lease、duplicate/cross-generation bind/promotion、wrong-generation clear、active-lease clear |
| `Integration/Bootstrap` | `ProductionProcessTopology` | `CreateConfiguration(exact Harmony)` once；持有 topology 并委托 install/teardown | process identity graph、root wiring、loop slot、generation assembly coordinator、world-load dispatch quarantine | duplicate create/install、incomplete exact graph、empty catalog/policy、generation state at process construction |
| `Integration/Runtime` | `ProductionGenerationSimulationFactory` | `CreateFreshGenesis` 创建 Stage A simulation aggregate；verified client material 创建 normal simulation aggregate | tick/random/native-plan/deterministic/native state、temporary genesis ports、role driver | control/session creation、OnLoad/GameClock tick origin、unverified snapshot、跨 generation reuse |
| `Integration/Runtime` | `GenerationAssemblyCoordinator` | fresh-host Stage A/Stage B 或 client one-stage assembly；terminal/reset exact teardown | private staged `GenesisSimulationAggregate` 或 `GenerationRuntime(driver, control)` | partial publication、driver recreation、duplicate/cross-generation promotion、slot/control mismatch、teardown order violation |

### 0.4 lifetime partition

| lifetime | created by | types that may live here | types forbidden here |
| --- | --- | --- | --- |
| process/mod lifetime | `MultiplayerMod.OnLoad` through `ProductionProcessTopology` | build facts、immutable policy/codecs/catalogs、exact native runtime、lifecycle event ledger、`EntityIdAllocator`、`LifecycleRegistry`、native lifecycle sink、mutation gate、world/host/role slots、`GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、session control factory | generation tick/random/native-plan/native state、active session control、snapshot、peer lease、host seed、client admission、receipt、Ready proof |
| one native world-load operation | typed host/client load owner plus `NativeWorldLoadOperationSlot` | `WorldLoadCapability`, `WorldLoadOperationGeneration`, attachment, load result and completion token | transport role inference, raw UI boolean, static reload flag, arbitrary packet bypass |
| one canonical generation | `GenerationAssemblyCoordinator` from sealed fresh-host or verified client material | fresh Stage A private `GenesisSimulationAggregate`，随后 Stage B private `GenerationRuntime`；client 直接形成 runtime；one control、same exact driver、transport lifecycle/activation、issuer、authority/journal、tick/RNG/native-step state、sealed native layout manifest、snapshot lineage；peer lease 由 host ledger 按 generation 绑定 | pre-J2 control/session publication、driver recreation、partial publication、第二 lifecycle registry、in-place transport-family change、GameClock/local delta tick origin、unsealed native layout |
| one logical peer lease | `HostPeerAuthorityLeaseLedger`，由 `ISessionAdmissionPort` 在 `AuthorityTransactionGate` 内调用 | logical peer id, binding/revision, credential lineage, tail/receipt, Ready handoff record；`CaptureOrRestoreSeed` 是唯一 durable snapshot seam | public reconnect token, `bool Live` mirror, transport-local player id as authority identity；assembly coordinator、admission port 和 runtime ports 不得保存写副本 |
| one real native tick | generation driver through `NativeSimulationLoopAdapter` | immutable `CanonicalNativeStepPlan`、`SimulationTickLease`、command execution context、local hash frontier | unplanned local native call、receive-time native execution、nested lease、caller-supplied completion、fixed/default delta 或 global RNG fallback |

The lifetime table rules out a common shallow design: an `OnLoad` factory must not create a fake
`HostAuthoritySeed` or `ClientSessionStart` merely to satisfy a constructor. Slots are real dependencies
whose session value remains unbound until the corresponding exact event has happened.

### 0.5 class-design decisions that block legacy coupling

- A proposal crosses only `IIntentPort`; a scheduled command crosses only a frozen `SyncRegistration`.
  `IPacket`, `PacketHandler.CurrentContext`, `ProtocolVerified`, a Unity receiver, and an arbitrary
  `MethodInfo` cannot appear in either value.
- A Native/Harmony patch produces either an untrusted `ClientIntent`, a raw
  `HostNativeObservationCapture`, or executes under a `HarmonyExecutionPermit`. It never constructs a
  `HostNativeObservation`, allocates identity/RNG, appends a journal frame, changes a peer lease, or
  sends authority bytes.
- A client admission establishes only `Loading`. `ReadyReserved` and `Live` are reachable only after
  the snapshot anchor, finite tail through `TailReplayTarget`, semantic receipt and Ready transaction.
- Persistence captures only committed state. `HostPeerAuthorityLeaseSeed` belongs to the host persistence
  section; client snapshots never contain credential verifier/lineage or host ownership. Pending plan
  reservation is unpersistable before journal append.
- `DebugTools/**` is an adapter above `IIntentPort` and `IReadOnlyQueryPort`. When runtime is unavailable,
  these typed ports may return `runtime_unavailable`; they cannot start a host/client session. There is no production `AgentBridge`
  type, string, assembly metadata, debug patch or retained debug artifact in the Release/Workshop path.

### 0.6 design-change ledger：source facts、target contract 与 required wiring

This is a static source-to-design reconciliation ledger. It records implementation obligations and known
incompatible shapes. It is not execution evidence and does not assert that the current tree compiles or
reaches any runtime state.

| topic | static source fact | frozen class decision | later implementation condition |
| --- | --- | --- | --- |
| root construction | 当前 `ProductionComposition` 的 component、codec 和 constructor shape 已互相错配；`ProductionCompositionInputs`/InputsFactory 仍表达旧四字段 flow。`MultiplayerMod.OnLoad` 已调用 exact `ProductionProcessTopology.CreateConfiguration(harmony)`，但该 root surface 在 concrete native layout manifest/provider composition 未被证明时刻意 terminal，未创建 configuration graph。 | `ProductionProcessTopology` 是唯一 process composition module。`OnLoad` 只有 `CreateConfiguration(exact Harmony) -> Configure -> Install`；configuration 持有 topology 并委托 install/teardown。没有 public leaf bag、interface、compatibility overload 或第二 construction root。 | 删除/替换 `ProductionComposition*` 旧 flow。缺一项 exact process identity、native runtime、frozen catalog/codec/policy、slot 或 ingress bind 都是 `NO-GO`。 |
| process identity graph | 当前 lifecycle allocator/registry、native observation、world lifecycle 和 role/session slot 尚未由一个 production owner 证明为同一 object graph。 | topology 恰好创建一次 `ProductionLifecycleEventLedger -> EntityIdAllocator -> LifecycleRegistry -> ProductionNativeLifecycleObservationSink`，并创建 world sink、host session slot、role slot、mutation gate、三种 ingress policy 与 revision planner。native callback 持有这组 process-long identity。 | generation reset/restore 只能修改同一 allocator/registry 的内容。第二 allocator、registry、observation sink 或 callback identity map 拒绝安装。 |
| native loop binding | `GenerationSimulationLoopBindingSlot` source type 已存在；但 `ProductionProcessTopology.CreateConfiguration(Harmony)` 在 concrete native layout manifest/provider composition 未被证明时刻意 terminal，因此没有可实际由 production root compose/install 的 process-owned non-null sink，也没有 runtime acceptance。 | topology 创建 one internal `GenerationSimulationLoopBindingSlot`，并执行一次 `runtime.Install(loopSlot)`。Detached 仅 ordinary no-session PassThrough；Binding/Loading/Terminating Skip；Genesis 仅 exact ControlCut J1；Bound 委托 normal exact driver。 | slot 不拥有 tick state、不公开 leaf/interface。stale lease/callback、duplicate/cross-generation bind/promotion、wrong clear 或 active-lease clear 均 terminal；factory 不 rebind adapter。 |
| immutable bootstrap policy | 当前 `FrozenBootstrapPolicy` source shape 仍持有 live native runtime、tick bridge 和 generic deferred-native state。 | policy 只保留 build、registry/codec、capacity、scheduler/random/native-simulation schema/version 与 native runtime descriptor/fingerprint。 | live runtime、tick bridge、generic deferred-native state、semantic seal、random state 或 current tick 出现在 policy 中即拒绝 freeze。 |
| generation simulation ownership | `ProductionGenerationSimulationFactory` source type 已存在；但 production root provider 尚未证明将 sealed origin/verified snapshot、observer/bridge/driver 与 native layout/state provider 组成一个可达 graph。tick origin 与 tail catch-up 的端到端调用链仍未闭合。 | `ProductionGenerationSimulationFactory` 是每 generation simulation state 的唯一 creator；fresh host 输入为 sealed origin，client 输入为 verified `CanonicalSnapshot + SnapshotGeneration`。 | factory 返回 disposable simulation aggregate；coordinator 在 teardown 最后 dispose。factory 不创建 control。OnLoad/GameClock tick、default state、复用上一 generation driver 均拒绝。 |
| generation assembly ownership | `GenerationAssemblyCoordinator` source type 已存在；但没有已证明的 production root provider/end-to-end composition 把 fresh genesis simulation 与 post-J2 session session 实际闭合。 | topology 持有 one `GenerationAssemblyCoordinator`；它是两个 factory 的唯一 caller。fresh Stage A 私有持有 `GenesisSimulationAggregate`，Stage B 以同一 driver 构造并发布 `GenerationRuntime`；client one-stage。 | pre-J2 control/session fact、driver recreation 或 partial publication 拒绝；failure 清 loop/dispose unpublished aggregate；terminal teardown 顺序不变。 |
| native simulation ABI / layout | ABI review 确认 `Game.Update()` 用 local `Time.deltaTime` 调 private `Game.SimEveryTick(float)`；后者修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次调用执行 0/N 个 1/60 substep，每 12 subtick 执行 200ms work，且这些字段不持久化。scheduler registration 实际有 ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> -> ManifestEntry<T>` 与 batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>` 两条路径；state registration 是 `InternalUpdate -> AddBucket`。`Game.OnSpawn` 的两个 stock batch 绕过 `UpdaterManager<T>.Add`。两个 `AddBucket` 都只属于受保护 sink。 | `TickStartFrame`/`SimulationTickLease` 携带 host-authored versioned `CanonicalNativeStepPlan`。target catalog 拦截 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>` 和 closed state `InternalUpdate`，以 `NativeLayoutProducerContext` 把 producer-local facts 带到 `ManifestEntry` slot emitter 或两级 sink guard；target-only `NativeLayoutTransition` 才能在 global cut 前打开 successor layout epoch。snapshot/hash 还包含 current plan、epoch manifest seal 与 ordered bucket cursor state。 | 这是 static design hard gate，尚无 runtime-proven implementation。external direct public `StateMachineUpdater.AddBucket`/`BucketGroup.AddBucket`、unknown batch/state specialization、render rate、rate/UI mismatch、duplicate/unannotated registration，或原地改变 sealed epoch一律 fail closed。禁止 fixed/zero delta、GameClock conversion、local `Time.deltaTime` authority、旧 read-only prefix seam 和 replay-only-without-native execution。 |
| session control lifetime | Source has a factory-like `ProductionSessionFactory` and one-shot activation, but no production caller closes the graph; stop does not make that object safely restartable. | `ProductionSessionControlFactory` creates one complete control per generation only when called by `GenerationAssemblyCoordinator`; process-lifetime `SessionControlSlot` publishes it only in the coordinator's complete bind transaction. | Coordinator clears loop binding first, then terminates/releases control, then disposes simulation. The next generation gets a new control; lifecycle restart/rebind and in-place transport-family switching are forbidden. |
| Native runtime ownership | `ProductionNativeRuntimeFactory` exists as the intended Native bundle creator, while current `ProductionComposition` still follows stale `BootstrapCatalogs`/old component shapes. | `GameBridge/Composition/ProductionNativeRuntimeFactory` is the sole creator of `NativeProductionBoundary`, exact target catalog, native target port, Native module registrations and Harmony install inputs. `BootstrapCatalogs` is stale/deleted and has no target role. | A second boundary, catalog, lifecycle registry, native handle port or Harmony registration set is a construction failure. Atomic composition rewrite is required before compile/runtime acceptance. |
| fresh genesis material | source 已有 typed origin facts/allocation、`ProductionGenerationSimulationFactory`、Genesis loop-stage surface、`CanonicalNativeStepPlan` 与 J0/J1/J2 校验形状；但 production root provider 尚未证明将它们与 native layout/state provider 组成可执行的 fresh-genesis composition。 | exact native completion 后封存 origin。Stage A `CreateFreshGenesis` 只建 simulation aggregate并绑定 Genesis；序列只能是 `J0 root -> J1 TickStart[exactly one registered global ControlCut] -> J2 TickCompletion`。Stage B 才创建 control/session。 | J1=CutAnchor，J2 prior/required-prefix=J1，J2 hash 是 post-genesis/post-native cut state；artifact 与 Stage B seed 绑定该 hash。`PreCutStateHash` 只证明 sealed Stage-A baseline，不与 J2 hash 相等。head=J2，exclusive tail=[J2]；pre-J2 control/admission/transport publication、独立 ControlCut frame、driver recreation 均拒绝。 |
| host admission identity | Admission and authority runtime are not yet proven to share one generation issuer; reconnect verification and snapshot-transfer identity are not closed by composition. | One exact issuer instance is injected into `SessionAdmissionPorts` and production authority runtime ports. Reconnect carries `PriorLease + Replacement`; the issuer independently verifies prior proof/lineage/revision/binding/tail/receipt. `HostPeerAuthorityLeaseLedger` owns verifier uniqueness across nonterminal persisted leases. | Admission facts bind the exact snapshot-transfer identity created by one verifier. Any duplicate verifier, issuer copy or equality-to-CUT shortcut rejects the generation. |
| transport/client activation | Current Steam lobby callbacks call `TryStartHost`/`TryStartClient`; current activation is one-shot but not tied to one termination owner. | `WirePayload` is exactly `{SessionControl, Authority, ClientIntent, Ready}` and only the lifecycle sends it. Client request contains external `ClientHello` XOR `ClientReconnect` plus explicit native config. Host config exists only after host root bind. Steam callbacks publish typed lobby facts only. | `TryPump: Unbound/Pumped/Faulted`; fault terminalizes dispatch, stops, clears carriers and invokes one bind-once `ISessionTerminationPort`. Prebind termination fails closed; no tick or retry follows fault. |
| host tick topology | `HostSimulationLoop` requires the host tick authority and hold gate; current root/plane code has incompatible constructor shapes and an intermediate host slot that does not own the complete tick contract. | `HostAuthorityCoordinator` is the one object implementing both `IHostSimulationTickAuthority` and `IHostTickHoldGate` for an epoch. `HostAuthorityLifecycleBindingSlot` publishes that coordinator only after fresh genesis. `PersistentSimulationLoop` receives both interfaces from the same bound coordinator. | No adapter may invent a second scheduler/hold gate or accept caller-supplied tick state. Signature mismatch is a design violation, not a reason for a compatibility overload. |
| static bootstrap and old patch routing | `Networking/**` and patch submission classes still query `MultiplayerRuntimeBootstrap.TryGetInstalled*`；`NativeHarmonyBootstrap` 直接引用 `Patches/GamePatches`。 | 删除 production static lookup。exact Harmony patch、callback state 和 raw ingress binding 只在 `GameBridge/Native/**`，由 topology install 注入。 | generation factory、lifecycle bridge 和 session ingress 不读取 `Networking.MultiplayerSession`、`ProtocolVerified`、legacy role、packet context 或 P12 connection。 |
| peer authority persistence | `ProductionAuthorityRuntimePorts` still has peer/token/live ownership state while `HostPeerAuthorityLeaseLedger` also owns leases and accepted commitments. | `HostPeerAuthorityLeaseLedger` is the sole writable peer aggregate. `ProductionAuthorityRuntimePorts` is restricted to trusted transport currentness, immutable egress adapter and read-only projection. | Delete/migrate `ProductionAuthorityPeerLease`, plaintext reconnect token, peer dictionary and `bool LiveOwnershipCommitted`; no write mirror survives in Integration. |
| finite tail propagation | `ClientAdmission`、projection、session start 和 replayer 已携带 `InitialPrefix`/`TailReplayTarget`；此前 `PrepareReady` 仍从 cursor、simulator 和 target 分散取值，缺少一个可审计的最终收敛值。 | The immutable chain is mandatory: `ClientAdmission -> AuthenticatedClientSessionProjection -> ClientSessionStart -> ClientTailReplayer -> TailReplayCheckpoint -> ClientPreparedProof`. Each value retains the exact `InitialPrefix` and `TailReplayTarget`; the replayer accepts a page only when its end is no later than the target and reaches Ready only at exact equality. `PrepareReady` consumes only the final checkpoint. | Host reads and freezes target under the same authority transaction that attaches/rebinds the Loading lease. Ordinary canonical envelopes carry tail frames; no tail frame batch belongs in admission. A checkpoint with a non-exact target, mixed generation, or non-final status cannot produce a Ready proof. |
| artifact、capacity 与 generation terminology | session materialization 需要 typed `CanonicalSnapshot`，wire/admission 使用 `SnapshotManifestIdentity`；旧文档仍多处用泛称 generation。 | artifact lifecycle 与 host/client readers 保持分离；`CanonicalEpochGeneration` 只属于 journal/cut/prefix anchor，`SnapshotGeneration` 只属于 transfer/load。`SnapshotManifestIdentity` 同时绑定两个 typed 字段。 | 两域不得 compare、derive、convert 或经 raw `long` 赋值。native artifact identity 从 prefix anchor 的 canonical generation 派生；load/restore 原样转发 exact SnapshotGeneration。 |
| entity admission failure | `EntityCreationMaterialization` has an unbound-admission rollback path. Once a native object becomes observable, native mutation cannot be treated as reversible allocation work. | `EntityIdentityReservation` rolls back only before journal publication. `LifecycleRegistry.Admit` may be undone only before native materialization becomes observable. Any materializer/bind failure after a native side effect poisons the generation and records a terminal reason. | `NetworkIdentity` is only a native view. Old callers of removed `EnsurePersistentPrefabIdentity`, `RegisterIdentity`, `IsUnavailableForBinding`, `ShouldResolveBehaviourIdentity` and similar APIs must be migrated to the lifecycle module or removed; no legacy helper resurrection. |
| unregistered domains | The typed immigration pieces live in `GameBridge/Social` (`ImmigrationContracts`, `ImmigrationExecutionCatalog`, `ImmigrationPlanning`) and `GameBridge/Native/Social` (`NativeImmigrationNativePort`); nothing wires them into a production command module. `SocialProductionCommandModule`, `ImmigrationOfferLedger` and the `NativeImmigrationOfferObservationPort` / `NativeImmigrationDeliveryMaterializer` pair named in the target column do not exist in the tree. The legacy UI patch path remains. | `ImmigrationModule` stays absent from the frozen production catalog until a real host offer snapshot producer, exact revision source, planner, materializer and legacy authority-path removal are all present. Any deferred native delivery must first prove a named Native domain's recoverable/hashable state. Its selection policy is `AnyReadyPeer`; native spawn/incubation commits remain `HostOnly`. | A preview, UI container, legacy packet or local reshuffle result cannot become an offer source. |
| Release physical stage | Source-root exclusion and early manifest checks do not prove final artifacts. Current dev-copy behavior can copy a PDB after earlier audit points. | `ReleaseArtifactAudit` owns the frozen candidate DLL/stage proof after ILRepack and after every copy into the dev or Workshop stage. It rejects Debug root/type/string/resource metadata, AgentBridge markers, PDBs and unallowlisted files, and binds the result to candidate and staged DLL SHA-256. | Source exclusion, an MSBuild item audit or a clean source scan alone cannot mark Release/Workshop as acceptable. |

construction seam 只有一个小入口；leaf graph 不公开。session control factory 由 process topology 持有，
每个 factory result 仍是 generation-owned。任何 caller 都不能传 optional/default leaf。

```csharp
public sealed class ProductionProcessTopology
{
    public static MultiplayerBootstrapConfiguration CreateConfiguration(
        Harmony exactHarmony);
}

public sealed class ProductionSessionControlFactory
{
    public ProductionSessionControl Create(
        CanonicalGenerationInputs generation);
}

public sealed class SessionControlSlot
{
    public void InstallForGeneration(ProductionSessionControl control);
    // only GenerationAssemblyCoordinator publishes and releases this slot
}

public interface ISessionTerminationPort
{
    void TerminateSession();
}

public sealed class SessionTerminationSlot
{
    public void Bind(ISessionTerminationPort target); // exactly once for bridge wiring
    public void TerminateSession();
}
```

`ProductionSessionControl` 被 generation slot 消费一次，不是 process-lifetime mutable registry 或
restartable adapter。`HostAuthorityLifecycleBindingSlot`、`AuthenticatedClientSessionProjectionSlot` 与
`NativeWorldLoadOperationSlot` 由 topology 内部创建并保持 unbound，直到 matching typed lifecycle event。
这里没有 `IProductionProcessTopology`；configuration 也不暴露 topology leaf。

### 0.7 outcome ownership and terminal propagation

Different layers have different local results. They must preserve their failure reason at the next layer rather
than compress it to `false`, a generic exception, a log line, or a stale success state. `CommandRejection` is
for untrusted proposal validation; it is not a replacement for session, load, native or Release outcomes.

| seam | structured outcome owner | non-terminal rejection | mandatory terminal/quarantine behavior |
| --- | --- | --- | --- |
| proposal ingress | `IIntentPort` / `AuthorityCommitOutcome` | unsupported proposal, policy/scope/schema failure; no allocation, journal or native effect | post-publication reservation failure, journal conflict or causal-byte conflict invokes `AuthorityTerminalFence` |
| session control ingress | `SessionControlIngress` with a typed `SessionFailure` detail | wrong discriminant before session mutation or an unavailable local transport | source/binding/generation/manifest/admission conflict terminates handshake and invalidates the client projection |
| snapshot/load/tail | `WorldLoadTransitionResult`, client step result and `ClientTailReplayResult` | unavailable loading data remains quarantined | wrong capability/generation, snapshot-anchor mismatch, target overrun, frame conflict or semantic mismatch fail-closes `WorldLoadDispatchGate` and generation |
| native materialization | `NativeMaterializationOutcome` owned by GameBridge execution | exact pre-native validation failure leaves lifecycle/journal state unchanged | a post-native binding discrepancy, unexpected callback or unprovable restore binding poisons the generation; it never performs heuristic repair |
| host peer/Ready | ledger reservation and `ReadyCommitOutcome` | stale proof/receipt/binding does not alter the Loading lease | partial Ready/rebind publication preserves no old callback right and terminalizes the affected generation/lease as defined by the authority transaction |
| Release/Workshop | `ReleaseArtifactAudit` result bound to candidate manifest | candidate is rejected before staging/publication | forbidden bytes/metadata/PDB or hash/tree mismatch invalidates the candidate; no deploy or Workshop upload follows |

The cross-layer result values are finite and value-only. They carry a stable failure code and a safe detail id;
they never serialize a reconnect proof, raw transport identity, native object, unbounded exception text or
packet bytes.

```csharp
public sealed class SessionControlResult
{
    public SessionControlIngressStatus Status { get; }
    public SessionFailure Failure { get; }
}

public sealed class SessionFailure
{
    public SessionFailureCode Code { get; }
    public string DetailId { get; }
}

public sealed class NativeMaterializationOutcome
{
    public NativeMaterializationDisposition Disposition { get; }
    public NativeMaterializationFailureCode Failure { get; }
}
```

The public typed CLI/query surface reads these outcomes through `IReadOnlyQueryPort`. It may present the
stable failure code and current generation/lease/replay status. It does not infer success from a submit return,
packet log or transport callback.

### 0.8 本文交付物与实现判定

本文的类设计交付物按四层固定，后续实现按同一顺序展开：

| 设计层 | 唯一 owner | 调用方获得的 seam | 当前判定 |
| --- | --- | --- | --- |
| Common protocol/sync | `ONIScheduledCommand`、`CanonicalAuthorityEnvelope`、`ProposalRegistry`、`SyncRegistry` | 有界 DTO 编解码、冻结 registry fingerprint、typed target/codec/executor registration | 设计已冻结；静态源码和契约已部分落地 |
| Host authority/joining | `HostAuthorityCoordinator`、`AuthoritativeCommandJournal`、`HostPeerAuthorityLeaseLedger`、`ISessionAdmissionPort` | proposal admission、tick/cut、journal publication、Ready/reconnect lease transition | 设计已冻结；完整 production owner graph 尚未闭合 |
| Client session/syncing | `AuthenticatedClientSessionProjectionSlot`、`ClientTailReplayer`、`ClientAppliedCheckpointCoordinator`、`ClientRestorePlanExecutor` | verified snapshot、bounded tail、applied checkpoint、restore/reconnect execution | 设计已冻结；native-world rebind carrier 和 runtime catch-up 仍缺证据 |
| GameBridge/Native + Integration | `NativeHarmonyBootstrap`、`NativeLayoutProducerIngress`、`GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、`ProductionProcessTopology` | exact Harmony/native ingress、generation assembly、process install/teardown | 设计已冻结；Native producer manifest 与 provider composition 保持 fail-closed |

跨层调用顺序只允许沿下面的方向前进：

```text
typed proposal / native observation capture
  -> frozen registry or Host authority planner
  -> one scheduled command / tick plan
  -> canonical journal append and prefix commitment
  -> host/client receive buffer
  -> exact tick execution and native materialization
  -> applied receipt / semantic state hash
  -> snapshot + exclusive tail / Ready proof
```

持久化、重连和 Release 复用同一组 owner：

- 持久化只保存 committed journal/snapshot、semantic seals、RNG/native accumulator、lifecycle entries、
  peer lease seed 和 applied checkpoint；pending reservation、live native object、transport callback 和
  Debug mailbox 不进入 artifact。
- 重连先校验 logical peer、connection generation、credential lineage、snapshot anchor、tail target、
  registry fingerprints 和 applied receipt，再进入 world-load、tail replay、native restore 与 Ready；
  任何 native-world carrier 缺失都返回 typed terminal，不生成默认对象。
- Release/Workshop 只接受冻结 candidate 的最终 DLL、metadata、资源和精确文件树；源码过滤、契约测试、
  fixture audit 和默认 Headless 结果不能替代最终字节审计、双机 hash、Release UI 或 Workshop 检查。

当前可以声明的范围是“类设计与部分源码 seam 已冻结”。`ProductionGenerationProviderComposer` 的
真实 owner 构造、native layout producer runtime、完整 command/tick lockstep、snapshot/tail runtime
追赶、Reconnect native-world rebind、双机 LAN/Steam、完整存档、Release UI 和 Workshop 仍维持
`NO-GO / 未验证`。后续任何新增类、公开方法、wire 字段或 owner 迁移，都先更新本节和对应详细合同，
再进入单批 production/test 实现。

### 0.9 多 owner 风险的固定解法

下面四组职责各自只有一个写 owner；其他类只能调用窄 seam，不能保存镜像状态：

| 主题 | 写 owner | 允许的调用顺序 | 明确禁止 |
| --- | --- | --- | --- |
| Host Ready 与 peer lease | `HostAuthorityCoordinator` 负责 authority transaction 的线性化和 terminal fence；`HostPeerAuthorityLeaseLedger` 负责 lease、Ready record、tail cursor、receipt 的可变状态 | `ISessionAdmissionPort -> HostAuthorityCoordinator -> HostPeerAuthorityLeaseLedger.Reserve/Commit -> AuthorityOutboxCommitter -> ReadyCommitOutcome`；append 后的 reservation/outbox 失败回到 coordinator 的 terminal fence | admission port、assembly coordinator、`ProductionAuthorityRuntimePorts` 保存 peer/Ready 写副本；ledger 自己做网络 I/O 或另起 journal append |
| peer lease 持久化 | `HostPeerAuthorityLeaseLedger` 是唯一 durable owner；`HostAuthorityReplaySeed` 是它的 capture/restore value | generation bind 时 ledger 从 seed 恢复；Reconnect 在同一 ledger 上 CAS 替换 binding；Release 由 coordinator 先冻结 egress，再让 ledger capture terminal seed | generation assembly coordinator 创建第二份 lease；transport id、plain token、`bool Live` 或客户端 checkpoint 充当 lease seed |
| generation teardown | `GenerationAssemblyCoordinator` 是唯一外部 teardown caller；`GenerationControl` 只拥有本代内部 pump/dispatch/native stop；`SessionControlSlot` 只保存 exact published reference | `coordinator -> GenerationSimulationLoopBindingSlot.ClearExact -> GenerationControl.Terminate/Release -> SessionTransportLifecycle.TryStop -> SessionControlSlot.ClearExact -> dispose driver/aggregate` | caller 直接调用 `ClearExact`、重复 `Release`、先清 slot 再 stop、把 control 变成可 restartable singleton |
| Native 子 owner | `ProductionNativeRuntimeFactory` 只创建 adapter；`NativeHarmonyBootstrap` 只安装/卸载 exact patch；`NativeSimulationLoopAdapter` 只执行 active step lease；`NativeCanonicalSimulationStatePort` 只 capture/restore accumulator；`NativeLayoutProductionSession`/`NativeLayoutTransition` 只封存和切换 layout epoch；`NativeWorldLoadOperationSlot` 只管理 world-load operation | topology 创建并注入这些对象；loop slot 把 generation lease 转给 simulation adapter；layout transition 只在 global cut 前被 coordinator 调用；world-load slot 只接受 typed load request/completion | runtime factory 直接执行 tick、Harmony callback 直接写 authority、layout session 直接改 sealed epoch、world-load slot 创建 Ready/peer/journal 状态 |

Reconnect 的类设计保持显式 terminal：`AuthenticatedClientSessionProjectionSlot` 只验证 admission，
`ClientRestorePlanExecutor` 只选择并校验 restore plan，`ClientAppliedCheckpointCoordinator` 只拥有
checkpoint apply/Release。只有未来提供 concrete `IClientNativeWorldRebindProof`、native carrier 和
production caller 后，才允许由 `ClientSessionRuntime` 按
`RestoreExact -> same generation driver -> bounded tail -> semantic receipt -> Ready` 驱动；在此之前
任何 cold-load、legacy packet 或默认 native object 都不属于实现路径。

文档中三个“Release”词保持分域：`ClientSessionRuntime.ReleaseCheckpoint` 释放 durable checkpoint，
`GenerationAssemblyCoordinator` 驱动 generation/control teardown，`ReleaseArtifactAudit` 审计候选
产物和 Workshop stage。`ProductionProcessTopology` 只负责按上述顺序调用这些 owner，不接管它们的内部
状态，也不把一个 Release 结果推断成另一个 Release 结果。

`ReleaseArtifactAudit` 是目标设计中的 artifact deep module。当前源码入口仍命名为
`HeadlessTests/ReleaseAssemblyAudit.cs`，它提供的是 CLI/fixture 审计实现；当前 source token 不足以证明
目标 artifact orchestrator 已经存在。后续迁移必须明确它与 `ReleaseAssemblyAudit` 的职责关系、冻结
candidate/stage 的调用者和最终 SHA-256 绑定，不能因 fixture 或 assembly CLI 通过就宣称 Release/Workshop
已验收。
