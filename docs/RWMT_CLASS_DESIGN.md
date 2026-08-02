# ONI Together RWMT 对齐类设计

**状态：设计基线；源码实施 `PARTIAL / NO-GO`。**

本文是 ONI Together 下一次同步改造的类、目录、依赖和不变量合同。它以
[RWMT `ScheduledCommand`](https://raw.githubusercontent.com/rwmt/Multiplayer/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Common/ScheduledCommand.cs)
与 [RWMT `Sync`](https://raw.githubusercontent.com/rwmt/Multiplayer/4a3be276bbf90cc597abfa5b299935ca8eeeb285/Source/Client/Syncing/Sync.cs)
的固定 revision `4a3be276bbf90cc597abfa5b299935ca8eeeb285` 为参照；它保留
RWMT 的“提案、排程、同一命令流、global cut、快照加尾日志”模型，不转移
RimWorld 的 faction、map、UI 或序列化假设。

本文覆盖 `Multiplayer/**` 的目标类和旧 `Networking/**` 的迁移入口。第 0–12 节和每个
后续“类设计冻结”小节是先于实现的 class contract；18.x 的“实现与验证记录”只记录已发生的
源码批次和证据，不把当前共享工作树的半成品倒推成目标设计。目标设计优先于同名或相近
的现有类；不符合合同的类要重构或删除，不能用 adapter 把旧 packet/timeline 语义留在
新 authority plane。

`RWMT_ONI_MULTIPLAYER_ARCHITECTURE.md` 保留系统级目标，
`RWMT_CANONICAL_JOINPOINT_DESIGN.md` 保留 cut/reload/replay/Ready 合同。本文固定
它们在代码中的唯一所有者、公开接口和禁止跨越的 seam。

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

RWMT 提供了 command scheduling 与 registered sync 的成熟形状；ONI 的 P13 不应把 RWMT 的
RimWorld-specific 或较弱的 persistence/reconnect 语义直接搬进来。下表固定“借什么”和“不借
什么”，避免后续把名称相似误写成语义一致。

| RWMT fixed revision `4a3be276…` | ONI target module | 保留的范式 | P13/ONI 的必要差异 |
| --- | --- | --- | --- |
| `Common/ScheduledCommand.cs` 的 `type/ticks/factionId/mapId/playerId/data` 顺序编码 | `Common/Protocol/ONIScheduledCommand`、`CanonicalAuthorityEnvelope`、`AuthorityFrame` | host 对命令指定模拟 tick，命令作为可序列化值传递 | 以 typed scope/target、canonical generation、sequence、causal identity、full prefix derivation carrier 替代 RimWorld faction/map/player sentinel；frame bytes 和 commitment 必须可复算。 |
| `Common/CommandHandler.Send` 的 policy -> schedule -> append -> broadcast 集中路径 | `Host/Authority/HostAuthorityCoordinator` | 单一 host admission seam | 计划 reservation、journal append、peer outbox responsibility 和 terminal fence 同一 transaction；不在 gate 内执行网络 I/O。 |
| `Client/Syncing/Sync.cs`、`SyncMethod`、`SyncField`、`SyncDelegate` | `Common/Syncing/ProposalRegistry`、`SyncRegistry`、`SyncCommandDescriptor`、`SyncMethodDescriptor` | registry 先定义可同步行为，再让网络/执行消费 registration | ONI catalog 只接受显式、frozen typed registration；不能 assembly scan 暴露任意游戏方法，也不能用 generic reflection field/delegate write。proposal 与 execution registry 必须分开。 |
| `Common/WorldData` 的 world artifact、command lists、temporary join-point list | `Common/Persistence/CanonicalSnapshot`、`Host/Joining/CanonicalCutCoordinator`、`AuthoritativeCommandJournal` | snapshot 加后续 command history 的追赶模型 | 一个 global cut、semantic seals、P13 exact envelope tail、generation-scoped receipt/lease；legacy serialized frame list 不可伪装成 P13 lineage。 |
| server joining/loading 与 client `Rejoiner` | `Host/Joining/IP13SessionAdmissionPort`、`HostPeerAuthorityLeaseLedger`、`Client/Session/AuthenticatedClientSessionProjectionSlot` | session admission 与 load/rejoin 是显式状态机 | logical peer、connection generation、opaque credential lineage、snapshot anchor、finite tail target 与 Ready proof 必须由 typed values 表达；不能退化为 transient player id 或重新 load 后的默认 session。 |

RWMT 并未提供 canonical P13 envelope、content-bound semantic receipt/hash、generation-scoped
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
  LoopSlot --> Native["ProductionNativeRuntimeFactory\nexact U59 runtime"]
  Native --> InstallNative["runtime.Install(loop slot)\nexactly once"]
  InstallNative --> BindWorld["worldSink.Bind\nruntime.FreshHostCanonicalRandom"]
  BindWorld --> Catalog["freeze runtime registration sources"]
  Catalog --> Policy["immutable P13FrozenBootstrapPolicy\nfingerprints, capacities and versions only"]
  Policy --> Root["root/session composition\nprocess slots remain unbound"]
  Root --> BindIngress["runtime.BindProposalIngress\nfrozen.Proposals + NativeProposalIntentSink(root.IntentPort)"]
  BindIngress --> BindPolicy["bind immutable policy"]
  BindPolicy --> Configuration["MultiplayerBootstrapConfiguration\nholds ProductionProcessTopology"]
  Configuration --> Bootstrap["MultiplayerRuntimeBootstrap.Configure -> Install"]
  Bootstrap --> Install["topology.Install\nU59/Harmony + persistent root"]
  Topology --> Assembly["P13GenerationAssemblyCoordinator\nsole generation assembly and teardown"]
  Root --> Assembly
  Assembly --> FreshStage["fresh Stage A\nCreateFreshGenesis -> GenesisSimulationAggregate"]
  FreshStage --> GenesisBind["loop slot Genesis\nexact ControlCut J1 only"]
  GenesisBind --> GenesisResult["J0 -> J1 -> J2\nFreshHostGenesisResult"]
  Assembly --> NativeLayout["target U59NativeLayoutManifest\nproducer-owned provenance -> sealed digest\ncurrent implementation: NO-GO"]
  NativeLayout --> ActiveGeneration
  GenesisResult --> FreshStageB["fresh Stage B\nconstruct one P13 control"]
  Assembly --> ClientStage["client one stage\nverified snapshot material"]
  ClientStage --> GenerationFactory["ProductionGenerationSimulationFactory\nsimulation state only"]
  FreshStageB --> ActiveGeneration["private P13GenerationRuntime\nsame driver + one control"]
  GenerationFactory --> ActiveGeneration
  Assembly --> ControlFactory["ProductionP13SessionControlFactory"]
  ActiveGeneration --> LoopSlot
```

topology 内部按固定顺序创建 exactly one process identity graph：
`ProductionLifecycleEventLedger -> EntityIdAllocator -> LifecycleRegistry ->
ProductionNativeLifecycleObservationSink`，以及 `BootstrapWorldLifecycleEventSink`、
`HostAuthoritySessionSlot`、`RuntimeRoleSlot`、`NativeMutationGate`、三种 ingress policy、revision
planner、`GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、exact U59 runtime、
frozen registration catalog 和 regular codec aggregate。随后依次完成 pre-native identities、loop slot、
native runtime construction、`runtime.Install(loopSlot)` exactly once、
`worldSink.Bind(runtime.FreshHostCanonicalRandom)`、registration freeze、immutable policy、root/session
composition、`runtime.BindProposalIngress(frozen.Proposals,
NativeProposalIntentSink(root.IntentPort))`、policy bind 和 install。任何调序、重复实例或未 bind leaf
都拒绝 configuration。

`LifecycleRegistry`、`EntityIdAllocator` 和 lifecycle event ledger 保持 process-long identity，因为
native callback 持有这组 exact object。generation bind/reset 只在同一实例上 restore/reset 内容；不得
创建第二个 allocator、registry 或 callback identity map。

`P13FrozenBootstrapPolicy` 是 immutable facts。它只保留 build facts、frozen registry/regular-codec
fingerprint、capacities、random/scheduler/native-simulation schema/version 与 native runtime
descriptor/fingerprint。它不保留 live `IProductionNativeRuntime`、`SimulationTickBridge`、semantic
snapshot seal、random state、current tick 或任何 generic deferred-native catalog。

`ProductionGenerationSimulationFactory` 是每个 canonical generation simulation state 的唯一 creator。
它只接受 sealed fresh-host generation origin，或 verified
`CanonicalSnapshot + SnapshotGeneration`；它创建 simulation tick bridge、generation deterministic/
native state/seal 与 host/client simulation driver，并把这些对象作为一个
disposable simulation aggregate 返回。coordinator 在 terminal/reset 的最后一步 dispose 该
aggregate。factory 不创建、持有或发布 `ProductionP13SessionControl`。

`Integration/Bootstrap/GenerationSimulationLoopBindingSlot` 是 process-owned internal deep module。
topology 创建它一次，并把它作为 non-null `ISimulationLoopSink` 传给唯一一次
`IProductionNativeRuntime.Install`。slot 不公开 leaf、不提供 compatibility interface，也不拥有 tick state。
其状态合同固定为 `Detached / Binding / Loading / Genesis / Bound / Terminating`。`Detached` 在 runtime
已安装但尚无 P13 generation 时，仅对普通 single-player、no-P13-active native execution 返回
`PassThrough`，且不创建 lease 或推进 authority；`Binding`、`Loading` 和 `Terminating` 一律返回 `Skip`。
`Genesis(generation, exact GenesisSimulationAggregate.Driver)` 只接受一个 exact registered global
ControlCut J1 plan 和 temporary driver，ordinary host/client tick、unarmed local call 与其他 plan 全部拒绝。
`Bound(generation, exact GenerationSimulationDriver)` 只向当前 exact driver 委托 normal
begin/complete/abort，并校验每个返回或完成 lease 的 generation 和 object reference。fresh-host promotion
只允许 `Genesis -> Bound`，保留同一 exact driver，并要求 Stage B prerequisites 完整；duplicate 或
cross-generation promotion terminal。clear 只接受 exact generation，并在 terminal release 前执行。
stale callback/lease、duplicate bind、cross-generation rebind 或 active lease 期间 clear 都 terminal。
两个 factory 都不直接 rebind raw U59 adapter；所有 generation 共用 process install 的同一个 adapter。

`Integration/Runtime/P13GenerationAssemblyCoordinator` 由 topology 创建一次。它是
`ProductionP13SessionControlFactory` 和 `ProductionGenerationSimulationFactory` 的唯一 caller，也是唯一
完整 generation assembly/teardown path。fresh host 使用两个 private、non-public stage。Stage A 在 exact
`Game.OnSpawn` completion 后把 sealed `FreshHostGenesisOrigin` 交给
`ProductionGenerationSimulationFactory.CreateFreshGenesis`，只创建 `GenesisSimulationAggregate`：generation
simulation driver/state/observer/native-plan state 和 temporary genesis execution ports。它不创建或发布
`ProductionP13SessionControl`、host authority session、admission facts、peer lease 或 transport。coordinator
把 aggregate 绑定到 loop slot 的 `Genesis` 状态，由 `FreshHostGenesisBootstrapExecutor` 通过 temporary
control execution slot 执行 `J0 -> J1 -> J2`、capture artifact，并取得 `FreshHostGenesisResult` 与
`HostAuthoritySeed`。Stage B 只在 exact seed/snapshot-transfer 与 local authority/admission facts 齐备后
调用 control factory 构造 one control，原子绑定 root/session facts，把同一 driver 从 `Genesis` promote
到 `Bound`，install control slot，再发布 private `P13GenerationRuntime(driver, control)`；禁止重建或重绑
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
`GameBridge/U59/U59HarmonyBootstrap`; no patch may query a static bootstrap for an authority object.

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
| `Host/Joining` | `IP13SessionAdmissionPort` implemented by `P13SessionAdmissionService` | `Admit(P13ClientHello, TrustedTransportIdentity)` and `Reconnect(P13ClientReconnect, TrustedTransportIdentity)` | no independent state; delegates all peer state to ledger | anything other than exact P13, frozen manifest/catalog, trusted current binding and retained snapshot/journal lineage |
| `Host/Joining` | `HostPeerAuthorityLeaseLedger` | attach/rebind, reserve Ready, freeze remote egress, capture/restore seed | logical peer binding, credential lineage, tail cursor, receipt, Ready record, lease stage | stale binding/proof/revision, non-exact receipt, duplicate or terminal lease |
| `Host/Authority` | `HostAuthorityLifecycleBindingSlot` | `BindFreshGenesis(seed, completion)` and generation-bound `Require` | one active host lifecycle binding | any seed not derived from the exact completed host-bootstrap world-load capability |
| `Client/Session` | `AuthenticatedClientSessionProjectionSlot` | bind verified `P13ClientAdmission`, capture projection, invalidate/terminate | one current immutable projection and invalidation generation | non-host source, lease binding mismatch, stale generation, duplicate bind or terminal state |
| `Client/Joining` | `ClientTailReplayer` | replay authenticated buffered envelopes through an exact target commitment | receive/apply cursor and finite tail progress | page/prefix discontinuity, frame conflict, replay past `TailReplayTarget` or missing target |
| `GameBridge/U59` | `U59HarmonyBootstrap`、`U59SimulationLoopAdapter`、`U59CanonicalSimulationStatePort`、`U59NativeLayoutProducer*`、`U59NativeLayoutTransition`、`ICanonicalNativeLayoutPort` | 各自通过窄 seam 安装 patch、执行 exact tick lease、capture/restore native state、收集 producer context、封存/切换 layout epoch；`ProductionNativeRuntimeFactory` 只负责创建和注入这些 adapter | `U59HarmonyBootstrap` 只拥有 patch install；loop adapter 只拥有 active plan/lease；state port 只拥有 accumulator projection；producer session 只拥有 in-flight permit；layout transition 只拥有 sealed epoch | duplicate patch install、缺 plan、read-only `dt` seam、ABI/state mismatch、lease mismatch、nested native tick、unknown/duplicate/unannotated registration、sink permit 次序错误，或试图原地修改 sealed epoch |
| `GameBridge/U59` | `U59WorldLoadOperationSlot` | arm/attach/record/complete one `NativeWorldLoadRequest` | one armed or active generation-bound native load operation | overlap, wrong load kind/generation, load failure, or `Game.OnSpawn` before matching load success |
| `GameBridge/Loading` | `ProductionSemanticSnapshotSealSource` | capture sorted canonical contributor seals | frozen contributor set only | missing/duplicate contributor id or empty canonical contributor state |
| `Integration/Transport` | `P13SessionControlIngress` + `P13ClientHandshakeDriver` | encode/decode P13 control bytes after a trusted transport identity exists | handshake state, never peer authority state | P12 control, wrong discriminant/state/source or invalid admission projection |
| `Integration/Transport` | `ProductionP13SessionControlFactory` + `P13SessionControlSlot` | coordinator constructs one control and publishes it only in the complete generation bind transaction | generation-owned lifecycle, activation, client activation, host admission slot and exact issuer | non-coordinator caller、partial install、generation mismatch、lifecycle rebind、transport-family switch in place |
| `Integration/Bootstrap` | `GenerationSimulationLoopBindingSlot` | process-installed `ISimulationLoopSink`；Detached/Binding/Loading/Genesis/Bound/Terminating exact state machine | phase、generation/driver reference、active lease reference；无 tick state | non-ControlCut genesis call、stale lease、duplicate/cross-generation bind/promotion、wrong-generation clear、active-lease clear |
| `Integration/Bootstrap` | `ProductionProcessTopology` | `CreateConfiguration(exact Harmony)` once；持有 topology 并委托 install/teardown | process identity graph、root wiring、loop slot、generation assembly coordinator、world-load dispatch quarantine | duplicate create/install、incomplete exact graph、empty catalog/policy、generation state at process construction |
| `Integration/Runtime` | `ProductionGenerationSimulationFactory` | `CreateFreshGenesis` 创建 Stage A simulation aggregate；verified client material 创建 normal simulation aggregate | tick/random/native-plan/deterministic/native state、temporary genesis ports、role driver | control/session creation、OnLoad/GameClock tick origin、unverified snapshot、跨 generation reuse |
| `Integration/Runtime` | `P13GenerationAssemblyCoordinator` | fresh-host Stage A/Stage B 或 client one-stage assembly；terminal/reset exact teardown | private staged `GenesisSimulationAggregate` 或 `P13GenerationRuntime(driver, control)` | partial publication、driver recreation、duplicate/cross-generation promotion、slot/control mismatch、teardown order violation |

### 0.4 lifetime partition

| lifetime | created by | types that may live here | types forbidden here |
| --- | --- | --- | --- |
| process/mod lifetime | `MultiplayerMod.OnLoad` through `ProductionProcessTopology` | build facts、immutable policy/codecs/catalogs、exact native runtime、lifecycle event ledger、`EntityIdAllocator`、`LifecycleRegistry`、native lifecycle sink、mutation gate、world/host/role slots、`GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、P13 control factory | generation tick/random/native-plan/native state、active P13 control、snapshot、peer lease、host seed、client admission、receipt、Ready proof |
| one native world-load operation | typed host/client load owner plus `U59WorldLoadOperationSlot` | `WorldLoadCapability`, `WorldLoadOperationGeneration`, attachment, load result and completion token | transport role inference, raw UI boolean, static reload flag, arbitrary packet bypass |
| one canonical generation | `P13GenerationAssemblyCoordinator` from sealed fresh-host or verified client material | fresh Stage A private `GenesisSimulationAggregate`，随后 Stage B private `P13GenerationRuntime`；client 直接形成 runtime；one control、same exact driver、transport lifecycle/activation、issuer、authority/journal、tick/RNG/native-step state、sealed native layout manifest、snapshot lineage；peer lease 由 host ledger 按 generation 绑定 | pre-J2 control/session publication、driver recreation、partial publication、第二 lifecycle registry、in-place transport-family change、GameClock/local delta tick origin、unsealed native layout |
| one logical peer lease | `HostPeerAuthorityLeaseLedger`，由 `IP13SessionAdmissionPort` 在 `AuthorityTransactionGate` 内调用 | logical peer id, binding/revision, credential lineage, tail/receipt, Ready handoff record；`CaptureOrRestoreSeed` 是唯一 durable snapshot seam | public reconnect token, `bool Live` mirror, transport-local player id as authority identity；assembly coordinator、admission port 和 runtime ports 不得保存写副本 |
| one real native tick | generation driver through `U59SimulationLoopAdapter` | immutable `CanonicalNativeStepPlan`、`SimulationTickLease`、command execution context、local hash frontier | unplanned local native call、receive-time native execution、nested lease、caller-supplied completion、fixed/default delta 或 global RNG fallback |

The lifetime table rules out a common shallow design: an `OnLoad` factory must not create a fake
`HostAuthoritySeed` or `ClientSessionStart` merely to satisfy a constructor. Slots are real dependencies
whose session value remains unbound until the corresponding exact event has happened.

### 0.5 class-design decisions that block legacy coupling

- A proposal crosses only `IIntentPort`; a scheduled command crosses only a frozen `SyncRegistration`.
  `IPacket`, `PacketHandler.CurrentContext`, `ProtocolVerified`, a Unity receiver, and an arbitrary
  `MethodInfo` cannot appear in either value.
- A U59/Harmony patch produces either an untrusted `ClientIntent`, a raw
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
| native loop binding | `GenerationSimulationLoopBindingSlot` source type 已存在；但 `ProductionProcessTopology.CreateConfiguration(Harmony)` 在 concrete native layout manifest/provider composition 未被证明时刻意 terminal，因此没有可实际由 production root compose/install 的 process-owned non-null sink，也没有 runtime acceptance。 | topology 创建 one internal `GenerationSimulationLoopBindingSlot`，并执行一次 `runtime.Install(loopSlot)`。Detached 仅 ordinary no-P13 PassThrough；Binding/Loading/Terminating Skip；Genesis 仅 exact ControlCut J1；Bound 委托 normal exact driver。 | slot 不拥有 tick state、不公开 leaf/interface。stale lease/callback、duplicate/cross-generation bind/promotion、wrong clear 或 active-lease clear 均 terminal；factory 不 rebind adapter。 |
| immutable bootstrap policy | 当前 `P13FrozenBootstrapPolicy` source shape 仍持有 live native runtime、tick bridge 和 generic deferred-native state。 | policy 只保留 build、registry/codec、capacity、scheduler/random/native-simulation schema/version 与 native runtime descriptor/fingerprint。 | live runtime、tick bridge、generic deferred-native state、semantic seal、random state 或 current tick 出现在 policy 中即拒绝 freeze。 |
| generation simulation ownership | `ProductionGenerationSimulationFactory` source type 已存在；但 production root provider 尚未证明将 sealed origin/verified snapshot、observer/bridge/driver 与 native layout/state provider 组成一个可达 graph。tick origin 与 tail catch-up 的端到端调用链仍未闭合。 | `ProductionGenerationSimulationFactory` 是每 generation simulation state 的唯一 creator；fresh host 输入为 sealed origin，client 输入为 verified `CanonicalSnapshot + SnapshotGeneration`。 | factory 返回 disposable simulation aggregate；coordinator 在 teardown 最后 dispose。factory 不创建 control。OnLoad/GameClock tick、default state、复用上一 generation driver 均拒绝。 |
| generation assembly ownership | `P13GenerationAssemblyCoordinator` source type 已存在；但没有已证明的 production root provider/end-to-end composition 把 fresh genesis simulation 与 post-J2 P13 session 实际闭合。 | topology 持有 one `P13GenerationAssemblyCoordinator`；它是两个 factory 的唯一 caller。fresh Stage A 私有持有 `GenesisSimulationAggregate`，Stage B 以同一 driver 构造并发布 `P13GenerationRuntime`；client one-stage。 | pre-J2 control/session fact、driver recreation 或 partial publication 拒绝；failure 清 loop/dispose unpublished aggregate；terminal teardown 顺序不变。 |
| native simulation ABI / layout | ABI review 确认 `Game.Update()` 用 local `Time.deltaTime` 调 private `Game.SimEveryTick(float)`；后者修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次调用执行 0/N 个 1/60 substep，每 12 subtick 执行 200ms work，且这些字段不持久化。scheduler registration 实际有 ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> -> ManifestEntry<T>` 与 batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>` 两条路径；state registration 是 `InternalUpdate -> AddBucket`。`Game.OnSpawn` 的两个 stock batch 绕过 `UpdaterManager<T>.Add`。两个 `AddBucket` 都只属于受保护 sink。 | `TickStartFrame`/`SimulationTickLease` 携带 host-authored versioned `CanonicalNativeStepPlan`。target catalog 拦截 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>` 和 closed state `InternalUpdate`，以 `U59NativeLayoutProducerContext` 把 producer-local facts 带到 `ManifestEntry` slot emitter 或两级 sink guard；target-only `U59NativeLayoutTransition` 才能在 global cut 前打开 successor layout epoch。snapshot/hash 还包含 current plan、epoch manifest seal 与 ordered bucket cursor state。 | 这是 static design hard gate，尚无 runtime-proven implementation。external direct public `StateMachineUpdater.AddBucket`/`BucketGroup.AddBucket`、unknown batch/state specialization、render rate、rate/UI mismatch、duplicate/unannotated registration，或原地改变 sealed epoch一律 fail closed。禁止 fixed/zero delta、GameClock conversion、local `Time.deltaTime` authority、旧 read-only prefix seam 和 replay-only-without-native execution。 |
| P13 control lifetime | Source has a factory-like `ProductionP13SessionFactory` and one-shot activation, but no production caller closes the graph; stop does not make that object safely restartable. | `ProductionP13SessionControlFactory` creates one complete control per generation only when called by `P13GenerationAssemblyCoordinator`; process-lifetime `P13SessionControlSlot` publishes it only in the coordinator's complete bind transaction. | Coordinator clears loop binding first, then terminates/releases control, then disposes simulation. The next generation gets a new control; lifecycle restart/rebind and in-place transport-family switching are forbidden. |
| U59 runtime ownership | `ProductionNativeRuntimeFactory` exists as the intended U59 bundle creator, while current `ProductionComposition` still follows stale `BootstrapCatalogs`/old component shapes. | `GameBridge/Composition/ProductionNativeRuntimeFactory` is the sole creator of `U59ProductionBoundary`, exact target catalog, native target port, U59 module registrations and Harmony install inputs. `BootstrapCatalogs` is stale/deleted and has no target role. | A second boundary, catalog, lifecycle registry, native handle port or Harmony registration set is a construction failure. Atomic composition rewrite is required before compile/runtime acceptance. |
| fresh genesis material | source 已有 typed origin facts/allocation、`ProductionGenerationSimulationFactory`、Genesis loop-stage surface、`CanonicalNativeStepPlan` 与 J0/J1/J2 校验形状；但 production root provider 尚未证明将它们与 native layout/state provider 组成可执行的 fresh-genesis composition。 | exact native completion 后封存 origin。Stage A `CreateFreshGenesis` 只建 simulation aggregate并绑定 Genesis；序列只能是 `J0 root -> J1 TickStart[exactly one registered global ControlCut] -> J2 TickCompletion`。Stage B 才创建 control/session。 | J1=CutAnchor，J2 prior/required-prefix=J1，J2 hash 是 post-genesis/post-native cut state；artifact 与 Stage B seed 绑定该 hash。`PreCutStateHash` 只证明 sealed Stage-A baseline，不与 J2 hash 相等。head=J2，exclusive tail=[J2]；pre-J2 control/admission/transport publication、独立 ControlCut frame、driver recreation 均拒绝。 |
| host admission identity | Admission and authority runtime are not yet proven to share one generation issuer; reconnect verification and snapshot-transfer identity are not closed by composition. | One exact issuer instance is injected into `P13SessionAdmissionPorts` and production authority runtime ports. Reconnect carries `PriorLease + Replacement`; the issuer independently verifies prior proof/lineage/revision/binding/tail/receipt. `HostPeerAuthorityLeaseLedger` owns verifier uniqueness across nonterminal persisted leases. | Admission facts bind the exact snapshot-transfer identity created by one verifier. Any duplicate verifier, issuer copy or equality-to-CUT shortcut rejects the generation. |
| transport/client activation | Current Steam lobby callbacks call `TryStartHost`/`TryStartClient`; current activation is one-shot but not tied to one termination owner. | `P13WirePayload` is exactly `{SessionControl, Authority, ClientIntent, Ready}` and only the lifecycle sends it. Client request contains external `P13ClientHello` XOR `P13ClientReconnect` plus explicit native config. Host config exists only after host root bind. Steam callbacks publish typed lobby facts only. | `TryPump: Unbound/Pumped/Faulted`; fault terminalizes dispatch, stops, clears carriers and invokes one bind-once `IP13SessionTerminationPort`. Prebind termination fails closed; no tick or retry follows fault. |
| host tick topology | `HostSimulationLoop` requires the host tick authority and hold gate; current root/plane code has incompatible constructor shapes and an intermediate host slot that does not own the complete tick contract. | `HostAuthorityCoordinator` is the one object implementing both `IHostSimulationTickAuthority` and `IHostTickHoldGate` for an epoch. `HostAuthorityLifecycleBindingSlot` publishes that coordinator only after fresh genesis. `PersistentSimulationLoop` receives both interfaces from the same bound coordinator. | No adapter may invent a second scheduler/hold gate or accept caller-supplied tick state. Signature mismatch is a design violation, not a reason for a compatibility overload. |
| static bootstrap and old patch routing | `Networking/**` and patch submission classes still query `MultiplayerRuntimeBootstrap.TryGetInstalled*`；`U59HarmonyBootstrap` 直接引用 `Patches/GamePatches`。 | 删除 production static lookup。exact Harmony patch、callback state 和 raw ingress binding 只在 `GameBridge/U59/**`，由 topology install 注入。 | generation factory、lifecycle bridge 和 P13 ingress 不读取 `Networking.MultiplayerSession`、`ProtocolVerified`、legacy role、packet context 或 P12 connection。 |
| peer authority persistence | `ProductionAuthorityRuntimePorts` still has peer/token/live ownership state while `HostPeerAuthorityLeaseLedger` also owns leases and accepted commitments. | `HostPeerAuthorityLeaseLedger` is the sole writable peer aggregate. `ProductionAuthorityRuntimePorts` is restricted to trusted transport currentness, immutable egress adapter and read-only projection. | Delete/migrate `ProductionAuthorityPeerLease`, plaintext reconnect token, peer dictionary and `bool LiveOwnershipCommitted`; no write mirror survives in Integration. |
| finite tail propagation | `P13ClientAdmission`、projection、session start 和 replayer 已携带 `InitialPrefix`/`TailReplayTarget`；此前 `PrepareReady` 仍从 cursor、simulator 和 target 分散取值，缺少一个可审计的最终收敛值。 | The immutable chain is mandatory: `P13ClientAdmission -> AuthenticatedClientSessionProjection -> ClientSessionStart -> ClientTailReplayer -> P13TailReplayCheckpoint -> ClientPreparedProof`. Each value retains the exact `InitialPrefix` and `TailReplayTarget`; the replayer accepts a page only when its end is no later than the target and reaches Ready only at exact equality. `PrepareReady` consumes only the final checkpoint. | Host reads and freezes target under the same authority transaction that attaches/rebinds the Loading lease. Ordinary canonical envelopes carry tail frames; no tail frame batch belongs in admission. A checkpoint with a non-exact target, mixed generation, or non-final status cannot produce a Ready proof. |
| artifact、capacity 与 generation terminology | session materialization 需要 typed `CanonicalSnapshot`，wire/admission 使用 `P13SnapshotManifestIdentity`；旧文档仍多处用泛称 generation。 | artifact lifecycle 与 host/client readers 保持分离；`CanonicalEpochGeneration` 只属于 journal/cut/prefix anchor，`SnapshotGeneration` 只属于 transfer/load。`P13SnapshotManifestIdentity` 同时绑定两个 typed 字段。 | 两域不得 compare、derive、convert 或经 raw `long` 赋值。native artifact identity 从 prefix anchor 的 canonical generation 派生；load/restore 原样转发 exact SnapshotGeneration。 |
| entity admission failure | `EntityCreationMaterialization` has an unbound-admission rollback path. Once a native object becomes observable, native mutation cannot be treated as reversible allocation work. | `EntityIdentityReservation` rolls back only before journal publication. `LifecycleRegistry.Admit` may be undone only before native materialization becomes observable. Any materializer/bind failure after a native side effect poisons the generation and records a terminal reason. | `NetworkIdentity` is only a native view. Old callers of removed `EnsurePersistentPrefabIdentity`, `RegisterIdentity`, `IsUnavailableForBinding`, `ShouldResolveBehaviourIdentity` and similar APIs must be migrated to the lifecycle module or removed; no legacy helper resurrection. |
| unregistered domains | Typed immigration offers, selection commits, planners and U59 port exist, but `SocialProductionCommandModule` does not wire the immigration catalog/planner; legacy UI patch path remains. | `ImmigrationModule` stays absent from the frozen production catalog until a real host offer snapshot producer, exact revision source, planner, materializer and legacy authority-path removal are all present. Any deferred native delivery must first prove a named U59 domain's recoverable/hashable state. Its selection policy is `AnyReadyPeer`; native spawn/incubation commits remain `HostOnly`. | A preview, UI container, legacy packet or local reshuffle result cannot become an offer source. |
| Release physical stage | Source-root exclusion and early manifest checks do not prove final artifacts. Current dev-copy behavior can copy a PDB after earlier audit points. | `ReleaseArtifactAudit` owns the frozen candidate DLL/stage proof after ILRepack and after every copy into the dev or Workshop stage. It rejects Debug root/type/string/resource metadata, AgentBridge markers, PDBs and unallowlisted files, and binds the result to candidate and staged DLL SHA-256. | Source exclusion, an MSBuild item audit or a clean source scan alone cannot mark Release/Workshop as acceptable. |

construction seam 只有一个小入口；leaf graph 不公开。P13 control factory 由 process topology 持有，
每个 factory result 仍是 generation-owned。任何 caller 都不能传 optional/default leaf。

```csharp
public sealed class ProductionProcessTopology
{
    public static MultiplayerBootstrapConfiguration CreateConfiguration(
        Harmony exactHarmony);
}

public sealed class ProductionP13SessionControlFactory
{
    public ProductionP13SessionControl Create(
        P13CanonicalGenerationInputs generation);
}

public sealed class P13SessionControlSlot
{
    public void InstallForGeneration(ProductionP13SessionControl control);
    // only P13GenerationAssemblyCoordinator publishes and releases this slot
}

public interface IP13SessionTerminationPort
{
    void TerminateP13Session();
}

public sealed class P13SessionTerminationSlot
{
    public void Bind(IP13SessionTerminationPort target); // exactly once for bridge wiring
    public void TerminateP13Session();
}
```

`ProductionP13SessionControl` 被 generation slot 消费一次，不是 process-lifetime mutable registry 或
restartable adapter。`HostAuthorityLifecycleBindingSlot`、`AuthenticatedClientSessionProjectionSlot` 与
`U59WorldLoadOperationSlot` 由 topology 内部创建并保持 unbound，直到 matching typed lifecycle event。
这里没有 `IProductionProcessTopology`；configuration 也不暴露 topology leaf。

### 0.7 outcome ownership and terminal propagation

Different layers have different local results. They must preserve their failure reason at the next layer rather
than compress it to `false`, a generic exception, a log line, or a stale success state. `CommandRejection` is
for untrusted proposal validation; it is not a replacement for session, load, native or Release outcomes.

| seam | structured outcome owner | non-terminal rejection | mandatory terminal/quarantine behavior |
| --- | --- | --- | --- |
| proposal ingress | `IIntentPort` / `AuthorityCommitOutcome` | unsupported proposal, policy/scope/schema failure; no allocation, journal or native effect | post-publication reservation failure, journal conflict or causal-byte conflict invokes `AuthorityTerminalFence` |
| P13 control ingress | `P13SessionControlIngress` with a typed `P13SessionFailure` detail | wrong discriminant before session mutation or an unavailable local transport | source/binding/generation/manifest/admission conflict terminates handshake and invalidates the client projection |
| snapshot/load/tail | `WorldLoadTransitionResult`, client step result and `ClientTailReplayResult` | unavailable loading data remains quarantined | wrong capability/generation, snapshot-anchor mismatch, target overrun, frame conflict or semantic mismatch fail-closes `WorldLoadDispatchGate` and generation |
| native materialization | `NativeMaterializationOutcome` owned by GameBridge execution | exact pre-native validation failure leaves lifecycle/journal state unchanged | a post-native binding discrepancy, unexpected callback or unprovable restore binding poisons the generation; it never performs heuristic repair |
| host peer/Ready | ledger reservation and `ReadyCommitOutcome` | stale proof/receipt/binding does not alter the Loading lease | partial Ready/rebind publication preserves no old callback right and terminalizes the affected generation/lease as defined by the authority transaction |
| Release/Workshop | `ReleaseArtifactAudit` result bound to candidate manifest | candidate is rejected before staging/publication | forbidden bytes/metadata/PDB or hash/tree mismatch invalidates the candidate; no deploy or Workshop upload follows |

The cross-layer result values are finite and value-only. They carry a stable failure code and a safe detail id;
they never serialize a reconnect proof, raw transport identity, native object, unbounded exception text or
packet bytes.

```csharp
public sealed class P13SessionControlResult
{
    public P13SessionControlIngressStatus Status { get; }
    public P13SessionFailure Failure { get; }
}

public sealed class P13SessionFailure
{
    public P13SessionFailureCode Code { get; }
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
| Host authority/joining | `HostAuthorityCoordinator`、`AuthoritativeCommandJournal`、`HostPeerAuthorityLeaseLedger`、`IP13SessionAdmissionPort` | proposal admission、tick/cut、journal publication、Ready/reconnect lease transition | 设计已冻结；完整 production owner graph 尚未闭合 |
| Client session/syncing | `AuthenticatedClientSessionProjectionSlot`、`ClientTailReplayer`、`ClientAppliedCheckpointCoordinator`、`ClientRestorePlanExecutor` | verified snapshot、bounded tail、applied checkpoint、restore/reconnect execution | 设计已冻结；native-world rebind carrier 和 runtime catch-up 仍缺证据 |
| GameBridge/U59 + Integration | `U59HarmonyBootstrap`、`U59NativeLayoutProducerIngress`、`GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、`ProductionProcessTopology` | exact Harmony/native ingress、generation assembly、process install/teardown | 设计已冻结；U59 producer manifest 与 provider composition 保持 fail-closed |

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
真实 owner 构造、U59 native layout producer runtime、完整 command/tick lockstep、snapshot/tail runtime
追赶、Reconnect native-world rebind、双机 LAN/Steam、完整存档、Release UI 和 Workshop 仍维持
`NO-GO / 未验证`。后续任何新增类、公开方法、wire 字段或 owner 迁移，都先更新本节和对应详细合同，
再进入单批 production/test 实现。

### 0.9 多 owner 风险的固定解法

下面四组职责各自只有一个写 owner；其他类只能调用窄 seam，不能保存镜像状态：

| 主题 | 写 owner | 允许的调用顺序 | 明确禁止 |
| --- | --- | --- | --- |
| Host Ready 与 peer lease | `HostAuthorityCoordinator` 负责 authority transaction 的线性化和 terminal fence；`HostPeerAuthorityLeaseLedger` 负责 lease、Ready record、tail cursor、receipt 的可变状态 | `IP13SessionAdmissionPort -> HostAuthorityCoordinator -> HostPeerAuthorityLeaseLedger.Reserve/Commit -> AuthorityOutboxCommitter -> ReadyCommitOutcome`；append 后的 reservation/outbox 失败回到 coordinator 的 terminal fence | admission port、assembly coordinator、`ProductionAuthorityRuntimePorts` 保存 peer/Ready 写副本；ledger 自己做网络 I/O 或另起 journal append |
| peer lease 持久化 | `HostPeerAuthorityLeaseLedger` 是唯一 durable owner；`HostAuthorityReplaySeed` 是它的 capture/restore value | generation bind 时 ledger 从 seed 恢复；Reconnect 在同一 ledger 上 CAS 替换 binding；Release 由 coordinator 先冻结 egress，再让 ledger capture terminal seed | generation assembly coordinator 创建第二份 lease；transport id、plain token、`bool Live` 或客户端 checkpoint 充当 lease seed |
| generation teardown | `P13GenerationAssemblyCoordinator` 是唯一外部 teardown caller；`P13GenerationControl` 只拥有本代内部 pump/dispatch/native stop；`P13SessionControlSlot` 只保存 exact published reference | `coordinator -> GenerationSimulationLoopBindingSlot.ClearExact -> P13GenerationControl.Terminate/Release -> P13SessionTransportLifecycle.TryStop -> P13SessionControlSlot.ClearExact -> dispose driver/aggregate` | caller 直接调用 `ClearExact`、重复 `Release`、先清 slot 再 stop、把 control 变成可 restartable singleton |
| U59 子 owner | `ProductionNativeRuntimeFactory` 只创建 adapter；`U59HarmonyBootstrap` 只安装/卸载 exact patch；`U59SimulationLoopAdapter` 只执行 active step lease；`U59CanonicalSimulationStatePort` 只 capture/restore accumulator；`U59NativeLayoutProductionSession`/`U59NativeLayoutTransition` 只封存和切换 layout epoch；`U59WorldLoadOperationSlot` 只管理 world-load operation | topology 创建并注入这些对象；loop slot 把 generation lease 转给 simulation adapter；layout transition 只在 global cut 前被 coordinator 调用；world-load slot 只接受 typed load request/completion | runtime factory 直接执行 tick、Harmony callback 直接写 authority、layout session 直接改 sealed epoch、world-load slot 创建 Ready/peer/journal 状态 |

Reconnect 的类设计保持显式 terminal：`AuthenticatedClientSessionProjectionSlot` 只验证 admission，
`ClientRestorePlanExecutor` 只选择并校验 restore plan，`ClientAppliedCheckpointCoordinator` 只拥有
checkpoint apply/Release。只有未来提供 concrete `IClientNativeWorldRebindProof`、native carrier 和
production caller 后，才允许由 `ClientSessionRuntime` 按
`RestoreExact -> same generation driver -> bounded tail -> semantic receipt -> Ready` 驱动；在此之前
任何 cold-load、legacy packet 或默认 native object 都不属于实现路径。

文档中三个“Release”词保持分域：`ClientSessionRuntime.ReleaseCheckpoint` 释放 durable checkpoint，
`P13GenerationAssemblyCoordinator` 驱动 generation/control teardown，`ReleaseArtifactAudit` 审计候选
产物和 Workshop stage。`ProductionProcessTopology` 只负责按上述顺序调用这些 owner，不接管它们的内部
状态，也不把一个 Release 结果推断成另一个 Release 结果。

`ReleaseArtifactAudit` 是目标设计中的 artifact deep module。当前源码入口仍命名为
`HeadlessTests/ReleaseAssemblyAudit.cs`，它提供的是 CLI/fixture 审计实现；当前 source token 不足以证明
目标 artifact orchestrator 已经存在。后续迁移必须明确它与 `ReleaseAssemblyAudit` 的职责关系、冻结
candidate/stage 的调用者和最终 SHA-256 绑定，不能因 fixture 或 assembly CLI 通过就宣称 Release/Workshop
已验收。

## 1. 已核对的真实边界与当前判定

### 1.1 本次刷新观察到的 production boot

本次只读刷新确认，`ProductionComposition` 的 component/constructor/codec shape 已经互相错配。
`MultiplayerMod.OnLoad` 已调用 `ProductionProcessTopology.CreateConfiguration(exact Harmony)`，但该 source
surface 在 concrete native layout manifest/provider composition 未被证明时刻意 terminal，尚未生成
configuration 或进入 install；`MultiplayerPersistentRoot`、U59 simulation adapter 和 typed command plane
因而不能成为 production runtime。旧 `Networking/**` 仍大量存在，旧 `DeterministicSimulationPatch`
与部分 load patch 已从共享工作树删除。这个中间状态不能被称为旧平面可用，也不能被称为
新平面已接管。

这构成当前 P13 bootstrap 的明确 `NO-GO`。`OnLoad` 已抵达唯一 topology surface，但该 surface fail closed，
尚未生成 configuration 或安装完整 exact graph；
default configuration、伪造 session artifact/seed、P12 `ProtocolVerified`、
`ShouldHostAfterLoad` 与 legacy role 都不能填补这些输入。当前 UI 经
`NetworkConfig.StartServer()` 仍抵达已 retired 的 `GameServer.Start()` 并得到失败结果；
该调用链同样不能启动 P13 host transport 或发布 host authority。

真实 native simulation seam 是 private `Game.SimEveryTick(float)`。U59 `Game.Update()` 以 local
`Time.deltaTime` 调用它；函数修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次调用可执行
0/N 个 1/60 substep，并每 12 subtick 执行 200ms work。这些 accumulator field 没有被原生持久化。
旧 read-only `float` prefix seam 已淘汰；当前 `U59HarmonyBootstrap.SimEveryTickPrefix(ref float dt, ...)`
surface 存在。它仍不能单独证明 host-authored plan 的 production execution：native cursor proof/provider
composition fail closed，`RunCatchUpTick` 也没有 production caller。故 canonical native plan、state
capture/restore 与 tail catch-up 的端到端 runtime acceptance 仍是 hard `NO-GO`；第 6.2 节只冻结合同。

这给迁移划出三个硬边界：

- `MultiplayerMod` 只能通过 `Integration/Bootstrap/ProductionProcessTopology.CreateConfiguration`
  构造完整、非空 configuration，再安装唯一 persistent root；不得安装未配置 root，也不得保留可写
  fallback plane。
- 旧 `DeterministicCommandTimeline` 与新 scheduler 不能同时对同一个 world 写入。新 command
  更不能在 executor 内反序列化旧 packet 或调用 `IPacket.OnDispatched`。
- 任何 native simulation 都要通过同一个 `U59SimulationLoopAdapter` 生命周期执行；transport
  receive、client control queue 和 host admission 都不能直接驱动 ONI 的 native tick。没有 matching
  `CanonicalNativeStepPlan` 的 local call 必须 skip。

### 1.2 当前源代码状态矩阵

下表是设计输入，不是迁移完成清单。

| 区域 | 本次刷新观察到的半成品 | 本次 class contract 的处理 |
| --- | --- | --- |
| process bootstrap | `MultiplayerRuntimeBootstrap` 有 `Configure`/`Install` 分离；旧 `ProductionComposition` 已错配。`OnLoad` 已有 target topology callsite，但 `CreateConfiguration(exact Harmony)` 因未证明的 concrete native layout manifest/provider composition 而 terminal。 | `OnLoad` 一次调用 `ProductionProcessTopology.CreateConfiguration(exact Harmony)`；configuration 持有 topology 并委托 install/teardown。slot 可保持 unbound，generation mutable state 不在 OnLoad 创建。 |
| `Common/Host/Client` | 已有 typed command、split tick、planner registry 等类，但 proposal/command 仍一对一绑定。 | proposal registry 和 execution registry 分开；一个 proposal 可以产生有不同 scope 的多个 command。 |
| `GameBridge/Build` | 共享工作树已有 proposal/commit 原型和 U59 planning leaf；它们尚未接入可实例化 production root。 | proposal 只实现 `ICommandProposal`；host 通过可回滚 reservation 生成每个 building 的 `BuildCommit`。 |
| native tick | client receive-time native phase、旧 read-only seam 与无 production caller 的 `RunCatchUpTick` 均不能闭合 native execution。`ref float` prefix、`CanonicalNativeStepPlan` 和 adapter source surfaces 已存在，但 native cursor proof/provider composition fail closed；native accumulator 与 producer-owned layout manifest 也没有可验收 persistence。 | `TickStartFrame` 只 arm；它与 lease 携带 versioned `CanonicalNativeStepPlan`。唯一 adapter 通过可控 `ref float dt` 或等价 seam 执行 plan；target manifest 由 ordinary scheduler、batch scheduler、state `InternalUpdate` 三组 candidate context 注解，并经两级 sink guard seal，再与 accumulator/current plan/ordered cursor state 一同 capture/restore/hash；tail catch-up 走同一 generation driver。 |
| generation simulation | `GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、`ProductionGenerationSimulationFactory` 与 native plan/adapter source surfaces 均存在；但没有 valid tick bridge provider 或能从 fail-closed topology 抵达这些 surfaces 的 complete production root/end-to-end composition。 | fresh host Stage A 从 sealed origin 创建 simulation aggregate并绑定 Genesis，J2 后 Stage B 才以同一 driver 加 one control；client 从 verified snapshot one-stage assemble。两端都不从 OnLoad/GameClock 取 tick。 |
| historical P12 paths | 旧 packet/pattern 仍散布在 `Networking/**`、tool/DLC/world patches。 | production 不保留 packet-to-intent 或 P12 decoder path。P12 是被 P13 decoder 拒绝的非权威历史协议；Riptide/Steam 只作为 P13 byte carrier。 |
| lifecycle | `LifecycleRegistry` 已有 Allocated/Bound/Retired/Tombstoned，但 allocate 和 admission 仍混在一起。 | allocation reservation、command-time admission、native bind 三步分离；snapshot 只保存已提交 allocation frontier 和持久 scheduler state。 |
| Debug/Release | non-Debug 项目项已排除完整 `DebugTools/**` 与 `Tests/**`，production source 的禁止标识静态复扫为零；尚未构建、检查 DLL 或 Workshop stage。 | 保留完整 `DebugTools/**` source-root 排除，并让 source/item、IL/Cecil 与 Workshop byte audit 消费同一个 canonical forbidden-marker set，再绑定冻结 DLL、stage 和候选哈希。 |

### 1.3 已核对的 U59 seam 与目标物理边界

下面列的是迁移涉及的 source family 与目标唯一 owner，不把历史文件名当作当前可达性的
证明。本次刷新确认 `U59HarmonyBootstrap`、`U59BuildCommitPlanningAdapter`、
`U59WorldLoadOperationSlot` 和 materialization adapters 已出现；它们仍不能替代完整 composition。
特别是 build planner 的直接 allocation、client receive 路径的 native phase，以及 legacy
patch/packet 调用方残留都必须在 implementation audit 中归零。

下面的唯一 owner 是目标 contract，不能描述为当前集中实现。
`Common`、`Host`、`Client` 和 `Integration` 在 cutover 后不直接引用这些游戏 API；所有调用
集中在 `GameBridge/U59/**` 的精确 adapter，并由启动时的 `U59HarmonyTargetCatalog` 验证完整
签名、重载集合和必要的 IL fingerprint。

| U59 / Unity seam | 迁移涉及的 source family | target 唯一 owner | cutover rule |
| --- | --- | --- | --- |
| `Game.Update()` -> private `Game.SimEveryTick(float)` | local `Time.deltaTime`；private `simDt`、`simSubTick`、`hasFirstSimTickRun`；0/N 个 1/60 substep；每 12 subtick 的 200ms work；原生不持久化。 | `U59HarmonyBootstrap`（唯一 patch registration） -> `U59SimulationLoopAdapter`（唯一 plan executor） -> `U59CanonicalSimulationStatePort`（exact ABI state capture/restore） | `TickStartFrame`/lease 必须给 host-authored versioned plan；prefix 必须可控制 `dt`。无 plan local call skip；catch-up 走相同 adapter。禁止 fixed/default delta、GameClock mapping 或 read-only prefix。 |
| `Game.OnSpawn` | `GamePatch` completion callback，`SaveLoaderPatch` 等待其完成。 | `GameBridge/U59/U59WorldLifecycleAdapter` | 只完成 generation-bound native world-load operation；不自行解除 fence。 |
| `SaveLoader.LoadFromWorldGen`、`SaveLoader.Load(IReader)` | old load patch/helper 分散调用。 | `GameBridge/U59/U59WorldLoadOperationSlot` implements `GameBridge/Loading/INativeWorldLoadPort` | 只在 generation-bound load transaction；旧 load callback routing 删除。 |
| `SaveLoader.Instance.Save`、`SaveLoader.GetActiveSaveFilePath` | old save helper/join-point path 持有。 | `GameBridge/U59/U59SnapshotArtifactAdapter` | 只在 global cut capture；不在 protocol 类中调用。 |
| `Game.StartDelayed`、`MonoBehaviour.StartCoroutine` | `DeterministicGameplayCoroutinePatch` 直接 interception。 | 删除；不存在 generic deferred-native replacement。 | 只有一个 separately proven named U59 domain 具备其 own recoverable/hashable native state 后，才可引入该领域专属合同；不得复活 generic registry、sentinel action 或 no-op catalog。 |
| `BuildingDef.Build`、`TryPlace`、`TryReplaceTile` | current building handlers 分散 native call。 | `GameBridge/U59/U59BuildingNativeAdapter` | 只在已执行 `BuildCommit` 的 command context。 |
| 四个 `GameObject` 返回型 `Util.KInstantiate` overload | `NativeMaterializers` / generic spawn path 直接使用。 | `GameBridge/U59/U59GenericPrefabNativeAdapter` | 只用于明确允许的 generic prefab。 |
| `Substance.SpawnResource` | current native resource handler 直接使用。 | `GameBridge/U59/U59ElementResourceNativeAdapter` | 只在元素资源 command execution。 |
| `Util.KDestroyGameObject` | current lifecycle/destruction path 直接使用。 | `GameBridge/U59/U59DestructionNativeAdapter` | lifecycle 已进入 retire/tombstone 的 execution。 |
| `KMonoBehaviour.OnSpawn/OnCleanUp` | legacy lifecycle bridge / patch 分散注册。 | `GameBridge/U59/U59LifecyclePatchAdapter` | 只报告或 bind 已 admission 的 identity；cleanup 不创建 identity。 |
| global `UnityEngine.Random` | `DeterministicSimulation` 直接 mutation。 | `GameBridge/U59/U59UnityRandomObservationAdapter` | 仅 Debug observation；production deterministic draw 只来自 `RandomStateBridge`。 |

完成建筑使用 `BuildingDef.Build`。通用 `KInstantiate` 没有 construction material、
`PrimaryElement`、`Deconstructable` 等完成建筑的原生初始化语义，不能用于完成建筑。

`GameBridge/U59/**` 是所有**同步权威** U59/Unity/Harmony target reference、patch registration、
native `GameObject` storage 和 native mutation call 的物理边界。无关的 UI/presentation 代码可以
继续使用 Unity，但不得获得 authority command、lifecycle write、journal 或 Ready capability。
其他 `GameBridge` 子目录只定义 platform-neutral policy、immutable identity/DTO 和 narrow adapter
contract；它们不得 import Unity/Harmony 或 expose native object。`MultiplayerMod` 只调用 bootstrap，
不能自行安装游戏 patch。

### 1.4 当前基础类必须纠正的地方

下列问题是源码结构事实，不能被当作实现细节忽略：

| 本次刷新观察到的形状 | 问题 | 本文的收敛要求 |
| --- | --- | --- |
| `IntentRouteIdentity` 同时携带 `CommandKind`、execution `RegistryId` 和 `SyncTargetId`；`SyncRegistration` 同时拥有 proposal decoder。 | client proposal 被错误地绑定到最终 command scope，host planner 无法安全生成 building creation command。 | `ClientIntent` 改为 `ProposalRegistryId + CausalKey + ProposalBytes`；proposal 与 execution registry 分开。 |
| `HostCommandPlannerRegistry` 按 execution `RegistryId` 冻结，`PreparedCommand` 只有 target/payload。 | 一个 plan 被强迫用输入 registration 编码全部输出，无法验证多 command/multi-scope output。 | planner 按 `ProposalRegistryId` 冻结；每个 `PreparedCommand` 显式持有 execution registration，并单独验证。 |
| `U59BuildCommitPlanningAdapter.Plan` 读取 `Assets`/`Grid` 后直接 `LifecycleRegistry.Allocate`。 | planner 在 journal append 前同时改变 allocator 与 lifecycle registry，append failure 不能恢复。 | 拆成只读 placement port、identity reservation port、command-time `Admit` 和 post-append allocation frontier commit。 |
| `ClientSimulatorEngine.ProcessControl` 执行 native phase/hash，`PersistentSimulationLoop` 的 client branch 跳过 original tick。 | transport/control 收到 frame 就可驱动 native simulation，无法证明每端原游戏 tick 的一次性边界。 | `TickStart` 只 arm；lease 型 U59 prefix/original/postfix 完成所有 native execution。 |
| `ProductionComposition` 与 command-plane/codec constructor 已错配；target topology callsite 已存在，但 `CreateConfiguration(exact Harmony)` 以未证明的 native layout manifest/provider composition fail closed。 | production root 无法被完整构造，任何 partial adapter 都不是可验收 runtime。 | `ProductionProcessTopology.CreateConfiguration(exact Harmony)` 是唯一 replacement；旧 composition/input/factory 全部删除，不加兼容 overload。 |
| `LifecycleRegistry` 只有 `Allocate`/`Admit` 两个独立入口，却把 host preallocation 与 client command-time admission 混在同一使用方式。 | creation target 的 lifecycle 时序不明，snapshot/replay 可能重复或遗漏 identity state。 | `EntityIdentityReservation`、`PlannedCreationTargetBinding` 与 command-time `Admit/Bind` 形成唯一 creation path。 |

### 1.5 当前不可冻结的结构性阻塞

下列事实来自当前 checkout 的直接调用链。它们决定 class design 的边界；不能用空
registry、默认 seed、假的 U59 binding 或 legacy packet adapter 把它们绕开。

| 阻塞 | 已观察到的事实 | 目标类合同 |
| --- | --- | --- |
| process topology 未闭合 | stale `ProductionComposition` 仍在。`OnLoad` 已将 `ProductionProcessTopology.CreateConfiguration(exact Harmony)` 作为 target callsite，但该 surface 因未证明的 native layout manifest/provider composition terminal，尚未形成可运行 topology。 | topology 内部创建 exact process identity graph、native runtime、catalog/codec/policy、root/session、proposal ingress/policy bind；configuration 委托 install/teardown。 | 缺 leaf 或顺序不符即拒绝；无 public leaf bag、interface、compatibility overload。 |
| stale descriptor/component graph | World execution 已改用 `SyncCommandDescriptor`，且 `ProductionNativeRuntimeFactory` 已是唯一目标 U59 bundle creator；但现有 `ProductionComposition` 仍引用 stale component/constructor graph。 | authority execution 使用 `SyncCommandDescriptor`；Harmony interception 使用 `SyncMethodDescriptor`；U59 bundle 只来自 `ProductionNativeRuntimeFactory`。 | 当前 graph 在 atomic composition rewrite 前不能宣称 compile/runtime 可达；不得恢复 `BootstrapCatalogs` 或假 wrapper。 |
| session artifact 不能伪装成 Protocol 13 journal | `CanonicalSessionArtifactSource`、host/client source wrapper 已出现，但 provider 和 lifecycle bridge wiring 尚未出现。artifact 内是 exact legacy wire frames，不是 `CanonicalAuthorityEnvelope`。 | `CanonicalArtifactLifecycle` 只发布已 seal 的 artifact；两个 typed input provider 只能提供可验证的 Protocol 13 snapshot/envelope lineage。non-empty legacy tail 没有真实 P13 lineage 时必须拒绝 seed/start materialization。 |
| generation graph 不完整 | loop binding slot、assembly coordinator、canonical native plan、state port 与 adapter source surfaces 均存在；但没有 proven valid tick-origin/bridge provider、native layout manifest/provider composition，或 `RunCatchUpTick` production caller，因此 complete production root/runtime path 未闭合。 | coordinator 对 fresh host 执行 private Stage A/Stage B，对 client 执行 verified-material one-stage assembly；只有 Stage B/client normal bind 涉及 control/root/session publication。 | 缺经过证明的 provider/composition、bridge/state proof 或 tail-catch-up caller 时维持 `NO-GO`；不使用 OnLoad、GameClock、local delta 或 default state。 |
| admitted World mutation 集合超过 native mapping | `U59BuildingConfigurationHandlers` 只覆盖一小组 exact ID，legacy/patch ingress 仍可产生更多 config family。host-native spawn/incubation 也仅有 contract，没有 installed admission port 或 patch callsite。 | `IBuildingConfigurationAdmissionPort` 必须在 revision reservation/journal append 前拒绝无 exact U59 handler 的 ID。Harmony/U59 patch 只构造 `HostNativeObservationCapture` 并调用 GameBridge-owned `IHostNativeObservationCapturePort`；Host 在 `AuthorityTransactionGate` 内验证 raw capture、签发 authority context，并构造 `HostNativeObservation`。Host-side `IHostNativeObservationPort` 再把它转为 prepared command；capture、observation 和 admission seam 都不能 materialize、append journal 或直接发送。 |
| Protocol 12 与 13 同时存在 | typed authority plane 固定 Protocol 13，旧 `Networking` session/handshake 仍留有 Protocol 12 状态。 | production 删除 P12 decoder/authority path。P12 只作为被 P13 拒绝的历史协议名称；Riptide/Steam 只承载 P13 bytes。Protocol 13 不接受兼容性假装升级。 |
| peer authority lease 没有唯一 owner | 现有 `HostAuthoritySeed` 只保存 `PeerReplayState`；草案 `ProductionAuthorityPeerLease` 另存明文 reconnect token 和 `bool Live`，两份状态的 rotate/Ready 不能原子化。 | `HostPeerAuthorityLeaseLedger` 成为 Host 唯一可写 aggregate。它持有 binding、credential verifier lineage、tail/receipt、Ready proof 与 live ownership；Integration 只验证当前 transport binding 和发送 immutable frame。 |
| U59 incubation ingress 的 declaring type 错配 | installed U59 的 `GoTo(StateMachine.BaseState)` 声明在 `StateMachine.Instance`，不是 `IncubationMonitor.Instance`；用派生 receiver 的 reflection 能找到继承方法，却会让 exact catalog 的 `DeclaredOnly` 校验失败。 | `world.incubation.go-to` 的 `SyncMethodDescriptor` 以 `StateMachine.Instance.GoTo(StateMachine.BaseState)` 为 target，另把 `IncubationMonitor.Instance` 作为 receiver classification。没有 exact target 时 module 不注册。 |
| immigration data plane 尚无可信 offer producer | 当前 legacy UI 能持有 `ITelepadDeliverable`，但没有 P13 host-owned offer snapshot、delivery materializer 或 revision source；UI preview 不能生成权威 offer。 | `ImmigrationOfferLedger` 与 `U59ImmigrationOfferObservationPort` 必须先提供 exact offer snapshot/commitment，再允许 `ImmigrantSelectionCommit` 或 reshuffle command 注册。没有 producer 时维持 fail-closed。 |

### 1.6 P13 session reachability、长期 provider slot 与唯一 owner

当前 `OnLoad -> Install` 的未配置异常、retired `GameServer.Start()`、没有 persistent transport
pump、没有 concrete semantic snapshot seal、没有 P13 hello/admission producer，以及没有 authenticated
client projection、canonical native plan、generation observer/bridge 和 native tail catch-up 都是
`NO-GO`。下表固定 value type、port、slot 与 adapter 的 owner。`OnLoad` 只构造 process topology 与
unbound slot；generation simulation、P13 control、issuer、transport lifecycle、admission/client
activation 和 DTO 只由 generation assembly coordinator 在 exact verified material 后创建/绑定。

| 层 | 类 / contract | 职责与拒绝边界 |
| --- | --- | --- |
| `Common/Session` | `P13ClientHello` | 只携带 `protocol = 13`、game build id、proposal/execution registry fingerprint、frozen mod/DLC build manifest 与 optional opaque reconnect proof。wire sender、legacy client id、P12 metadata 或 `ProtocolVerified` 不能写入其 authority identity。 |
| `Common/Session` | `P13ClientAdmission` | Host 签发的 immutable control value：`LogicalPeerId`、exact `ClientEpochLease`/`ConnectionBinding`、canonical snapshot manifest + artifact identity/transfer reference、initial `AppliedSimulationReceipt`、initial `JournalPrefixCommitment`、explicit capacities 与 `ReadyCommitToken`。 |
| `Common/Session` | `P13ReconnectCodec` | canonical P13 reconnect request/response codec；只编码 opaque proof 与 P13 binding/replay fields，不能把 P12 token、packet registry metadata 或 transport-local numeric id 升格为 credential lineage。 |
| `Host/Joining` | `IP13SessionAdmissionPort` + `HostPeerAuthorityLeaseLedger` | generation-owned host-only P13 control entry。one exact `IP13AuthorityAdmissionMaterialIssuer` instance 同时注入 `P13SessionAdmissionPorts` 与 production authority runtime ports。initial verifier 在所有 nonterminal persisted leases 中唯一；reconnect request/reservation 显式携带 `PriorLease + Replacement`，issuer 独立验证 prior proof/lineage/revision/binding/tail/receipt。facts 绑定由 one verifier 创建的 exact snapshot-transfer identity。transport 只传 trusted identity 与 immutable bytes。 |
| `Host/Authority` | `HostAuthorityLifecycleBindingSlot` | `OnLoad` 创建的 long-lived real slot。它只在 fresh-host genesis snapshot/journal/seed 已由 exact world-ready transaction 产生后绑定 `HostAuthorityCoordinator`；unbound、stale generation 或 incomplete seed 均拒绝 activation。 |
| `Host/Joining` | `HostBootstrapWorldLoadFence` | shared `WorldLoadLifecycleStateMachine` 上的 host-bootstrap owner。UI 只能请求它 arm `WorldLoadOperationGeneration`/`WorldLoadCapability`；它不从 `ShouldHostAfterLoad`、legacy role 或 raw `long` 推断 host state。 |
| `Client/Session` | `AuthenticatedClientSessionProjectionSlot` | `OnLoad` 创建的 long-lived real projection source。它只接受 exact `P13ClientAdmission` 与 current `TrustedTransportIdentity`，验证 binding/generation、snapshot、两份 fingerprint、receipt/prefix coverage、capacities 与 Ready token；disconnect、reconnect reservation、rotation 或 terminal ingress 立即 invalidate。 |
| `Integration/Transport` | `IP13SessionHandshakeTransportPort` + `P13ClientHandshakeDriver` | exact current connection/generation 上发送/接收 hello、admission、reconnect control bytes。driver 只在 transport 给出 `TrustedTransportIdentity` 后发送 hello，并把 verified admission 交给 client projection slot。它不经过 `GameStateRequestPacket`、`ProtocolVerified` 或 `PacketHandler.CurrentContext`。 |
| `Host` | `FreshHostGenesisBootstrapExecutor` + `FreshHostGenesisOrigin` / `Preparation` / `Result` / `ExecutionPorts` | executor 位于 normal host coordinator 之前，只接受 exact world-ready origin。它临时绑定 `CanonicalControlExecutionSlot` sink，以 registered simulator/state hash 执行 CUT，随后 capture/publish，并以同一 snapshot reference + manifest 形成 seed、entropy、cut hash 和 retained TickStart/TickCompletion tail。公开 activation 输入没有 raw `CanonicalSnapshotCaptureRequest`。 |
| `Integration/Runtime` | `ProductionGenerationSimulationFactory` | 唯一 per-generation simulation-state creator。fresh host 只接受 exact completion/J0 后 sealed origin；client 只接受 verified `CanonicalSnapshot + SnapshotGeneration`。创建 tick bridge、deterministic/native state/seal 和 role driver；不创建 P13 control。 |
| `Integration/Runtime` | `P13GenerationAssemblyCoordinator` | topology-owned、两个 factory 的唯一 caller。fresh Stage A 私有持有 simulation aggregate并绑定 Genesis，J2 result 后 Stage B 用同一 driver 构造/publish runtime；client one-stage。failure 清 exact loop state并 dispose unpublished aggregate；terminal order 不变。 |
| `Integration/Bootstrap` | `GenerationSimulationLoopBindingSlot` | process-owned internal sink。Detached ordinary PassThrough；Binding/Loading/Terminating Skip；Genesis 仅 exact registered ControlCut J1；Bound normal exact driver。promotion 保留同一 reference并校验 generation。 |
| `GameBridge/U59/Simulation` | `CanonicalNativeStepPlan` + `U59CanonicalSimulationStatePort` + target `U59NativeLayoutProducerTargetCatalog` / `U59NativeLayoutProducerContext` / `U59NativeLayoutSinkGuards` / `U59NativeLayoutManifest` / `U59NativeLayoutTransition` / `ICanonicalNativeLayoutPort` | plan 是 host-authored/versioned，进入 `TickStartFrame` 与 lease。state port 依 exact U59 ABI capture/restore accumulator、current plan、layout manifest 和 ordered bucket cursors。catalog 覆盖 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>`、state `InternalUpdate`；context-bound `ManifestEntry` 只发 slot，两级 guard 完成 sink permit。fresh/client/successor layout 分别经 `SealFresh`、`RequireClientLayout`、`BeginSuccessor`、`SealSuccessor`；缺 proof 时不得省略 cursor 或伪造 layout key。 |
| `Integration/Transport` | `ProductionP13SessionControlFactory` + `P13SessionControlSlot` + bind-once `P13SessionTerminationSlot` | control 只由 generation assembly coordinator 创建和发布，explicit activation 发生在完整 bind 后。`TryPump` 只有 `Unbound/Pumped/Faulted`；fault 依次 terminalize dispatch、Stop、clear carriers、调用 termination port，之后无 tick/retry。termination 汇入 coordinator 的 exact-generation teardown；prebind termination fail closed。 |
| `Networking/Transport` | Steam/Riptide P13 byte carriers | 只承载 `P13WirePayload` 的 `{SessionControl, Authority, ClientIntent, Ready}`，且只有 generation lifecycle 能发送。Steam lobby callback 只校验并捕获 typed lobby fact；不调用 activation、不启动 adapter、不推导 config、不建立 P13 authority。 |
| `GameBridge/U59/Loading` | `U59WorldLoadOperationSlot` + `ProductionSemanticSnapshotSealSource` | operation slot 只把已 arm 的 exact load operation 附着到 U59 prefix/postfix/`Game.OnSpawn`，不推断 role。semantic source 只从 frozen real grid/world、lifecycle binding、两份 fingerprint、native simulation state 与 domain-ledger contributors 产生 seal；empty bytes、empty contributor registry、native-save digest alone 或 synthetic frontier 均拒绝 capture。 |

`ProductionProcessTopology.CreateConfiguration(exact Harmony) -> Configure -> Install()` 可以安装一个
process identity graph 已闭合、所有 session slot 仍 unbound 的 persistent root，并把 runtime 一次安装到
Detached loop slot；它不要求 `OnLoad` 已有 session artifact、peer lease、snapshot、client admission 或
tick origin。session activation 只发生在 coordinator 从 fresh-host sealed material 或 client verified
material 完成对应 assembly 之后。fresh host 的 Stage A 只发布 private genesis execution capability，不发布
P13 control/session fact；Stage B 在 J2 result 后才发布 complete runtime。每次终止均由 coordinator 按固定
teardown order 销毁 control 和 simulation；同一对象不得 restart/rebind，transport family 也不得原位切换。
任何 default/no-op slot、legacy session field、P12 proof 或 synthetic seed 使 construction 或 bind 拒绝。

这些是当前的 `PARTIAL / NO-GO` 原因。它们不是在这一轮通过文档“补齐”的实现，也不授权
提前运行 build、LAN、Steam、Release 或 Workshop 验收。

## 2. 领域语言与身份域

术语不可互换。所有 wire identity 都有稳定域和明确零值规则。

| 术语 / 类型 | 含义 | 约束 |
| --- | --- | --- |
| `ClientIntent` | typed UI 或 Harmony proposal source 提交的未授权提案。 | 不含 authority sequence、scheduled tick、transport identity 或可执行 game object。 |
| `ONIScheduledCommand` | host 已接受并安排到一个模拟 tick 的不可变命令。 | 不是 transport packet；一个 command 只描述一个 domain mutation。 |
| `AuthorityFrame` | journal 的一个带 ordinal 的 canonical wire envelope。 | bytes、frame digest 和 journal prefix 均不可变。 |
| `JournalPrefixCommitment` | authority 已发布的全局 frame-byte 前缀。 | 证明字节顺序；不证明任何 peer 已执行。 |
| `TailAcceptedCursor` | peer 的内部无回调 outbox 已接管 frame 的事实。 | 不等于 socket delivery、ACK 或 execution。 |
| `AppliedSimulationReceipt` | 一个 simulator 已在规定 tick phase 执行到的 command/tick frontier。 | 只在 semantic execution 和 state hash 成功后前进。 |
| `TickStartFrame` | host 冻结 tick `T` 的可执行 command prefix 与 versioned `CanonicalNativeStepPlan`。 | 必须在任何 peer 执行 `T` bucket/native phase 前收到并验证；不接受 local delta 或 default plan。 |
| `TickCompletionFrame` | host 完成 tick `T` 的声明。 | `LastExecutedSequence` 从 scheduler 派生；携带状态 hash/seal。 |
| `LogicalPeerId` | 跨 reconnect 保持的参与者身份。 | transport player id 和 connection generation 不可替代它。 |
| `ConnectionBinding` | 当前 transport connection、binding id、connection generation 的组合。 | 只由 session/reconnect transaction 写入。 |
| `HostPeerAuthorityLease` | Host 对一个 logical peer 的 generation-scoped 权威会话 aggregate。 | 绑定、credential verifier、tail/receipt、Ready proof 与 live ownership 由同一 Host ledger 原子写入；不能拆成 Integration 的 token/bool map。 |
| `P13ClientHello` | client 在获得 exact `TrustedTransportIdentity` 后提交的 Protocol 13 admission request。 | protocol/build/两份 registry fingerprint/mod-DLC manifest 必须等于 frozen configuration；optional reconnect proof 仍是 opaque value。P12 handshake、`ProtocolVerified`、legacy client id 与 packet metadata 不构成其字段来源。 |
| `P13ClientAdmission` | Host 对 one current logical peer/connection generation 的 immutable P13 session admission。 | 包含 exact binding、snapshot identity、initial receipt/prefix、capacities 与 Ready token；只能由 `IP13SessionAdmissionPort` 在 Host gate 内签发。 |
| `P13ReconnectCodec` | P13 reconnect request/response 的 canonical codec。 | 只传 opaque proof 和 verified P13 lineage；不升级 P12 credential、transport-local number 或 legacy barrier。 |
| `P13SessionControlResult` / `P13SessionFailure` | P13 handshake/control seam 的 structured outcome 和安全 failure detail。 | code/detail id 有界、无 secret；错误不会降级成 `bool`、log-only 或 generic packet error。 |
| `NativeMaterializationOutcome` | GameBridge execution 对 pre-native rejection 或 post-native failure 的 value-only outcome。 | 不携带 native object；post-native failure 必须关联 terminal/poison path，不能走 heuristic rollback。 |
| `ReconnectCredentialProof` / `ReconnectCredentialVerifier` | 客户端提交的 opaque reconnect proof 与 Host 持久化的不可重放 verifier/lineage。 | wire 不携带可复用 host secret；credential、connection generation、capability、barrier 和 tail owner 一次 rebind 同时轮换。 |
| `SessionRandomRoot` | 源于已加载 U59 save 的 stable colony identity 的 session master seed 和 stream state。 | host 只在成功 load/worldgen 后捕获；client 只从 canonical snapshot 恢复，不能本地重推 seed。 |
| `ImmigrationOfferSnapshot` | 一个 Telepad 当前可交付 offer 的 host-owned immutable value projection。 | offer identity、option ordering、delivery shape 与 commitment 同时冻结；generation/reshuffle 的 random provenance 属于 offer commit，不属于 selection execution。它不保存 Unity/`ITelepadDeliverable`。 |
| `SyncCommandDescriptor` | 已排程 typed command 的稳定 handler identity、execution schema 和 binding fingerprint。 | 不含 declaring type、method name、native parameter 或 Harmony target id；只用于 authority execution registry。 |
| `HarmonyIngressDescriptor` | 已安装 native/Harmony interception 的精确方法身份。 | 以 `SyncMethodDescriptor` 表示；不作为 `ONIScheduledCommand` 的 execution descriptor。 |
| `CanonicalSessionArtifact` | post-reload seal 后才可读取的 native save、cut identity 和 exact legacy frame evidence。 | 它不是 Protocol 13 journal、receipt 或 seed；非空 legacy tail 不能靠 ordinal/sequence 转换为 P13 prefix。 |
| `CanonicalEpochGeneration` | journal、global cut、prefix anchor 与 reconnect lineage 的 generation。 | 不能与 snapshot/load generation 比较、派生、转换或共用 raw `long`。native artifact identity 从其 prefix anchor 派生。 |
| `SnapshotGeneration` | snapshot transfer 与 native load/restore operation 的 generation。 | `P13SnapshotManifestIdentity` 显式绑定该值和 canonical generation；load/restore 原样转发 exact typed value。 |
| `P13SnapshotManifestIdentity` | snapshot 的 canonical wire identity，绑定 snapshot/build、`SnapshotGeneration`、`CanonicalEpochGeneration`、prefix anchor、fingerprints 与 digest。 | 它不是 `CanonicalSnapshot` 内容；两个 generation 字段不可互相填充。 |
| `CanonicalNativeStepPlan` | host 对一次 canonical tick 的 versioned native execution plan。 | 进入 TickStart/lease/snapshot/hash；不从 `GameClock`、local `Time.deltaTime`、固定 delta 或零值生成。 |
| `WorldLoadOperationGeneration` / `ConnectionGeneration` / `CoordinatorProgressRevision` | native operation、transport binding 和 coordinator publication progress 的独立时间轴。 | 公共 seam 使用不同 value type；禁止 raw `long` 跨域比较或赋值。 |

### 2.1 Protocol 值对象

`Common/Protocol` 不依赖 Unity、Harmony、Riptide、Steam、`Networking` 或 `DebugTools`。

| 类 | 字段 / 接口 | 不变量 |
| --- | --- | --- |
| `CommandKind` | 正数 `int` value object。 | 不是 enum；值一旦发布不可重排。每个值恰好对应一个 frozen `RegistryId`。 |
| `CommandScope` | `Global`、`World`、`Entity`、`Building`、`CellRange`。 | scope 与 `SyncTargetId` 的字段组合严格匹配。 |
| `RegistryId` | stable canonical string。 | 绑定 descriptor、payload schema、target resolver、executor 和 fingerprint。 |
| `SyncTargetId` | scope、world、net id、lifecycle revision、**`int PrefabHash`**、cell range。 | entity/building 使用正 net id、revision、非零 prefab hash；cell range 显式带 world 和有序 cell；不得传 bare net id。 |
| `ImmutablePayload` / `ImmutableDigest` | owned bytes、SHA-256。 | constructor deep-copy；外部无法修改内部 bytes。 |
| `ONIScheduledCommand` | protocol version、generation、scheduled tick、sequence、kind、scope、target、source peer、causal key、typed command bytes、registry id。 | generation/sequence/kind 为正；scope 等于 target scope；causal key 有界且不可变；source peer 来自 trusted ingress。 |
| `CanonicalAuthorityEnvelope` | protocol/schema version、generation、frame ordinal、frame kind、exact body bytes、prior-prefix identity、resulting last-command sequence。 | frame identity、body 与 prefix derivation carrier 全部进入 canonical envelope bytes 和 frame digest；接收端不接受 envelope 外的 prefix proof。 |
| `AuthorityFrame` | generation、ordinal、kind、canonical bytes、frame digest、`JournalPrefixCommitment`。 | ordinal 连续；同 ordinal 只能重复相同 bytes；它没有 peer execution 语义。 |
| `TickStartFrame` | tick、`ExecutableThroughSequence`、scheduler/RNG version、`CanonicalNativeStepPlan`。 | tick bucket 与 native plan 已冻结；所有 sequence `<= ExecutableThroughSequence` 的 command schedule 不晚于 `T`。 |
| `TickCompletionFrame` | tick、`LastExecutedSequence`、state hash、scheduler/RNG state version、required journal prefix identity。 | 仅由 host execution 完成后产生；required prefix 是已从更早 canonical envelope bytes 推导出的完整 identity，不接受 ordinal 或 side-channel digest 替代。 |
| `JournalPrefixCommitment` | generation、frame ordinal、last published command sequence、prefix digest。 | 每个 authority frame append 一次；不称为 `CommandReceipt`。 |
| `TailAcceptedCursor` | peer、binding revision、journal commitment。 | 只在 internal outbox reservation commit 后写入。 |
| `AppliedSimulationReceipt` | peer、generation、completed tick、last executed sequence、state hash、required journal commitment。 | 只在 target resolution、registered execution、native phase 与 state hash 都成功后前进。 |

### 2.2 canonical envelope 的 prefix 证明

`CanonicalAuthorityEnvelope` 采用非循环的 `JournalPrefixDerivationCarrier`。carrier 在 wire 上包含
完整 `PriorPrefixIdentity(generation, frame ordinal, last published command sequence, prefix digest)`
和 `ResultingLastPublishedCommandSequence`。当前 frame 的 protocol/schema version、generation、
ordinal、kind、body length 与 exact body bytes 同样属于 canonical envelope bytes。它们共同进入
frame digest，并由 trusted host binding 的 transport provenance 覆盖。

发送端和接收端只能用 frozen `JournalCommitmentCodec.Append(prior, authenticated frame identity,
exact body bytes, resulting last-command sequence)` 推导当前 `JournalPrefixCommitment`。发送端 append
前要求 `prior` 等于 journal head；接收端要求它等于本地 `JournalReceiveCursor` 的 exact commitment，
再验证 ordinal 连续、frame-kind 对 resulting sequence 的规则和 full-envelope frame digest。全部通过后
才能把 frame 写入 immutable buffer 并推进 receive cursor。genesis frame 的 `prior` 来自 snapshot/cut
manifest 中的 exact commitment，不使用零值猜测。

任何 frame body 引用更早的 authority prefix，都要携带该 prefix 的完整 identity。典型例子是
`TickCompletionFrame.RequiredJournalPrefix`：它必须与接收端先前从 canonical envelope bytes 推导并
保存的 commitment byte-exact 相等。实现不得从 ordinal、当前 journal head、page metadata、ACK、
transport connection 或另一条 control message 合成缺失字段；也不得用 envelope 外的 side-channel
proof 推进 receive cursor、`AppliedSimulationReceipt` 或 Ready。

`ProtocolCompatibility` 在新数据面 cutover 时升为 **Protocol 13**。Protocol 12 是非权威历史协议；
其 handshake/admission/payload 在 P13 decoder 阶段拒绝，不存在 production P12 decoder path。
Steam/Riptide 是 P13 byte carrier，不是“P12 transport”；P12 field、proof、role、token 或 metadata
不能填充 P13 state。
Release candidate 的 packet count、registry fingerprint、wire manifest 和 protocol version 从同一 frozen
catalog 生成，不保留旧的常量计数假设。

## 3. 目录与依赖方向

目录镜像 RWMT 的责任分离：`Common` 保持纯 protocol/registry，`Host` 承担 RWMT server analogue，
`Client` 负责接收/执行，`GameBridge/U59` 是真实 external adapter，`Integration/Bootstrap` 只组装
process graph，`Integration/Runtime` 只创建 generation graph，`Transport` 只承载 authenticated bytes。
ONI 的 host authority 与游戏同进程运行，不添加一个假的 network `Server` project。

```text
ONI_Together/
  Multiplayer/
    Common/
      Protocol/         # 纯值对象、canonical codec、fingerprint
      Syncing/          # proposal/execution descriptor、typed registration、execution contracts
      Session/          # logical peer、P13 hello/admission/reconnect codec、connection-independent identities、WorldLoadLifecycleStateMachine
      Persistence/      # snapshot manifest、commitment、semantic seals
      Control/          # IIntentPort / IReadOnlyQueryPort，禁止 debug types
    Host/
      Authority/        # HostAuthorityCoordinator、gate-owned commit、authority lifecycle binding slot
      Genesis/          # FreshHostGenesisBootstrapExecutor + Origin/Preparation/Result/ExecutionPorts；pre-host-authority，无 transport/UI
      Scheduling/       # HostTickScheduler、tick buckets、host simulator drive
      Joining/          # P13 admission、peer lease ledger、HostBootstrapWorldLoadFence、cut、tail/receipt、reconnect、Ready host state、HostWorldReloadFence
      Transport/        # internal outbox reservation；不做 network I/O callback
    Client/
      Receiving/        # JournalReceiveCursor、buffer、transport provenance
      Simulation/       # client simulator drive、apply cursor、epoch-bound hash、receipt
      Joining/          # snapshot load、tail replay、Ready client state
      Session/          # client epoch、AuthenticatedClientSessionProjectionSlot、ClientWorldLoadFence、world-load binding
    GameBridge/
      Composition/      # ProductionNativeRuntimeFactory；唯一 U59 runtime-bundle creator
      Entity/           # value-only lifecycle、identity、materializer policy、tombstone
      Build/            # 无 Unity 类型的 building policy/materializer contract
      World/            # value-only native capture facts、receiver classification、ingress handoff contract
      Simulation/       # mutation gate、RNG、state hash、simulation contract
      Loading/          # INativeWorldLoadPort、snapshot/load policy and artifact contract
      U59/              # 唯一同步权威 U59/Unity/Harmony 调用：catalog、patch、native adapter
        Entity/         # instantiate/resource/destroy/lifecycle patch adapter
        Build/          # BuildingDef adapter
        Simulation/     # SimEveryTick patch、CanonicalNativeStepPlan executor、U59 accumulator state port
        Loading/        # SaveLoader/artifact adapter、U59WorldLoadOperationSlot、semantic snapshot seal source
        Harmony/        # exact U59 method catalog and ingress patch registration
        World/          # world-state/native-event adapters
        Social/         # immigration/schedule/policy adapters
        Dlc/            # DLC object adapters
    Integration/
      Transport/        # P13 envelope、trusted carrier mapping、per-generation control factory/lifecycle/activation/termination
      Presentation/     # after-Ready resync / ephemeral classification
      Runtime/          # P13GenerationAssemblyCoordinator、ProductionGenerationSimulationFactory、P13GenerationRuntime
      Bootstrap/        # ProductionProcessTopology、GenerationSimulationLoopBindingSlot、persistent root、process install/teardown
    DebugTools/         # Debug build only; typed mailbox/CLI/query adapter
```

允许的方向：

```mermaid
flowchart LR
  Common["Common"]
  GameBridge["GameBridge"] --> Common
  Host["Host"] --> Common
  Host --> GameBridge
  Client["Client"] --> Common
  Client --> GameBridge
  Integration["Integration"] --> Common
  Integration --> Host
  Integration --> Client
  Integration --> GameBridge
  Debug["Debug only"] --> Common
  Debug --> Integration
  Release["Release DLL"] -. excludes .-> Debug
```

禁止的方向：

- `Common` 引用 Unity、Harmony、Riptide、Steam、legacy `IPacket` 或 `DebugTools` namespace；
- `GameBridge` 引用 transport、Ready、journal、`PacketSender` 或 legacy timeline；
- `Host` 与 `Client` 相互引用；
- `Command executor` 调用 `PacketSender`、journal、Ready、reconnect 或 scheduler；
- transport callback 直接写 world、identity、Ready 或 canonical state；
- Release 源码或 metadata 引用 `Debug`、`DebugTools`、`AgentBridge`、`AgentControl`。

## 4. 同步注册与 typed execution seam

RWMT 的 `Sync` 将注册成员与 Harmony patch 放在同一体系。ONI 不接受自动反射暴露任意
游戏方法；每一个动作都必须有显式 registration。native interception 与已排程 command execution
使用不同 descriptor，避免把 U59 adapter method name 伪装成 Harmony target。

### 4.1 `SyncRegistry`

`SyncRegistryBuilder` 在 bootstrap 中构造 registry，`SyncRegistry` 在 handshake 前冻结。
每个 registration 由下列类组成：

| 类 | 职责 | 必须具备的内容 |
| --- | --- | --- |
| `ProposalRegistryId` / `ProposalRegistration<TProposal>` | 未授权意图的稳定入口。 | proposal codec、proposal scope、authority policy、允许产生的 execution registry 集合；它不复用 `RegistryId`，也不携带已分配 command target。 |
| `SyncCommandDescriptor` | 已排程 authority command 的执行身份。 | stable handler id、execution schema id、binding fingerprint；key 由 handler id 派生；不含 native method identity。 |
| `SyncMethodDescriptor` | 精确 native/Harmony ingress 方法协议。 | declaring type、method、参数类型、return policy、U59 binding fingerprint；只属于 ingress catalog。 |
| `HarmonyExecutionPermit` | command executor 进入一个精确 native ingress 时的短生命周期 permit。 | 绑定 current `CommandExecutionContext`、ingress binding key、generation/tick/sequence；不可序列化、不可缓存、不可授权其他 ingress。 |
| `SyncFieldDescriptor` | 版本化领域字段更新。 | field revision、read adapter、apply adapter、value schema；禁止通用 reflection write。 |
| `SyncDelegateDescriptor` | 可重放回调。 | target/capture codec；禁止 closure、Unity graph 和 arbitrary delegate serialization。 |
| `SyncRegistration<TPayload,TTarget>` | 一个**已排程 command**的封闭 typed binding。 | `SyncCommandDescriptor`、registry id、kind、scope、command codec、payload-aware target resolver、executor、authority policy；不解码 UI proposal。 |
| `ICommandPayload` | command payload marker。 | 每个 payload 是 immutable domain DTO；没有 `IPacket` 或 raw dispatch context。 |
| `ICommandProposal` | host planning 前的 proposal marker。 | 和 `ICommandPayload` 是两个不兼容的 marker；一个类型不能同时实现二者。 |
| `IResolvedSyncTarget` | 已验证的执行 target marker。 | 只含 `SyncTargetId` 和 value-only resolution facts；不含 `GameObject`、Unity object 或 U59 type。 |
| `INativeTargetHandlePort` | policy 到 native object 的窄 bridge。 | public members 不暴露 Unity type；实现和唯一 opaque handle 均在 `GameBridge/U59/**`。 |
| `INativeWorldLoadPort` | `SnapshotLoader` 到 native save/load 的窄 bridge。 | 位于 `GameBridge/Loading`，唯一实现是 `GameBridge/U59/U59WorldLoadOperationSlot`；只接受 immutable artifact identity/read port、generation 和 value-only request，返回 typed success/failure；不暴露 Unity/U59 type，不直接改变 `WorldLoadDispatchGate` phase、Ready/session/journal。 |
| `ITypedCommandExecutor<TPayload,TTarget>` | 唯一 domain executor。 | 只接收 matching typed payload/target 和 `CommandExecutionContext`。 |
| `SyncCommandDescriptorValidator` | authority registry startup validator。 | 验证 handler/schema id、derived binding key、fingerprint、registration uniqueness 与 command binding schema；不能把 unknown descriptor 默认判为 valid。 |
| `U59HarmonyIngressValidator` | ingress catalog startup validator。 | 只验证 `SyncMethodDescriptor` 与 target catalog 的 `MethodInfo`、overload、return policy、fingerprint 完全一致。 |

`ProposalRegistry` 与 `SyncRegistry` 同时在 handshake 前冻结。前者按
`ProposalRegistryId` 解码 `ICommandProposal`，后者按 `RegistryId` 解码并执行
`ICommandPayload`。两者的 fingerprint 都写入同一个 frozen candidate manifest。这样
`BuildProposal` 可以是 `CellRange` proposal，而 host 计划出的每个 `BuildCommit` 都是独立的
`Building` command；不需要伪造一个 client 已知的 building NetId。

registry 内部可用 erased adapter 存放不同的 generic registration；它在构造时验证
`TPayload`/`TTarget`。公开 `Common` seam 只能传递 `ICommandPayload`、
`ICommandProposal` 和封闭的 `IResolvedSyncTarget`。`object`、`Type.Invoke`、通用 packet
switch、任意 reflection write 和未注册 delegate 不属于该 seam。

`SyncRegistryFingerprint` 以 sorted canonical descriptor identity 计算，写入：

- handshake compatibility；
- `CanonicalSnapshotManifest`；
- journal/cut plan；
- Release audit 和 frozen candidate manifest。

任何 fingerprint、protocol、game build、DLC、registry id、codec schema 或 target scope
不匹配都在 world ownership 前拒绝。

`SyncCommandDescriptor` 的公开形状保持很小，复杂度留在 frozen registry construction 内：

```csharp
public sealed class SyncCommandDescriptor : SyncDescriptor
{
    public string HandlerId { get; }
    public string ExecutionSchemaId { get; }

    public SyncCommandDescriptor(
        string handlerId,
        string executionSchemaId,
        string bindingFingerprint);
}
```

`BindingKey` 由 `command::` 加 `HandlerId` 规范派生，不能由调用方另传。canonical identity
必须包含 descriptor kind、handler id、schema id 和 fingerprint。registry builder 从 command codec、
target binding 与 executor ABI 计算 `ExecutionSchemaId`/fingerprint，再拒绝不同 binding 复用同一
handler id。这样 `world.assignment.execute.v1`、`social.schedule-add.execute.v1`、
`dlc.studyable.execute.v1` 可以稳定进入 candidate fingerprint，却不会要求 U59 中存在同名方法。

### 4.2 Harmony 的三个明确模式

Harmony ingress 与 authority execution 是两个相邻但不重叠的 catalog：

```text
real U59 method/property
  -> U59HarmonyIngressCatalog + SyncMethodDescriptor
  -> Harmony proposal capture -> ClientIntent
  -> host-native raw capture -> HostNativeObservationCapture
      -> GameBridge-owned IHostNativeObservationCapturePort
      -> [Host AuthorityTransactionGate] validate raw capture and issue authority context
      -> HostNativeObservation
      -> IHostNativeObservationPort
      -> IHostNativeAuthorityAdmissionPort
      -> HostAuthorityCoordinator

canonical ONIScheduledCommand
  -> SyncRegistry + SyncCommandDescriptor
  -> typed target resolver -> ITypedCommandExecutor
  -> narrow U59 native port
```

`U59HarmonyTargetCatalog` 只保存上半图的真实 target。`WorldExecutionCatalog`、
`SocialExecutionCatalog` 和 `DlcExecutionCatalog` 不得把 adapter 的 `Apply(...)` 或 wishful
`ApplyXxx(...)` 放入该 catalog；它们使用 `SyncCommandDescriptor`。`SyncFieldDescriptor` 和
`SyncDelegateDescriptor` 也不能成为绕过 command registry 的 generic execution path。

已注册 Harmony ingress 只有三个模式：

1. **proposal mode**：没有 `CommandExecutionContext`。它从已注册 native call 捕获
   stable domain arguments，构造 `ClientIntent`，提交 `IIntentPort`，并跳过原方法。
   host 本地 UI 与 remote client 都走同一 admission path。
2. **host-native capture mode**：host-side U59/Harmony patch 只读取 exact native facts，构造
   value-only `HostNativeObservationCapture`，并调用
   `IHostNativeObservationCapturePort.Capture(...)`。capture 只含 receiver classification、canonical
   native parameters、world/prefab facts、ingress descriptor/fingerprint 和 local correlation；它不含
   authority/gate proof、causal ticket、`RandomStreamId`、reservation identity、sequence 或 journal
   state。patch 不构造 `HostNativeObservation`，不分配或推导 identity/RNG，不预留，不 journal，不
   materialize，不写 peer lease，也不发送。Host 的 capture-port implementation 在
   `AuthorityTransactionGate` 内验证 raw capture，创建 authority/gate proof、causal ticket、
   `RandomStreamId` 与 reservation 或 existing lifecycle reference，再构造 immutable
   `HostNativeObservation`。它随后调用 Host-side `IHostNativeObservationPort`、
   `IHostNativeAuthorityAdmissionPort` 和 `HostAuthorityCoordinator`；这条链是 host-native event
   的唯一 commit route。
3. **execution mode**：active `CommandExecutionContext` 带由 matching typed executor 铸造的
   `HarmonyExecutionPermit`；permit 的 ingress binding key 必须与 `SyncMethodDescriptor` 精确相等。
   它允许原方法或 explicit native adapter 执行；不产生 intent、packet、NetId 分配或二次 mutation。
   `RegistryId` 本身不足以允许任意 native ingress。

`NativeMutationGate` 只承认 `CommandExecutionContext`、`LoadApplicationContext` 和明确
的 presentation-only context。baseline/load 不是 command execution；presentation 不得
写 authoritative simulation state。所有 scope 必须在 `finally` 中恢复。

### 4.3 proposal registry、host planner 与 creation target

当前半成品把 `IProposalDecoder` 挂在 `SyncRegistration` 上，并把
`IHostCommandPlannerRegistry` 按 execution `RegistryId` 查找。这会强迫 proposal target scope
和计划结果的 command scope 相同。它能处理 `Move` 这类一对一既有实体操作，却无法正确处理
“cell-range build proposal -> 多个 building commit”。目标设计把两层拆开。

```csharp
public sealed class ClientIntent
{
    public ProposalRegistryId ProposalId { get; }
    public string CausalKey { get; }
    public ImmutablePayload ProposalBytes { get; }
}

public interface IHostCommandPlanner<TProposal>
    where TProposal : ICommandProposal
{
    HostCommandPlan Plan(
        TrustedProposalIngress ingress,
        TProposal proposal,
        HostPlanningSnapshot snapshot,
        IAuthorityPlanReservationCollector reservations);
}

public sealed class PreparedCommand
{
    public RegistryId ExecutionRegistrationId { get; }
    public SyncTargetId Target { get; }
    public ICommandPayload Payload { get; }
}
```

`ClientIntent` 没有 `CommandKind`、scheduled tick、sequence、frame ordinal 或 execution
`SyncTargetId`。proposal codec 自身只承载 `CellRange`、source/destination、desired intent、
lifecycle target 等客户端实际输入事实，不携带或猜测 authoritative expected revision。
`ProposalRegistration` 声明 proposal scope 和 allowed output registry set；
`HostCommandPlannerRegistry` 按 `ProposalRegistryId` 查 planner。每个 `PreparedCommand` 由
`SyncRegistry` 单独查 registration、验证 `Target.Scope`、codec、authority policy 和 output
allowlist。一个 plan 可以产生多个 `PreparedCommand`，也可以产生多个 execution scope；它不能
产生零 command、未知 registration、或 source target 由坐标/名称猜出的 command。

`HostCommandPlan` 还持有一组无外部可见副作用的 `IAuthorityPlanReservation`。它只允许以下
三次调用，且全部由 `HostAuthorityCoordinator` 在 authority gate 内调用：

```text
AbortBeforePublication()        # journal append 前任意失败
CommitAfterJournalAppend()      # exact frame bytes 已 append
PoisonAfterPublicationFailure() # append 后的内部 commit 失败，generation terminal
```

reservation 不可发送网络、不可调用 UI/delegate、不可生成 native object。它解决 host 在 append
前为 build/minion/creature 预留 identity 的需要：append 前可回滚；append 后不能重新使用
identity，任何内部 commit 失败都 terminal。causal idempotence 在 planner 前命中同一 immutable
outcome，因此 client retry 不会再次申请 allocation。

creation command 的 target 不能用“先 resolve 一个已绑定对象”的规则。`SyncRegistration` 的 target
binding 分为 `ExistingTargetBinding`、`CellRangeTargetBinding`、`WorldTargetBinding`、
`GlobalTargetBinding` 和 `PlannedCreationTargetBinding`。最后一种只验证 command target 与
payload 内 `EntityLifecycleIdentity`/`ExpectedBindingDescriptor` 的 byte-exact 一致；它不查找
GameObject。executor 在 `CommandExecutionContext` 内按下列顺序执行：

```text
verify planned identity and allocation descriptor
-> LifecycleRegistry.Admit(identity)             # idempotent exact admission
-> U59 materializer creates/places native object
-> LifecycleRegistry.Bind(observed descriptor)   # only after exact native binding
```

现有实体操作使用 `ExistingTargetBinding`，要求 lifecycle 已 `Bound` 且 U59 opaque-handle port
验证 native binding。创建、取消和销毁不能通过 query 时隐式创建或重新绑定。这个规则同样适用于
generic prefab、minion、creature、ore 和 incubation 的 creation family。

#### Build 的专用 planning 合同

`BuildProposal` 只实现 `ICommandProposal`，使用 canonical world/geometry、building definition、
materials、facade、priority 和用户请求的 policy。它不含 `EntityLifecycleIdentity`，也不直接调用
`BuildingDef`。`BuildCommit` 只实现 `ICommandPayload`；每个 placement 恰好一个 command，target
为 `SyncTargetId.Building(world, netId, revision, prefabHash)`，payload 包含同一个 planned identity。

```text
BuildProposal(CellRange)
  -> BuildCommitPlanner under AuthorityTransactionGate
      -> IBuildPlanningReadPort validates U59 definition/Grid and returns ordered placements
      -> IBuildingIdentityReservationPort reserves N lifecycle identities
      -> N x PreparedCommand(BuildCommitRegistration, Building target, BuildCommit)
  -> canonical command frames
  -> tick execution: admit -> BuildingDef.Build/TryPlace/TryReplaceTile -> bind
```

`IBuildPlanningReadPort` 和 `IBuildingIdentityReservationPort` 是 `GameBridge/Build` 的 narrow
contracts；实现可以在 `GameBridge/U59/**` 读取 `Assets`/`Grid` 和 allocator，但不能 materialize
或 mutate world。`U59BuildCommitPlanningAdapter` 不能继续直接调用
`LifecycleRegistry.Allocate`，因为当前 `Allocate` 同时推进 allocator 与 registry entry，不能在
journal append failure 时回滚。它要拆为 allocator reservation 和 command-time `Admit`。

完成建筑只允许 `U59BuildingNativeAdapter` 的 `BuildingDef.Build`、`TryPlace` 或
`TryReplaceTile` 分支。四个 `Util.KInstantiate` overload 只属于明确许可的 generic-prefab
family，不能成为完成建筑的替代 materializer。

## 5. 单一 host authority commit

### 5.1 公开深模块

`HostAuthorityCoordinator` 是 authority 数据面的唯一公开入口。它拥有
`AuthorityTransactionGate`；不把 sequence allocation、frame construction、journal append
或 queue commit 公开给其他 production caller。它的 public API 只接受 trusted value input，
只返回 immutable outcome；没有由 caller 传入的 authority view、sequence、ordinal、receipt
或 completion seal。

```text
HostAuthorityCoordinator
  CommitProposal(TrustedProposalIngress)
  BeginTick(HostTickTrigger)
  CompleteTick(HostTickHandle)
  AbortTick(HostTickHandle, HostTickAbort)
  BeginOrAttachCut(CanonicalCutRequest)
  RebindPeer(ReconnectClaim)
  CommitReady(ReadyCommitRequest)
```

P13 session admission 使用 `Host/Joining/IP13SessionAdmissionPort`，不把 transport callback
直接接到 coordinator data plane。它只接受 decoded `P13ClientHello` 与 exact
`TrustedTransportIdentity`，在 `AuthorityTransactionGate` 内验证 protocol、game build、mod/DLC
manifest 和两份 frozen registry fingerprint，并通过 `HostPeerAuthorityLeaseLedger` 创建或 rebind
lease。它签发 immutable `P13ClientAdmission`；P12 `ProtocolVerified`、wire sender、legacy client id、
packet registry metadata 和 `GameStateRequestPacket` 均不能参与这个 transition。

它的实现可以拆成小的内部 module，外部只学一个 authority seam：

| 内部类 | 唯一责任 |
| --- | --- |
| `ProposalRouter` / `ProposalValidator` | 从 frozen `ProposalRegistry` 解析 proposal，验证 role、phase、world、proposal bounds、desired intent 与 lifecycle target；不信任客户端提供的 expected revision。 |
| `HostCommandPlannerRegistry` | 按 `ProposalRegistryId` 选取唯一 typed planner；planner 在 authority gate 内通过 reservation collector 读取并预留当前 authoritative revision，把 expected -> committed transition 写入 commit，同时限制输出到 declaration 的 execution registry 集合。 |
| `HostPlanReservationSet` | 管理 identity/other planning reservation；append 前 abort，append 后 commit，post-append failure poison。 |
| `CommandSequencer` | 在 authority gate 内分配 monotonic command sequence 和 nondecreasing scheduled tick。 |
| `HostTickScheduler` | 保存 immutable tick buckets、冻结 T bucket、驱动 host semantic execution、产生 tick-start/completion。 |
| `CanonicalFrameEncoder` | 将 typed command 或 tick DTO、exact frame identity 和 `JournalPrefixDerivationCarrier` 编为 canonical envelope bytes；不会解析 legacy packet。 |
| `AuthoritativeCommandJournal` | append exact `AuthorityFrame`，更新 `JournalPrefixCommitment`。 |
| `IP13SessionAdmissionPort` | 在 authority gate 内将 one exact P13 hello/reconnect proof 转为 ledger transaction 和 immutable P13 admission。它不创建 transport identity，不调用 P12 handshake，也不发送非 immutable control bytes。 |
| `HostPeerAuthorityLeaseLedger` | 对每个 peer 保持 binding、credential verifier lineage、tail cursor、semantic receipt、Ready proof 与 live ownership；提供 snapshot/restore、reconnect 和 Ready 的唯一 atomic transition。 |
| `HostAuthorityLifecycleBindingSlot` | long-lived Host/Authority slot。它在 `OnLoad` 已是 concrete dependency，却只在 fresh-host genesis seed/artifact/journal 和 exact world-ready capability 已齐备时 bind coordinator/session；unbound slot 不能执行 admission、tick、cut 或 egress。 |
| `HostBootstrapWorldLoadFence` | Host/Joining 的 fresh-host load owner。它只用 `WorldLoadOperationGeneration`、`WorldLoadCapability` 与 typed transition result arm/complete operation；UI intent、legacy role 和 raw number 没有 authority effect。 |
| `AuthorityOutboxCommitter` | 只对 frozen 的**远端 live peer**预留、提交无回调 internal outbox responsibility；host 已由同一 scheduler 直接执行 bucket，不产生 authority frame loopback。 |
| `AuthorityTerminalFence` | 任何外部可见 partial publication 后停止 generation、解锁，再在锁外 teardown。 |

### 5.2 authority commit 的线性化点

一个合法 intent 的唯一状态变迁是：

```text
untrusted proposal
  -> proposal route/decode/validation
  -> [AuthorityTransactionGate]
       host planner produces a nonempty typed plan + reversible reservations
       validate every planned command against its own execution registration
       allocate sequence + scheduled tick for each planned command
       canonicalize every typed command and allocate its frame ordinal
       freeze current remote live-peer leases and reserve their non-visible outboxes
       append JournalPrefixCommitment
       commit plan reservations, record TailAcceptedCursor and commit outboxes
  -> committed scheduled command set
```

proposal decode/validation 失败时没有 sequence、journal、outbox、allocator frontier、game object
或 peer state 变化。planner 只能通过 host-owned read ports 读取 game state；它不能 native
materialize。真实 network I/O 在 internal outbox commit 之后运行，不能在 authority gate 内回调
上层或调用 disconnect delegate。reservation 只保留 immutable bytes/identity frontier、绝不对外
可见；planner、outbox reserve 或 frame encoding 失败时 abort 所有 reservation，journal 还未
append，因此没有 published command。append failure 同样 abort reservation。journal append 成为
canonical publication；之后才允许 commit plan reservation、写 `TailAcceptedCursor` 并 commit
outbox。成功 append 后的任何 failure（包括 plan reservation、tail record 或任一 outbox commit）
都触发 `AuthorityTerminalFence`：poison 尚未完成的 reservation、禁止该 generation 继续进展，
不倒退 journal 或假装未发布。

`AuthorityEgressTransaction` 可以保留为 `HostAuthorityCoordinator` 的 private collaborator；
它不能继续作为 caller 在 admission 后单独调用的公开 API。`IHostLoopbackOutbox` 不属于目标
contract：host scheduler 直接从 immutable bucket 执行本地 command。保留一个 loopback reservation
只会制造第二份 local-delivery 时序和虚假的 transport success。

### 5.3 provenance

`TrustedProposalIngress` 从 transport `DispatchContext` 生成：logical peer、connection binding、
connection generation 和 authenticated sender 都来自 session state。wire payload 里的 sender id、
logical peer、tick、sequence、frame ordinal、execution target identity 一律不作为 authority input。
`CausalKey` 可以来自 client proposal，但 coordinator 对同一 peer/generation/key 的相同 proposal
bytes 返回同一 immutable plan/outcome；不同 bytes terminal。host 生成的 planned identity、target、
sequence、tick、frame ordinal 和 canonical payload 永远不由 proposal 覆盖。

### 5.4 peer authority lease：重连、Ready 与 egress 的单一 aggregate

`PeerReplayState` 只描述 tail 与 semantic receipt，不能单独承担 reconnect credential 或 live
ownership。目标 `HostPeerAuthorityLeaseLedger` 是 `Host/Joining` 的深模块，所有 peer session
transition 都经过它；`Integration/Runtime` 不再保存一份可写的 peer token/bool 字典。

`IP13SessionAdmissionPort` 是首次 hello 与 reconnect proof 进入这个 aggregate 的唯一 Host
control-plane seam。它从 `P13ClientHello` 和 current `TrustedTransportIdentity` 获得输入，在 gate 内
freeze/validate compatibility 后调用 `AttachAuthenticatedPeer` 或 `ReserveReconnect`。transport code
不分配 `LogicalPeerId`、不选择 capability、不给 receipt/prefix 填默认值，也不决定 lease stage。

```text
HostAuthorityCoordinator
  -> HostPeerAuthorityLeaseLedger
       HostPeerAuthorityLease
         LogicalPeerId
         CanonicalEpochGeneration + LifecycleBindingId
         PeerTransportBinding
         ReconnectCredentialVerifier + CredentialLineage
         PeerReplayState(TailAcceptedCursor, AppliedSimulationReceipt)
         ReadyProofRecord + HostPeerLeaseStage
  -> AuthorityOutboxCommitter(remote live leases only)
  -> IAuthenticatedAuthorityTransportRegistry(read-only currentness + send adapter)
```

`HostPeerAuthorityLease` 的 stage 为 `Loading`、`ReadyReserved`、`Live`、
`ReconnectReserved`、`Terminal`。它的 public seam 保持五个操作：`AttachAuthenticatedPeer`、
`ReserveReconnect`、`ReserveReadyCommit`、`FreezeLiveEgress`、`CaptureOrRestoreSeed`。这些操作
由 authority gate 调用；ledger 内部可以使用 reservation 对象处理 append 前 abort、append 后
commit 和 publication failure poison。

`ReserveReconnect` 必须同时验证旧 binding、opaque credential proof、credential lineage、exact
`ReadyProofRecord` 与 current transport。替换 binding 的 connection generation 恰好等于旧值加一，
且 capability、barrier owner、tail owner 与 credential lineage 一起轮换。commit 前后任一状态均不能
让旧 binding、旧 credential 或旧 Ready proof 获得 callback 权限。`ReserveReadyCommit` 只接受与
snapshot identity、journal commitment、`AppliedSimulationReceipt` 精确相等的 proof；成功后才把
lease 变为 `Live`。`OwningPeer` policy 另需一个 target-ownership projection；没有真实 producer
时返回拒绝，不能把 `Live` 当成 ownership。

持久化的 `HostAuthorityReplaySeed` 因而保存 `HostPeerAuthorityLeaseSeed[]`，不再只保存
`PeerReplayState[]`。每个 seed 至少含 logical peer、完整 binding、credential verifier/lineage、
tail/receipt、Ready stage/proof 与 terminal reservation state。plaintext reconnect token、legacy
`ulong` token、client id、`SyncBarrier` 或 old ready flag 都不能转换成这些字段。现有把
`ProductionAuthorityPeerLease` 放在 Integration 并以 `string ReconnectToken + bool Live` 表示
session 的草案只可作为待删除实现，不可成为 composition 输入。

## 6. command、tick、journal 与 receipt 的正确关系

### 6.1 三个 cursor

同一个名称不能承载三种不同语义。每个 simulator 保存：

| cursor | owner | 推进条件 |
| --- | --- | --- |
| `JournalReceiveCursor` | client/host receiving plane | 验证 full canonical envelope、prior-prefix exact equality，并从 authenticated derivation carrier 推导当前 `JournalPrefixCommitment`；只写 buffer。 |
| `TailAcceptedCursor` | host peer ledger | peer 内部 outbox 已接受 immutable bytes；不涉及 socket 或 game execution。 |
| `SimulationApplyCursor` / `AppliedSimulationReceipt` | simulator engine | command 在对应 tick phase 成功执行，tick completion 的 state seal 成功。 |

`JournalReceiveCursor` 可以走过一个尚未到 tick 的 command，把它放进
`ScheduledCommandBuffer`。它不前进 `AppliedSimulationReceipt`。这允许后续
`TickStartFrame` 到达而不违反 frame order。

### 6.2 tick 运行模型

`HostTickScheduler` 是“execute commands at tick T”的唯一 owner。每条 command 的
`ScheduledTick` 在 authority commit 后固定；scheduler 分配 tick 时保证 command sequence
对应的 scheduled tick 不倒退。开始执行 `T` 前，scheduler 封闭 `T` bucket；后续 admission
只能进入未来 tick。

```text
authority commits command frames for T or future T
  -> every simulator journals and buffers exact bytes
  -> HostTickScheduler freezes bucket(T)
  -> host freezes versioned CanonicalNativeStepPlan(T)
  -> authority commits TickStartFrame(T, ExecutableThroughSequence, NativeStepPlan)
  -> each simulator arms one native tick lease carrying that exact plan
  -> Harmony prefix executes bucket(T) and applies the plan through the controlled native seam
  -> Game.SimEveryTick(float) performs the plan's exact 0/N native substeps
  -> Harmony postfix captures native accumulator state
  -> state hash covers deterministic state, native accumulator/current plan and required bucket cursors
  -> authority commits TickCompletionFrame(T, LastExecutedSequence, StateHash)
  -> client matches completion to its pending local hash and advances AppliedSimulationReceipt
```

`TickStartFrame` 授予 tick 的执行资格；`TickCompletionFrame` 证明 host 已完成该 tick。
这两个 frame 不能合并，也不能让 client 等待一个“已经执行完才产生”的 frame 来执行该
frame 所要求的 command。`LastExecutedSequence` 与 `FrameOrdinal` 均由 scheduler/journal
head 推导，caller 不得提供它们作为 authority 输入。completion 的 required prefix identity
也属于 canonical body bytes；client 只接受已经由自身 receive cursor 从更早 envelope 推导出的
exact commitment，不能用 completion 到达时的 current head 或裸 ordinal 回填。

#### U59 native timing hard gate

ABI review 固定了 native 行为：`Game.Update()` 读取 local `Time.deltaTime`，调用 private
`Game.SimEveryTick(float)`；后者修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次 call
可能运行 0/N 个 1/60 substep，并在每 12 subtick 执行 200ms work。这些字段不由原生 save 持久化。
`GameClock` 也不是 canonical simulation time。

`TickStartFrame` 和 `SimulationTickLease` 因此必须携带 host-authored、versioned
`CanonicalNativeStepPlan`。plan 的 schema 要足以让 exact U59 ABI 在所有 peer 上复现同一 native
phase，但本设计不把未经实现证明的 fixed delta、zero default 或 `GameClock` conversion 写进合同。
`GameBridge/U59/Simulation/U59CanonicalSimulationStatePort` capture/restore native accumulator、current
plan 与 `StateMachineUpdater` bucket cursor state；只有 explicit proof 能证明某个 bucket cursor 与同步
状态无关时，才允许从 canonical state 中移除它。以上 state 全部进入 snapshot 与 state hash。

`U59HarmonyBootstrap.SimEveryTickPrefix(ref float dt, ...)` 已是 current controlled execution seam；
旧 read-only `float` seam 已淘汰，不能再作为 current-source blocking fact。未 arm exact plan 的 local native
call 返回 `Skip`。但 `ref` seam 本身不能证明 canonical runtime：`U59CanonicalSimulationStatePort` 的 native
cursor proof/provider composition 仍 fail closed。catch-up 仍必须经同一个 generation driver 和
`U59SimulationLoopAdapter` 执行 exact plan；tail replay 只 journal/buffer frame，不执行 native phase；
`RunCatchUpTick` 没有 production caller，不能视为已闭合路径。

#### U59 native layout manifest hard gate

静态 IL 给出的 scheduler producer coverage 有两条，不能压缩成 `ManifestEntry<T>` 单点：

```text
ordinary: SimAndRenderScheduler.Add(object, bool)
          -> UpdaterManager<T>.Add
          -> public SimAndRenderScheduler.Schedule<T>(name, bucketUpdater, rate, updater, loadBalance)
          -> private ManifestEntry<T>(name, loadBalance)
batch:    public SimAndRenderScheduler.RegisterBatchUpdate<UI,T>(batch)
          -> private ManifestEntry<UI>(actual MakeBucketId, false)
state:    closed GameStateMachine<...>.State.InternalUpdate(...)
          -> StateMachineUpdater.AddBucket
          -> StateMachineUpdater.BucketGroup.AddBucket
```

`UpdaterManager<T>.Add` 不能作为 sole seam。stock `Game.OnSpawn` 直接注册
`RegisterBatchUpdate<ISim200ms, Klei.AI.AmountInstance>` 与
`RegisterBatchUpdate<ISim1000ms, SolidTransferArm>`，两条调用都绕过它。`ManifestEntry<T>` 只负责创建
entry/bucket 并发出 producer-local slot；inner sink guard 在 native call 返回后记录 frame 与 frame-local
insertion slot。它不负责猜 producer family、actual generic identity、rate 或 batch type。

目标类设计包含三个 producer module。`U59NativeLayoutProducerTargetCatalog` 解析全部八个 closed
`Schedule<UI>` target、两个 stock closed `RegisterBatchUpdate<UI,T>` target、可在实例化前证明的 closed
`InternalUpdate` target，以及 private `ManifestEntry<UI>` slot emitter；unknown external scheduler/batch/state
specialization terminal。`U59NativeLayoutProducerContext` 是 generic-neutral runtime value：ordinary context
来自 exact `Schedule` 参数和实际 generic context；batch context 由 `RegisterBatchUpdate` transpiler 保存原始
`ldtoken T`、`GetUpdateRate<UI>()` 结果与 `MakeBucketId(Type, rate)` 的实际 local；state context 使用
`__instance.GetType()` 作为 actual state identity，并保存 `BaseState.longName`。不得用 generic declaring type、
nested `State::sm`、`rate -> interface`、stack trace 或 post-hoc object scan 替代 actual identity。

state transpiler 还要捕获真实 locals：`updateTableIdx`、`UpdateAction`、`bucketCount`、slot 和 bucket。
action ordinal 是 action append 之前的 `updateActions.Count`，不是任一 IL local。manager prefix 必须在
`StateMachineManager.CreateStateMachine(Type)` 调用 `Activator.CreateInstance` 之前准备 closed target；
`stateMachineCreatedCBs` 在 `CreateStates -> BindStates -> InitializeStateMachine` 之后才执行，已经太晚。

`U59NativeLayoutSinkGuards` 为每个 producer bucket 发放 exactly-one permit。两个 sink 都必须 guard，状态只能
按下列次序推进：

```text
Pending
-> EnteredStateMachineSink       # StateMachineUpdater.AddBucket prefix
-> EnteredBucketGroupSink        # BucketGroup.AddBucket prefix
-> Completed(frame, frameLocalSlot)
                                  # exact BucketGroup.AddBucket post-call only
```

完成时只读取刚返回的 `bucket.frame`。producer context 携带的是 producer-local slot；inner sink guard 在
`BucketGroup.AddBucket` prefix 从 exact pre-call frame list count 捕获 native frame-local insertion slot，
并把两者合入 completed permit。不得扫描 `bucketGroups`、`bucketFrames`、`bucketTable` 或既有 bucket。
缺 permit、错序、重复进入、exceptional return、rate/UI mismatch、direct
`StateMachineUpdater.AddBucket`、direct `BucketGroup.AddBucket` 都 terminal。

Harmony boundary 仍是 hard gate。项目使用 Harmony `2.4.2`；candidate 必须是
`ContainsGenericParameters == false` 的 exact `MethodInfo`。generic runtime body 可以共享，不能据此自动
判为 `NO-GO`。只有 generic-neutral helper 从 actual instance/value 恢复 identity，且 runtime probe 对每次
invocation 观察到 exactly one wrapper hit，shared body 才可接受；否则 terminal。该条件目前只有静态设计，
没有 U59 Mono runtime 证据。

probe 与 future production installer 共用 one-shot transaction。transaction 同时要求 real Unity-ready、
virgin `StateMachineManager.stateMachines` 和 virgin `SimAndRenderScheduler.bucketTable`；assembly load、
`MethodInfo` resolve 或 patch 不立即报错都不是 ready witness。安装、producer invocation、sink completion、
证据封存与 teardown 都在该 transaction 内完成。`MultiplayerMod.OnLoad -> Configure -> Install` 只能 arm
它，不能假定 witness 已成立，也不能用第二个 Harmony root 或延后补注册。

event stream 是 primary evidence。scheduler probe 在同一 all-target installation 中依次覆盖全部八个
`Schedule<UI>` closure、上述两个 stock batch closure 与各自 context-bound `ManifestEntry<UI>`。每个
source invocation 必须产生 exactly one wrapper hit 和 one context bind；`ManifestEntry` hit 或 cleanup
`delegate = null` 是 zero emission/zero permit，entry miss 则必须为 exact
`loadBalance ? GetFrameCount(rate) : 1` 个 producer slot 各产生 one emission 和 one completed permit。
state `InternalUpdate` 同样按每个 bucket slot，而不是按整次 invocation，验证 emission/permit。render rate
`0..2` 必须识别并排除，sim rate `3..7` 才进入 manifest。state probe 先在一个干净 process 安装一个
closed representative、触发至少两个不同 closed state type，以观察 actual `__instance.GetType()` 与
exactly-one generic-neutral wrapper hit；再在另一个干净 process 测试 multiple-closed installation 的
shared-body duplicate/loss policy。`Harmony.GetPatchInfo` 在安装前后记录 owner/count/target mapping，作为
辅助归属证据，不能替代 event stream。

negative probe 在同一 one-shot transaction 内验证 rate/UI mismatch、unknown batch specialization、direct
`StateMachineUpdater.AddBucket`、direct `BucketGroup.AddBucket`，以及 reflection 直接调用 private
`ManifestEntry` 均 terminal。duplicate-install attempt 在调用 Harmony 前 terminal。任何 wrapper
duplicate/loss、context 丢失、sink 次序漂移、cleanup 残留或 virgin/Unity-ready witness 不成立都保持
`NO-GO`；不得退化为 open-generic patch、reflection fallback、rate/name provider 或 post-hoc scan。

`U59NativeLayoutManifest` 的 canonical body 至少绑定 U59 assembly fingerprint、canonical epoch、layout
epoch、仅含 sim registration 的 global order、每个 registration 的 producer family/stable key/producer
slot、sink-assigned frame/frame-local insertion slot、cursor state 与 sealed digest。snapshot 与 state hash
验证整个 body。未知、duplicate、unannotated、render、缺 slot/frame、seal/fingerprint/canonical-generation/
layout-epoch mismatch，或原地向 sealed manifest 加 entry 一律 terminal。restore 先验证 manifest，再按
manifest global order验证 live bucket 的 rate/frame/frame-local slot/name/type，只有完整 layout equality
成功后才恢复 cursor；不得按观察到的 native list 顺序、object reference 或 runtime ordinal 重排。

`U59NativeLayoutTransition` 是 target-only、当前未实现的 globally ordered layout-transition command。
它只能在 global cut 前显式打开 successor layout epoch；两端随后以相同 producer provenance 注册 same
sim layout、seal successor manifest，并把 successor epoch/manifest digest 放入新的 snapshot/hash lineage。
这不是对既有 sealed manifest 的 mutation。普通 runtime registration、未知/unannotated registration，或
试图原地改写 sealed epoch 都 terminal。它不得依据 `Detached`、worldgen、generation loop phase 或任何
“当前还未 bind”的状态自动允许、延后或 freeze。manifest 的 seal 是 value-state condition，不是 loop-slot
phase gate。

canonical layout 的 generation seam 使用 target `ICanonicalNativeLayoutPort`，不保留单次 `Freeze()` 合同：

```csharp
internal interface ICanonicalNativeLayoutPort
{
    U59NativeLayoutManifest SealFresh(CanonicalEpochGeneration generation);
    U59NativeLayoutManifest RequireClientLayout(
        CanonicalEpochGeneration generation,
        NativeSimulationState snapshotState);
    U59NativeLayoutTransitionScope BeginSuccessor(U59NativeLayoutTransition transition);
    U59NativeLayoutManifest SealSuccessor(U59NativeLayoutTransitionScope scope);
}
```

`SealFresh`、`RequireClientLayout` 与 `SealSuccessor` 这三个 manifest-returning method 返回刚验证的
immutable manifest identity，使 coordinator、canonical snapshot、transfer/admission、reconnect 和 Ready 可以
携带同一 value，而不通过第二个 mutable lookup 获取 digest。`BeginSuccessor` 只返回 transition scope，
不构成 manifest identity。
`SealFresh` 只封存 virgin producer transaction 的 manifest。snapshot payload 保存 canonical manifest body、
cursor state 和 sealed digest；client `RequireClientLayout` 先验证 payload/digest，再允许 native cursor
restore。reconnect 沿同一 canonical generation 复用已验证的 immutable manifest/digest，不重新收集或 reseal
layout。successor 只能由 `BeginSuccessor(transition)` 打开，并由 matching scope 的 `SealSuccessor` 关闭。
client load 失败时先撤销尚未发布的 layout bind/restore，再清 world-load/generation binding；不能先回滚
snapshot/session 状态后留下已安装的 successor layout。

`AuthorityTransactionGate` 只覆盖 bucket freeze、tick-start publication 和 completion
publication；它不跨 native simulation phase 持有。tick `T` 的 native execution 在锁外进行，
但 `T` bucket 已 immutable，任何 re-entrant Harmony/UI proposal 都重新走
`HostAuthorityCoordinator` 并被排程到未来 tick。host 回到 gate 后只为刚完成的 `T` 派生
`LastExecutedSequence`、state hash 和 `TickCompletionFrame`；不能补写、重排或撤销 `T` bucket。

#### 唯一 `Game.SimEveryTick` 生命周期

`ISimulationLoopSink` 不能再只有 `bool TryBeginSimulationTick(float)`。bool 无法区分
single-player pass-through、loading fence skip 和已经打开的 multiplayer tick，容易让 postfix
对错误的 tick 调 `Complete`。目标 contract 使用 immutable lease：

```csharp
public abstract class SimulationTickStart
{
    public sealed class PassThrough : SimulationTickStart { }
    public sealed class Skip : SimulationTickStart { }
    public sealed class Execute : SimulationTickStart
    {
        public SimulationTickLease Lease { get; }
    }
}

public abstract class NativeSimulationInvocation
{
    public sealed class OrdinaryNativeCall : NativeSimulationInvocation { }
    public sealed class ArmedCanonicalPlan : NativeSimulationInvocation
    {
        public CanonicalNativeStepPlan Plan { get; }
    }
}

public interface ISimulationLoopSink
{
    SimulationTickStart Begin(NativeSimulationInvocation invocation);
    void Complete(SimulationTickLease lease);
    void Abort(SimulationTickLease lease, Exception error);
}
```

`OrdinaryNativeCall` 只表达没有 active P13 generation 的原生 single-player invocation；它不携带
default/zero plan，也不能进入 generation driver。`GenerationSimulationLoopBindingSlot` 在 Detached 时
可为它返回 `PassThrough`。Binding、Loading 与 Terminating 均返回 `Skip`。Genesis 只接受 Stage A
预注册的 global ControlCut J1 `ArmedCanonicalPlan`，拒绝 ordinary call、normal host/client tick、unarmed
local call 和其他 plan。Bound 才把 normal armed plan 委托给已 promote 的 same exact driver。

`U59HarmonyBootstrap` 是唯一 `Game.SimEveryTick(float)` patch-registration owner；它只注册一组
prefix/postfix/finalizer，并将其 callback 委托给唯一的生命周期执行者
`U59SimulationLoopAdapter`。adapter 的 controlled prefix 构造 ordinary invocation 或取得已 arm plan 后调
process-owned loop slot 的 `Begin`：
`PassThrough` 让原游戏继续且不创建 lease；`Skip` 跳过原游戏；`Execute` 把 lease 存入
Harmony `__state` 并按 plan 运行 native phase。postfix 只能对该 lease 调 `Complete`；finalizer 只能
对该 lease 调 `Abort`。catch-up 同样通过受控 seam 运行这三步，不能另设 direct-native
path。旧 `DeterministicSimulationPatch`、第二个 tick patch 和 receive callback 中的 native tick
一律删除。

`HostSimulationLoop` 与 `ClientSimulationLoop` 都实现这个 contract：

| 阶段 | host | client |
| --- | --- | --- |
| `Begin` | `HostTickScheduler` 在 gate 内 freeze/publish 带 plan 的 `TickStartFrame`；generation driver 执行 frozen bucket 后返回携带 exact plan 的 `HostTickLease`。 | receiver 只 journal/buffer/arm。generation driver 要求 start、plan、完整 command prefix 和前一 completion 都存在，执行 frozen bucket 后返回 `ClientTickLease`。 |
| native phase | adapter 依 plan 驱动 `Game.SimEveryTick` 的 0/N substep 并 capture accumulator/current plan。 | 同一个 adapter 执行同一个 plan；transport/control handler 不得代替，local delta 不进入 authority。 |
| `Complete` | 计算 hash，在 gate 内发布 `TickCompletionFrame`，关闭 host lease。 | 计算 local hash，记录 pending `(generation,tick,lastSequence,hash)`；不推进 `AppliedSimulationReceipt`。 |
| completion receive | host 已发布的 completion 是该 tick 唯一 seal。 | `AuthorityFrameReceiver` 可先缓存 completion；`ClientSimulatorEngine.MatchCompletion` 只在 matching local lease 已完成后比较 host seal，成功才推进 receipt。 |
| `Abort` | 终结当前 generation，绝不发 completion。 | freeze/terminal；本地 pending lease 不能被下一 tick 覆盖。 |

command/native phase 不存在 generic deferred-native observer、registry 或 pending queue。
`SimulationTickBridge`、random state、native simulation state 和 semantic seals 都是 generation-owned，
由 `ProductionGenerationSimulationFactory` 创建后由 generation simulation aggregate 持有，并由
`P13GenerationAssemblyCoordinator` 在 teardown 最后 dispose。只有 separately proven named U59 domain
才能定义自己的可恢复、可哈希 pending state；该 domain 未被证明前不得向 scheduler 插入抽象延迟动作。

client 的 `ProcessControl(TickStartFrame)` 因而只能执行 decode、frame-order validation、buffer 与
arm；它不能调用 native phase 或 state hash port。当前把 native phase 放在
`ClientSimulatorEngine.ProcessControl`，并让 `PersistentSimulationLoop` 返回 `false` 的形状不满足
本合同，必须在 source implementation 前修正。

host 也通过同一 `JournalReceiveCursor`、`ScheduledCommandBuffer`、typed executor、
`NativeMutationGate` 和 `SimulationApplyCursor` 执行。host 没有 admission 时直接调用 ONI
mutation 的旁路。

### 6.3 semantic receipt 和 Ready

`AppliedSimulationReceipt` 至少绑定：

```text
(logical peer, canonical generation, completed tick,
 last executed sequence, required journal prefix commitment, state hash)
```

它只在 target resolve、codec decode、registered executor、native execution、tick phase 和
state hash 都成功后前进。deserialization、frame receive、journal append、page checkpoint、
transport queue acceptance、socket ACK 都不能推进它。

`HostReadyHandoffService` 的 `Prepared` proof 和 `Committed` proof 比较 exact
`AppliedSimulationReceipt` 与 frozen snapshot/cut identity。journal head 增长会使旧
`Prepared` 可撤销；`Committed` 在同一 authority gate 内先进入 peer 的 internal outbox，
再转移 live routing ownership。reconnect 保留 exact semantic receipt，不能用一个
tail accepted cursor 替代它。

## 7. Client simulator、snapshot、cut 与 reconnect

### 7.1 Client classes

| 类 | 责任 | 失败语义 |
| --- | --- | --- |
| `ClientEpochTransaction` | 原子绑定 generation、opaque reconnect proof、capability、connection/barrier/tail/world-fence identity、registry fingerprints、snapshot identity。 | stale input 无副作用；同 generation identity conflict terminal。 |
| `AuthenticatedClientSessionProjectionSlot` | topology 构造的 long-lived projection slot。它只安装 exact `P13ClientAdmission` + current `TrustedTransportIdentity`，并给 generation assembly coordinator 提供 immutable verified material。 | admission 不是 P13、binding/generation/fingerprint/snapshot/receipt/prefix/capacity/Ready token 不精确，或 slot 已 rotation/terminal 时拒绝；disconnect/reconnect reservation 会 invalidate。 |
| `AuthorityFrameReceiver` | 验证 trusted host binding、transport envelope canonical bytes、frame ordinal、journal commitment。 | 不可信 sender、byte conflict、ordinal gap terminal。 |
| `JournalReceiveCursor` | 将通过验证的 command/tick frame 写入 immutable buffer。 | 不调用 native world mutation。 |
| `ScheduledCommandBuffer` | 以 `(tick, sequence)` 保存已 journal command。 | 同 identity 不同 bytes terminal；容量触发 cut rotation/terminal。 |
| `ClientSimulatorEngine` | arm tick-start、冻结/执行 command bucket、记录 local post-native hash、匹配 tick-completion、形成 `AppliedSimulationReceipt`。 | target missing/revision mismatch、handler failure、hash mismatch freeze/terminal。 |
| `ClientSimulationLoop` | 在由 `U59HarmonyBootstrap` 唯一注册、`U59SimulationLoopAdapter` 唯一执行的真实 native tick 内取得/完成 `ClientTickLease`。 | start 缺失、command prefix 缺失、前一 completion 缺失时返回 `Skip`，不偷偷运行原 tick。 |
| `U59CanonicalSimulationStatePort` | 依 exact U59 ABI capture/restore native accumulator、current plan 与 required `StateMachineUpdater` bucket cursors。 | 缺 field/fingerprint、计划外 local call、snapshot state 缺失或 cursor 未被 proof 排除时 terminal。 |
| `ClientPendingTickLedger` | 保存一个已 local-native-complete、等待 host completion 的 hash tuple。 | 同 tick/identity/hash conflict terminal；不能覆盖或跳过 pending tick。 |
| `ClientStateHashPort` | 绑定 exact `ClientEpochBinding`，只将真实 `(generation, tick, lastExecutedSequence)` 交给 shared `StateHashCollector`。 | binding/generation 不一致、负 tick 或 synthetic frontier 一律失败；不能用 snapshot prefix、0 或 lease metadata 填充 sequence。 |
| `SnapshotLoader` | 调用 `GameBridge/Loading/INativeWorldLoadPort` 加载 native artifact，随后恢复 allocator/RNG/scheduler state。 | 原生 load 成功不足以解除 fence。 |
| `SnapshotValidator` | 校验 save hash、grid、lifecycle、registry、RNG、scheduler seals。 | 只读；不得修复 Grid、NetId 或 GameObject。 |
| `ClientTailReplayer` | 校验每页 exact journal prefix，写入 receiver/buffer。 | page checkpoint 与 final head/Ready proof 分离。 |
| `ClientReadyHandoffService` | 处理 Prepared、PreparedAck、Committed。 | 只接受 exact immutable proof；无 ACK loop。 |

### 7.2 global cut

`CanonicalCutCoordinator` 仍是 host-side state machine，使用与 command commit 相同的
`AuthorityTransactionGate`。它只处理 global cut，不生成 per-client repair snapshot。

```text
prefix through CUT(G)  -> immutable native snapshot + semantic seals
post-CUT authority frames -> one global AuthoritativeCommandJournal
```

cut marker 是 `CommandKind.ControlCut` 的 scheduled command；restore 是唯一的
`CommandKind.ControlRestore`，并且是 cut 后第一个 execution command。snapshot 包含：

- native save artifact 和 SHA-256；
- cut generation、tick、sequence、marker ordinal、`JournalPrefixCommitment`；
- frozen `SyncRegistryFingerprint`、scheduler、RNG、`EntityIdAllocator`、lifecycle/tombstone state；
- versioned `CanonicalNativeStepPlan`、private `simDt`/`simSubTick`/`hasFirstSimTickRun` projection，以及
  sealed `U59NativeLayoutManifest`（U59 fingerprint、canonical epoch、layout epoch、only-sim global
  order、producer stable keys、producer slot、sink-assigned frame/frame-local slot、cursor state 与 digest）。未经 explicit irrelevance
  proof 排除的 cursor 不得省略；restore 先 validate manifest 再按其 global order restore；successor
  layout 只由 pre-global-cut `U59NativeLayoutTransition` 形成新的 snapshot/hash lineage；
- read-only grid/lifecycle/registration semantic seals；
- 已经 authority-committed 但尚未执行的 future tick buckets、其 exact command bytes 和
  已提交 allocation frontier。

snapshot 不保存任何 append 前 `IAuthorityPlanReservation`，因为那类 reservation 没有 canonical
publication。已经 append 的 `BuildCommit`/creation command 会在 scheduler state 或 post-cut
journal 中保留 exact planned identity；因此 restore 后 allocator 不会重用 ID，且 command 在自己
的 tick 执行 `LifecycleRegistry.Admit`。已 `Bound` 的 lifecycle entry 在 restore 后恢复为
`Allocated + RequiresNativeRestoreBinding`，只允许 `BindAfterNativeRestore` 校验同一 immutable
descriptor。snapshot 不允许根据 Grid、name、position 或遗留 `NetworkIdentity` 猜回 lifecycle。

客户端可见的 `CanonicalSnapshot` 不保存 reconnect credential verifier 或 host peer ownership。
Host 在同一 cut 的私有 persistence section 另保存 `HostPeerAuthorityLeaseSeed[]`，并仅在 host
恢复 authority 时交给 `HostPeerAuthorityLeaseLedger`。这份 seed 与 snapshot manifest 的 generation、
prefix、registry fingerprints 和 lifecycle binding 精确绑定；其缺失、版本不匹配或 secret/verifier
损坏使 host session bind 拒绝，不能退化为一个新 token 或默认 live peer。

`AuthoritativeCommandJournal` 保存 exact `AuthorityFrame` bytes。旧
`ReliableSyncBacklog` 的 arbitrary reliable packet queue 不再作为权威来源；它拆分为
global journal、peer tail cursor、after-Ready resync queue 和 explicit ephemeral drop policy。
持久化保存 snapshot/cut commitment、commitment codec version、next expected ordinal 和 post-cut
exact canonical envelope bytes。restore/tail replay 从持久化 commitment 开始，逐 frame 重新验证
prior identity 并推导 resulting commitment；page checkpoint 只索引 exact bytes，不能保存或生成
一份脱离 envelope 的替代 prefix proof。

### 7.3 reconnect 和 load fence

`ReconnectTransaction` 在一个 authority transaction 内替换：logical peer 的 current
transport binding、connection generation、capability、sync barrier owner、tail cursor、
`AppliedSimulationReceipt`、lease/plan。旧 callback 在 transport ingress 按 captured
connection generation 丢弃。任何 binding 与 cursor 的混合可见状态 terminal。
reconnect 保留同一 generation 的 exact receive/apply commitment lineage，并从新 binding 重发
原始 canonical envelope bytes。新连接携带的 cursor/proof 只能与 snapshot、journal replay 已推导
或持久化的完整 commitment 做 equality check；它不能成为 commitment 字段的来源。缺少 derivation
carrier、codec version 不匹配、prior identity conflict 或 TickCompletion required-prefix conflict
一律 terminal，不能通过重新计算 side-channel metadata 修复。

当前 `WorldLoadLifecycleFence` 不是 final owner。它在 cutover 前拆为
`Common/Session/WorldLoadLifecycleStateMachine`（value-only phase/generation/capability transition
owner）、`Integration/Bootstrap/MultiplayerPersistentRoot` 内唯一的 `WorldLoadDispatchGate`
（persistent producer quarantine owner）、`Client/Session/ClientWorldLoadFence`（client typed
transition port）、`Host/Joining/HostBootstrapWorldLoadFence`（fresh-host typed transition owner）与
`Host/Joining/HostWorldReloadFence`（cut/reload quorum typed transition owner）。host/client 只能提交
typed transition request，不能直接改变 shared phase。

host UI 在 native `LoadGame`/`NewGame` 前只能调用 `HostBootstrapWorldLoadFence.BeginHostBootstrap`。
该调用 arm exact `WorldLoadOperationGeneration`/`WorldLoadCapability`，不发布 transport-host role，
不启动 `GameServer.Start()`，也不 bind authority。`GameBridge/U59/U59WorldLoadOperationSlot` 保存该
pre-armed operation；U59 load prefix 只 attach matching operation，postfix 只记录其 load success，
`Game.OnSpawn` 只 complete 同一个 operation。它不能从 `ShouldHostAfterLoad`、`IsHostInSession`、
transport id 或 callback ordering 推断 role。`U59WorldLoadOperationSlot` 的 client/canonical reload path
复用同一个 exact operation-slot contract，overlap 和 generation conflict terminal。

`GameBridge/U59/U59WorldLifecycleAdapter` 只把 slot 验证后的 native load/`Game.OnSpawn` callback 转为
带 generation/capability 的 value event，不能改变 fence phase。`WorldLoadDispatchGate` 隔离 tick
pump、packet dispatch into world、animation scan、bulk aggregation、main-thread actions 和 session
callbacks；只有 generation/capability 精确匹配的 loading control、snapshot/tail transfer、Ready 和
terminal message 可以穿过。它不通过“packet type 相同”做宽松 bypass。

### 7.4 canonical session artifact 与 typed session start

`CanonicalJoinPointCoordinator` 当前同时拥有 plan、marker、capture、reload、quorum、artifact
publication 和 terminal teardown，不能继续充当每个 consumer 的直接依赖。目标拆出一个
`CanonicalArtifactLifecycle` deep module：它拥有 staged/captured/published artifact state 和
publication revision；`CanonicalJoinPointCore` 只拥有 cut state transition，
`CanonicalPostCutJournal` 只拥有 exact ordered frame retention，`CanonicalReloadController` 只驱动
native reload saga，`ReadyManager` 只拥有 peer proof/quorum ledger。

```text
CanonicalJoinPointCore + CanonicalPostCutJournal
  -> CanonicalArtifactLifecycle.PublishAfterPostReloadSeal
  -> CanonicalSessionArtifactSource
  -> host: sealed FreshHostGenesisOrigin -> P13GenerationAssemblyCoordinator Stage A
             -> CreateFreshGenesis -> GenesisSimulationAggregate
             -> J0/J1/J2 -> FreshHostGenesisResult
             -> Stage B -> same driver + one control -> complete runtime
  -> client: verified CanonicalSnapshot + exact SnapshotGeneration
             -> P13GenerationAssemblyCoordinator
             -> simulation factory + control factory -> atomic normal bind
```

`CanonicalArtifactLifecycle` 的外部 seam 只表达 artifact 生命周期，不暴露 coordinator 的 transport
或 Ready side effect：

```csharp
public interface ICanonicalArtifactLifecycle
{
    CanonicalCaptureTicket Stage(CanonicalCaptureInput input);
    void CommitCapture(CanonicalCaptureTicket ticket);
    void PublishAfterPostReloadSeal(CanonicalPublicationTicket ticket);
    bool TryReadPublished(out CanonicalSessionArtifact artifact);
    void Invalidate(CanonicalEpochGeneration generation);
}
```

所有 ticket 只能由 coordinator 的 authority gate 创建；`Stage` 未经 `CommitCapture` 不可读取，
`PublishAfterPostReloadSeal` 只能接收 matching generation 的 post-reload semantic seal，`Invalidate`
使同一 generation 的后续读失败。network I/O、world load、Ready quorum 和 packet callback 留在
各自 orchestration module，不能借这个 interface 写 artifact state。

`CanonicalSessionArtifactSource.TryReadPublished` 在同一 coordinator gate 内只能返回已 published 且
exact plan/identity 匹配的 immutable snapshot。normal cut/client consumer 还要求 matching Ready；fresh
host 的 `FreshHostGenesisBootstrapExecutor` 在 exact `HostBootstrapWorldLoadFence` capability 已由
`Game.OnSpawn` complete 后，使用同一 gate 的 genesis publication 与相同 snapshot reference/manifest
构造 `FreshHostGenesisResult`，再交给 normal host coordinator 和
`HostAuthorityLifecycleBindingSlot`。此时不存在 peer Ready，也不能向 client
或 presentation consumer 暴露 artifact。consumer materialize 前后都必须以
`CanonicalEpochGeneration`、cut tick/sequence、marker ordinal、publication revision、journal frontier
和 published identity 复核 currentness；reload、rotation、journal append 或 reset 中任何一个进度变化
都令结果无效。

artifact 可以保存 native save bytes/SHA-256、stable baseline commitment、post-reload grid/lifecycle
seal 和 `ExactLegacyJournalFrames`。后者的字段必须明确标成 legacy bytes：它既不是
`CanonicalAuthorityEnvelope`，也不含 `JournalPrefixCommitment`、`AppliedSimulationReceipt` 或
Protocol 13 frame digest。不得以 legacy frame ordinal、command sequence 或任意 digest 合成 P13
lineage。

typed snapshot material 与 canonical transfer identity 分开传播：

```text
P13SealedCanonicalArtifact -> CanonicalSnapshot -> host seed / generation assembly coordinator
P13CanonicalSnapshotTransferVerifier(artifact)
  -> P13SnapshotTransferIdentity -> admission wire
  -> AuthenticatedClientSessionProjection
transferred CanonicalSnapshot + exact SnapshotGeneration
  -> verify manifest identity against admission
  -> client generation assembly coordinator -> load/restore
```

admission wire 不携带 `CanonicalSnapshot` object；`P13SnapshotTransferIdentity` 也不能代替 native
artifact bytes 或 deterministic snapshot sections。host 以同一次 capture/publish 的 typed identity 和
canonical manifest/digest 交叉验证。client 独立取得 typed `CanonicalSnapshot` 后，逐项验证 snapshot
id、build、两个 typed generation、prefix anchor、proposal/execution fingerprint、manifest/transfer
digest，再把 exact `SnapshotGeneration` 原样传给 world load/restore。

两个 source wrapper 都依赖显式 provider，不读取 legacy session fields：

| source | required provider | 必须给出的真实值 | 拒绝条件 |
| --- | --- | --- | --- |
| `P13HostAuthoritySeedSource` | `IP13HostAuthoritySeedInputsSource` | canonical snapshot、host authority position/receipt、peer binding/tail/apply replay seed、pending command set。 | snapshot/cut/fingerprint/receipt 不同；provider 缺失；legacy post-cut journal 非空但没有逐帧 P13 envelope lineage。 |
| `P13ClientSessionStartSource` | `IP13ClientSessionStartInputsSource` | authenticated lease/capability、verified typed `CanonicalSnapshot`、exact manifest `SnapshotGeneration`、绑定 frozen catalog/ports 的 loader、semantic receipt、explicit capacities。 | 两个 generation 混用、snapshot/transfer identity、registry、receipt 或 fence 不匹配；loader/catalog/port 由 default/legacy state 伪造。 |

generation assembly coordinator 只消费 sealed `FreshHostGenesisOrigin` 或这两个 source 的 verified output，
并作为两个 factory 的唯一 caller。fresh Stage A 消费 origin，但不构造 session；host Stage B 只能在
exact genesis result/seed/transfer publication 之后、且 source 能证明 P13 start window 时绑定。client
只能在 authenticated lease 与完整 loader ready 后 one-stage bind。没有 concrete provider/wiring 时不构造 session，
不把 legacy tail replay 解释成 new authority plane。

`OnLoad` 构造的 source/slot 是 long-lived real provider，不是已完成 session 的 wrapper。
`HostAuthorityLifecycleBindingSlot`、`AuthenticatedClientSessionProjectionSlot`、
`CanonicalSessionArtifactSource` 与 `U59WorldLoadOperationSlot` 可以在 persistent root 安装时保持
unbound；它们只有在 exact host bootstrap 或 exact client P13 admission 产生 real immutable value 后才
readable。`TryReadPublished` 在 artifact 未发布时保持失败，slot 未 bind 时拒绝 capture；root 不能以
empty snapshot、default receipt/prefix、legacy packet tail 或 fabricated seed 让 session start。

### 7.5 fresh-host 与 client 的 exact bind event sequence

fresh host 的 event order 固定如下：

```text
ProductionProcessTopology configuration installed with session slots unbound
-> host UI calls HostBootstrapWorldLoadFence.BeginHostBootstrap before native LoadGame/NewGame
-> U59 load prefix attaches the exact armed U59WorldLoadOperationSlot operation
-> U59 load postfix records success for that operation
-> exact Game.OnSpawn completes the same host-bootstrap operation
-> bind exact fresh-world random fact
-> seal typed CanonicalEpochGeneration + SnapshotGeneration allocation for that exact completion
-> derive explicit genesis origin and J0 root commitment; no OnLoad/GameClock tick source
-> construct FreshHostGenesisOrigin from exact completion, J0, root digest, pre-CUT hash and snapshot id
-> P13GenerationAssemblyCoordinator Stage A accepts sealed FreshHostGenesisOrigin
-> ProductionGenerationSimulationFactory.CreateFreshGenesis creates only
   GenesisSimulationAggregate(driver/state/observer/native-plan state/temporary execution ports)
-> no P13 control, host authority session, admission fact, peer lease or transport exists
-> coordinator binds the aggregate's exact driver to GenerationSimulationLoopBindingSlot.Genesis
-> FreshHostGenesisBootstrapExecutor creates opaque FreshHostGenesisPreparation
-> bind a temporary CanonicalControlExecutionSlot sink from FreshHostGenesisExecutionPorts
-> publish J1 TickStart carrying exactly one registered global ControlCut and CanonicalNativeStepPlan;
   J1 is CutAnchor and there is no separate ControlCut frame
-> execute that CUT through the generation driver and controlled native adapter
-> publish J2 TickCompletion with prior=J1, required prefix=J1,
   state hash=post-genesis/post-native cut state and journal head=J2
-> capture and publish the exact artifact
-> re-read the same snapshot reference + manifest and return FreshHostGenesisResult:
   HostAuthoritySeed + sealed entropy + J2 post-native cut-state hash
   + validated retained P13 tail [J2]
-> coordinator Stage B validates exact HostAuthoritySeed/snapshot-transfer identity
-> construct and bind local authority, admission facts and HostAuthorityLifecycleBindingSlot
-> ProductionP13SessionControlFactory creates exactly one control
-> coordinator atomically binds root/session facts, promotes the same exact driver
   GenerationSimulationLoopBindingSlot.Genesis -> Bound, and installs P13SessionControlSlot
-> publish private P13GenerationRuntime(same driver, one control); no driver recreation/rebind
-> explicit host activation port starts selected Steam/Riptide lifecycle from explicit config
-> reserve and publish world activation
-> world activation publishes and exact Game.SimEveryTick lease lifecycle may begin
```

`HostBootstrapWorldLoadCompletion` 在 `HostAuthorityLifecycleBindingSlot.BindFreshGenesis` 成功前保持
未消费；executor 或 capture 失败不能烧掉 completion。任一步失败都按相反顺序撤销已发布的 world
activation reservation、local authority、admission facts、lifecycle binding、artifact/preparation、temporary
control sink 与 random binding。Stage A/B failure clear exact loop state、dispose unpublished aggregate，且不
发布 control/driver/session fact。terminal/reset 先 clear loop slot，再 terminate/release control，最后
dispose driver/aggregate。transport activation 不能早于 Stage B complete bind。UI、CLI、`DebugTools/**`
不能构造 origin/preparation，也不能提供 empty/default
generation、J0/root digest、pre-CUT hash、snapshot id、build、fingerprint、cut codec、native plan 或 tail。
host seed receipt causally covers J1；它不与 CutAnchor 混作同一个 receipt/prefix 语义。

client 的 event order 固定如下：

```text
external request supplies exact P13ClientHello XOR P13ClientReconnect plus explicit native client config
-> process-owned handshake port requires the exact host carrier and current TrustedTransportIdentity
-> P13ClientHandshakeDriver advances the external request
-> Host IP13SessionAdmissionPort creates/rebinds the peer lease under AuthorityTransactionGate
   and atomically freezes TailReplayTarget as an exact JournalPrefixCommitment
-> P13ClientAdmission arrives on the exact host connection generation
   with same-generation TailReplayTarget equal to or descendant of InitialPrefix;
   the target contains no AuthorityFrame bytes or legacy metadata
-> AuthenticatedClientSessionProjectionSlot validates and installs the immutable projection
-> AuthorityFrameReceiver receives and buffers ordinary exact canonical P13 envelopes
-> canonical transfer yields typed CanonicalSnapshot and exact SnapshotGeneration
-> verify manifest identity including both generation domains; no raw-long conversion
-> P13GenerationAssemblyCoordinator accepts verified client material
-> ProductionGenerationSimulationFactory restores exact serialized scheduler/native state
   and creates the exact client generation driver
-> coordinator constructs one ProductionP13SessionControl
-> coordinator atomically binds root/session facts,
   GenerationSimulationLoopBindingSlot and P13SessionControlSlot
-> publish one private P13GenerationRuntime(driver, control); no partial publication
-> explicit client activation starts the bound generation lifecycle; only Started arms generation traffic
-> U59WorldLoadOperationSlot loads the typed snapshot using exact SnapshotGeneration
-> Game.OnSpawn completes that operation
-> ClientTailReplayer replays buffered P13 envelopes only through TailReplayTarget;
   later envelopes remain buffered for live (TailReplayTarget == InitialPrefix means zero tail)
-> catch-up tick plans execute through the same generation driver/U59SimulationLoopAdapter;
   replay without native plan execution cannot advance semantic receipt
-> semantic receipt and Ready handoff
-> client role/world activation publishes
-> exact Game.SimEveryTick lease lifecycle may begin
```

`P13ClientHello`/`P13ClientAdmission` never transit through `GameStateRequestPacket` or historical
`ProtocolVerified`. P12 is rejected historical protocol state. Only P13 bytes cross Steam/Riptide carriers;
P12 cannot create logical identity, connection binding, credential lineage, capability, snapshot identity,
journal commitment, receipt or Ready proof.

## 8. GameBridge：实体、物化、销毁和随机数

### 8.1 lifecycle

`LifecycleRegistry` 是唯一可写 identity map 的模块。它与 `EntityIdAllocator` 保持 process-long object
identity，generation bind/reset 只 restore/reset 内容。native callback 不得在 reset 后看到第二个实例。
状态只允许：

```text
Allocated -> Bound -> Retired -> Tombstoned
```

| 类 | 责任 | 禁止事项 |
| --- | --- | --- |
| `EntityIdAllocator` | host 创建可回滚 `EntityIdentityReservation`，在 journal append 后推进 committed allocation frontier。 | client local allocation；在 planner 外直接推进 frontier；从坐标/名称猜 identity。 |
| `LifecycleRegistry` | value-only admit、bind、retire、tombstone、snapshot/restore。 | 存取 `GameObject`/Unity handle，或 query 时 AddComponent、register、stale cleanup、发送 packet。 |
| `IdentityLookup` | pure `ExistingTargetBinding` -> bound `IResolvedSyncTarget` lookup。 | `GetNetIdentity` 式隐式创建、heuristic rebind、tombstone repair。 |
| `PlannedCreationTargetResolver` | 校验 command target、planned identity 与 allocation descriptor 的 exact equality。 | 查找/要求已存在 GameObject，或在 resolve 阶段写 lifecycle。 |
| `EntityMaterializerRegistry` | entity family 到唯一 materializer 的显式注册。 | 一个领域事件多条物化路径。 |
| `DestructionCoordinator` | execution 内先 retire，再 native destroy，最后 tombstone。 | cleanup 回补 identity 或重新广播 spawn。 |

现有 `Extensions.GetNetIdentity`、`TryGetNetIdentity`、`GetNetId` 的调用方必须分类。已执行的
creation command 在 `NativeMutationGate` 内先调用 `LifecycleRegistry.Admit`，再物化和 `Bind`；
它不是 planner 的副作用。观察、cleanup、presentation、query 和 late callback 只能使用
`IdentityLookup`。`EntityIdAllocator` 与 `LifecycleRegistry` 不能再由单一 `Allocate()` 同时写入，
否则 host planning 失败无法回滚 allocator/registry，也无法证明未发表 proposal 无副作用。

`LifecycleRegistry` 只保存 `LifecycleEntry` value state 和 expected binding descriptor；native
lookup/bind 通过 `INativeTargetHandlePort` 进入 `GameBridge/U59/**`。native `NetworkIdentity`
component 只能是 GameObject 上的 view，不是第二个 registry。
`NetworkIdentityRegistry` 不得 allocate、bind、revise、retire、tombstone 或镜像
`LifecycleRegistry` 状态；legacy lifecycle bridge 在 one-way cutover 删除。snapshot restore
把原先 `Bound` 的记录恢复为带 immutable expected binding descriptor 的 `Allocated`，只有
`BindAfterNativeRestore` 校验同一 world/net id/revision/prefab hash 后才能再次转为 `Bound`。
在此之前 `IdentityLookup` fail closed，不能用 object scan、位置、名称或旧 component 回填。

`CanonicalEpochGeneration` 和 `SnapshotGeneration` 在 snapshot/transfer/load 链中始终分域。
prefix anchor、journal 和 native artifact identity 使用前者；transfer manifest、world-load request 与
restore 使用后者。`P13SnapshotManifestIdentity` 同时携带两个 typed 字段，只用于证明它们属于同一
manifest；这不授权 compare、derive、convert 或把一个字段的 `.Value` 赋给另一个字段。

### 8.2 materializer

| materializer | domain payload | native adapter | 约束 |
| --- | --- | --- | --- |
| `BuildingMaterializer` | `BuildCommit` | `U59BuildingNativeAdapter` | completed/queued/replacement 走各自 `BuildingDef` API；identity 必须与 active command target 相同。 |
| `GenericPrefabMaterializer` | `GenericPrefabCommit` | `U59GenericPrefabNativeAdapter` | native-required prefab 和 completed building 拒绝。 |
| `ElementResourceMaterializer` | `ElementResourceCommit` | `U59ElementResourceNativeAdapter` | 资源参数、world、identity 全由 command payload 给出。 |
| `MinionMaterializer` | `MinionCreateCommit` | explicit minion adapter | template install、spawn、identity bind、deterministic ready 分开。 |
| `CreatureMaterializer` | `CreatureCreateCommit` | explicit creature adapter | 只接受 catalog 声明 template。 |

`BuildCommit` 是 host-owned typed payload，至少含 cell、position、orientation、
building definition id、**nonzero int prefab hash**、选材、temperature、facade、priority、
object layer、replacement policy、time built 和 planned lifecycle identity。proposal 不分配
identity，不调用 `BuildingDef`，也不从本机 UI 或 Grid 补参数。

### 8.3 simulation state

| 类 | 所有权 |
| --- | --- |
| `RandomStateBridge` | 用 versioned `RandomStreamId` 派生并持久化 deterministic stream 的 algorithm/state/draw count。 |
| `U59PersistentSessionSeedSource` | 在成功 worldgen/load 后读取 `SaveLoader.Instance.GameInfo`，以 `SaveGame.GetSaveUniqueID(GameInfo)` 的 strict UTF-8 SHA-256 前八字节导出 nonzero master seed，并创建空 stream canonical state。 |
| `SessionRandomStateSlot` | 在 host bind 前只接受上述 U59 source，在 client bind/restore 时只接受 canonical snapshot random section；同一 persistent root 共享它。 |
| `StateHashCollector` | sorted read-only contributors 的 canonical hash；不修复 world。 |
| `NativeMutationGate` | command/load/presentation context admission；所有 native mutation 要求相应 context。 |
| `ProductionGenerationSimulationFactory` | `CreateFreshGenesis` 只创建 Stage A simulation aggregate与 temporary execution ports；verified client material 创建 normal aggregate。它不创建 control/session；最终 dispose 由 assembly coordinator 触发。 |
| target `U59NativeLayoutProducerTargetCatalog` / `U59NativeLayoutProducerContext` / `U59NativeLayoutSinkGuards` | catalog 精确列出 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>`、state `InternalUpdate` candidates；context 保存 actual generic/runtime identity 与 producer locals；guards 要求 `AddBucket -> BucketGroup.AddBucket` exactly ordered permit，并只在 post-call 读取 `bucket.frame`。当前无 runtime-proven implementation，保持 `BLOCKED / NO-GO`。 |
| target `U59NativeLayoutManifest` / `U59NativeLayoutTransition` / `ICanonicalNativeLayoutPort` | manifest 绑定 assembly fingerprint、canonical/layout epoch、producer stable key、global order、producer slot、sink-assigned frame/frame-local slot、cursor state 与 sealed digest。internal port 返回 fresh/client/successor 的 verified immutable identity；transition 是 target-only pre-global-cut command。当前无 production implementation，保持 `BLOCKED / NO-GO`。 |
| `U59CanonicalSimulationStatePort` | exact ABI capture/restore `simDt`、`simSubTick`、`hasFirstSimTickRun`、current native plan 和 sealed manifest-required state-machine bucket cursors；不可从任一 `AddBucket` sink、Detached phase 或 post-hoc scan 推断 key/order。 |

`RandomStreamId` 是 canonical tagged union：`Command(generation, world, sequence)`、
`Tick(generation, world, tick)`、`Control(generation, control kind, control revision)`、
`Load(generation, snapshot digest)`。`RandomStateBridge` 用固定 algorithm version、session seed 和
domain-separated canonical `RandomStreamId` bytes 派生 seed；每次 draw、algorithm state 和 draw
count 均进入 persistence/state hash。zero-command tick 必须使用 `Tick` stream，不能回退 global
RNG。`UnityEngine.Random` 仅可由 `U59UnityRandomObservationAdapter` 在 Debug observation
读取，不能进入 receipt、baseline、cut proof 或 convergence claim。任何 handler 使用 Unity
global RNG 时，要么改为 `RandomStateBridge`，要么在 multiplayer session 中 fail closed。

`U59PersistentSessionSeedSource` 不能在 bootstrap、连接建立或 client local startup 调用。fresh host
只有在 `LoadFromWorldGen` 或 `Load(IReader)` 成功、`GameInfo` 已恢复后捕获 random root；save header 的
stable colony identity 是唯一可接受来源。`Guid`、`Random`、world seed、clock、transport id 和本地
client derivation 都不进入 session seed。snapshot 始终编码 nonzero master seed 与完整 stream state；
client 仅 restore，永不从本机 save 再派生。

`SimulationTickBridge`、random state、native simulation state、semantic seal 和 role driver 都属于一个
canonical generation。fresh host factory 只从 exact native completion/J0 后的
sealed origin 建立它们；client factory 只从 serialized snapshot state restore。`OnLoad`、`GameClock`、
local `Time.deltaTime` 和 bootstrap policy 都不能提供 current tick。`SimulationTickBridge`、native state port
与 adapter source surfaces 已存在，但 production root 尚未提供有效 tick-origin/bridge provider，且 native
cursor proof/provider composition fail closed，仍是 `NO-GO`。当前不存在 generic deferred-native abstraction；只有 separately
proven named U59 domain 才可增加领域专属的可恢复、可哈希 pending state。

### 8.4 U59 专用实体构建合同

以下类属于 `GameBridge/U59/**` 的 implementation。它们的 value contract 在 `GameBridge/World`、
`GameBridge/Social`、`GameBridge/Dlc`；`Common`、`Host`、`Client` 与 `Integration` 不保存 native
object 或 `ITelepadDeliverable`。

| 领域 | value-side class | U59 adapter | 精确规则 |
| --- | --- | --- | --- |
| incubation Start/Complete | `IncubationTransitionCommit`、`IncubationPendingCommandLedger` | `U59NativeEventMaterializationPort` | Start 只进入 hatching；Complete 以 Start 已提交 child identity 调用 `IncubationMonitor.SpawnBaby(IncubationMonitor.Instance)`。U59 不提供 template 参数，schema 显式编码 `TemplateArguments.Count == 0`。 |
| incubation ingress | `IncubationTransitionObservation` | `U59LifecyclePatchAdapter` / `U59HarmonyTargetCatalog` | `GoTo` 的 descriptor 精确指向 `StateMachine.Instance.GoTo(StateMachine.BaseState)`；`IncubationMonitor.Instance` 只作 receiver/state 分类。`SpawnBaby` 是 `IncubationMonitor` 的 private static exact target。 |
| bionic assignment | `BionicAssignmentProposal` -> `BionicAssignmentCommit` | `U59BionicAssignmentIngressAdapter` / `U59DlcNativePort` | ingress 只 canonicalize `MinionIdentity`、`StoredMinionIdentity` 或 `MinionAssignablesProxy.GetTargetGameObject()`；null、`AssignmentGroup` 与未知 `IAssignableIdentity` 拒绝。commit 不含 invented slot id 或 `target_instance_id`；native execution 使用 permit 后的 `BionicUpgradeComponent.Assign` / `Unassign`。 |
| immigration | `ImmigrationOfferStateMachine`、slot-only `ImmigrantSelectionProposal`、`ImmigrantDeliveryPlan` | `U59ImmigrationOfferObservationPort`、`U59ImmigrationDeliveryMaterializer` | offer order、selection slot、delivery shape、commitment 与 generation/reshuffle RNG 是 host state。selection 以 exact active deliverable 进入 `Telepad.OnAcceptDelivery`；reject 调 `Telepad.RejectAll`。UI `ImmigrantScreen` 只捕获 proposal，不执行 authority mutation。任何 deferred native delivery 必须先作为具名领域证明其可恢复、可哈希 state；当前没有该合同。 |

`IncubationPendingCommandLedger` 是 pending child identity 的唯一 persistence/hash contributor。Start
reservation 只在 journal append 后转 committed；Complete 需要 incubator target、template id、prefab
hash 与 child identity 全部精确匹配，成功后消耗同一 entry。abort 恢复 reservation，post-publication
failure poison 清除 entry。codec 按 lifecycle target 排序，拒绝重复、非规范顺序、截断、尾随 bytes
和 template-argument count 非零的 payload。

### 8.5 immigration offer 与 materialization 的完整类设计

移民不是普通 entity create。一个 `ImmigrantOfferSnapshot` 保存 full printing-pod lifecycle target、
generation、strict lowercase SHA-256 commitment 和有序 `ImmigrantOfferSlot[]`；每个 slot 只有 stable
index 与 immutable `ImmigrantOptionValue`。commitment 的 canonical bytes 包含 domain tag、schema、
pod target、generation、slot count、每个 `(slot index, option bytes)`。它不得先排序 option，也不得
把 uppercase commitment 规范化后接受。

```csharp
public interface IImmigrationOfferReadPort
{
    ImmigrationOfferSnapshot RequireCurrent(SyncTargetId printingPod);
}

public interface IImmigrationOfferStateMachine
{
    void InstallInitial(ImmigrationOfferSnapshot next);
    void Replace(ImmigrantOfferIdentity expected, ImmigrationOfferSnapshot next);
    ImmigrantOfferSnapshot RequireSelection(
        ImmigrantOfferIdentity expected, int slotIndex);
    void CompleteSelection(ImmigrantOfferIdentity expected);
    void CompleteReject(ImmigrantOfferIdentity expected);
}
```

这个 aggregate 位于 `GameBridge/Social`，只保存 immutable value data。它是 canonical snapshot 和
state-hash contributor；不保存 `Telepad`、`ImmigrantScreen`、container 或 `ITelepadDeliverable`。
`InstallInitial` 要求没有 active offer；reshuffle 用 `Replace(expected, next)` 做 CAS。native timeout/end
也必须进入 typed expiry transition。`Telepad.OnAcceptDelivery` 会先调用 `EndImmigration`，因此旧
`ImmigrantOfferEndPatch -> legacy Clear()` 不能继续写 authority state，否则会在 materialization 前
重入并提前清掉 offer。

proposal 和 commit 的职责固定如下：

```text
ImmigrantOfferOpenProposal { PrintingPodTarget }
ImmigrantSelectionProposal { ExpectedOffer, RejectAll, SlotIndex? }
ImmigrantReshuffleProposal { ExpectedOffer, ordered slot selectors }

ImmigrantOfferCommit {
  Initial | Replace,
  ExpectedIdentity?,
  NextSnapshot,
  RandomPlanningProvenance     # 只用于 initial generation / reshuffle
}
ImmigrantSelectionCommit {
  ExpectedOffer,
  Reject | Accept,
  SlotIndex?,
  ImmigrantDeliveryPlan?       # Accept 时由 host 从 stored slot 复制
}
```

selection proposal 不携带 complete option、planned identity 或 RNG。Reject 的 slot 与 delivery plan
都为空；Accept 两者都存在。selection/reject execution 的 random draw count 固定为零。初次 offer
generation 和 reshuffle 的 RNG advance 与 identity reservation 使用同一 authority transaction：
append 前可 abort，append 后 commit，post-publication failure poison。

`ImmigrantDeliveryPlan` 是 union，不能再把结果塞进一个 `PlannedIdentity`：

```text
DuplicantDeliveryPlan
  fixed option + one planned minion creation

CarePackageDeliveryPlan
  fixed option + planned wrapper creation
  + ordered planned content creations
```

每个 planned creation 由 `EntityLifecycleIdentity`、`ExpectedBindingDescriptor` 和 exact native
descriptor 组成。Host planner 从 package id/quantity 的 U59 catalog 计算 content batch：element
为一个 resource，discrete prefab 为 exact `ceil(quantity)` 个 child。child family 必须逐 package
catalog 证实；未知 package 拒绝，不能默认 `GenericPrefab`。所有 wrapper/content identity 由一次
reservation transaction 批量预留。

`IImmigrationSelectionMaterializerPort.Materialize(plan, printingPod)` 复用通用 planned/batch creation
scope 与 `AdmitCreation -> exact observed binding -> Bind` 路径。duplicant delivery 可以在 command
内完成。care package 的任何 deferred native delivery 当前没有 production contract，因而不得登记
generic pending action、调用 `CarePackage.SpawnContents` 自行产生未计划 child，或假称进入
snapshot/state hash。只有该具名 U59 domain 另行证明其 native state 可恢复且可哈希后，才能引入
domain-specific contract；native side effect 后任一 binding 或 offer completion 失败仍须
session poison/resync/terminal，没有可信 rollback 或 retry path。

当前 production path 仍使用 legacy packet、legacy offer state 与 order-insensitive commitment；
`IImmigrationHostPlanner` 和 `IImmigrationSelectionMaterializerPort` 也没有 concrete P13 source。
在上述 aggregate、U59 observation、planner、具名 domain contract 和 legacy authority path 证明完成前，
`Social/ImmigrationModule` 必须保持未注册。

### 8.6 DLC planner 的拆分合同

`IDlcHostPlanner` 不能继续作为一个接收所有 DLC proposal 的聚合 interface。它会把 bionic、dock、
POI、geothermal、fossil、cryo、particle、rocket、filter、locker、studyable、tear 与 minnow 的
不同 state/revision 模型压成一份 generic read。目标目录在 `GameBridge/Dlc/Planning/**`，每种
commit 有一对专用 read/reservation seam，例如：

```text
IBionicAssignmentReadPort       -> BionicAssignmentPlanner
IRemoteWorkerDockReadPort       -> RemoteWorkerDockPlanner
IPoiTechReadPort                -> PoiTechPlanner
IGeothermalReadPort             -> GeothermalPlanner
IFossilMarkerReadPort           -> FossilMarkerPlanner
IRocketSettingsReadPort         -> RocketSettingsPlanner
IClusterLocationFilterReadPort  -> ClusterLocationFilterPlanner
IStudyableReadPort              -> StudyablePlanner
ITemporalTearReadPort           -> TemporalTearPlanner
IMinnowDiscoveryObservationPort -> MinnowDiscoveryPlanner
```

每个 read port 返回 immutable actual state、exact lifecycle target、current revision 与所需 native
descriptor；planner 在 authority gate 内据此预留 `StateRevisionTransition`，再产生单一 typed commit。
没有 exact read/revision source 的 route 不注册。`DlcPlannerCatalog` 只装配这些 typed planner；它不
提供 fallback planner、default transition、reflection target lookup 或 bare NetId resolver。

`BionicAssignmentPlanner` 的 read model 是特例：它读取 upgrade lifecycle target、actual current
assignee canonical target 和 slot availability，产生 nullable assignee commit。`BionicUpgradeComponent`
内部选择 empty slot，因此 command schema 没有 slot field。执行侧的 `U59DlcNativePort` 只在 active
`HarmonyExecutionPermit` 下调用 exact `Assign(IAssignableIdentity)` 或 `Unassign()`；planner/adapter
都不把 `AssignmentGroup`、unknown assignee 或 native instance id 转成 canonical identity。

## 9. Integration：P13 transport 与历史协议删除边界

`IPacket` 是已退出 production authority path 的历史 representation。production 没有 P12 decoder
或 packet-to-intent compatibility seam；旧 packet callsite 必须
改为 typed proposal/observation/presentation source 或删除。P12 payload 由 P13 ingress 拒绝。

| 输入族 | `Integration` 输出 | 目标 command / 处理 | 必须保留的字段 |
| --- | --- | --- | --- |
| typed UI/native proposal source | `ClientIntent` | 对应 frozen typed proposal DTO。 | lifecycle target、desired intent、stable causal key、domain arguments；caller expected revision 不进入 proposal。 |
| build tool ingress | `BuildProposal` | host 生成 `BuildCommit` 和 planned lifecycle entries。 | world/cells/definition/materials；client 不分配 ID。 |
| copy-settings tool ingress | `CopySettingsProposal` | typed destination target 与 source target。 | 两个 lifecycle-bound ref；禁止 source cell/name fallback。 |
| cell-range tool ingress | `CellRangeProposal` | typed `SyncTargetId.Cells(world,start,end)`。 | explicit world 和 canonical bounds。 |
| Immigrant selection | `ImmigrantSelectionProposal` | host 从 `ImmigrationOfferLedger` 的 exact ordered snapshot 生成 `ImmigrantSelectionCommit`。 | offer identity/slot/commitment、delivery plan；selection/reject 不携带或消耗随机流。care package 可产生 0..N 个 lifecycle creates，不能假定一个 identity。 |
| native host event | `HostNativeObservationCapture` | Host 在 `AuthorityTransactionGate` 内验证 raw capture、构造 `HostNativeObservation`，再经 Host-side observation/admission port 进入独立 `NativeSpawnCommit`、`IncubationTransitionCommit` 等。 | raw capture 只含 receiver classification、canonical native parameters、world/prefab facts、ingress descriptor/fingerprint 和 local correlation；authority/gate proof、causal ticket、reservation/existing lifecycle target 与 random stream 由 Host 生成。 |
| schedule/research/speed/social mutation | explicit domain proposal | host planner 读取并预留当前 revision，再产生一个 revision-bound typed command。 | desired intent、world/entity lifecycle target；expected -> committed revision 只存在于 commit。 |
| `P13ClientHello` / `P13ClientAdmission` / P13 reconnect | dedicated P13 control DTO | `IP13SessionAdmissionPort`、`HostPeerAuthorityLeaseLedger`、`AuthenticatedClientSessionProjectionSlot` 与 host/client joining state machine。 | exact `TrustedTransportIdentity`、P13 binding/generation、two registry fingerprints、snapshot identity、receipt/prefix、capacity、opaque reconnect proof 与 Ready proof；P12 metadata、`ProtocolVerified`、legacy client id 或 packet registry fingerprint 不进入 authority state。 |
| historical P12 handshake/control/payload | rejected at P13 ingress | no production owner。 | P12 role/proof/token/metadata never supplies P13 logical identity、lease、snapshot、journal、receipt 或 Ready；Steam/Riptide carry P13 bytes only。 |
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
socket receive/send 只把 P13 bytes 与 `TrustedTransportIdentity` 交给 P13 decoder；P12 handshake、`GameStateRequestPacket`、
`ProtocolVerified`、`PacketHandler.CurrentContext`、legacy client id、packet registry metadata、Steam lobby
proof、legacy role/token/barrier 都不得创建、补全或验证 P13 logical peer、connection binding、credential
lineage、capability、snapshot identity、journal prefix、semantic receipt 或 Ready proof。

`HostNativeObservationCapture` 与 `IHostNativeObservationCapturePort` 位于 `GameBridge/World`，构成
U59/Harmony patch 唯一可调用的 value-only handoff。capture 的字段固定为 receiver classification、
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

每个 module 同时声明 proposal、execution registration、host planner 和 exact U59 ingress；不声明
historical packet decoder。一个类只拥有一个方向；不要让 `PacketHandler`、Harmony patch 或
DebugTools action 自行选择 executor。

| module | proposal -> command | GameBridge/U59 execution owner | 入口与边界 |
| --- | --- | --- | --- |
| `Tools/CellRangeToolModule` | `CellRangeProposal` -> one `CellRangeToolCommit` | `U59ToolCommandPorts` / `U59CellRangeTargetPort` | Attack、Capture、Cancel、Clear、Dig、Disinfect、EmptyPipe、Harvest、Mop、Disconnect、cell-priority；所有 endpoints canonicalize world/start/end。 |
| `Tools/BuildModule` | `BuildProposal(CellRange)` -> N `BuildCommit(Building)` | `IBuildPlanningReadPort` + `IBuildingIdentityReservationPort` + `U59BuildingNativeAdapter` | `BuildToolPatch` / `UtilityBuildToolPatch` 只发 proposal；host 生成每个 building identity。 |
| `Tools/BuildingInteractionModule` | `BuildingLifecycleProposal`、`CopySettingsProposal`、`MoveProposal`、`EntityPriorityProposal` -> corresponding commit | lifecycle/copy/move/priority U59 ports | CopySettings 的 source/destination 都是 lifecycle-bound；source 是 payload ref，destination 是 execution target。 |
| `World/WorldStateModule` | assignment、building config、name、research/red-alert/speed proposal -> revision-bound command | `WorldExecutionCatalog` uses `SyncCommandDescriptor`; exact U59 world ports | proposal 只带 intent 与 lifecycle target；host planner 读取并预留当前 revision，commit 才携带 expected -> committed transition。`IBuildingConfigurationAdmissionPort` 在 reservation/journal 前验证每个 exact configuration ID；speed gameplay 与 cut/restore control 不共用 command kind。 |
| `World/NativeEventModule` | `HostNativeObservationCapture` -> Host-gate-issued `HostNativeObservation` -> `NativeSpawnCommit` / `IncubationTransitionCommit` | `IHostNativeObservationCapturePort` + element/creature/incubation U59 adapters | U59 patch 只提交 raw capture。Host 在 gate 内创建 causal ticket、authority proof、random stream 与 lifecycle reference 后走 Host-side observation/admission chain；client 不能重放 Unity callback。 |
| `Social/ImmigrationModule` | selection/reshuffle proposal -> ordered delivery-plan commit | `U59ImmigrationOfferObservationPort` + `U59ImmigrationDeliveryMaterializer` | `ImmigrationOfferLedger` 固定 active offer order、commitment 与 delivery shape；initial generation/reshuffle commit 持有 `RandomPlanningProvenance`，selection/reject draw count 为零。缺少 exact Telepad offer source 或 delivery plan 时 module 不注册。 |
| `Social/ScheduleAndPolicyModule` | schedule/outfit/consumable policy proposal -> global/entity revision commit | `SocialExecutionCatalog`/`PolicyExecutionCatalog` use `SyncCommandDescriptor`; explicit schedule/policy adapters | proposal 不携带 expected revision，也不得为 validation 临时构造 `PolicyRevisionTransition(0,1)`；host planner 在同一 authority transaction 读取并预留 revision。global default、template mutation、minion permission 分开注册，commit 承载 revision transition。 |
| `Dlc/DlcStateModule` | typed proposal -> revision-bound/lifecycle-bound commit；`MinnowDiscoverCommit` host-only | `DlcExecutionCatalog` + per-domain `IDlcStateObservationPort` + exact DLC U59 adapter | 每个 planner 先从 host observer 读取 actual state/revision 并预留 transition；缺一个 observation/revision source 的 route 不注册。`BionicAssignment` 只使用 canonical lifecycle target，不使用 bare NetId、slot id 或 native instance id。 |
| `Control/JoinModule` | handshake/reconnect/cut/Ready DTO | Host/Client joining state machine | 不经过 proposal/command registry；它们不能写 simulation。 |
| `Presentation/AfterReadyModule` | cursor/chat/animation/config snapshot | presentation-only adapter | 不进入 journal、不推进 receipt；loading policy 明确为 resync 或 drop。 |

`Integration/Bootstrap/ProductionProcessTopology` 以固定顺序构造 process module：pre-native identity
graph、`GenerationSimulationLoopBindingSlot`、exact U59 runtime、`runtime.Install(loopSlot)`、world random
bind、runtime registration freeze、regular codecs、immutable policy、root/session graph、proposal ingress
bind、policy bind、install。host/client generation 只由
`Integration/Runtime/P13GenerationAssemblyCoordinator` 在 matching verified material 后组装；simulation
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
  -> exact U59 runtime
runtime.Install(GenerationSimulationLoopBindingSlot) exactly once
worldSink.Bind(runtime.FreshHostCanonicalRandom)
runtime.RegistrationSources -> frozen proposal/execution/planner catalog
ProductionProtocolCodecsFactory -> one regular codec aggregate
ordinary Schedule + batch RegisterBatchUpdate + state InternalUpdate candidate contexts
  -> context-bound ManifestEntry slot emission / two-stage AddBucket sink guards
  -> target U59NativeLayoutManifest(layout epoch) -> sealed digest
  (current production implementation BLOCKED / NO-GO)
pre-global-cut U59NativeLayoutTransition -> successor layout epoch -> same producer registration -> sealed successor digest
build/registry/codec/native descriptor/native-simulation schema facts + layout epoch/manifest schema/seal
  -> immutable P13FrozenBootstrapPolicy
process graph -> root/session composition
runtime.BindProposalIngress(frozen.Proposals, NativeProposalIntentSink(root.IntentPort))
policy bind -> MultiplayerBootstrapConfiguration(topology)
  -> MultiplayerRuntimeBootstrap.Configure -> topology.Install
sealed fresh origin OR verified CanonicalSnapshot + exact SnapshotGeneration
  -> P13GenerationAssemblyCoordinator
fresh: CreateFreshGenesis -> GenesisSimulationAggregate
  -> loop slot Genesis -> exact J0/J1/J2 only -> FreshHostGenesisResult
  -> local authority/admission facts -> ProductionP13SessionControlFactory.Create
  -> atomic Stage B: root/session + same driver Genesis-to-Bound + control slot
  -> private P13GenerationRuntime(same driver, one control)
client: verified material -> simulation factory + control factory
  -> atomic normal Bound/root/session/control bind -> private P13GenerationRuntime
terminal/reset -> clear loop slot -> terminate/release control -> dispose simulation
```

`MultiplayerMod.OnLoad` 只能调用一次 `CreateConfiguration(exact Harmony)`，再 `Configure -> Install`。
topology install 可以创建 persistent root、main-thread runner、loop slot 和 generation assembly coordinator；
它把 U59 runtime 一次安装到 Detached slot，只接线 concrete process dependency，不能读取或
fabricate session artifact、host seed、peer lease、client projection、receipt/prefix 或 Ready state。fresh
host generation 只在 exact `Game.OnSpawn` completion/J0 后组装；client generation 只从 verified typed
snapshot 与 exact `SnapshotGeneration` 组装。fresh Stage A 只允许 Genesis ControlCut；Stage B 在 J2
result 与 authority/admission prerequisites 完整后以同一 driver 原子 promote/bind。client 仍在
driver/control/root prerequisites 完整后一次原子 bind；任何提前 session activation 都拒绝。
production 不构造任何 historical packet registry 或 P12 decoder。`StateHashCollector` 必须在
generation construction 时注册 deterministic/native contributor；
empty collector 不能代表 semantic hash。`HostPeerAuthorityLeaseLedger`、
`HostAuthorityLifecycleBindingSlot`、`HostBootstrapWorldLoadFence`、
`AuthenticatedClientSessionProjectionSlot`、`U59WorldLoadOperationSlot`、
`ProductionSemanticSnapshotSealSource`、`IP13SessionAdmissionPort`、
`IP13SessionHandshakeTransportPort`、`ProductionP13SessionControlFactory`、
`P13SessionControlSlot`、`P13SessionTerminationSlot`、`IP13SessionTerminationPort`、
`GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、
`IAuthenticatedAuthorityTransportRegistry`、remote-only `IAuthorityTransportOutbox`、
`IHostAuthorityTerminalPort`、target-ownership projection、`IClientStateHashPortFactory`、
`IPresentationPlane`、`ILifecycleEventSink` 和 `INativeLifecycleObservationSink` 都必须有 concrete
implementation。slot 的 current session value 可以未 bind；empty/default/no-op implementation 不可返回
configuration。`LifecycleRegistry`/allocator 保持 process-long exact identity；generation restore/reset
不替换实例。`IHostLoopbackOutbox`、Integration-owned reconnect validator/peer map 和旧
`IClientFlowControlPortFactory` 不属于目标图。

`LegacyLifecycleBridge` 与任何历史 decoder 引用必须连同旧 production callsite 一起删除；没有声明的
symbol 不能靠 build-order、reflection 或 conditional branch 隐藏。

## 10. Debug、Release 和 Workshop isolation

Debug control 是生产 `IIntentPort`、`IReadOnlyQueryPort` 的 adapter。建议的类关系是：

```text
DebugTools/AgentBridgeMailboxAdapter
  -> DebugTools/TypedCliAdapter
      -> Common/Control/IIntentPort + IReadOnlyQueryPort
          -> Integration process topology / active generation projection
              -> HostAuthorityCoordinator / client query projection
```

`IIntentPort` 接受 typed action DTO，返回 `IntentSubmissionReceipt`，至少包含
`CausalKey`、`ProposalRegistryId`、local disposition（`Queued`、`Rejected`、`Unavailable`）和
结构化 failure code。它报告的是本地 ingress 接受状态，不把 `Queued` 伪装成 host admission 或
gameplay execution 成功。`IReadOnlyQueryPort` 返回 `SessionStatus`、`ReplayStatus`、
`CandidateStatus` 等不可变查询结果。两者都不暴露 raw packet、reflection method、arbitrary
payload、executor、journal、Ready internal 或 native object。AgentBridge mailbox、CLI、debug
action name、test catalog 和 screenshot implementation 只存在于 `DebugTools/**`。当 production runtime
未安装或 session unbound 时，typed intent/query 只返回 `runtime_unavailable`；它们不能借此启动 host、
client、transport 或 world activation。

Release isolation 是物理编译和 artifact 两层合同：

1. Release 从一个完整 `DebugTools/**/*.cs` source root 排除，debug Harmony patch 同样在该 root
   或一个完整 explicit debug item group。不能依赖逐文件 curated removal 清单。
2. production diagnostic 通过 production-owned logging/query abstraction；Networking/Patches
   不直接 `using ONI_Together.DebugTools`。
3. source/item audit、IL/Cecil assembly audit 与 Workshop byte audit 必须消费同一个 canonical
   forbidden-marker set；检查 metadata、type/member/parameter/attribute names、strings、resources、
   PDB presence 和 staged tree。`AgentBridge`、`AgentControl`、`AgentAction`、`DebugTools`、
   `DebugConsole`、debug action ids 与 debug patch names 均为零命中。
4. Workshop packager 只读取唯一 frozen candidate 的 allowlisted Release artifact、metadata、
   translations、assets 和 notices；拒绝 Debug DLL、PDB、Python CLI、mailbox path、test
   artifact 和未审计 staging content。

当前项目文件已把非 Debug 的 `DebugTools/**`、`Tests/**` 从编译/资源项中物理排除，production
source 的 forbid-token 静态复扫也为零。这只能说明 source/item 前置条件成立。Release DLL 尚未构建，
现有 source、Cecil audit 与 Workshop byte scanner 的 marker 集合仍有漂移，必须收敛为一个 canonical
set，并把通用 `DebugTools` 纳入 type/symbol/string marker，
并与候选 manifest 的 DLL SHA-256 和最终 stage DLL SHA-256 绑定；在此之前 Release isolation 仍是
`NO-GO`。

## 11. 旧模块的迁移、删除和唯一所有权

| 当前模块 | 目标 owner | cutover 规则 |
| --- | --- | --- |
| `Networking/Determinism/DeterministicCommand*`、`DeterministicCommandTimeline` | `Common/Protocol`、`Host/Authority`、`Host/Scheduling`、`Client/Simulation` | 新 scheduler 接管时一次删除旧 executable timeline。 |
| `DeterministicSimulationPatch` | `U59HarmonyBootstrap`（唯一注册） -> `GameBridge/U59/U59SimulationLoopAdapter`（唯一 lifecycle executor） + `HostTickScheduler` / simulator engine | `Game.SimEveryTick` 只进一个 runtime，且只有 bootstrap 能注册其 patch。 |
| bool 型 `ISimulationLoopSink`、read-only prefix `float`、client receive-time native phase | `CanonicalNativeStepPlan` + lease 型 sink + `U59SimulationLoopAdapter` + `U59CanonicalSimulationStatePort` + target producer-owned `U59NativeLayoutManifest` | `TickStart` 只 arm；prefix 以 `ref float dt` 或等价 seam enforce plan；0/N substep、accumulator/current plan、manifest seal/global order/bucket cursor 经 snapshot/hash；completion 只匹配已完成 lease。 |
| `StateMachineUpdater.AddBucket` / `BucketGroup.AddBucket` 的 Detached-only gate，或 `ManifestEntry<T>` 单点 producer | `U59NativeLayoutProducerTargetCatalog` + `U59NativeLayoutProducerContext` + `U59NativeLayoutSinkGuards` -> `U59NativeLayoutManifest` / pre-global-cut `U59NativeLayoutTransition` | ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> -> ManifestEntry<T>`、batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>`、state `InternalUpdate -> AddBucket` 都进入 exact candidate set；stock Game.OnSpawn 两个 batch 绕过 `UpdaterManager<T>.Add`。`ManifestEntry` 只发 slot；两个 sink 依 permit 严格推进并在 post-call 读取 `bucket.frame`。unknown/direct/duplicate/unannotated registration 或原地修改 sealed epoch terminal。动态 registration 只由 transition 打开 successor epoch 后的同构 registration 造成；不按 Detached/worldgen/loop phase freeze。 |
| `RunCatchUpTick` 无 caller、tail replay 只 buffer | `P13GenerationAssemblyCoordinator` 持有的 exact role driver | tail catch-up 逐 plan 经 bound loop slot 进入同一个 adapter；没有 native execution 不推进 semantic receipt。 |
| process-long `SimulationTickBridge` / random state | `ProductionGenerationSimulationFactory` + coordinator-owned simulation aggregate | 每 generation 从 sealed origin 或 verified snapshot 创建，coordinator teardown 最后 dispose；OnLoad/GameClock 不产生 tick。 |
| U59 runtime install 缺 non-null generation-independent sink | `Integration/Bootstrap/GenerationSimulationLoopBindingSlot` | topology 创建一次并让 runtime 安装一次；Detached/Binding/Loading/Genesis/Bound/Terminating 控制 pass-through、skip、genesis CUT 与 normal delegation。factory 不 rebind raw adapter。 |
| simulation factory 与 control factory 无共同 generation owner | `Integration/Runtime/P13GenerationAssemblyCoordinator` | fresh Stage A 创建/绑定 private genesis aggregate，Stage B 用同一 driver 加 control并发布 runtime；client one-stage。failure 零 session/control publication，teardown 为 loop clear -> control release -> aggregate dispose。 |
| `ProductionComposition`、`ProductionCompositionInputs`、InputsFactory | `Integration/Bootstrap/ProductionProcessTopology` | 原子删除旧四字段 flow；只保留 one-shot `CreateConfiguration(exact Harmony)`，无 public leaf bag/interface/compatibility overload。 |
| `AuthorityFrameKind.Tick`、`AuthoritativeTickFrame`、`AuthorityFrameFactory.CreateTickFrame`、`HostAuthorityRuntime.PublishTick` 及 client tick item/codec | `TickStartFrame`、`TickCompletionFrame`、`HostTickScheduler`、`ClientSimulatorEngine` | 同一 candidate 内删除旧单一 Tick serialization、receive/apply branch；任何旧 tick bytes 均 fail closed。 |
| `PacketHandler` client gameplay ingress | 删除；native/UI owner 直接调用 typed `IIntentPort` | production 不保留 packet-to-intent decoder；旧 callsite 必须原子迁移或不可达。 |
| `GameClient` 的 `GameStateRequestPacket`、`ProtocolVerified` admission flow | `P13ClientHandshakeDriver` + `IP13SessionHandshakeTransportPort` + `IP13SessionAdmissionPort` | transport 先给 exact `TrustedTransportIdentity`，driver 再发 `P13ClientHello`；P12 packet metadata、legacy lobby proof、`PacketHandler.CurrentContext` 与 numeric transport id 不进入 P13 authority。 |
| `MultiplayerSession.ShouldHostAfterLoad` 和 UI 直接 native load | `HostBootstrapWorldLoadFence.BeginHostBootstrap` + `U59WorldLoadOperationSlot` + `FreshHostGenesisBootstrapExecutor` | UI 先 arm typed host-bootstrap operation，再调用 native `LoadGame/NewGame`；prefix/postfix/`Game.OnSpawn` 只推进 matching operation，UI flag 不发布 role、origin/preparation 或 session authority。 |
| retired `GameServer.Start()` host path | generation-owned `ProductionP13SessionControl` activation | root host bind 后用 explicit host config 启动 selected Steam/Riptide P13 lifecycle；Steam lobby callback 不启动 transport。 |
| `NetworkingComponent.Update` 的 presentation flush | generation control `TryPump` | persistent main-thread runner 只 pump selected P13 lifecycle；Faulted 触发 dispatch terminal -> Stop -> carrier clear -> sole termination port，不驱动 native tick或重试。 |
| `PacketSender` host gameplay egress | `HostAuthorityCoordinator` internal outbox | 所有 authority frame 经 gate；没有 direct host command broadcast。 |
| proposal decoder 挂在 `SyncRegistration`、planner 按 execution `RegistryId` 查找 | `ProposalRegistry` + `HostCommandPlannerRegistry(ProposalRegistryId)` + `SyncRegistry` | proposal scope 与 command scope 分开；每个 plan output 单独按 execution registration 验证。 |
| `LifecycleRegistry.Allocate` 被 build planner 直接调用 | `EntityIdentityReservation` + command-time `LifecycleRegistry.Admit` | append 前可 abort，append 后 commit frontier；每个 `BuildCommit` 使用 host-generated building target。 |
| `ProductionSyncCatalog`、`ProductionPacketRegistration`、`PacketSyncAdapters`、`PacketPayloadCodec<TPacket>`、`PacketCommandExecutor`、`ProposalTargetAdapters`、`IPacketExecutionAdapter` | 删除 | `SyncRegistryBuilder` / `SyncRegistration<TPayload,TTarget>` 替代；新 catalog 零 `IPacket`、`PacketRegistry`、packet type-name dispatch 和 generic legacy executor。 |
| `RuntimeComposition`、`ProposalIngressRequest`、`CatalogIntentIngress`、`PacketIntentArguments`、`LegacyPacketExecution`、`ILegacyPacketExecutor` | 删除 | `MultiplayerRuntimeBootstrap` 与 typed native/UI `IIntentPort` 替代；不保留 packet-to-intent、P12 decoder 或 compatibility authority path。 |
| `HostAuthorityRuntime.SubmitProposal`、`HostAuthorityRuntime.PublishTick`、public `AuthorityEgressTransaction.Publish` | 删除或收为 `HostAuthorityCoordinator` private collaborator | 不保留 caller-supplied admission view、tick frame、sequence、ordinal、receipt 或 completion seal。 |
| `ReliableSyncBacklog` canonical tail | `AuthoritativeCommandJournal` + `HostPeerAuthorityLeaseLedger` | authority tail cursor 是 peer lease 的字段；arbitrary reliable queue 降为 after-Ready/presentation 或删除。 |
| Integration-owned `ProductionAuthorityPeerLease` / reconnect token map / live bool | `HostPeerAuthorityLeaseLedger` + persisted `HostPeerAuthorityLeaseSeed` | peer authority state 只有一个 Host owner；Integration 只做 authenticated transport currentness/outbox adapter，不能 mirror mutation。 |
| `IHostLoopbackOutbox` | 删除 | host scheduler 直接执行 frozen bucket；egress transaction 只保留 remote peer reservations。 |
| legacy immigrant offer state / order-insensitive offer commitment | `ImmigrationOfferLedger` + `ImmigrationOfferSnapshot` + `DeliveryPlan[]` | legacy UI/packet 不可升级为 P13 offer proof；exact Telepad observation 和 delivery materialization 完成前不注册 route。 |
| `IncubationMonitor.Instance.GoTo` 作为 exact descriptor declaring type | `StateMachine.Instance.GoTo(StateMachine.BaseState)` descriptor + incubator receiver classification | `DeclaredOnly` catalog 必须命中 installed U59 MethodDef；继承反射匹配不构成 target validation。 |
| `CanonicalJoinPointCoordinator` | `CanonicalJoinPointCore` + `CanonicalPostCutJournal` + `CanonicalArtifactLifecycle` + `CanonicalReloadController` + Ready proof ledger | plan/capture/publish/subscription/failure 分开；shared gate 保留；artifact state 不再散落于 coordinator fields。 |
| `ReadyManager*` | host/client handoff services | 端侧状态分离，proof DTO 放 Common。 |
| `NetworkIdentityRegistry`、`Extensions` | `GameBridge/Entity/LifecycleRegistry` / `IdentityLookup` | lookup 无副作用；lifecycle mutation 显式。 |
| `GameBridge/Entity/LifecycleRegistry`、`BuildingMaterializer`、`NativeMaterializers` 的 Unity-bearing foundation | value-only policy classes + `GameBridge/U59/**` opaque handle/native adapter | cutover 前移除非 U59 `GameObject` storage/call；不能靠 interface 名称掩盖 Unity reference。 |
| `GamePatch` / `SaveLoaderPatch` 的 `Game.OnSpawn` completion callback | `GameBridge/U59/U59WorldLifecycleAdapter` | load operation 与 fence 绑定；native callback 不能自行解除 fence。 |
| `Networking/JoinPoints/WorldLoadLifecycleFence` | `Common/Session/WorldLoadLifecycleStateMachine` + `Integration/Bootstrap/MultiplayerPersistentRoot.WorldLoadDispatchGate` + `Host/Joining/HostBootstrapWorldLoadFence` + `Host/Joining/HostWorldReloadFence` + `Client/Session/ClientWorldLoadFence` + `GameBridge/U59/U59WorldLoadOperationSlot` | 删除 current static/mixed owner；UI 只 arm host-bootstrap typed operation，U59 prefix/postfix/`Game.OnSpawn` 只推进 matching operation；第二个 `Game.SimEveryTick` patch 删除，只保留由 `U59HarmonyBootstrap` 注册、且 callback 唯一委托给 `U59SimulationLoopAdapter` 的一组 patch。 |
| `DeterministicGameplayCoroutinePatch` 的 `StartDelayed` / `StartCoroutine` interception | 删除，无 generic replacement | 当前不存在 generic deferred-native abstraction。只有 separately proven named U59 domain 才能定义领域专属、可恢复且可哈希的 state；不得保留 stable-ID registry、sentinel action、no-op catalog 或 coroutine closure replay。 |
| `DeterministicSimulation` 的 global `UnityEngine.Random` path | `RandomStateBridge`；仅 Debug `U59UnityRandomObservationAdapter` | production draw 必须携带 `RandomStreamId`；删除 global RNG mutation。 |
| `SpawnPrefabPacket` / generic lifecycle ingress | materializer registry | entity family 唯一物化器；building never generic spawn。 |
| `DebugTools/AgentControl` | `DebugTools/**` | 保留 typed control/query adapter；runtime unavailable 时只返回 typed failure，不能启动 session；Release 零引用。 |

process graph 的唯一 owner 是 `Integration/Bootstrap/ProductionProcessTopology`；bootstrap 只执行
configuration guard 和委托。`MultiplayerMod.OnLoad` 只能 one-shot 创建 configuration，调用
`Configure`，再安装 topology。此时 root 保持 session unbound；它不能用 default input、P12
authority、empty artifact、fake seed 或 local tick 提前 bind session，
也不能先或后 `AddComponent<NetworkingComponent>`、安装旧 authority tick patch、启动旧 canonical
packet plane 或调用 retired `GameServer.Start()` 再尝试“替换”为新 runtime。topology 在 root install
前完成 U59 target catalog validation、explicit registry construction/fingerprint、P13 transport/session
ports、host/client slot construction、persistent transport-pump runner、GameBridge adapters 与 runtime
install。fresh host 仅在 exact world-ready/J0 后由 generation assembly coordinator 组装；client 仅在
exact P13 admission、verified snapshot/`SnapshotGeneration` 后组装。任一 concrete dependency 或 later bind proof 失败都使
对应 construction/bind fail closed，不创建半初始化 fallback plane。Release candidate 的 static
construction audit 必须证明 production 只能经此 bootstrap 构造 runtime，且旧
`NetworkingComponent` / `DeterministicSimulation` plane 在同一 cutover 不再被安装。

## 12. 不变量和验收边界

1. 每次 authoritative domain mutation 只有一个 typed `ONIScheduledCommand`、一个 execution
   registration、一个 executor、一个 materializer/lifecycle path。一个 proposal 可以计划多个
   command，但每个 output 都有独立 sequence、target 和 causal sub-identity。
2. host 和 client 在同一 scheduled tick 使用同一 typed payload、target identity 和
   command context 执行；host 不在 admission 时调用 native mutation。
3. `AuthorityTransactionGate` 是 sequence/tick allocation、frame ordinal、journal append、
   peer outbox responsibility、cut/rebind/Ready publish 的唯一外层 gate。
4. `JournalPrefixCommitment`、`TailAcceptedCursor`、`AppliedSimulationReceipt` 的字段和
   推进条件互不复用。
5. `TickStartFrame` 在 bucket/native execution 前发布，并携带 host-authored versioned
   `CanonicalNativeStepPlan`；`TickCompletionFrame` 在 exact plan 的 semantic/native execution 后发布。
   caller 不能伪造 plan、executed sequence 或 ordinal；禁止 fixed/default delta 和 GameClock mapping。
6. `SyncTargetId` 的 world/net/revision/prefab hash 必须与 `LifecycleRegistry` 完全一致。
   missing、tombstone、revision mismatch 和 byte conflict fail closed；禁止 heuristic rebind。
7. snapshot 只含 CUT 前缀，journal 只含 CUT 后 exact authority frames；validation 永不修复
   native world。
8. reconnect 原子旋转所有 binding identity；stale generation/callback 无副作用。
9. legacy `IPacket` 不跨入 new command execution plane。
10. AgentBridge 只在 Debug；Release DLL 和 Workshop 包不含相关 type、string、metadata、
    resource、debug patch 或 staging artifact。
11. 每个 production session 恰好由 `U59HarmonyBootstrap` 注册一组
    `Game.SimEveryTick(float)` patch；prefix 必须以 `ref float dt` 或等价 seam enforce exact plan，
    prefix/native/postfix/finalizer 只能由 `U59SimulationLoopAdapter` 执行。无计划 local call skip；
    catch-up 走同一 adapter；旧 patch、第二注册者或 replay-only native bypass 不得并存。
12. authority commit 先完成无可见副作用的 plan/outbox reservation，再 append journal，
    再 commit allocation frontier、写 `TailAcceptedCursor` 并 commit outbox；reserve/append failure
    不能改变 journal head，append 后 commit 失败只能 terminal。
13. authority data-plane 的非 `GameBridge/U59/**` source 不得 import、store、return 或 accept
    Unity/Harmony/U59 native types；opaque native handle 不得 expose 这些 types。无关 UI/presentation
    code 也不得借此取得 authority port。Harmony/U59 host-native patch 只能构造
    `HostNativeObservationCapture` 并调用 GameBridge-owned
    `IHostNativeObservationCapturePort`；Host 在 `AuthorityTransactionGate` 内创建
    `HostNativeObservation` 的 authority/gate proof、causal ticket、`RandomStreamId` 与 lifecycle
    reservation/reference，再通过 Host-side observation/admission chain 到
    `HostAuthorityCoordinator`。static bridge、compatibility bridge 和 patch-side authority construction
    均被禁止。
14. 每个 production random draw 都必须有 versioned `RandomStreamId`；zero-command tick、
    cut/restore 和 load 都没有 global RNG fallback。generic deferred-native action 不得定义 random
    stream；具名领域只有在单独证明后才能声明其 own versioned stream。
15. `ICommandProposal` 与 `ICommandPayload` 不可兼容。client 可提交 cell/source/destination、
    desired intent 与既有 lifecycle target，但不能提交或猜测 authoritative expected revision、
    host-generated lifecycle identity、execution
    target、sequence、tick、ordinal 或 receipt。
16. `TickStartFrame` 的 receive path 只做 journal/buffer/arm。host 和 client 都以携带 exact
    `CanonicalNativeStepPlan` 的 immutable `SimulationTickLease` 穿过 U59 lifecycle；native accumulator、
    current plan、sealed `U59NativeLayoutManifest` 和 required state-machine bucket cursor 进入
    snapshot/hash。candidate set 必须覆盖 ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> ->
    ManifestEntry<T>`、batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>` 与 state `InternalUpdate ->
    AddBucket`；`ManifestEntry` 只发 slot，两个 `AddBucket` sink 只接受
    `Pending -> EnteredStateMachineSink -> EnteredBucketGroupSink -> Completed(frame, frameLocalSlot)` permit。
    rate `3..7` 进入 sim layout，rate `0..2` 精确排除。unknown batch/state specialization、rate/UI mismatch、
    duplicate/unannotated、reflection direct `ManifestEntry` 或 external direct 两级 sink 均 terminal。普通 registration
    不得修改 sealed epoch；只有 target-only
    `U59NativeLayoutTransition` 在 global cut 前打开 successor epoch、两端注册同一 producer layout 并 seal
    successor manifest，才能进入下一 snapshot/hash lineage。client 只有 matching local hash 与 host
    completion seal 均存在时才推进 `AppliedSimulationReceipt`。
17. `IIntentPort` 的返回值只描述 structured ingress status；Debug CLI 的完成条件来自
    `IReadOnlyQueryPort` 的 session/replay/receipt state，不能靠日志或一次 Submit 返回值猜测。
18. 每个 authority frame 的 canonical envelope bytes 必须认证 exact frame identity、body、
    prior-prefix identity 和 resulting last-command sequence；`JournalReceiveCursor` 只能由这些 bytes
    推导 resulting `JournalPrefixCommitment`。TickCompletion、persistence、tail replay、reconnect 和
    Ready 都不得接受 synthesized 或 side-channel prefix proof。
19. `SyncMethodDescriptor` 只描述真实 U59/Harmony ingress；每个 authority execution registration
    只使用 `SyncCommandDescriptor`。command descriptor validator 与 Harmony ingress validator 都必须
    fail closed；unknown descriptor 不能因 validator 的默认分支而通过。
20. proposal 的任何 validation 路径都不能实例化、缓存或比较假的 `StateRevisionTransition`。revision
    由 host planner 在 authority gate 内读/预留，且只进入 prepared command/commit。
21. `CanonicalSessionArtifact` 内的 legacy bytes 永远不是 Protocol 13 envelope lineage。host/client
    seed/start provider 缺失，或 non-empty tail 未能给出 exact P13 carrier 时，session bind 必须拒绝。
22. `CanonicalEpochGeneration` 只标识 journal/cut/prefix anchor，`SnapshotGeneration` 只标识
    transfer/load；`P13SnapshotManifestIdentity` 显式绑定二者。两域不得 compare、derive、convert 或经
    raw `long` 赋值。native artifact identity 从 prefix anchor canonical generation 派生，load/restore
    原样转发 SnapshotGeneration。world-load、connection、coordinator revision 同样使用独立 typed value。
23. `HostPeerAuthorityLeaseLedger` 是 reconnect、tail/receipt、Ready proof 与 live ownership 的唯一
    可写 owner。binding rotate、credential lineage rotate、Ready transfer 和 persisted seed 要在同一个
    authority transaction 中线性化；`string token + bool live`、client id 或 legacy barrier 都不构成
    lease proof。
24. host 不消费自身 authority frame。host 从 scheduler 的 frozen bucket 直接执行；authority egress
    只面向 frozen remote live lease。任何 local loopback queue、receipt 或 outbox reservation 都是
    禁止的第二数据面。
25. persistent session master seed 只来自成功 U59 load/worldgen 后的
    `SaveGame.GetSaveUniqueID(SaveLoader.Instance.GameInfo)`。它经过固定 strict UTF-8 SHA-256
    derivation 并映射零值到一；client 只 restore snapshot random state。
26. incubation complete 只复用 Start 已 committed 的 child identity，template argument count 固定为零。
    `world.incubation.go-to` 的 exact declaring type 是 `StateMachine.Instance`；target catalog、permit
    与 patch 必须共享该 descriptor。
27. immigration selection proof 必须包含 ordered offer slot 和 immutable delivery plan。care package 的
    native delivery 可产生多个 child 或零 child，单一 planned lifecycle identity 不足；UI preview、
    legacy sorted commitment 和 local RNG 不可作为 authority source。
28. bionic Assign/Unassign 的 assignee 只能由 `MinionIdentity`、`StoredMinionIdentity` 或
    `MinionAssignablesProxy` canonicalize 成 lifecycle target。`AssignmentGroup`、null、unknown native
    type、bare instance id 和 invented slot id 都被拒绝。
29. client state hash 绑定 exact `ClientEpochBinding`，且只以实际完成 lease 的
    `(canonicalGeneration, tick, lastExecutedSequence)` 取 hash；任何 synthetic frontier 都 terminal。
30. `OnLoad` 只 one-shot 调用 `ProductionProcessTopology.CreateConfiguration(exact Harmony)`，再执行
    `Configure -> Install`。topology 内部按 pre-native identities、loop slot、native runtime、
    `runtime.Install(loopSlot)`、world random bind、registration freeze、immutable policy、root/session、
    proposal ingress bind、policy bind 的顺序闭合。
    没有 public leaf bag、`IProductionProcessTopology` 或 compatibility overload；旧
    `ProductionComposition*` flow 删除。`P13SessionControlSlot` 初始 unbound；每 generation 只 install
    one new control；它只由 generation assembly coordinator 创建和发布。
31. 每 generation one exact `IP13AuthorityAdmissionMaterialIssuer` instance 同时注入
    `P13SessionAdmissionPorts` 与 authority runtime ports。initial verifier 在全部 nonterminal persisted
    leases 中唯一；reconnect request/reservation 携带 `PriorLease + Replacement`，issuer 独立验证 prior
    proof/lineage/revision/binding/tail/receipt。facts 绑定 one verifier 创建的 exact snapshot-transfer
    identity。P12/lobby/packet metadata 不构成任何 P13 proof。
32. fresh-host UI 只 arm `HostBootstrapWorldLoadFence`。matching `Game.OnSpawn` 后封存
    `FreshHostGenesisOrigin`/J0；coordinator Stage A 调用 `CreateFreshGenesis`，只创建
    `GenesisSimulationAggregate` 并绑定 loop slot Genesis。该状态只执行 registered ControlCut plan。
    genesis 序列严格为
    `J0 -> J1 TickStart[exactly one registered global ControlCut] -> J2 TickCompletion`：J1=CutAnchor，
    J2 prior=J1、required prefix=J1、state hash 是 post-genesis/post-native cut state、journal head=J2，
    retained tail=[J2]。`PreCutStateHash` 只证明 sealed Stage-A baseline；artifact 与 Stage B seed
    绑定 J2 hash，二者不得要求相等。ControlCut 没有独立 frame；host seed receipt 因果覆盖 J1，不与
    cut anchor 混作同一语义。Stage B
    在 exact result/seed/transfer 与 authority/admission facts 齐备后才以同一 driver创建 control并 promote
    Genesis-to-Bound；J1/J2 前不得发布 control、host session、peer lease 或 transport。
33. client activation request 显式携带 external `P13ClientHello` XOR `P13ClientReconnect` 与 explicit
    native client config；不推断 proof/endpoint/identity。native activation 只有 `Started` 才 arm；
    `TryPump == Pumped` 且 exact carrier 已存在后 driver 才能 Advance。snapshot load、tail、receipt、
    Ready 完成前不能发布 client activation 或 multiplayer native tick。Steam lobby callback 只发布
    typed lobby fact，不能 activation/start/config derivation/P13 authority。
34. generation-owned `P13SessionTransportLifecycle.TryPump` 是唯一 transport update/receive owner，
    结果只有 `Unbound/Pumped/Faulted`。Faulted 后按 dispatch terminal、Stop、carrier clear、sole
    `P13SessionTerminationSlot -> IP13SessionTerminationPort.TerminateP13Session()` 顺序终止；target
    验证 exact active generation并进入 coordinator teardown。不执行 tick/retry，slot prebind fail closed；
    teardown 先 clear loop slot，再 terminate/release control，最后 dispose simulation。
35. 在 canonical snapshot anchor，`P13ClientAdmission.InitialPrefix` 必须与
    `P13ClientAdmission.InitialReceipt.RequiredJournalCommitment` exact equality，并与
    `SnapshotTransfer.Manifest.PrefixAnchor` 的 canonical generation/anchor identity 一致；manifest 的
    exact `SnapshotGeneration` 另行传给 transfer/load，不参与 prefix equality。该 equality 建立
    client 的 initial P13 lineage；只有 snapshot anchor 之后的 exact canonical P13 tail frame 才能
    推进 receive cursor、tail state 或后续 receipt。transfer metadata、page checkpoint、Ready input
    或 side-channel digest 都不能替代或提前推进它。这是 peer/client admission receipt invariant，
    不适用于 fresh-host seed receipt。后者的 `RequiredJournalCommitment` 是 CUT 后 TickStart
    commitment，必须经 validated retained P13 tail 因果覆盖 snapshot CUT anchor，不能与 anchor 做
    equality；其 state hash 是 J2 的 post-genesis/post-native cut state，artifact 与 Stage B seed 必须
    绑定该 hash。`PreCutStateHash` 仍仅证明 sealed Stage-A baseline，不能要求与 J2 相等。typed
    `CanonicalSnapshot` 与 transfer identity 分开传播，wire identity 不能替代 snapshot material。
36. `IP13SessionAdmissionPort` 的 admission 只 attach 一个 `HostPeerLeaseStage.Loading` lease，附带
    Host-issued、sender-free `ReadyHandoffBinding` 与 opaque `ReadyCommitToken`。admission 不接受或
    产生 `ReadyHandoffProof`/`ReadyHandoffRecord`，不进入 `Prepared`、`ReadyReserved` 或 `Live`。
    client 完成 exact snapshot 与 P13 tail materialization，并形成相应 semantic receipt 后，
    `HostReadyHandoffService` / ledger 才能开始 `Prepared -> PreparedAcknowledged -> Committed`、
    `ReadyReserved -> Live` 的 Ready transition。
37. `P13ClientAdmission.TailReplayTarget` 是 Host 在同一 `AuthorityTransactionGate` admission
    transaction 内冻结的 exact `JournalPrefixCommitment`。它与 `InitialPrefix` 同 generation，且在
    exact P13 lineage 中等于或后继于 `InitialPrefix`；它不含 `AuthorityFrame` bytes、frame batch、
    `IPacket` 或任何 legacy metadata。client 只从 ordinary exact canonical P13 envelope 接收 frame，
    并只 replay 到该 target；`TailReplayTarget == InitialPrefix` 表示 zero tail。target 之后的 frame
    保留给 live buffer，不能混入 snapshot/tail materialization 或 Ready proof。
38. `P13FrozenBootstrapPolicy` 只保存 immutable build/registry/codec/capacity/schema/version/native
    descriptor/native-simulation-schema facts；live runtime、tick bridge、generic deferred-native state、
    semantic seal、random state 和 current tick 不得进入 policy。
39. `ProductionGenerationSimulationFactory` 是 generation simulation state 的唯一 creator。fresh host 只从
    sealed origin，client 只从 verified `CanonicalSnapshot + SnapshotGeneration` 创建；它返回 disposable
    simulation aggregate，coordinator 在 teardown 最后 dispose。factory 不创建、持有或发布 P13 control。
40. generic deferred-native observer、registry 和 pending queue 均不存在。tail catch-up 必须由同一
    generation driver/adapter 执行 native plan；`CanonicalNativeStepPlan` 与 driver/adapter source surfaces
    已存在，但 production root 缺有效 bridge provider、native cursor/layout provider composition 与
    `RunCatchUpTick` production caller，保持 `NO-GO`。只有 separately proven named U59 domain 才能定义领域专属、可恢复
    且可哈希的 pending state。
41. topology 创建 one process-owned internal `GenerationSimulationLoopBindingSlot`，并以它作为 non-null
    sink 只执行一次 `IProductionNativeRuntime.Install`。状态为 Detached/Binding/Loading/Genesis/Bound/
    Terminating。Genesis 只接受 same-generation registered global ControlCut J1 plan；ordinary/normal/unarmed
    call 均拒绝。promotion 只允许同一 exact driver `Genesis -> Bound`。stale callback/lease、duplicate/
    cross-generation bind/promotion、wrong-generation clear 或 active-lease clear 均 terminal；factory 不
    rebind raw adapter。该 loop-state machine 不授权 native layout registration，也不决定 manifest 的
    freeze：target-only `U59NativeLayoutTransition` 才可在 global cut 前打开 successor layout epoch；两端
    完成相同 producer registration 并 seal successor manifest 前，任何 runtime registration 都 terminal
    divergence。
42. topology 持有 one `P13GenerationAssemblyCoordinator`，它是 simulation/control factory 的唯一 caller。
    fresh Stage A 私有持有 `GenesisSimulationAggregate`，不发布 control/session/admission/lease/transport；
    Stage B 只在 exact result 与 prerequisites 后以 same driver 构造并发布
    `P13GenerationRuntime(driver, control)`。client 保持 one-stage verified-material assembly。任何 failure 清
    exact loop state并 dispose unpublished aggregate；terminal/reset 固定 clear loop、terminate/release control、
    dispose driver/aggregate。
43. `U59NativeLayoutManifest` 是 producer-owned native value state，不是 `ManifestEntry<T>` 单点推断、
    `BucketGroup.AddBucket` sink-side patch result，也不是 Detached/worldgen/generation-loop phase flag。它绑定
    exact U59 assembly fingerprint、canonical epoch、only-sim entry、producer family/stable key、global order、
    producer slot、sink-assigned frame/frame-local slot、cursor state 和 sealed digest；snapshot/hash/restore 对同一 canonical body 做 exact validation。
    scheduler ordinary context 来自 exact `Schedule` args 与 actual generic context；batch context 来自原始
    `ldtoken T`、rate 和 actual `MakeBucketId` local。state identity 只来自 `__instance.GetType()`，helper 必须
    generic-neutral；action ordinal 是 append 前的 `updateActions.Count`，并与真实 `updateTableIdx`/action/
    `bucketCount`/slot/bucket locals 一起捕获。manager prefix 在 `Activator.CreateInstance` 前准备 target，created
    callback 已太晚。shared generic body 只有 actual instance identity 与 exactly-one wrapper-hit probe 均 green
    才可接受。sealed manifest 对一个 layout epoch immutable；target-only `U59NativeLayoutTransition` 只能在
    global cut 前打开 successor epoch，并要求两端 producer registration 与 successor manifest seal 一致。
44. `ICanonicalNativeLayoutPort` 是 layout generation 的唯一 internal seam：fresh 走 `SealFresh`，client 在任何
    cursor restore 前走 `RequireClientLayout(generation, snapshotState)` 并验证 payload/digest，successor 走
    matching `BeginSuccessor(transition) -> SealSuccessor(scope)`。`SealFresh`、`RequireClientLayout` 与
    `SealSuccessor` 这三个 manifest-returning method 将同一个 immutable manifest identity 交给
    snapshot/transfer/admission/reconnect/Ready lineage；`BeginSuccessor` 只返回 transition scope，不参与该
    identity 传播。reconnect 复用同
    generation manifest/digest，不重新收集；client load failure 先撤销未发布 layout bind/restore，再清
    world-load 与 generation binding。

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

该批次闭合的是“descriptor 不再只是孤立类型，而是有独立、可指纹验证的 frozen registration surface”这一类不变量；它没有宣称 method/field/delegate 已经进入统一的 scheduled command/tick executor。当前 production U59 Harmony catalog 仍需后续以真实 ingress binding 接入该 registry，并补 Host/Client dispatcher；在此接入完成前，method/field/delegate 的运行时同步仍是 `NO-GO`，而现有 typed command execution 继续由 `SyncRegistry`、Host scheduler 和 Client executor 负责。

本轮已完成的验证只覆盖本批次的 Common/Syncing registration surface 与现有 fail-closed seams；它没有把
静态 closed target 枚举伪装成 U59 Mono runtime proof。Debug/Release mod 和 HeadlessTests 均已编译成功：
Debug `4` MSBuild reference-conflict warnings/`0` errors、Release `4` MSBuild reference-conflict warnings/`0` errors，
Headless `0` warnings/`0` errors。精确测试结果为：新 patch registration contract `1/1`、Common/Syncing
`2/2`、U59 `1/1`、production topology `1/1`、P14 `4/4`、Release audit fixture `10/10`，以及
`python3 -m unittest scripts.test_agent_bridge_release_isolation` `7/7`。

完整 Headless 离线套件也已执行一次，最终结果为 `83/96 passed`（13 项失败），当前仍为 `NO-GO`：其中失败项读取已经退休的
`Scripts/Duplicants/MinionMultiplayerInitializer.cs`、`Networking/Determinism/DeterministicSimulation.cs`，
依赖旧 catalog kind/status，或在工作树运行根目录下无法定位 repository root。这些是测试与当前
Common/Client/Server source boundary 尚未迁移的旧契约，不通过恢复旧 production 文件或放宽新不变量处理。
`ProductionProcessTopology`、`GenerationSimulationLoopBindingSlot`、`P13GenerationAssemblyCoordinator`、
`ProductionGenerationSimulationFactory`、`CanonicalNativeStepPlan`、native state port 与 adapter 虽已存在
source surfaces，`MultiplayerMod.OnLoad` 也确实调用 topology root，但
`ProductionProcessTopology.CreateConfiguration(Harmony)` 在 concrete native layout manifest/provider composition
未被证明时刻意 terminal，因而没有 production root/end-to-end composition。有效 tick-origin/bridge provider、
native accumulator/producer-owned layout-manifest/bucket-cursor persistence、cursor proof 与 native tail-catch-up
caller 仍未证明；target `U59NativeLayoutTransition` 与 `ICanonicalNativeLayoutPort` 仍未实现。ordinary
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

## 本批次源码迁移：U59 Harmony ingress 接入冻结 patch registry

上一批只建立了 Common/Syncing 的 `SyncPatchRegistry`。本批次把它接到已有的 U59 Harmony proposal ingress，闭合以下调用边界：

```text
U59HarmonyTargetCatalog
  -> Tool/Social/WorldHarmonyIngressBindings
  -> U59SyncPatchRegistryFactory
  -> SyncPatchRegistry (immutable)
  -> HarmonySyncBridge.SubmitProposal
  -> ProposalRegistry / Host planner
```

### 新增和调整的类

| 类/接口 | 所在层 | 本批次职责 | 边界 |
|---|---|---|---|
| `SyncMethodRoute` | Common/Syncing | 固定一条 `ProposalRegistryId -> ExecutionRegistrationId` route，并验证稳定 identity | 只描述 route，不创建 scheduled command，不执行 native 方法 |
| `SyncMethodRegistration` | Common/Syncing | 支持单 proposal 多 output 与多个 proposal route 两种显式形状；按 route pair canonical sort 并生成 fingerprint | 多 proposal route 要求 proposal、execution、pair 均唯一；旧单 proposal 形状不替代真实 route 语义 |
| `U59SyncPatchRegistryFactory` | GameBridge/U59/Composition | 合并 Tool/Social/World binding 快照，冻结 proposal-mode method registrations；host-native observation 只验证 shape 后跳过 | observation 不会被伪装成 client proposal；空 registry、未知 mode、重复 target、非法 route 均拒绝 |
| `HarmonySyncBridge` | GameBridge/Harmony | proposal submit 前按 descriptor binding key/fingerprint/contract fingerprint 和 route pair 校验 frozen registry | host-native observation 沿独立 admission 路径，不读取 patch registry |
| `IProductionNativeRuntime.PatchRegistry` | GameBridge/Composition | 让 U59 runtime 在构造期生成并持有 immutable registry | `BindProposalIngress` 不能改变 registry |
| `P13FrozenBootstrapPolicy.PatchRegistryFingerprint` | Integration/Bootstrap | 将 patch registry digest 写入 frozen manifest，顺序位于 proposal/execution fingerprint 之后、codec fingerprint 之前 | 不改变现有 execution registry fingerprint；仍需后续把该 digest纳入完整 session wire contract |
| `RegistryFingerprintSnapshotContributor` | GameBridge/Loading | 以 schema v2 同时写 execution、proposal、patch 三类 registry digest | 只提供语义 snapshot contributor，不证明 native state hash 已在真实双机运行时一致 |

Tool、Social、World binding 容器现在各自持有按 `TargetId` ordinal 排序的只读 `Bindings`/`Snapshot`。Social 的 `social.policy.consumable` 与 `social.policy.outfit-items` 每个包含两条合法 proposal route；factory 将每个 binding 聚合为一个 multi-route `SyncMethodRegistration`，保留 route pair 的唯一性约束。

这批源码已经把“U59 descriptor 有 frozen registry 身份、proposal ingress 使用同一 descriptor 与 route 事实、snapshot/manifest 记录同一 patch digest”变成可静态检查的生产不变量。它没有把 Harmony method 变成 `ONIScheduledCommand` executor，也没有接通 method/field/delegate 的 Host/Client tick dispatcher、generation assembly provider、native layout provider 或真实重连 tail caller。当前状态仍为 `PARTIAL / NO-GO`。

## 本批次源码迁移：U59 native cleanup 与实体生命周期闭环

本批次针对审计发现的真实不变量断点：native `KMonoBehaviour.OnCleanUp` 原来只记录 observation 并删除 U59 handle，未推进 `LifecycleRegistry`，导致 registry 仍为 `Bound`、`IdentityLookup` 仍可能返回 `Found`，而 canonical lifecycle hash 继续纳入一个已不存在的 native entity。

### 类职责与调用边界

| 类 | 所在层 | 本批次职责 | 失败/Release 边界 |
|---|---|---|---|
| `LifecycleRegistry.BeginNativeCleanup` | GameBridge/Entity | exact admitted identity 的 `Bound -> Retired`，允许同一 cleanup 事务在 explicit destroy 与 native callback 之间重复观察但不重复写事件 | `Allocated`、restore-waiting、未知 identity 直接拒绝；不接受猜测 state |
| `LifecycleRegistry.CompleteNativeCleanup` | GameBridge/Entity | `Retired -> Tombstoned` 并记录 canonical lifecycle event；已经 Tombstoned 的同一事务幂等返回 | `Bound`/`Allocated` 不能直接完成；保持两阶段顺序断言 |
| `U59LifecyclePatchAdapter` | GameBridge/U59 | `OnCleanUpPrefix` 保存 native cleanup lease，按 exact descriptor 验证并先 Begin 再 Forget；postfix/finalizer 完成 tombstone | world/revision/prefab 不匹配、没有 admitted identity 或 handle 不匹配均 fail-closed；异常 finalizer 仍完成 terminal tombstone，同时保留原 exception |
| `DestructionCoordinator` | GameBridge/Entity | explicit destruction 与 native callback 共享 Begin/Complete seam，避免双写 Retire/Tombstone | 不再拥有第二套独立生命周期转换；native adapter 失败时保留 Retired，下一边界由 terminal/恢复策略处理 |
| `U59HarmonyBootstrap` | GameBridge/U59/Harmony | 对 `lifecycle.on-clean-up` 同时安装 prefix、postfix、finalizer，保证真实 Harmony callback 具备两阶段边界 | 这只闭合 cleanup callback wiring；不绕过当前 sub-tick、SpawnResource、incubation、reverse patch 的既有 terminal seam |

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
- U59 exact identity、observation、Begin→Forget 顺序、postfix/finalizer wiring；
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

本批次没有改变 `U59HarmonyBootstrap` 中尚未具备真实实现的 `RequireCurrentIngressBridge`、`ReverseSimEveryTick`、sub-tick producer、SpawnResource callsite 和 incubation ingress 终止边界；因此整体同步架构仍为 `PARTIAL / NO-GO`，不能据此宣称 RWMT 完整 lockstep、双机 hash、重连、Steam、Release UI 或 Workshop 已验收。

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

本批次源码已改变，上一候选及其 hash 全部失效。generation assembly provider、真实 U59 native ingress、host/client tick executor、reconnect tail、双机 hash、Steam、Release UI 和 Workshop 仍未闭合，因此整体状态继续为 `PARTIAL / NO-GO`。本批次源码落定后已执行一次新的 Debug/Release/Headless 分层验证；未授权时不 commit、不 push、不部署、不上传 Workshop。

### 本批次一次性验证证据

- `git diff --check`：通过。
- Debug mod build：`Build succeeded`，`0` errors，`5` warnings（既有 MSB3277/DebugConsole 警告）。
- Release mod build：`Build succeeded`，`0` errors，`4` warnings（既有 MSB3277）。
- Headless build：`Build succeeded`，`0` warnings，`0` errors。
- 精确 reservation contract：`1/1 passed`。
- 相邻 lifecycle：`1/1 passed`；Common/Syncing：`2/2 passed`；U59：`2/2 passed`。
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

这条边界只约束已存在的 typed scheduled command/tick 执行链。它没有实现或放宽 `U59HarmonyBootstrap` 的 reverse patch、sub-tick producer、SpawnResource callsite、incubation ingress 或 native layout provider，也没有把 receive/control handler 变成 native executor。

### 独立契约

新增 `ONI_Together.HeadlessTests/P13TickLifecycleContractTests.cs`，并在 `Program.cs` 注册默认测试和 `tick-contract-red` typed CLI。契约覆盖：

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

源码变化已经使上一候选及其 hash 失效。当前整体状态仍为 `PARTIAL / NO-GO`：没有真实 U59 native ingress、generation assembly provider、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 或 Workshop 验收证据。未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：authoritative journal ordering 与 exclusive cut-tail

### 目标与边界

这一批次把 Host 侧 command/frame/journal 的顺序不变量收敛到同一个 `JournalHead`。它覆盖的是命令准备、frame 构造、journal append、CUT restore 和 seed lineage；没有把接收 handler 伪装成 U59 native executor，也没有扩大到尚未具备真实 ingress 的游戏实体方法。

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

新增 `ONI_Together.HeadlessTests/P13JournalContractTests.cs`，并注册默认测试与 `journal-contract-red` typed CLI。Roslyn source-backed contract 覆盖：sequencer preview/commit owner binding、factory 三参数 virtual-head create、typed body parity、journal append-before-mutation、restore 首帧分支、normal/genesis CUT shape、exclusive tail、empty-tail causal coverage，以及 command publication 的 abort/poison 边界。

本批次源码已改变，前一候选及其 hash 失效。本批次一次性离线验证记录在 `/tmp/oni_journal_validation.ptEw58/`：

- `git diff --check`、批次文件尾随空白扫描和 `ast-grep --lang csharp` 解析通过；`P13JournalContractTests.cs` 保持 500 行上限。
- Debug mod build：exit `0`，`0` errors，`5` warnings；Release mod build：exit `0`，`0` errors，`4` warnings。日志分别为 `debug-build.log`、`release-build.log`。
- Headless build：exit `0`，`0` warnings，`0` errors；日志为 `headless-build.log`。
- 精确 `journal-contract-red`：`PASS`；精确 `tick-contract-red`：`PASS`。
- 完整离线 Headless：`88/101 passed`，`13` failures；日志为 `full-headless.log`。失败仍是退休 initializer/determinism source、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根目录、旧 catalog kind/status、旧 Debug UnitTest metadata 和旧 `PacketHandler.CurrentContext` 契约；journal、tick、Common/Syncing、lifecycle reservation/cleanup、U59 ingress、P14 contract 均通过。
- Release audit fixture：`10/10 passed`；AgentBridge release isolation：`7/7 passed`。日志分别为 `release-audit-fixture.log`、`agentbridge-isolation.log`。

这些结果只证明源码、编译和离线契约边界。真实 U59 native ingress、generation assembly、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 和 Workshop 仍是未验证门禁，整体保持 `PARTIAL / NO-GO`。未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：generation assembly provider boundary

### 本批次的设计决策

generation assembly 的 provider 依赖现在使用一个 typed bundle 表达。bundle 只有在所有必需 provider 都已通过构造器检查后才能创建；production root 不从 slot 中猜测缺失对象，也不使用空实现补齐依赖。

```text
ProductionGenerationAssemblyProviders
  ├─ ProductionGenerationFactoryProviders
  │    ├─ ProductionGenerationSimulationFactory
  │    ├─ ProductionP13SessionControlFactory
  │    └─ IP13GenerationCommandPlaneFactory
  ├─ ProductionGenerationRuntimeProviders
  │    ├─ IP13GenerationPublicationPort
  │    ├─ FreshHostGenesisBootstrapExecutor
  │    └─ ICanonicalNativeLayoutPort
  └─ ProductionGenerationActivationProviders
       ├─ FreshHostActivationPorts
       └─ P13SessionActivationSources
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
  -> P13GenerationAssemblyFactories
  -> P13GenerationProcessSlots
  -> P13GenerationAssemblyServices
  -> P13GenerationAssemblyCoordinator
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

本批次完成了 provider identity、atomic binding、缺失诊断和 exclusive tail 的源码边界。当时记录的 command-plane/native-transport provider 缺口已在后续批次补上具体 class；`IP13GenerationPublicationPort`、`IP13FreshHostControlInputsFactory`、`IP13ClientControlInputsSource` 和 U59 native layout provider 仍没有 production 实例。因此 bundle 当前保持未绑定，`ProductionProcessTopology` 继续在 native layout 或 operational generation assembly 缺失时 terminal。

本批次源码改变后，之前的 candidate 与 hash 全部失效。该批次不产生可部署 candidate，也没有双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 或 Workshop 验收证据。整体状态保持 `PARTIAL / NO-GO`，未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：client tail convergence checkpoint

### 本批次的设计决策

客户端尾部追赶不再在 `PrepareReady` 内分别读取 receive cursor、simulator receipt 和 admission target。`ClientTailReplayer` 现在是这一段数据面的唯一状态 owner，并在 snapshot validated、每次成功 tail frame replay 后生成不可变 `P13TailReplayCheckpoint`。checkpoint 同时绑定：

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
| `P13TailReplayCheckpoint` | Client/Joining | 保存一个 generation-bound、target-bound、可用于 Ready proof 的尾部收敛值 | 混 generation、final checkpoint 不等于 target、携带可变队列或 transport 状态 |
| `ClientTailReplayer` | Client/Joining | 在 `SnapshotValidated -> ReplayingTail` 后接收连续 authority frame，更新 checkpoint，并唯一决定 target 是否已到达 | 超 target、target 后继续收帧、未 final 时导出 Ready proof |
| `ClientSessionRuntime.PrepareReady` | Client | 读取 final checkpoint，构造 `ClientPreparedProof` 并交给 handoff | 直接拼接 cursor/simulator/target 的散落状态，绕过 checkpoint |
| `ClientReadyHandoffService` | Client/Joining | 继续校验 checkpoint 派生 proof 与 Ready token/binding/receipt 的 exact equality | host-only 接受不完整 receipt、漂移 target 或不同 generation |

### 迁移后的链路

```text
published sealed artifact/currentness
  -> native load + deterministic restore + semantic validation
  -> SnapshotValidated
  -> ReplayingTail
  -> P13TailReplayCheckpoint (target exact)
  -> ClientPreparedProof
  -> ReadyCommitted
  -> Gameplay
```

### 验证状态

新增 `ONI_Together.HeadlessTests/ClientSnapshotTailContractTests.cs`，并注册 `client-snapshot-tail-contract-red` typed CLI 与默认测试。source-backed contract 覆盖 snapshot identity/observation ordering、epoch monotonic admission、world-load one-shot fence、tail checkpoint/overshoot、tail buffer queue/release、exact envelope decode 与 trusted binding、runtime snapshot/tail/Ready 顺序和 Prepared/ReadyCommitted proof equality。

本批次源码改变后，provider-boundary 批次之前的 candidate/hash 全部失效。下一次统一验证后，仅记录编译与离线契约结果；真实 native carrier、generation provider wiring、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI 和 Workshop 仍不得由静态 contract 推断为通过。整体状态保持 `PARTIAL / NO-GO`，未授权时不 commit、不 push、不部署、不上传 Workshop。

## 追加批次：generation command-plane 与 native transport provider 的类设计

### 设计冻结

本批次把两个此前只有接口、缺少具体类型的 seam 写成了可构造的类。类型边界遵循现有 P13 调用链：generation assembly 负责提供同一代的 control 与 simulation，command-plane factory 负责把它们装配成 Host/Client/Simulation 三个 typed 输出，native transport factory 负责把已解析的 Riptide/Steam 配置转换为对应生命周期对象。

这两个 factory 都位于 composition boundary。它们不创建新的全局 session、不从旧 `NetworkConfig` 推导身份、不把缺失依赖替换为空对象，也不在 transport 层执行 gameplay mutation。生产 root 仍需要显式实例化并绑定这些 provider；当前源码还没有完成这一步，因此本节描述的是已冻结的 class contract 和实现边界。

### 类图与所有权

```text
ProductionGenerationAssemblyProviderBinding
  -> P13GenerationAssemblyCoordinator
       -> IP13GenerationCommandPlaneFactory
            -> ProductionGenerationCommandPlaneDependencies
                 ├─ ProductionCommandPlaneDependencies
                 ├─ ProductionProtocolCodecs
                 ├─ SyncRegistry / ProposalRegistry
                 ├─ HostCommandPlannerRegistry
                 ├─ ProductionAuthorityRuntimePorts
                 ├─ HostAuthoritySessionSlot
                 ├─ TypedHostSimulatorPort
                 ├─ HostWorldActivationPortSlot
                 ├─ IHostNativeCapturePlanner
                 ├─ IHostAuthorityLifecycleBindingProjection
                 └─ ISimulationLoopSink (显式 role loop)
            -> P13GenerationSessionFactories
                 ├─ HostAuthoritySessionFactory
                 ├─ control.ClientRuntimeFactory
                 └─ RoleSimulationLoop

P13NativeTransportActivationPort
  -> IP13NativeTransportFactory
       -> P13NativeTransportFactory
            ├─ P13RiptideHostTransportConfiguration
            │    -> P13RiptideNativeTransportLifecycle
            ├─ P13RiptideClientTransportConfiguration
            │    -> P13RiptideNativeTransportLifecycle
            ├─ P13SteamworksHostTransportConfiguration
            │    -> P13SteamworksNativeTransportLifecycle
            └─ P13SteamworksClientTransportConfiguration
                 -> P13SteamworksNativeTransportLifecycle
```

文件所有权固定如下：

| 文件 | 类/职责 | 所在边界 |
|---|---|---|
| `Multiplayer/Integration/Runtime/ProductionGenerationCommandPlaneFactory.cs` | `ProductionGenerationCommandPlaneDependencies` 保存 immutable typed 依赖；`ProductionGenerationCommandPlaneFactory` 创建 Host authority session factory 并返回 generation session factories | Integration/Runtime，归 generation assembly composition root 使用 |
| `Networking/Transport/P13NativeTransportFactory.cs` | `P13NativeTransportFactory` 对 host/client 配置做四种精确 typed dispatch | Integration/Transport activation，归 `P13NativeTransportActivationPort` 使用 |
| `HeadlessTests/GenerationCommandPlaneTransportContractTests.cs` | Roslyn source-backed contract，锁定上述签名、顺序、四路 dispatch 和 forbidden mechanism | HeadlessTests，只验证源码结构与离线 CLI |

### `ProductionGenerationCommandPlaneDependencies`

这个类是 command-plane factory 的唯一依赖入口。构造器要求完整 typed bundle，并在构造期拒绝 null 或空 `gameBuildId`。其字段表达了 Host authority session 创建所需的真实对象：协议 codec、命令/提案 registry、planner、authority runtime ports、host session slot、typed simulator、world activation、native capture planner、lifecycle binding projection，以及已经由上层决定的 role simulation loop。

`RoleSimulationLoop` 必须由 composition root 注入。factory 不在内部创建 `PersistentSimulationLoop`、`ClientSessionSlot` 或新的 `MultiplayerCommandPlanes`，避免同一 generation 出现两个 command-plane owner。这个约束解决了构造阶段和 provider 绑定阶段的先后关系：simulation aggregate 先由 assembly coordinator 创建，真实 role loop 再作为 typed 依赖进入 factory。

### `ProductionGenerationCommandPlaneFactory.Create`

真实接口是：

```csharp
P13GenerationSessionFactories Create(
    ProductionP13SessionControl control,
    GenerationSimulationAggregate simulation);
```

执行顺序固定为：

```text
1. 拒绝 null control / simulation
2. 比较 control.CanonicalGeneration 与 simulation.CanonicalGeneration
3. 用同一 generation 的版本、codec、registry、planner 建立 HostAuthorityConfiguration
4. 用 authority runtime、control.HostAdmissionPorts、host simulator、world activation、lifecycle binding 建立 HostAuthorityPorts
5. 把 control.HostAdmissions 绑定到 HostAuthoritySessionSlot
6. 创建 HostAuthoritySessionFactory
7. 返回 canonical generation、Host factory、control.ClientRuntimeFactory、显式 RoleSimulationLoop
```

generation identity 的比较发生在所有 Host 对象创建之前。比较失败会抛出 `ArgumentException`，不会产生半成品 session。成功返回的 `P13GenerationSessionFactories` 是 assembly coordinator 后续安装到 `P13GenerationSessionFactoriesSlot` 的唯一结果；客户端运行时 factory 仍来自当前 `ProductionP13SessionControl`，不会复用上一代实例。

该 factory 的语义仍是“组装已存在的权威执行端口”。它没有把所有 ONI 方法自动变成 `ScheduledCommand`，也没有替代 `SyncMethod`/`SyncField`/`SyncDelegate` 注册体系。command/tick 的完整覆盖范围仍取决于现有 `SyncRegistry`、`ProposalRegistry`、native ingress 和 role loop 是否已经绑定到真实 root。

### `P13NativeTransportFactory`

`P13NativeTransportFactory` 实现 `IP13NativeTransportFactory`，提供两个 typed 方法：

```csharp
bool TryCreateHost(
    P13NativeIngress ingress,
    IP13NativeHostTransportConfiguration configuration,
    out IP13NativeTransportLifecycle lifecycle);

bool TryCreateClient(
    P13NativeIngress ingress,
    IP13NativeClientTransportConfiguration configuration,
    out IP13NativeTransportLifecycle lifecycle);
```

两条路径都先把 `out lifecycle` 置空，再检查 ingress 和 configuration。Host 只接受 host 配置，Client 只接受 client 配置；Riptide 和 Steamworks 各自映射到对应 native lifecycle。未知类型、空对象和 host/client 错配都返回 `false` 且保持 `lifecycle == null`。实现没有 reflection、`Activator.CreateInstance`、默认 transport、no-op transport 或字符串类型名分派。

factory 只负责生命周期对象的选择。配置中的 address、port、lobby、peer identity 和 capability 仍由各自的 `P13*TransportConfiguration` 持有，并在 `TryStartHost`/`TryStartClient` 边界由具体 Riptide/Steamworks lifecycle 验证。这样 transport 选择和网络启动各自只有一个 owner，重连与 generation binding 仍由上层 session/activation 事务负责。

### 与 RWMT `ScheduledCommand` 的对应关系

本批次建立的是 RWMT 范式中的 composition 和 transport seam：

```text
typed proposal/command registry
  -> HostAuthorityConfiguration
  -> HostAuthoritySessionFactory
  -> generation-bound session factories
  -> native transport lifecycle
```

`P13GenerationSessionFactories` 的 Host 输出接到已有 Host admission、journal、tick scheduler、publication 和 simulation loop；Client 输出接到已有 snapshot/tail/Ready 追赶链。每个 command 的 tick、sequence、frame commitment 和 applied receipt 仍由已有 Common/Host/Client 类型维护。本批次没有把这些字段降级成字符串或日志协议，也没有把 snapshot/tail recovery 声称为全局 deterministic lockstep。

### 独立契约与一次性验证

新增 `GenerationCommandPlaneTransportContractTests`，通过 Roslyn 解析生产源码，检查以下可观察边界：

- `IP13GenerationCommandPlaneFactory.Create` 的两个 typed 参数与 typed 返回值；
- command-plane dependencies 的完整依赖集合和 fail-fast 入口；
- generation identity 检查先于 Host construction；
- Host factory、Client runtime factory 和 role loop 都进入同一个 `P13GenerationSessionFactories`；
- 禁止在 factory 内重新创建 `MultiplayerCommandPlanes`、`ClientSessionSlot`、`PersistentSimulationLoop` 或 `DeterministicSimulation`；
- native transport 的四种 exact configuration/lifecycle dispatch；
- null、unknown、wrong-role 均 fail-closed；
- 禁止 reflection、default/no-op transport 和动态类型创建。

本批次一次性离线验证记录：

- Debug mod build：exit `0`，`0` errors，`4` warnings；Release mod build：exit `0`，`0` errors，`4` warnings。warnings 是已有 reference conflict；没有新增编译错误。
- Headless build：exit `0`，`0` warnings，`0` errors。
- 精确 `generation-command-plane-transport-contract-red`：`PASS`。
- 精确 `generation-assembly-contract-red`、`journal-contract-red`、`tick-contract-red`、`client-snapshot-tail-contract-red`：全部 `PASS`。
- Release audit fixture：`10/10 passed`。
- AgentBridge release isolation：`7/7 passed`。
- 全套离线 Headless：`91/104 passed`，13 个失败属于已退休 source/旧契约：缺失 `MinionMultiplayerInitializer.cs`、退休 `DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根目录探测、旧 catalog kind/status、旧 Debug UnitTest metadata，以及旧 `PacketHandler.CurrentContext`。新增 command-plane/native transport contract 通过；没有恢复退休源文件或降低断言。

证据目录与日志：

- `/Users/eric/OxygenNotIncludedMod/ONI_Together/.omo/evidence/generation-command-plane-transport-contract-20260801.md`
- `/Users/eric/OxygenNotIncludedMod/.omo/evidence/native-transport-factory-verification-20260801.md`
- `/tmp/oni_generation_transport_validation.dQIVjb/`

### 状态与未关闭边界

本批次让两个具体 provider class 达到 source-backed/compile-level GO。`ProductionGenerationAssemblyProviderBinding` 仍没有真实调用方完成全 bundle 绑定；publication、native layout、fresh-host origins/random facts/control inputs、client start/control inputs 仍缺少生产实例。`P13NativeTransportFactory` 也尚未通过真实 Riptide/Steam 进程启动证明 ingress 到 lifecycle 的端到端行为。

因此整体结论保持 `PARTIAL / NO-GO`。未完成的验收包括真实 ONI 双机 LAN、重连追赶、双端 state hash、完整存档、Steam、Release UI、Workshop stage 字节审计和冻结候选双端 hash。源码变化已经使旧 candidate/hash 失效；本批次未 commit、未 push、未部署、未上传 Workshop。

## 追加批次：generation control-input provider 与 publication reservation

本批次把上一节仍停留在接口层的三个 generation seam 写成了具体 class，但没有伪造 production root 所缺的 provider。实现范围严格限定为：fresh-host control inputs、client control inputs，以及 sealed artifact 到 transport/local-authority slot 的 publication reservation。

### `P13FreshHostControlInputsFactory`

该类实现 `IP13FreshHostControlInputsFactory`，构造器只接受完整的 `P13GenerationDependencies`。`Create(FreshHostGenesisResult result)` 的 generation 来源固定为：

```text
result.Seed.Position.CanonicalGeneration
```

它在返回 `P13CanonicalGenerationInputs` 之前检查同一 generation 是否同时出现在：

- `PublishedArtifact.Manifest.PrefixAnchor`；
- `Seed.Snapshot.Manifest.PrefixAnchor`；
- `TickStart` 与 `TickCompletion`；
- `TickCompletion.RequiredJournalCommitment`；
- `RetainedTail.Anchor`。

任一对象缺失、generation 为零或 frontiers 不一致都会 fail-fast。该类不读取 legacy session 字段，不创建默认 receipt、默认 prefix 或新的 simulation/session object。

### `P13ClientControlInputsSource`

该类实现 `IP13ClientControlInputsSource`，同样只接受显式 `P13GenerationDependencies`。client generation 来源固定为：

```text
start.Epoch.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration
```

它同时校验 `InitialReceipt`、`InitialJournalCommitment` 和 `TailReplayTarget` 的 generation 与 snapshot manifest 完全一致，然后返回同一份 typed dependencies。没有 `start.CanonicalGeneration`、legacy snapshot generation 或默认 control input 的 fallback。

### `ProductionP13GenerationPublicationPort`

该类实现内部接口 `IP13GenerationPublicationPort`，构造器只接受三个真实 owner：

```text
P13SealedArtifactLifecycle
ProductionProcessTransportBindingSlot
P13LocalAuthorityIdentitySlot
```

publication 的状态机为：

```text
PrepareFreshHost / PrepareClient
  -> 校验 immutable publication、control/simulation/native layout generation
  -> 校验 sealed artifact currentness、snapshot reference、SnapshotGeneration
  -> 只建立一个 reservation，不产生 transport 或 authority side effect

reservation.Commit
  -> transport.Bind(control)
  -> localAuthority.Bind(identity)
  -> active = exact binding

ClearExact(exact generation)
  -> transport.ClearExact(generation, control)
  -> localAuthority.Reset()
  -> active = null
```

`Commit` 中 authority bind 失败时会先对同一 control 执行 exact transport clear；任一 bind/clear 失败都会将 publication port 置为 terminal，并清掉未提交 reservation。`Dispose` 只释放尚未提交的 reservation；已提交 reservation 不会通过 Dispose 重复清理。stale generation、并行 reservation、currentness 变化、artifact reference 变化和 native layout 缺失都拒绝发布。

### 与 production root、重连和 Release 的边界

这三个 class 只负责 generation assembly coordinator 需要的 typed input/publication seam。它们没有被擅自接入 `ProcessCompositionGraph.Compose`，因为真实 root 仍缺少至少以下 provider 的可证明来源：

- `FreshHostGenesisBootstrapExecutor` 的 production construction；
- `ICanonicalNativeLayoutPort` 的 U59 concrete provider；
- fresh-host origins/random-facts 的完整 activation composition；
- authenticated client session-start source；
- `ProductionAuthorityRuntimePorts` 所需的 authority admission material issuer；
- native ingress/configuration/lifecycle 与 generation transition 的唯一绑定点。

因此 `ProductionGenerationSlots.RequireOperationalAssemblyBinding()` 仍保持 fail-closed。重连、snapshot/tail、transport clear 和 Release isolation 不得把本批次的 staged publication 误当作已完成的 runtime session。任何源码变化也会使旧 candidate/hash 失效。

### 独立 contract 与验证边界

新增 `P13GenerationPublicationInputContractTests`，通过 Roslyn 解析真实生产源码，检查：

- fresh-host/client generation 的唯一来源和 frontiers 全等约束；
- publication constructor 的三个 typed owner；
- Prepare 只建立 reservation，且 current artifact/native layout/generation 检查在绑定前发生；
- Commit 的 transport → local authority 顺序、exact rollback、terminal fail-closed；
- `ClearExact` 的 active-generation gate；
- 禁止 reflection、动态类型创建、默认 reservation、`return null` 和 no-op provider。

本批次的结论仅限 source-backed/compile-level：生产类已落地，测试契约已独立注册并可执行；没有因此宣称真实双机、重连、双端 hash、完整存档、Steam、Release UI 或 Workshop 已验收。整体状态继续是 `PARTIAL / NO-GO`。

### 最终一次离线验证记录

最终源码稳定后只执行了一轮统一验证，日志目录为 `/tmp/oni_generation_publication_final.JvDHFB/`：

- Debug mod build：exit `0`，`0` errors，`4` 个已有 reference-conflict warnings；
- Release mod build：exit `0`，`0` errors，`4` 个已有 reference-conflict warnings；
- Headless build：exit `0`，`0` warnings，`0` errors；
- `generation-publication-input-contract-red`：`PASS`；
- 相邻 `generation-command-plane-transport-contract-red`、`generation-assembly-contract-red`、`journal-contract-red`、`tick-contract-red`、`client-snapshot-tail-contract-red`：全部 `PASS`；
- Release fixture：`10/10 passed`；
- AgentBridge release isolation：`7/7 passed`；
- 全套离线 Headless：`92/105 passed`。13 个失败均为既有退休 source/旧契约：缺失 `MinionMultiplayerInitializer.cs`、退休 `DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根探测、旧 catalog kind/status、旧 Debug UnitTest metadata、旧 `PacketHandler.CurrentContext`。本批次三个 P13/P14 generation contract 均通过，没有恢复退休源文件，也没有降低断言。

本轮没有启动 ONI、没有双机 LAN/Steam、没有完整存档或 Release UI/Workshop 验收；没有冻结 candidate，也没有 commit、push、部署或上传 Workshop。最终 Release DLL SHA-256 为 `9993b6037332de56878ebbc18ffb7488bcfe8a116c20f91eb7c1614d530078a3`，但由于源码仍未完成全 provider root binding，这只是本轮构建产物证据，不是可发布候选。

## 下一批源码前的类设计冻结：U59 native producer registry 与 generation provider closure

这份设计把当前两个结构性空洞写成可以直接实现和验收的类合同。它们分别解决 U59
原生调度布局的 producer provenance，以及 generation assembly 的 11 个 provider 是否由同一
个 root 一次性闭合。当前代码已经有 `U59NativeLayoutProducerTargetCatalog`、
`U59NativeLayoutProducerContext`、`U59NativeLayoutSinkGuards`、
`U59NativeLayoutProducerTransaction` 和 `U59NativeLayoutPort` 的数据结构，但没有已证明的
production ingress 把真实 U59 registration 写入 transaction。当前代码也有
`ProductionGenerationAssemblyProviders` 和 `BindOperationalAssembly`，但没有 production caller
把真实 provider owner 组合成完整 bundle。下面的类型解决这两个缺口；在对应实现落地前，
`NativeLayoutProviderUnavailable` 和 `GenerationAssemblyProviderMissing` 继续是正确的终止状态。

### 1. 目录与唯一 owner

文件位置固定如下。实现批次不得把 producer registration 放回巨型
`DeterministicLoadBalancedRegistration.cs`，也不得让 generation root 直接知道 U59 的私有反射
字段。

| 文件 | 类 | owner 与边界 |
| --- | --- | --- |
| `Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs` | `U59NativeLayoutProductionSession` | U59 process-install 创建一次；拥有 target catalog、sink guards、fresh transaction 和当前 layout epoch；不拥有 generation/session/transport。 |
| `Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProducerIngress.cs` | `U59NativeLayoutProducerIngress`、`IU59NativeLayoutProducerIngress` | 由三个明确的 Harmony registration seam 调用；把已观察的 native registration 转成 context，并按 permit 顺序写入当前 transaction。 |
| `Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs` | `U59NativeLayoutProductionBinding` | 把 session 与 `U59CanonicalSimulationStatePort` 的 cursor provider 绑定；只允许一次 fresh bind 和每个 successor epoch 一次 successor bind。 |
| `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs` | `ProductionGenerationProviderComposer`、`ProductionGenerationProviderInputs` | 唯一 generation provider composer；只接受 root 已经构造的 typed owners，不从 global/static lookup 猜对象。 |
| `HeadlessTests/U59NativeLayoutProducerContractTests.cs` | `U59NativeLayoutProducerContractTests` | source-backed contract；检查三类 ingress、permit 顺序、sealed epoch 和禁止的 fallback。 |
| `HeadlessTests/ProductionGenerationProviderClosureContractTests.cs` | `ProductionGenerationProviderClosureContractTests` | source-backed contract；检查 11 个 provider id 的完整、唯一、同代绑定。 |

`DeterministicLoadBalancedRegistration` 和 `DeterministicSimBucketPhasePatch` 只保留游戏 ABI
观察、native rollback 与 lifecycle admission。它们不再成为 layout manifest 的第二个 owner。
`U59NativeLayoutProductionSession` 通过三个小接口被 patch 调用，patch 不读取 transaction、
manifest 或 layout epoch 的私有字段。

### 2. `U59NativeLayoutProducerIngress`

该接口只允许三种 producer family，每一种都对应当前已经存在的真实 native registration seam：

```csharp
interface IU59NativeLayoutProducerIngress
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

三个方法的 `target` 必须是已经由 `U59NativeLayoutProducerTargetCatalog` 注册过的 closed
`MethodInfo`。`rate`、group/frame/slot、state metadata 和 bucket identity 全部来自当前 native
call 的观察结果。调用方不能传 stable key、global order 或 manifest digest；这些值由
`U59NativeLayoutProducerContext` 和 transaction 生成。这样可以防止 patch 自己复制一份 layout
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

### 3. `U59NativeLayoutProductionSession` 状态机

该 session 的状态只有 `Detached`、`FreshCollecting`、`FreshSealed`、`SuccessorCollecting`、
`Terminating`、`Terminal`。它的构造器接受：

```csharp
U59NativeLayoutProductionSession(
    U59NativeLayoutProducerTargetCatalog targets,
    U59NativeLayoutSinkGuards guards,
    U59NativeLayoutPort layout,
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

`BeginFresh` 才创建一个新的 `U59NativeLayoutProducerTransaction` 并调用
`layout.BindFreshTransaction`。`SealFresh` 只在至少一个真实 producer emission、cursor shape
与 assembly fingerprint 全部通过后调用 `layout.SealFresh`。`BeginSuccessor` 必须先验证 prior
manifest digest、prior epoch、successor epoch 和 generation；successor transaction 的 expected
provenance 固定为 prior manifest 的 producer key/family 序列，不能按当前进程重新排序。

`Terminate` 只接受 exact generation，并要求没有 active producer permit、没有 active native
lease、没有未消费的 transition scope。清理顺序是：停止 ingress、清 transaction 引用、清
transition scope、再清 layout owner。任何清理失败都会把 session 标成 `Terminal`，后续 root
必须走 world reload；不能重新利用旧 session。

`U59CanonicalSimulationStatePort` 只通过 `IU59NativeLayoutStateAccessor` 读取当前 manifest 和
验证 cursor shape。它不创建 producer transaction，也不调用 `RegisterClosedTarget`。这样 native
snapshot 的 `layoutState`、manifest digest 和 cursor proof 都来自同一个 session owner。

### 4. U59 producer target 的注册合同

`U59HarmonyTargetCatalog.Create()` 完成 U59 ABI fingerprint 与 Harmony ingress target resolve。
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

当前 `U59HarmonyTargetCatalog.Native.cs` 中的 native target 仍只描述方法签名；下一批实现需要
把 producer target registration 单独加入 `U59NativeLayoutProducerTargetCatalog`，保持 ingress
target 与 producer target 的 namespace/职责分离。`SyncMethodDescriptor` 不能承担 native
layout producer identity。

### 5. `ProductionGenerationProviderComposer`

generation root 需要一个显式输入值对象，字段与 provider id 一一对应：

```csharp
internal sealed class ProductionGenerationProviderInputs
{
    internal IGenerationSimulationFactory SimulationFactory { get; }
    internal IP13SessionControlFactory SessionControlFactory { get; }
    internal IP13GenerationCommandPlaneFactory CommandPlaneFactory { get; }
    internal IP13GenerationPublicationPort Publication { get; }
    internal IFreshHostGenesisBootstrapExecutor GenesisExecutor { get; }
    internal ICanonicalNativeLayoutPort NativeLayout { get; }
    internal IFreshHostGenerationOriginSource FreshHostOrigins { get; }
    internal IFreshHostGenerationRandomStateSource FreshHostRandomFacts { get; }
    internal IP13FreshHostControlInputsFactory FreshHostControlInputs { get; }
    internal IP13ClientSessionStartSource ClientSessionStart { get; }
    internal IP13ClientControlInputsSource ClientControlInputs { get; }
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
U59HarmonyBootstrap
  -> U59HarmonyTargetCatalog
  -> U59NativeLayoutProducerTargetCatalog.Freeze
  -> U59NativeLayoutProductionSession
  -> U59NativeLayoutProducerIngress
  -> U59CanonicalSimulationStatePort(layout session)

ProductionProcessTopology
  -> process identity graph
  -> U59 native runtime + layout session
  -> fresh/client origin, random, control-input sources
  -> genesis executor + authority admission material issuer
  -> session-control / command-plane / publication providers
  -> ProductionGenerationProviderComposer.Compose
  -> ProductionPersistentRootComposition.Compose
```

`U59NativeLayoutProductionSession` 不知道 `CanonicalAuthorityEnvelope`、peer、Ready、transport
或 persistence；`ProductionGenerationProviderComposer` 不知道 `StateMachineUpdater` 的私有
field、Harmony callback 或 U59 assembly ABI。两个模块之间只能通过
`ICanonicalNativeLayoutPort`、provider typed interfaces 和 immutable policy 连接。

以下路径保持明确关闭：

- 没有 producer target registration 时，U59 native layout provider 返回
  `NativeLayoutProviderUnavailable`。
- 没有 fresh-host genesis facts source 时，generation composer 返回精确
  `fresh_host_origins`/`fresh_host_random_facts`/`genesis_executor` 缺失。
- 没有 authority material issuer 的真实 fresh-genesis bind 时，不创建 host control/session。
- 只有部分 provider 时，不创建 persistent root，不安装新的 generation callback。
- Debug-only diagnostic 或 AgentBridge 类型不得进入 `ProductionGenerationProviderInputs`。

### 7. 独立契约与实现批次验收

下一次源码批次必须由两个独立 agent 分工：production agent 只改
`Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs`、
`U59NativeLayoutProducerIngress.cs`、`ProductionGenerationProviderComposer.cs` 以及对应真实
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

本节是下一批实现的 design freeze，不表示类型已经落地，也不表示真实 U59 producer 已经被
绑定。当前工作树仍标记 `PARTIAL / NO-GO`。在这两个 seam 的 production caller、source-backed
contract 和统一离线验证都完成前，不更新为 `GO`，不冻结 candidate，不 commit、不 push、不
部署、不上传 Workshop。

### 9. 本批源码迁移结果与边界

本批已按上述 class contract 落地，但只完成 source seam，不宣称 production root 或真实 native
ingress 已经闭合：

- `Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProductionSession.cs`
  - 实现六态 session、fresh/successor epoch 与 manifest identity 校验、producer permit 边界、
    terminal/recovery 语义，以及 `U59NativeLayoutProductionBinding` 的同一 layout owner 和
    one-shot fresh/successor bind。
- `Multiplayer/GameBridge/U59/Simulation/U59NativeLayoutProducerIngress.cs`
  - 实现三个 typed `Observe*` 入口；每个入口按
    `RequireActiveGeneration → RequireRegisteredTarget → Begin → EnterStateMachineSink →
    EnterBucketGroupSink → Complete` 执行，异常尝试 abort 并 terminalize。没有复制 stable key、
    global order、manifest digest 或 layout epoch。
- `Multiplayer/Integration/Runtime/ProductionGenerationProviderComposer.cs`
  - 以 11 个现有 typed provider owner 构造三个 provider group；输入 non-null、owner reference
    uniqueness、provider ID 闭合和 composer one-shot 均 fail-closed；只调用一次
    `ProductionGenerationSlots.BindOperationalAssembly`。
- `HeadlessTests/U59NativeLayoutProducerContractTests.cs` 与
  `HeadlessTests/ProductionGenerationProviderClosureContractTests.cs`
  - 独立 source-backed contract，覆盖三类 ingress、permit 顺序、sealed epoch/scope、11 个
    provider ID/owner、single bind、禁止 reflection/default/no-op/fallback。
- `HeadlessTests/Program.cs`
  - 新增 `u59-native-layout-producer-contract-red` 和
    `generation-provider-closure-contract-red` CLI，并加入默认测试集合。

明确未做的跨边界动作：

- 没有修改 `U59HarmonyBootstrap.PatchSubTickCallbacks`；当前 production bootstrap 仍没有可证明
  的 sub-tick producer bridge，旧 `Patches/**` 也被 production compile boundary 排除，不能把
  旧 patch 当作真实 native ingress。
- 没有把 provider composer 接入 `ProductionProcessTopology`。目前仍缺少可由 source-backed
  typed owner 证明的 native layout session、fresh-host genesis authority/material issuer、完整
  client/host activation graph、transport/lifecycle identity witness；因此保留
  `RequireOperationalAssemblyBinding()` 的 fail-closed root gate。
- `U59NativeLayoutPort` 仍没有 clear/reset owner API；绑定 transaction/manifest 后的 session
  `Terminate` 会 terminalize，而不是伪造 Detached reset。

本节只记录源码结构已落地，不提升验收等级。一次统一离线验证完成前，状态仍为
`PARTIAL / NO-GO`；即使 Debug/Release/Headless 构建和 source contract 通过，也不能替代双机
LAN、重连追赶、双端 hash、完整存档、Steam、Release UI、Workshop 和 candidate hash 验收。

### 10. 最终离线验证记录

源码冻结后的最后一轮增量验证证据目录为：
`/tmp/oni_u59_provider_final_last.hNUyP3/`。

- Headless build：exit `0`，`0 warning / 0 error`。
- 新 contract：`u59-native-layout-producer-contract-red`、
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

- `U59NativeLayoutProductionSession.cs`: `0fed84c1d7ec76958a8d663427fed9f20eaba8f0bea56f0d6cb5f07e391286a2`
- `U59NativeLayoutProducerIngress.cs`: `b068ce1539b53f9290854e7b0f8765cd68b81ab7378481b2f8dbe9731e3f3287`
- `ProductionGenerationProviderComposer.cs`: `d6860528d8f64baf2999713a11f4909be539c8e58b2fd025e17174c8a439b9db`
- `U59NativeLayoutProducerContractTests.cs`: `d51043e224c95921e5d34d997129c1474fe2ab8f67f2c996dc2f2b200cd490db`
- `ProductionGenerationProviderClosureContractTests.cs`: `7b8cf29ed13068e38e9d5ba52073f53de5c1a174ec33101402bee0e59f83a59c`
- `Program.cs`: `8b5675e8c52a354ed788c7241290243805b9b6565ee4a4a1934d86caaa6343db`

这些结果只把本批源码和离线 contract 标记为 compile/source-level GO；production root、Harmony
native producer call-site、真实双机 LAN、Steam、重连追赶、双端 hash、完整存档、Release UI、
Workshop 和 candidate hash 仍是未验证的独立 GO/NO-GO 门禁。整体状态继续为 `PARTIAL / NO-GO`。

### 11. Entity execution/lifecycle source contract 批次

本轮继续沿着 Common/Client/Syncing 的 command execution 边界补充了一个独立的
world/entity lifecycle contract。测试文件是
`HeadlessTests/WorldEntityExecutionLifecycleContractTests.cs`，CLI 是
`world-entity-execution-lifecycle-contract-red`。

该 contract 固定以下调用链：

```text
WorldExecutionCatalog
  -> typed payload codec
  -> exact lifecycle identity/revision resolver
  -> native materializer
  -> LifecycleRegistry AdmitCreation
  -> native side effect observation
  -> exact binding
  -> LifecycleRegistry Bind

snapshot restore
  -> Bound -> Allocated + RequiresNativeRestoreBinding
  -> U59 exact (NetId, revision, world, prefab) observation
  -> native handle bind
  -> BindAfterNativeRestore
  -> U59WorldTargetPorts / IdentityLookup target validation
  -> ClientEpoch snapshot validation
  -> ReplayingTail
  -> tick execution and completion
  -> AppliedSimulationReceipt
```

测试覆盖：

- Native spawn 和 incubation registration 的 command kind、scope、authority、resolver、executor
  必须来自 `WorldExecutionCatalog` 的同一 typed registration。
- creation 必须先完成 `AdmitCreation`，native side effect 之后才允许 exact `Bind`；native 已经产生
  可观察副作用后失败时，lifecycle 和 allocator 必须 poison，不能回到可重试状态。
- snapshot 中的 `Bound` entry 恢复为 `Allocated + RequiresNativeRestoreBinding`；普通 `Bind` 被拒绝，
  `BindAfterNativeRestore` 必须验证完整 binding descriptor。
- U59 lifecycle callback 只能接受 exact NetId、revision、world id 和 prefab hash；native target
  handle bind 与 lifecycle rebind 都必须在 resolver 成功前完成。
- Client epoch、tail replayer 和 simulator 只有在 snapshot validation、tail state、target state、
  native execution、completion hash 全部满足后才能推进 applied receipt。
- cleanup 继续使用 `Bound -> Retired -> Tombstoned` 两阶段 transition，和既有 U59 Prefix/Postfix/
  Finalizer 以及 explicit destruction seam 共用同一 registry。

这批没有扩大到 `ProductionProcessTopology` 或 `IProductionNativeRuntime` 的 root ownership。当时的
snapshot loader 仍使用 fail-closed 的缺失 preload port；本节记录的是该批次的历史边界。随后已在
第 13 节补上显式 `LifecycleRegistry` preload port 和 post-native deterministic restore port，并把
P13 snapshot loader 改成要求同一 process graph 的 typed owners。没有在 loader 中添加隐藏查找、反射
或 fallback，也没有复制 lifecycle registry。

本轮 HeadlessTests Debug build：exit `0`，`0 warning / 0 error`；
`world-entity-execution-lifecycle-contract-red`、generation/provider、command-plane、publication、
journal、tick 与 client snapshot/tail 相邻 CLI 均 PASS。Release fixture 为 `10/10`，AgentBridge
isolation 为 `7/7`；完整离线 Headless 为 `95/108 passed`，失败仍是既有 retired/legacy expectation。
这些结果只覆盖源码/离线门禁；双机 LAN、重连追赶、完整存档、Steam、Release UI、Workshop 和
candidate hash 验收仍未执行，整体状态仍为 `PARTIAL / NO-GO`。

### 12. U59 producer 与 generation root composition 批次

本批把 U59 真实 ABI 和 generation root 的缺口写成了可执行的类型边界。U59 producer catalog
现在保存五条精确 target fact：

```text
SimAndRenderScheduler.UpdaterManager<UpdaterType>.Add(UpdaterType, bool) -> void
SimAndRenderScheduler.Schedule<SimUpdateType>(
    string,
    UpdateBucketWithUpdater<SimUpdateType>.IUpdater,
    UpdateRate,
    SimUpdateType,
    bool) -> SimAndRenderScheduler.Handle
SimAndRenderScheduler.RegisterBatchUpdate<UpdateInterface,T>(
    UpdateBucketWithUpdater<UpdateInterface>.BatchUpdateDelegate) -> void
StateMachineUpdater.AddBucket(UpdateRate, StateMachineUpdater.BaseUpdateBucket) -> void
StateMachineUpdater.BucketGroup.AddBucket(StateMachineUpdater.BaseUpdateBucket) -> void
```

其中前三条来自安装版 `Assembly-CSharp-firstpass` 的 nested declaring type，后两条是 closed
StateMachine target。前两类 scheduler target 仍然带 open/generic identity，不能直接注册为 closed
Harmony callback；五条 fact 的 availability 都是 `UnavailableNoSafeHarmonyCallback`。两个
StateMachine `AddBucket` 只进入 native target catalog，不进入 Harmony ingress 集合。

`U59HarmonyBootstrap` 在安装前检查同一个 typed availability gate。缺少 producer callback 时，
安装以 `ProductionCompositionTerminalCode.NativeRuntimeUnavailable` 终止，seam 是
`u59.harmony.native-producer-ingress`，detail 是
`u59_native_producer_callbacks_unavailable`。现有 `Game.SimEveryTick(void,float)` 仍是唯一已闭合
的 simulation ingress。代码没有引入 `InternalUpdate`、`SimAndRenderScheduler.Add`、open-generic
patch、动态 assembly/type 扫描或 fallback。

generation root 现在按以下顺序执行：

```text
ProductionPreRootComposition.Compose
  -> ProductionNativeRuntimeFactory.Create
  -> ProductionProtocolGraph.Freeze
  -> ProductionGenerationRootComposition.Compose
  -> RequireGenerationComposition
  -> ProductionPersistentRootComposition.Compose
```

root composition 会先检查 generation slot 是否已经 operational，再生成唯一 blocker 列表；本批
列出的七个 blocker 是：

```text
simulation.factory
command-plane.factory
genesis.executor
fresh-host.origins
fresh-host.control-inputs
client.session-start
client.control-inputs
```

每个 blocker 都携带 required owner type 和 detail id。当前 root evidence 还可能在 native layout
owner 缺失时加入 `native-layout` blocker。只要 blocker 列表非空，topology 在调用
`ProductionPersistentRootComposition.Compose` 前抛出 `RootCompositionIncomplete`；没有
`ProductionGenerationProviderInputs` 构造，没有 `ProductionGenerationProviderComposer` caller，
没有 partial `BindOperationalAssembly`。11-provider composer 仍保留 one-shot、ID 闭合、owner
reference 唯一和一次绑定约束，等真实 typed dependency graph 完整后才能接入。

新增独立 contract：

- `generation-provider-root-contract-red` 验证七个 root blocker、unique provider id、topology
  顺序、typed terminal 和未绑定状态；
- `u59-native-producer-runtime-ingress-contract-red` 验证 firstpass nested ABI、五条 target
  family、fingerprint guard、唯一 `Game.SimEveryTick` callback owner 和 unavailable terminal；
- 两个 contract 都加入默认 Headless 测试集合，CLI 与默认过滤均通过。

本批最终离线验证使用同一工作树输入完成：

- Debug mod build：exit `0`，4 条既有 reference-conflict warning，0 error；
- Release mod build：exit `0`，4 条既有 reference-conflict warning，0 error；
- Headless build：exit `0`，0 warning，0 error；
- 精确 contract CLI：11/11 PASS；
- 相邻过滤：root composition、U59 producer runtime ingress、U59 native layout producer，3/3 PASS；
- Release fixture：`10/10 passed`；AgentBridge isolation：`7/7 passed`；
- 全套离线 Headless：`97/110 passed`。13 个失败分别是旧 Minion initializer admission、旧 immigrant
  RNG/reshuffle、旧 DeterministicSimulation bucket ownership、旧 world-baseline root、四个旧
  initializer source-gate、旧 actual ONI catalog audit、旧 catalog status classification、旧
  Debug UnitTest skip metadata、旧 build authority architecture。它们都依赖已经删除或退休的
  P12/legacy source、旧 catalog 形状或旧 metadata 断言；本批没有恢复这些 source，也没有降低测试
  断言。新 root/U59 contract 在全套 Headless 中均 PASS。

本批源码 hash：

```text
ProductionGenerationRootComposition.cs
cbcf03a3ca7aa2ba3fd92e993b3bd188132b711f692e318fff6ee7a56ad2bf09
ProductionPreRootComposition.cs
dd682b638dd84e11ffcb34a2d6441ebcf4bddbf647159045f8c37f49ec7728b0
ProductionProcessTopology.cs
4881db86aea6c048e56a1700ed10a9114d55b14ea7a8620b49b7111f458478bd
ProductionGenerationProviderComposer.cs
d6860528d8f64baf2999713a11f4909be539c8e58b2fd025e17174c8a439b9db
U59HarmonyTargetCatalog.cs
f9c397896110ee0da2848c03e54644f15465a117b06feea91ba040d7bc30d0e9
U59HarmonyTargetCatalog.Native.cs
664d2e4a6e109dbe3d0e1dbceea2841c31c0665d0ae144f940e4430f5622e8f2
U59HarmonyTargetCatalog.Producers.cs
eb6c1708f9cdc71d46defcac08feab405542762007e6c76f6f569e71be86d75a
U59HarmonyBootstrap.cs
3dd7ced71e7692c2b6faf3d78f2fce8cde0eca955117e00897dcb672a0f01e3b
U59NativeProducerRuntimeIngressContractTests.cs
1e5755d3d0081065bddab690d75864f56a3a975e10c3ee6cb4ed33c3e46ba8a6
GenerationProviderRootCompositionContractTests.cs
ca6e74b2222a76fa3968cd55ca229131fe71485896d8ae6dae9a6005f8f68111
HeadlessTests/Program.cs
112ea0384524adcd064690f6e3591315e029aedc307e50db0c4daf3cac747b11
```

这些 hash 只绑定本批源码和离线验证输入。U59 runtime 安装、真实 sub-tick producer callback、
双机 LAN、重连追赶、双端 state hash、完整存档、Steam、Release UI、Workshop、candidate 冻结和
两端字节 hash 仍未验证；整体状态继续为 `PARTIAL / NO-GO`。

### 13. owner phase 与 snapshot restore 批次

本批先把 composition phase 和 snapshot restore 的对象边界固定下来，再接入已有调用方。
`ProductionPersistentRootComposition.PrepareOwners` 只创建一套 persistent owner bundle，随后由
`Compose(preRoot, owners)` 消费同一组引用。bundle 包含：

- `MultiplayerCommandPlanes`、`BootstrapBoundaries`、authority/client transport；
- `WorldLoadDispatchGate`、`HostWorldActivationPortSlot`；
- `ProductionGenerationStateSlot`、`SessionRandomStateSlot`、pending command owner；
- `CanonicalSnapshotCaptureSource`、initial capture handoff；
- pre-root 的 lifecycle registry、host session、termination、local authority、artifact lifecycle、
  host lifecycle 和 generation transport owner witness。

这样可以把 owner phase 与 provider phase 分开表达：

```text
PreRoot(native/protocol/slots)
  -> PrepareOwners(exact persistent owners, once)
  -> construct 11 typed providers when all real dependencies exist
  -> ProductionGenerationProviderComposer.Compose(one-shot)
  -> ProductionPersistentRootComposition.Compose(preRoot, owners)
  -> BindRoot(world activation + native proposal ingress)
```

当前 source 只证明了第一步 owner lift 和最后一条 root consumption 路径。11-provider assembly 仍然
没有合法 production caller；缺少 `P13GenerationDependencies`、fresh genesis authority/material
issuer、client/host activation graph、transport/lifecycle identity witness 时，root 必须保留
typed blocker，不能在 PreRoot 重新 `new` random/state/planes/world activation，也不能用默认 provider
或反射查找填位。

snapshot restore 的 class boundary 已经固定：

```text
CanonicalSnapshotRestorePort
  -> ICanonicalSnapshotPreloadRestorePort.PrepareBeforeNativeLoad
  -> INativeWorldLoadPort.Load
  -> ICanonicalSnapshotPreloadRestorePort.RestoreAfterNativeLoad
  -> ICanonicalSnapshotPreloadRestorePort.ReleaseAfterNativeLoad
```

`ProductionLifecycleSnapshotRestorePort` 持有 process graph 中唯一的 `LifecycleRegistry`。它在 native
load 前解码 allocator/lifecycle snapshot，并在失败时恢复旧 lifecycle snapshot；native load 完成后
只调用 `ICanonicalPostNativeDeterministicRestorePort`。
`CanonicalPostNativeDeterministicRestorePort` 恢复 scheduler、random、native simulation、pending
commands 和 semantic seals，完成 exact seal re-capture；任意阶段失败会按 pending、native、random、
tick 顺序回滚。它不持有 `LifecycleRegistry`，也不调用 `RestoreSnapshot`，所以不会把 lifecycle
恢复推迟到 native spawn 之后或创建第二个 lifecycle owner。

`ProductionP13ClientSnapshotLoaderFactory` 现在要求 `ProductionP13ClientSnapshotStatePorts`
同时提供同一 `LifecycleRegistry`，并要求 deterministic state 是
`CanonicalDeterministicStatePort`。缺少这些 typed owners 会直接终止 loader composition；旧的两参
`CanonicalSnapshotRestorePort` 只保留 fail-closed 诊断构造，不能作为生产 P13 caller。

本批的源码 contract 要求：

- owner bundle 只能由一个 pre-root 生成，persistent root 必须消费 exact references；
- provider composition 必须保持 11 个 ID 闭合、owner reference 唯一、one-shot bind；
- lifecycle preload、post-native restore、abort、release 必须是同一 snapshot state 的线性流程；
- post-native restore 不得恢复 lifecycle，semantic seals 必须在 apply 后再次完全相等；
- Release/Workshop 仍只允许 DebugTools 在 Debug 构建面出现，AgentBridge 相关类型、字符串、元数据
  和调试产物不得进入 Release。

本节不提升验收等级。provider caller、真实 U59 callback、socket delivery/ACK、客户端 native
materialization、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI、Workshop 和 candidate
hash 仍是独立门禁；任一门禁没有证据时，整体保持 `PARTIAL / NO-GO`。

### 14. 本批最终离线门禁

owner phase、生命周期 preload、post-native restore 和对应 source contract 接线完成后，最后一轮
离线验证使用 `/tmp/oni-final-validation.vEizEV/` 与
`/tmp/oni-final-posttest.4iX2EV/` 两个连续证据目录。第二个目录是在修正
`P13GenerationAssemblyCompositionContractTests` 的 overload 断言后重新编译和复跑的结果；它覆盖
最终工作树中的所有 generation/provider/lifecycle contract。

最终结果：

- Headless Debug/Release build：均 exit `0`，`0 warning / 0 error`。
- 12 个精确 CLI：全部 exit `0`，包括 tick、journal、client snapshot/tail、generation assembly、
  command-plane/native transport、publication/input、U59 native layout producer、provider closure、
  typed root blocker、provider composition integration、U59 native producer runtime ingress 和
  world/entity lifecycle restore。
- 相邻过滤：world/entity `1/1`，generation provider `2/2`，均 exit `0`。
- 全套离线 Headless：`97/110 passed`，13 项失败仍是已退休/legacy expectation：旧 Minion initializer、
  旧 DeterministicSimulation、旧 immigrant RNG/reshuffle、旧 world-baseline root、旧 catalog
  kind/status、旧 Debug UnitTest metadata 和旧 build-authority/PacketHandler 断言。没有恢复退休源文件，
  没有降低断言。
- Release fixture：`10/10 passed`；AgentBridge Release isolation：`7/7 passed`；Workshop transaction
  contract：`8/8 passed`。
- 对当前 Release DLL 的直接 `release-audit` 仍 exit `134`，Mono.Cecil 无法解析外部
  `Assembly-CSharp-firstpass`。这只证明本地 resolver/game-assembly 环境不足，不能证明 Release DLL
  字节干净。
- 文档完整复读：3648 行、319929 bytes。当前文件 hash 由外层 handoff 与最终证据绑定，避免在
  文档正文内自引用自身 hash。

本批源码 hash：

```text
CanonicalDeterministicStatePort.cs                 dfbeb587f4846951841262cce792dccecf60fcbce2e138311cf94569ce4e9c71
CanonicalPostNativeDeterministicRestorePort.cs     5d0660d2dd494bb104a3d2125b89186b61f4270d2f64a0bd5bab737cf21c29af
CanonicalSnapshotRestorePort.cs                    fe0173375bda148cfd42132993feb979d5062ff1035ffff322ab7801d341f3a8
ProductionLifecycleSnapshotRestorePort.cs           3a6b944502a103e757cc6604ce94e0af4a5e22488a5fab476e434a448d87c949
ProductionP13ClientSnapshotLoaderFactory.cs         fac7f438290206c8ad6239764232ce6e605728093cc9735120ceff8be4dd39a8
ProductionGenerationOwnerBundle.cs                  7354e111828b0208aaa8a313cce826451c6f6c07d71c70f2fc7011fe39e51c2a
ProductionPersistentRootComposition.cs              a5072ef6d18067f49b8e94f5d85aa98edc4a11d0eef59576dd4490c8668166ee
WorldEntityExecutionLifecycleContractTests.cs       15264fe2fcc23cc388b06852181ffb2c7d69c15023b017220c24937fdc65562c
P13GenerationAssemblyCompositionContractTests.cs    bae22e350da2630a84e87ea6c0b93e380e252154c1d0d13886f5c638e560965f
GenerationProviderCompositionIntegrationContractTests.cs b61b51af3c52e9dc5cb1dc588bcf86f3eb93ec36cd569c0b23ef8fb6dfdf9d59
```

`generation-provider-composition-integration-contract-red` 的 PASS 文本仍明确包含
`BLOCKED: typed root blocker remains fail-closed; operational assembly is not claimed`。因此本节只
关闭源码和离线 contract 门禁，不能把生产 root、真实 U59 producer、socket delivery/ACK、客户端
native materialization、双机 LAN、Steam、重连、完整存档、Release UI、Workshop 或 candidate hash
标为 GO；整体状态继续是 `PARTIAL / NO-GO`。

### 15. authority egress 的 reservation 与 delivery 分界

本批把真实生产 egress 中最容易被混淆的两个阶段拆成不同的类和状态。调用链保持为：

```text
HostAuthorityCoordinator
  -> AuthorityEgressTransaction.Reserve
  -> IAuthorityOutboxReservation.CommitResponsibilityWithoutCallbacksOrFailure
  -> AuthorityDispatchHandoff
  -> ProductionAuthorityRuntimePorts.Dispatch
  -> exact connection/carrier validation under _gate
  -> IP13NativeTransportSender.TrySend under the same _gate
  -> client P13NativeIngress / ClientCommandPlane
```

`IAuthorityOutboxReservation` 只表示 authority 已经为一次发送责任占位；它不表示网络已经接受
字节。实际发送结果由 `IAuthorityDeliveryReceiptSource` 读取，结果对象是
`AuthorityDeliveryReceipt`，其不可变 `AuthorityDeliveryCorrelation` 同时绑定：

- `LogicalPeerId`；
- 完整 `ConnectionBinding`（connection id、binding id、connection generation、authenticated
  sender id）；
- `PeerLeaseRevision`；
- canonical authority payload 的 `ImmutableDigest`；
- 单调递增的 `AttemptOrdinal`。

`AuthorityDeliveryStatus` 的值是 `Published`、`BindingStale`、`PayloadRejected`、`SendRejected`、
`HandoffMissing` 和 `TerminalInvalidated`。失败结果不再通过“先从 `_committed` 删除、再调用
`TrySend`、异常后无状态”来表达。`ProductionAuthorityRuntimePorts.DispatchCommitted` 在一个
`_gate` 线性化边界内完成 exact committed handoff 检查、当前 connection/carrier 检查、wire
payload 构造和 `TrySend`；只有 `TrySend == true` 才从 `_committed` 消费 handoff。绑定过期、载荷
拒绝或发送失败都会留下 committed responsibility，并写入带 expected/observed generation 的
typed receipt，允许上层决定重试或 terminalize，而不是把责任静默丢失。

`TripTerminal` / Release 先为仍在 `_committed` 中的每个 handoff 写入
`TerminalInvalidated`，再清理 reserved/committed 字典。receipt ledger 是有界、线程安全的观察
面；它不是 ACK，也不是客户端已经接收或应用的证明。客户端当前仍只在
`AuthorityFrameReceiver`、`JournalReceiveCursor`、`ClientSimulatorEngine` 和
`SimulationApplyCursor` 中形成本地 receive/apply 状态，尚未通过 authority egress 发送回 host 的
apply ACK。因此本批关闭的是 host 侧 reservation→publication 的线性化和失败可见性，不宣称
RWMT 完整 command/tick lockstep、网络 ACK、双端 hash 或运行时 GO。

本批类边界与生产文件如下：

```text
Host/Transport/AuthorityOutboxContracts.cs
  IAuthorityDeliveryReceiptSource
  AuthorityDeliveryStatus
  AuthorityDeliveryCorrelation
  AuthorityDeliveryReceipt

Integration/Runtime/ProductionAuthorityRuntimePorts.Delivery.cs
  receipt ledger、ordinal、correlation 构造、terminal invalidation

Integration/Runtime/ProductionAuthorityRuntimePorts.Reservations.cs
  exact handoff、binding/carrier/payload/send 顺序、成功后消费 committed
```

本批不能关闭的边界保持显式：U59 native observation 仍没有可证明的 proposal ABI；11-provider
generation assembly 仍缺少真实 owner witness；client snapshot/tail materialization 的完整
generation caller 仍未由 root 绑定；client receive/apply receipt 尚未反向传输；Release DLL 的
外部游戏程序集解析和真实双机 LAN、重连、Steam、完整存档、Release UI、Workshop、候选冻结及两端
字节 hash 仍必须单独验收。整体状态继续为 `PARTIAL / NO-GO`。

本批最终离线验证（同一当前工作树输入）为：mod Debug/Release build 分别 exit `0`（Debug 5 条
既有 warning，Release 4 条既有 reference-conflict warning，均为 0 error）；Headless Debug/Release
build 均 exit `0` 且 0 warning/0 error；authority delivery receipt 加上 12 个既有 P13/generation/
U59/lifecycle contract 共 13 个精确 CLI 全部 PASS；相邻 world/entity `1/1`、generation provider
`2/2`；完整 Headless `97/110 passed`，13 项仍是已退休/legacy 断言；Release fixture `10/10`、
AgentBridge isolation `7/7`、Workshop transaction `8/8`。当前 Release DLL 的直接 Cecil audit 仍以
exit `134` 失败，因为本地 resolver 缺少外部 `Assembly-CSharp-firstpass`；它不是 Release 通过证据。
文档完整复读为 3722 行、324426 bytes；最终文件 SHA-256 记录在同批 `.codex_handoff.md`，避免在
文档内部保存会因该行自身变化而失效的自引用 hash。这些结果只关闭本批源码/离线
contract 门禁，不提升整体运行验收等级。

### 16. 追加批次：client preload、generation simulation 与 exact snapshot activation

本批修正的是 client session 的 ownership 顺序，不是给旧 `ClientSessionStart` 增加一个兼容入口。
客户端必须先获得经过 admission、manifest、registry、receipt、prefix 和 tail 校验的不可变 preload，
再建立 deterministic generation state，最后由一个具体的 snapshot activation factory 创建 loader、
world-load fence 和最终 `ClientSessionStart`。因此边界固定为：

```text
P13ClientSessionStartSource
  -> AuthenticatedClientSessionProjection.CreatePreload
  -> AuthenticatedClientSessionPreload
  -> P13ClientSnapshotAssemblyMaterial
  -> ProductionGenerationSimulationFactory.CreateClient
  -> GenerationSimulationAggregate.DeterministicState
  -> ProductionP13ClientSnapshotActivationFactory.Create
  -> ProductionP13ClientSnapshotLoaderFactory.Create
  -> ClientWorldLoadFence + WorldLoadCompletionRouter.BindClient
  -> AuthenticatedClientSessionPreload.CreateStart
  -> P13ClientSnapshotActivation
  -> publication / control-plane install
```

`AuthenticatedClientSessionProjection` 只负责把已认证 admission 转成
`AuthenticatedClientSessionPreload`；它不持有 `SnapshotLoadCoordinator` 或 `ClientWorldLoadFence`。
`P13ClientSnapshotAssemblyMaterial` 只携带 preload、snapshot generation 和 canonical generation，
所以 simulation 可以在没有 native loader 副作用的情况下先构造 deterministic state。只有
`ProductionP13ClientSnapshotActivationFactory` 才能把这个 exact state 交给
`ProductionP13ClientSnapshotLoaderFactory.Create`，再把同一个 generation 绑定到
`ProductionWorldLoadCompletionRouter`。缺少 loader、fence、registry、lifecycle 或 deterministic
state 时，factory 必须终止；不允许 default、空 loader、fallback generation 或重新读取旧
`ClientSessionStart`。

`P13GenerationAssemblyCoordinator.AssembleClient` 的参数因此是
`(P13ClientAssemblyRequest, IP13ClientSnapshotActivationFactory)`。执行顺序为 native layout
require、loading loop、simulation、exact activation、generation re-check、control/command plane
creation、publication、role/loaded loop bind 和 atomic commit。rollback 与 terminate 都先调用
`P13ClientSnapshotActivation.ClearExact`，再清理 world-load loop、publication、session factories、
control 和 simulation；`ProductionWorldLoadCompletionRouter.ClearClientExact` 与 bind 使用同一个
canonical generation。旧的一参 `AssembleClient` 只保留 fail-closed obsolete 诊断，不是生产 fallback。

client session 的唯一 slot 也在本批固定：`ProductionPersistentRootComposition` 创建一个
`ClientSessionSlot`，把同一个 reference 注入 four client planes；
`ProductionCommandPlaneFactory` 不得在 `Create` 内部重新 `new ClientSessionSlot`。这个约束只证明
ownership 语义和 source boundary，不能伪装成 caller 已经存在；当前仍没有合法的 production
`ProductionGenerationProviderComposer.Compose` caller，也没有把新的 preload/activation provider
从 persistent root 绑定到真实游戏生命周期的完整 witness。

本批同步更新了 client snapshot/tail、generation assembly 和 publication/input contracts，使断言
针对 live preload/activation API，而不是已删除的旧 start-only 形状。provider closure 仍要求冻结的
11 个 provider ID；client session boundary 现在包含 typed preload 与 typed activation 两个依赖，
但它们必须由同一 client-session provider boundary 明确消费，不能借重复 ID、隐式字段或反射隐藏。

本节的验收边界保持严格：当前四个 build 和精确 client/generation/authority contracts 可以证明
源码顺序、唯一 ownership、exact bind/clear 和 fail-closed rollback；它们不能证明 RWMT 完整
`ScheduledCommand`/tick lockstep、所有实体方法的 `SyncMethod`/`SyncField`/`SyncDelegate` 覆盖、
真实 native materialization、socket delivery/apply ACK、重连追赶、双机 hash、完整存档、Steam、
Release UI、Workshop 或候选 hash parity。整体状态继续为 `PARTIAL / NO-GO`。

本批最后一轮离线验证使用同一当前工作树输入：Headless Debug/Release build 均 exit `0` 且 `0 warning /
0 error`；14 个精确 client/generation/U59/lifecycle/authority CLI 全部 exit `0`；完整 Headless 为
`97/110 passed`，剩余 13 项仍是旧 Minion initializer、旧 immigrant RNG/reshuffle、旧
DeterministicSimulation/world-baseline、旧 catalog kind/status、旧 Debug UnitTest metadata 和旧
build-authority/PacketHandler 断言。Release fixture 为 `10/10`，AgentBridge Release isolation 为
`7/7`，Workshop transaction contract 为 `8/8`。当前 Release DLL 的直接 Cecil audit 仍 exit `134`，
因为本地 resolver 缺少外部 `Assembly-CSharp-firstpass`；因此没有把 Release binary、Release UI、
Workshop stage bytes 或 candidate hash 标为 GO。

### 17. 类设计冻结：command execution、entity lifecycle 与 native materialization

本节把下一次源码迁移需要落地的 command/entity 数据面单独冻结。它依据当前真实源码调用图，
区分已经存在的生产执行 seam、只有类型没有 caller 的类，以及必须保持 fail-closed 的缺口。实现
前先固定这组类，后续测试只能穿过这里声明的公共接口；不能通过旧 packet、反射扫描、默认
materializer、空 native handle 或未绑定 generation provider 让测试先变绿。

#### 17.1 责任链与目录边界

```text
Common/Syncing
  SyncRegistryBuilder -> SyncRegistry
  SyncRegistration<TPayload,TTarget>
  SyncCodecBinding / SyncTargetBinding / SyncExecutorBinding

Host/Authority
  FrozenProductionCommandCatalog
  IProductionCommandRegistrationSource
  authority proposal -> scheduled ONIScheduledCommand

Client/Syncing
  AuthorityFrameReceiver -> JournalReceiveCursor
  ClientCommandExecutor -> SyncRegistration
  ClientSimulatorEngine -> SimulationApplyCursor

GameBridge/Entity
  LifecycleRegistry -> IdentityLookupTargetResolver<TPayload>
  EntityCreationMaterialization -> IEntityMaterializer
  EntityMaterializerRegistry
  DestructionCoordinator

GameBridge/U59
  U59NativeTargetHandlePort
  U59ProductionRegistrationSources
  U59 native adapters / Harmony ingress / simulation state port
```

`SyncRegistry` 只保存冻结后的 typed registration；它不持有 lifecycle、Unity `GameObject` 或
simulation tick。`LifecycleRegistry` 只保存 entity identity、expected binding 和 lifecycle state；
它不执行 command handler，也不创建 native object。`ClientSimulatorEngine` 只负责 tick window、
命令顺序、native step plan、state hash 和 apply receipt；它不解析 Unity entity。三者通过 typed
`SyncRegistration`、`IResolvedSyncTarget`、`CommandExecutionContext` 和
`SimulationApplyCursor` 连接，避免一个聚合类同时拥有协议、实体和 tick 状态。

#### 17.2 `SyncRegistry` 与 `ClientCommandExecutor`

`SyncRegistryBuilder.Add` 是唯一 registration admission；`Freeze` 之后得到不可变
`SyncRegistry`。每一项必须包含下面这些值和对象：

| 类 | 所有权 | 公共 seam | 不变量 |
| --- | --- | --- | --- |
| `SyncRegistryBuilder` | frozen catalog construction | `Add(ISyncRegistration)`、`Freeze()` | registry id、command kind、binding key、binding fingerprint、contract fingerprint 全部唯一；至少存在一项；freeze 后拒绝写入 |
| `SyncRegistry` | generation-independent immutable registry | `TryGet(RegistryId)`、`TryGet(CommandKind)`、`TryDecode(...)`、`Fingerprint` | registration 按稳定 id 排序；fingerprint 由 canonical identity 计算；无运行时可变 state |
| `SyncRegistration<TPayload,TTarget>` | one typed command descriptor | `DecodePayload`、`ResolveTarget`、`Execute` | payload、target、scope、registry id、kind 和 executor context 必须完全匹配；resolver 成功时返回的 `TargetId` 必须等于 command target |
| `ClientCommandExecutor` | client tick execution | `Execute(ReceivedAuthorityFrame, CommandExecutionMode)` | 只接受 decoded command frame；先 frozen registration，再 bounded decode，再 exact target resolve，最后 typed executor；handler exception 进入 terminal |

`ClientCommandExecutor` 的失败映射固定如下：registration 缺失、kind/scope 不匹配、payload
decode 失败、handler 抛异常属于 terminal；target missing 属于 freeze；revision mismatch、
tombstone、scope mismatch 属于 terminal；handler 返回失败属于 freeze。任何 resolver 返回
非法 `TargetResolutionFailure` 都按 terminal 处理。command random 使用
`RandomStreamId.Command(canonicalGeneration, target.WorldId, sequence)`，调用方不得另造随机源。

生产 caller 只能是 `ClientSessionRuntimeFactory` 创建的 `ClientSimulatorEngine`。host/client 必须
从同一 `FrozenProductionCommandCatalog` 得到相同 execution registry fingerprint；只验证注册数量
或能反射找到 handler，不构成 catalog closure。

#### 17.3 `LifecycleRegistry`、identity lookup 与 U59 native handle

`LifecycleRegistry` 是 process-long identity owner，也是 reservation observer。它的实体状态只有：

```text
Allocated -> Bound -> Retired -> Tombstoned
```

状态含义和允许调用如下：

| 状态 | 可执行操作 | 拒绝条件 |
| --- | --- | --- |
| `Allocated` | creation materialization、exact native bind、snapshot restore 后的 rebind | 普通 command target lookup；重复 bind；未完成 native restore 的直接执行 |
| `Bound` | command target lookup、state apply、native cleanup | revision/world/prefab 不同；重复 bind；没有 live U59 handle |
| `Retired` | cleanup complete -> tombstone | 继续执行 command；跳过 cleanup 直接恢复 bound |
| `Tombstoned` | 仅作为 terminal identity 留存 | 任何重新绑定、执行或复用 net id |

`LifecycleRegistry.Lookup(SyncTargetId)` 先验证 net id，再验证 lifecycle revision、world id 和 prefab
hash；只有 `Bound` 返回 found。`IdentityLookupTargetResolver<TPayload>` 接着调用
`INativeTargetHandlePort.ValidateBoundTarget`，所以 registry 中有 identity 不能替代 live native
handle。`U59NativeTargetHandlePort` 负责真实 `GameObject` handle、`U59NativeIdentity`、world/prefab/
revision exact match 以及 `Forget`；它不改变 lifecycle state。

snapshot restore 的顺序固定为：

```text
LifecycleRegistry.RestoreSnapshot
  -> prior Bound entries become Allocated + RequiresNativeRestoreBinding
  -> native world load / entity reconstruction
  -> U59NativeTargetHandlePort bind
  -> LifecycleRegistry.BindAfterNativeRestore
  -> IdentityLookupTargetResolver accepts command target
```

restore 后没有 `BindAfterNativeRestore` 的 identity 必须继续拒绝 command。generation reset 只能由
同一个 registry owner 执行；不能在 reconnect 或 world load 中新建第二个 allocator、registry 或
native target map。

#### 17.4 `EntityCreationMaterialization` 与 materializer registry

`EntityCreationMaterialization` 是创建事务的唯一 side-effect seam。它的公共入口是：

```csharp
ExpectedBindingDescriptor Execute(
    EntityLifecycleIdentity identity,
    ExpectedBindingDescriptor expectedBinding,
    Func<INativeMaterializationObservation, ExpectedBindingDescriptor> materializeNative)
```

调用顺序必须保持：

1. `LifecycleRegistry.AdmitCreation(identity)`；
2. native adapter 执行一次并通过 `MarkObservableSideEffect()` 声明真实副作用；
3. returned binding descriptor 与 expected descriptor 精确相等；
4. `LifecycleRegistry.Bind(identity, observed)`；
5. 返回 binding descriptor。

副作用发生前失败时，只能 rollback unbound admission。副作用已发生，或 native callback 已返回
但 descriptor 不完整时，必须 poison lifecycle/allocator，并抛出
`NativeMaterializationTerminalException`。该异常不能被 command executor 转换成普通 target
missing，也不能通过重试假装 side effect 未发生。

`EntityMaterializerRegistry` 的公共 seam 是按 `EntityFamily` 选择 materializer，提供
`Materialize(EntityLifecycleCommand)`、`ApplyState(EntityLifecycleCommand, IResolvedSyncTarget)`，以及
native ingress 使用的 `Materialize(NativeSpawnCommit)`。registry 由同一批生产 root 创建，并持有同一
`EntityCreationMaterialization` 与 `NativeMutationGate`；family route 注册和 typed materializer
构造只能在 registry 内发生。当前已接通的 route 是：`GenericPrefab`、`ElementResource`、`Building`
和现有孵化 native-event 对应的 `Creature`。`U59ProductionNativeRuntime` 把这个 registry 传给
world/tools 两个 registration source；world 的 native event port 只调用 registry 的 native ingress，
build-tool ports 只消费 registry-owned `BuildingMaterializer`，不再各自 new typed materializer。

这批实现仍然没有把 opaque `EntityLifecycleCommand.DescriptorPayload` 当作可解码的 typed
descriptor：没有安全 decoder、没有默认 materializer，也没有把上述 family routes 伪装成
`IEntityMaterializer` 的 command registration。因此 `Materialize(EntityLifecycleCommand)` 与
`ApplyState(...)` 在未显式 `Register(IEntityMaterializer)` 时继续对 family fail-closed；这正是当前
协议边界，而不是未验证的兼容路径。`Minion` 没有 native adapter，不能由 GenericPrefab 或
Creature route 代替；`Creature` 仅表示已有 incubation ingress，不表示所有 creature 方法已经
进入 command/tick lockstep。

目标 owner 图如下：

```text
U59ProductionNativeRuntime
  -> one LifecycleRegistry
  -> one NativeMutationGate
  -> one EntityCreationMaterialization
  -> one EntityMaterializerRegistry
       -> family-specific IEntityMaterializer
            -> exact U59 native adapter
            -> EntityCreationMaterialization
            -> LifecycleRegistry bind/retire/tombstone
```

`DestructionCoordinator` 负责销毁路径：`BeginNativeCleanup`、native destroy、
`CompleteNativeCleanup`。native destroy 失败不能把 `Retired` 伪造回 `Bound`；异常进入 terminal
poison/release 路径，后续 target lookup 不得继续使用可能已失效的 handle。

#### 17.5 `ClientSimulatorEngine` 与 command/tick 交界

`ClientSimulatorEngine` 是 client tick 的唯一 orchestration class。它只依赖：

- `ScheduledCommandBuffer`：按 canonical generation、tick 和 sequence 冻结 command window；
- `ClientCommandExecutor`：执行本 tick 的 typed commands；
- `ClientPendingTickLedger`：记录 authority tick start/completion 和 local completion；
- `IP13GenerationNativeStepPlanPort`：arm exact `CanonicalNativeStepPlan`；
- `IClientStateHashPort`：计算 generation/tick/sequence-bound state hash；
- `IZeroCommandTickRandomPort`：零命令 tick 的 deterministic random preparation；
- `SimulationApplyCursor`：提交 `AppliedSimulationReceipt`。

一次 tick 的顺序固定为：

```text
authority TickStart
  -> pending ledger preview/admit
  -> freeze command window
  -> arm exact native step plan
  -> execute commands in sequence order
  -> prepare zero-command random when window is empty
  -> native simulation loop
  -> state hash(canonicalGeneration, tick, lastSequence)
  -> match authority completion
  -> SimulationApplyCursor.Advance
  -> remove completed commands
```

native plan 只能按 object identity 与 armed tick plan 匹配；generation、tick、sequence、state hash
或 journal commitment 任一不一致，都进入 terminal/freeze 处理。`ClientSimulatorEngine` 不负责网络
重传、snapshot loading 或实体 materialization；这些分别由 transport/session 和 GameBridge owner
完成。

#### 17.6 生产 registration 与 caller 现状

`U59ProductionRegistrationSources` 当前拥有真实的 world、tools、social、policy registration
source。每个 source 通过 `FrozenProductionCommandCatalog` 注册 proposal、execution 和 host planner。
本批把 materializer ownership 上移到 `U59ProductionNativeRuntime`：world/tools source 只向共享
registry 注册各自的 exact U59 adapter，并把 registry-owned typed materializer 传入 execution catalog。
这闭合了生产 construction root 的 single-owner 约束，但没有创造不存在的 world factory caller，也
没有把 opaque lifecycle command decoder 当作已实现。

当前 caller 状态按证据分类：

| 类/入口 | 当前状态 | 设计结论 |
| --- | --- | --- |
| `ClientSessionRuntimeFactory -> ClientCommandExecutor` | 有真实 caller | 保留为唯一 client execution seam |
| `ProductionProtocolGraph.Freeze -> ProductionCommandCatalog` | 有真实 pre-root caller | 保留；root blocker 解除前不宣称 operational generation |
| `U59ProductionRegistrationSources` | 有真实 native runtime construction caller | 保留 registration source 分层 |
| `EntityMaterializerRegistry` | `U59ProductionNativeRuntime` 唯一 production owner；通过 shared instance 注册 GenericPrefab、ElementResource、Building、Creature(incubation) | 保留 single owner；`EntityLifecycleCommand` 仍需显式 typed registration 才能执行 |
| `ProductionWorldModuleFactory.CreateU59` | 已改为显式接收 shared registry，当前仍没有 production caller | 不在 factory 内重复构造；未来 caller 必须传入同一 runtime-owned registry |
| `IFreshGenesisNativeStepPlanSource` | 没有 production implementation | 继续保持 provider blocker，不创建 default plan |
| `ProductionGenerationProviderComposer` | 没有合法 root caller | 继续 fail-closed；不借命令/entity 类填充 generation owner |

#### 17.7 persistence、reconnect 与 Release 边界

- snapshot 只保存 lifecycle identity、expected binding、allocator 和 deterministic state；Bound
  entity 恢复为 Allocated，native rebind 成功后才能重新执行。
- tail replay 只接受 exact canonical generation、journal prefix、sequence、target commitment
  和 receipt；旧 connection generation 或旧 native handle 不得复用。
- reconnect 不能新建 `LifecycleRegistry`、`SyncRegistry`、`ClientCommandExecutor` 的不一致副本；
  它必须重用 frozen registry fingerprint，并在 native restore/rebind 后重新通过 target resolver。
- Release source、DLL、Workshop stage 不得含 AgentBridge/DebugTools 的类型、字符串、metadata 或
  调试产物。Headless contract 和 Release fixture 只证明静态边界，不能替代真实游戏加载。

#### 17.8 D18 实现批次证据：registry owner 与 family dispatch

本批已经完成设计中要求的最小 construction-root 迁移，但只闭合 materializer owner/typed native
ingress，不宣称完整 deterministic lockstep。实际生产链为：

```text
U59ProductionNativeRuntime
  -> EntityCreationMaterialization(inputs.Lifecycles)
  -> EntityMaterializerRegistry(creation, mutationGate)
  -> U59WorldRegistrationSource(shared registry)
       -> RegisterGenericPrefab(U59GenericPrefabNativeAdapter)
       -> RegisterElementResource(U59ElementResourceNativeAdapter)
       -> U59NativeEventMaterializationPort(shared registry)
       -> RegisterIncubation(U59 native-event port)
  -> U59ToolsRegistrationSource(shared registry)
       -> RegisterBuilding(U59BuildingNativeAdapter)
       -> BuildingCommandExecutor(registry-owned BuildingMaterializer)
```

`NativeSpawnCommit.GenericPrefab/ElementResource` 现在只经由 registry 的 family route 进入
materializer；未知 kind、缺失 route、重复 family 或类型不匹配都抛出 `InvalidOperationException`。
`EntityLifecycleCommand` 的 opaque payload、Minion adapter、完整 creature method surface、
snapshot native rebind 和 destruction coordinator 仍未接通，不能用现有 incubation route 推断已经
完成。独立 `entity-materializer-registry-contract-red` CLI 已验证 owner、四个 typed route、native
ingress、shared runtime wiring、duplicate/unsupported fail-closed 和 Release source boundary；它是
source contract，不是 native game-load 或双机同步证明。

本批一次性离线验证结果：mod Debug/Release build 均 exit `0`（保留既有 reference-conflict warnings，
Debug 另有既有 `DebugConsole.scrollPos` warning）；Headless Debug/Release build 均 exit `0`、`0 warning /
0 error`；新 route 与相邻 world/entity、generation provider、U59 producer、tick、journal、snapshot/tail、
authority、generation assembly 共 12 个精确 CLI 均 exit `0`；完整 Headless 为 `97/110 passed`，13 个
失败属于既有退休/旧契约，未由本批修改；Release fixture `10/10`、AgentBridge isolation `7/7`、Workshop
transaction `8/8`。直接 Release DLL Cecil audit 仍 exit `134`，因为本地 resolver 缺少外部
`Assembly-CSharp-firstpass`，所以没有把 binary/Release UI 标成 GO。

本节完成后，设计状态仍为 `PARTIAL / NO-GO`。generation provider blocker、socket delivery/apply
ACK、双机 LAN、重连追赶、完整存档、Steam、Release UI、Workshop、candidate freeze 和两端 hash
parity 仍是独立门禁。

#### 17.9 D21 类设计冻结：EntityLifecycleCommand 的 typed data plane

D21 把 `EntityLifecycleCommand` 从“只有 opaque payload 的类型”推进到一条可冻结的 typed
execution seam。协议只编码命令元数据和 descriptor bytes，不扫描类型、不从 payload 推断 family：

```text
EntityLifecycleCommand
  -> EntityLifecycleCommandCodec (schema 1, max 65536, strict trailing-byte rejection)
  -> EntityLifecycleExecutionCatalog
       -> SyncRegistryBuilder.Add
            CommandKind.EntityLifecycle / CommandScope.Entity
            HostOnly / entity.lifecycle.command.v1
       -> EntityLifecycleTargetResolver
            exact target + lifecycle identity + native handle
       -> NativeMutationCommandExecutor
       -> EntityMaterializerRegistry.Execute
            Create -> typed family materializer
            ApplyState -> explicit materializer seam
            other operation -> terminal unsupported
```

`EntityLifecycleCommandCodec` 的固定字段顺序为 schema、operation、net id、revision、family、
prefab hash、world id、descriptor length 和 exact descriptor bytes。operation、family、identity
constructor、descriptor length、payload size、trailing bytes 任何一项失败都拒绝解码；codec 不包含
Unity、Harmony、transport 或 DebugTools 依赖。

`EntityLifecycleTargetResolver` 只接受 `CommandScope.Entity`，因为 `CommandKind.EntityLifecycle`
在 frozen `SyncRegistry` 中只有一项；building 的既有 `BuildCommit` 仍使用独立
`CommandScope.Building` registration。生命周期命令若带 building family，必须以 entity target 精确
表达同一个 net id/revision/world/prefab binding；scope、revision、identity lookup、tombstone 或
native handle 任一不一致都 fail-closed。`Minion` 没有 native adapter，继续拒绝。

construction root 仍只创建一个 `EntityMaterializerRegistry`。D21 在所有 U59 family route 注册完成
后，由 `EntityLifecycleExecutionCatalog` 调用 registry-owned lifecycle materializer registration：
GenericPrefab、ElementResource、Building 的 `Create` descriptor 有显式 binary decoder；Creature
incubation、Minion、通用 state apply、BindExisting 和 Tombstone 没有完整 native seam，保持 terminal
unsupported。现有 `Register(IEntityMaterializer)` 的显式扩展语义保留，typed native route 注册不会
偷偷覆盖外部 family materializer。

这个边界让 `ClientCommandExecutor` 可以消费同一个 frozen registration fingerprint，但它没有把
native save/rebind、所有 creature/minion method、完整 command/tick lockstep 或 reconnect restore
伪装成已完成。D21 的下一步仍然是显式 admission mode、唯一 client restore plan 和真实 native
caller；不能从这条 registration 线推断 host/client 两端 hash parity。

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
Integration root / P13 reconnect admission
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
canonical generation、snapshot identity 和 registry fingerprints。连接身份只由 P13 admission/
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

`IClientAppliedCheckpointStore` 是 typed boundary，不规定使用文件、游戏存档或 SQLite；下一批只
把它用于“当前 native world 仍在内存中的 session/reconnect checkpoint”。生产实现必须提供以下
语义：

```csharp
ClientCheckpointReadResult Read(ClientAppliedCheckpointIdentity identity);
ClientCheckpointCommitResult Commit(
    long expectedRevision,
    ClientAppliedCheckpoint checkpoint);
void Clear(ClientAppliedCheckpointIdentity identity);
```

实现必须使用 staging、完整 bytes 校验、可恢复备份和原子替换。写入顺序为：

```text
encode exact checkpoint
  -> write staging bytes
  -> flush + verify digest/identity/revision
  -> atomically replace current
  -> retain previous recoverable backup until next commit is durable
```

读取时只能接受 current 或通过同一 checksum 验证的 recoverable backup；current/trial/backup 都
损坏或 identity 不匹配时 terminal。不得“选一个能读的旧文件”继续，不得通过日志猜测最后成功
tick，不得把 `Read` 缺失当作初始空 receipt。store 不持有网络发送职责，也不发送 ACK；它只提供
一个 durable session-checkpoint commit result。这个 result 不能被解释为 native simulation 已
落盘。

真正的 cold-start/restart 持久化必须由 `IClientCanonicalRecoveryArtifactStore` 完成。它只能接收
已经由 canonical cut/native save/deterministic state capture 产生的
`ClientCanonicalRecoveryArtifact`，并对同一 manifest、native save digest、deterministic state
digests、prefix anchor 和 pending tail 做原子发布。`ClientAppliedCheckpointStore` 与 recovery
artifact store 不得共用一个“最后 receipt”字段，也不能以 checkpoint store 的成功替代
`P13SealedArtifactLifecycle` 的 publish proof。当前代码只证明 host/persistent-root 有
`ICanonicalSnapshotCaptureSource` 方向，尚未证明 client recovery artifact 的 production caller。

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
  -> PrepareReady only from final P13TailReplayCheckpoint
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

### 18.12 D19 实现与验证记录（2026-08-01）

D19 已完成一批 session/rebind checkpoint 源码迁移，但只完成了本节设计中
明确允许的 native world 仍在内存时的边界，未完成 cold-start/restart artifact。
实际接入的 production owner graph 为：

```text
ClientSessionRuntimeFactory
  -> one ClientSessionStateGate
  -> JournalReceiveCursor / AuthorityFrameReceiver
  -> ClientJournalCheckpointSource
  -> SimulationApplyCursor
  -> ClientAppliedCheckpointCoordinator
  -> ClientSimulatorEngine / ClientCommandPlane / ClientTailReplayer
```

实际 apply 线性化顺序已经落在
`ClientAppliedCheckpointCoordinator.ApplyMatchedTick`：

```text
PrepareCandidate
  -> CaptureAfter(exact canonical envelope bytes)
  -> IClientAppliedCheckpointStore.Commit
  -> CommitCandidate
  -> PendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

store 异常、拒绝、空结果或不完全相等的 `AlreadyCommitted` 都以
`CheckpointPersistenceFailed` freeze；不会在 durable commit 前推进 receipt、pending
ledger 或 command buffer。`AuthorityFrameReceiver`、receive plane、apply、restore 和 tail
replay 现在共享同一个 `ClientSessionStateGate`，不再各自拥有 receive/apply 线性化锁。

本批新增或接线的主要 production 文件为：

- `Multiplayer/Common/Persistence/ClientAppliedCheckpoint.cs`；
- `Client/Syncing/ClientSessionStateGate.cs`、`ClientJournalCheckpointSource.cs`、
  `ClientAppliedCheckpointCoordinator.cs`、`SimulationApplyCursor.cs`、
  `JournalReceiveCursor.cs`、`AuthorityFrameReceiver.cs`、`ClientSimulatorEngine.cs`；
- `Client/ClientCommandPlane.cs`、`ClientSessionFactory.cs`、`ClientSessionSlot.cs`；
- `Client/Joining/ClientTailReplayer.cs`；
- `Integration/Transport/ProductionP13SessionFactory.cs`。

这批仍保留两个明确边界，不能写成已完成：

1. `ClientSimulationStart` 和 `AuthenticatedClientSessionProjection` 仍以
   `InitialReceipt`、`InitialJournalCommitment`、`TailReplayTarget` 三个 admission 输入
   传递；它们尚未整体收敛为一个 `InitialCheckpoint` value object，因此 18.8 的最终输入
   形状仍是下一批迁移项。
2. `IClientAppliedCheckpointStore` 已成为必填 typed injection，并由 P13 root 透传，
   但本批没有伪造 concrete/no-op store；staging、checksum、可恢复 backup、原子替换的
   durable writer 仍未被 `ProductionPersistentRootComposition` 构造。故本批不能声称
   “client checkpoint 已 durable 落盘”，只能声称 apply 前沿已经以明确 store contract
   和 fail-closed 顺序隔离出来。

独立 `client-applied-checkpoint-contract-red`、相邻 tick/journal/snapshot-tail/authority/
generation/entity contracts 均通过；mod Debug/Release 与 Headless Debug/Release 编译通过。
Release fixture、AgentBridge isolation、Workshop transaction contract 通过。默认 Headless
全套仍有退休文件、旧 catalog、旧 immigrant 和 root-resolver 失败；直接 Release DLL Cecil
audit 因缺少外部 `Assembly-CSharp-firstpass` resolver 未验证。没有双机 LAN、真实 reconnect
追赶、完整存档、两端 hash parity、Steam、Release UI、Workshop stage 或 candidate freeze
证据。当前状态保持 `PARTIAL / NO-GO`。

分层验证证据：
`.omo/evidence/client-applied-checkpoint-d19-layered-validation-20260801.md`；生产静态证据：
`.omo/evidence/client-applied-checkpoint-d19-20260801/static-validation.md`。

### 18.13 D20 类边界冻结：单一 session 输入与 durable store（2026-08-01）

D20 只收敛已经由真实调用链证明的两个源码断点，不把孤立 API 当成重连完成：

```text
P13 admission
  -> AuthenticatedClientSessionProjection
  -> ClientSimulationStart
       InitialCheckpoint = applied receipt + initial receive commitment
       TailReplayTarget  = admission 的独立 transient stop frontier
  -> ClientSessionRuntimeFactory
       one gate / one receiver / one cursor / one executor / one coordinator
```

`TailReplayTarget` 不能塞入 durable checkpoint。它属于本次 admission 的 immutable replay
边界；checkpoint 只保存当前 applied frontier、当前 received frontier 和两者之间的 exact
canonical envelope bytes。Fresh admission 的 `InitialCheckpoint` 是 revision `0`、空 tail，
由同一个 projection owner 根据 snapshot manifest、logical peer、generation、registry
fingerprints 和 snapshot prefix 一次构造。factory 不再从三份独立 getter 重新拼 checkpoint。

D20 的 Common persistence codec 只负责编码/解码结构化值和 exact bytes，不能引用 Client decoder、
Unity、Harmony 或 transport。production store 负责：

```text
encode -> unique staging -> Flush(true) -> decode/digest/identity/revision verify
       -> current/previous recoverable atomic replacement
```

`Read` 只接受 identity、generation、revision、完整 bytes digest 全部一致的 current 或 previous；
`Commit` 使用 expected-revision CAS；`AlreadyCommitted` 只有 exact checkpoint 才可继续；
`Clear(identity)` 的 generation 由 identity 自身绑定，不能清理另一代。此 store 只覆盖 native
world 仍在内存时的 session/rebind checkpoint，不替代 `ClientCanonicalRecoveryArtifactStore`
或 `P13SealedArtifactLifecycle` 的 cold-start/native save artifact。

静态审计已经确认当前真实 production 调用链仍没有 `IClientAppliedCheckpointStore.Read` 或
`ClientAppliedCheckpointCoordinator.Restore` caller，P13 admission wire 也没有 Fresh/Reconnect
mode；当前 reconnect 仍无条件走 native snapshot load。因此 D20 实现即使完成 codec/store 和
单一输入，也只能把这些边界实现为可注入、可审计的 typed owner，不能宣称 live reconnect、
完整存档、进程重启恢复或 deterministic native snapshot parity 已完成。下一批若要闭合重连，
必须新增显式 admission mode、唯一 root restore plan、live-native 与 cold-start 分流，并让
同一个 store 的 `Read` 在该边界发生；不得用 lease revision、日志或缺失值猜模式。

D20 的验收顺序固定为：

1. 编译 production Debug/Release 与 Headless Debug/Release；
2. `client-checkpoint-store-contract-red` 精确契约；
3. 相邻 tick/journal/snapshot-tail/authority contract；
4. 默认 Headless 离线全套，逐条记录既有失败；
5. Release fixture、Release source/binary marker、AgentBridge isolation、Workshop
   transaction；
6. 只有在 root caller、真实双机 LAN/reconnect、完整存档、两端 hash、Steam、Release UI 和
   Workshop stage 全部取得证据后，才允许把状态从 `PARTIAL / NO-GO` 改为 GO。

### 18.14 D20 实现与分层验证记录（2026-08-01）

D20 已把单一 session 输入和 production-safe checkpoint store 写入源码，但没有伪造尚不存在
的 reconnect caller。当前实现链为：

```text
P13AuthenticatedClientSessionProjectionMaterializer
  -> ClientAppliedCheckpoint (fresh revision 0, exact empty tail)
  -> AuthenticatedClientSessionProjection.InitialCheckpoint
  -> ClientSimulationStart.InitialCheckpoint + TailReplayTarget
  -> ClientSessionRuntimeFactory
       -> ClientCheckpointRestoreValidator
       -> SimulationApplyCursor / JournalReceiveCursor
       -> ClientAppliedCheckpointCoordinator

ClientAppliedCheckpointCodec
  -> strict binary body + protocol/schema + field digests + trailing SHA-256
ProductionClientAppliedCheckpointStore
  -> expected-revision CAS
  -> staging Flush(true) + decode/exact verification
  -> current/previous atomic replacement and fail-closed reads
```

实际修改的 production owner 为：

- `Client/ClientSessionFactory.cs`：删除 `InitialReceipt`/`InitialJournalCommitment` split，改为
  `InitialCheckpoint` 与独立 `TailReplayTarget`；factory 从 checkpoint 初始化 apply/receive
  cursor，并调用 validator。
- `Client/Session/AuthenticatedClientSessionProjection.cs`：只保留 `InitialCheckpoint` 与
  target；fresh snapshot 校验要求 checkpoint 与 snapshot cut exact 相等。
- `Client/Joining/ClientCheckpointRestoreValidator.cs`：集中校验 generation、snapshot id、
  proposal/execution registry fingerprints、snapshot commitment、peer/receipt/frontier 和
  target extension。
- `Common/Persistence/ClientAppliedCheckpointCodec.cs`：纯 Common/BCL 编解码，拒绝版本、长度、
  checksum、字段 digest、trailing bytes 错误。
- `Integration/Runtime/ProductionClientAppliedCheckpointStore.cs`：显式路径注入，current/
  previous/staging 分离，CAS、`Flush(true)`、重新 decode/exact 比对和 `File.Replace`；不引用
  DebugTools、AgentBridge、Unity static 或 Headless writer。
- `Integration/Transport/ProductionP13SessionFactory.cs` 与
  `Integration/Runtime/ProductionGenerationControlInputProviders.cs`：将唯一 checkpoint 输入
  沿真实 materializer/projection/control-input 调用链传递。

独立测试 agent 新增 `client-checkpoint-store-contract-red`，并迁移相邻 generation-publication、
snapshot-tail、session-owner、tick contract 的 stale split 断言；所有这些 route 串行通过。Headless
测试项目没有引用 production assembly，因此 codec/store route 是 source-backed contract，不能
解释为文件系统 runtime durability 证明。

D20 的硬边界没有改变：只读审计仍证明 `IClientAppliedCheckpointStore.Read` 和
`ClientAppliedCheckpointCoordinator.Restore` 没有 production caller；P13 wire 没有显式
Fresh/Reconnect mode；当前 reconnect 仍无条件走 `StartNativeLoad()`。因此本批可以声称
“单一 checkpoint 输入、typed validator、可注入 durable store contract/实现和静态 Release-safe
边界已落地”，不能声称 live reconnect、完整存档、进程重启恢复、native deterministic snapshot
parity、双机 LAN、Steam、Release UI 或 Workshop GO。

分层证据：

- mod Debug/Release build：0 errors；既有程序集版本冲突 warnings 保留。
- Headless Debug build：0 warnings、0 errors；
  `client-checkpoint-store-contract-red`、`client-applied-checkpoint-contract-red`、
  `generation-publication-input-contract-red`、`client-snapshot-tail-contract-red`、
  `client-session-owner-closure-contract-red`、`tick-contract-red` 串行通过。
- 默认 Headless 全套、直接 Release Cecil audit、真实 LAN/reconnect、完整存档、两端 hash、Steam、
Release UI、Workshop stage 和 candidate freeze 未在 D20 重新验证，状态仍为 `PARTIAL / NO-GO`。

### 18.15 D21 EntityLifecycleCommand 实现与分层验证记录（2026-08-01）

D21 完成了第 17.9 节冻结的实体生命周期 command/data-plane 迁移。生产调用链现在是：

```text
U59ProductionNativeRuntime
  -> one EntityMaterializerRegistry
  -> U59World/U59Tools native family routes
  -> EntityLifecycleExecutionCatalog
       -> frozen SyncRegistry registration
       -> EntityLifecycleCommandCodec
       -> exact EntityLifecycleTargetResolver
       -> NativeMutationCommandExecutor
       -> EntityMaterializerRegistry.Execute
```

本批 production 文件为：

- `Multiplayer/GameBridge/Entity/EntityLifecycleCommandCodec.cs`：schema 1 的有界 binary codec，
  固定字段顺序、enum/identity constructor 校验、最大 65536 bytes 和 trailing bytes 拒绝。
- `Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs`：typed target、resolver、
  executor、contract id、descriptor payload decoder 和 `SyncRegistration<EntityLifecycleCommand,
  EntityLifecycleTarget>`。
- `Multiplayer/GameBridge/Entity/EntityMaterializerRegistry.cs`：保持 native route 与显式
  `IEntityMaterializer` 扩展分离，在所有 route 完成后由 lifecycle catalog 注册 GenericPrefab、
  ElementResource、Building 的 registry-owned lifecycle materializer。
- `Multiplayer/GameBridge/U59/Composition/U59ProductionRegistrationSources.cs`：U59 tools source
  持有 lifecycle execution catalog，并在同一个 frozen builder 中先注册 lifecycle command 再注册
  tools executions。

`Create` 已经有 GenericPrefab、ElementResource、Building 的显式 descriptor/native materializer
路径；`ApplyState`、`BindExisting`、`Tombstone`、Creature incubation 的完整 lifecycle command
路径以及 Minion native adapter仍未存在，相关 operation 会 terminal fail-closed。现有
`BuildCommit` 继续拥有 `CommandScope.Building`；D21 的 `CommandKind.EntityLifecycle` 只有一条
`CommandScope.Entity` registration，building family 若通过该命令出现，必须使用 entity target
精确表达相同 identity，不能混用两个 scope。

独立测试 agent 新增 `ONI_Together.HeadlessTests/EntityLifecycleCommandContractTests.cs`，并在
`Program.cs` 添加 `entity-lifecycle-command-contract-red` route。该契约覆盖 codec schema/size/
trailing/enum 边界、frozen registration、exact identity/native handle、Minion 拒绝、registry-owned
executor 以及 Activator/reflection/default/no-op/fallback 禁止项。精确 route 通过：

```text
entity-lifecycle-command-contract-red                  PASS
entity-materializer-registry-contract-red              PASS
tick-contract-red                                       PASS
journal-contract-red                                    PASS
client-snapshot-tail-contract-red                       PASS
client-session-owner-closure-contract-red               PASS
client-applied-checkpoint-contract-red                  PASS
client-checkpoint-store-contract-red                    PASS
generation-publication-input-contract-red               PASS
authority-delivery-receipt-contract-red                 PASS
generation-assembly-contract-red                        PASS
generation-command-plane-transport-contract-red        PASS
generation-provider-closure-contract-red                PASS
u59-native-producer-runtime-ingress-contract-red         PASS
```

其中 `world-entity-execution-lifecycle-contract-red` 仍失败于既有 stale assertion：测试期待
`ClientSimulatorEngine` 直接调用 `_applyCursor.Advance(matched)`，当前 D19/D20 已经由
`_checkpointCoordinator.ApplyMatchedTick(matched)` 接管该边界；本批没有删除或放宽这个断言。

本批一次性分层验证结果：

- mod Debug/Release build：均 `0 error`；保留既有 assembly version conflict warnings，Debug 保留
  `DebugConsole.scrollPos` unused warning。
- Headless Debug/Release build：均 `0 warning / 0 error`。
- 默认 Headless 全套：`96/110 passed`。剩余失败来自缺失 Minion initializer、旧 immigrant
  RNG/reshuffle、deterministic/catalog/root-resolver、Debug UnitTest metadata、build-authority
  `CurrentContext` 旧断言，以及上面的 world/entity stale assertion；没有为本批降低断言。
- Release fixture：`10/10`；AgentBridge isolation：`7/7`；Workshop transaction：`8/8`。
- D21 production 文件 `git diff --check` 无输出；静态扫描未发现 AgentBridge、AgentControl、
  AgentJoin、DebugTools、System.Reflection、Activator、NoOp、Fallback 或 `.Invoke(`。

直接对最终 Release merged DLL 的 Cecil audit 仍受本地缺少外部
`Assembly-CSharp-firstpass` resolver 阻塞；没有真实双机 LAN、重连追赶、完整存档、两端 hash
parity、Steam、Release UI、Workshop stage 或 candidate freeze 证据。D21 状态保持
`PARTIAL / NO-GO`，没有 commit、push、部署或 Workshop 上传。

### 18.16 D22 类设计冻结：P13 Admission Mode 与 Client Restore Plan（源码迁移已落地）

这次已经按冻结设计迁移生产 C#。只读调用链确认 Fresh 与 Reconnect 在 host 入口处分开，
此前两条路径收敛成同一个无 mode 的 `P13ClientAdmission`，客户端最终都进入
`AuthenticatedClientSessionProjection.CreateStart` 和 `ClientSessionRuntime.StartNativeLoad()`。
当前源码已经把 admission mode、restore descriptor、checkpoint read/validation 和 cold/live
execution dispatch 接入这条调用链；live-native rebind 仍在没有真实 native port 时 fail closed。

当前真实链路是：

```text
TryStartHello / TryStartReconnect
  -> P13SessionAdmissionService.Admit / Reconnect
  -> CreateAdmission(material, authority, token)
  -> P13ClientAdmission (Mode + RestoreDescriptor)
  -> P13ClientAdmissionCodec
  -> P13ClientHandshakeDriver.TryAcceptAdmission
  -> P13AuthenticatedClientSessionProjectionMaterializer
  -> AuthenticatedClientSessionProjection.CreateStart
  -> ClientSessionRuntimeFactory.Create
  -> ClientSessionRuntime.StartNativeLoad
```

`CanonicalCutCoordinator.RestorePlan` 属于 host cut 恢复状态，描述 cut identity、frozen peers 和
capture request。客户端计划不能复用它。客户端计划必须绑定 peer、generation、snapshot manifest、
lease revision、credential lineage、checkpoint identity、tail target 和 native world 路径。

#### 18.16.1 Common/Session 的 wire 类

Common 只保存不可变协议值和编解码，不引用 Unity、Harmony、native handle 或 transport implementation。
当前 admission 协议固定为 `P13SessionControlProtocol.CurrentSchemaVersion = 3`；schema 2
不按兼容分支解码，双方 schema 不一致直接拒绝。

```text
P13AdmissionMode
  Fresh = 1
  Reconnect = 2

ClientRestoreSourceKind
  AdmissionSnapshot = 1
  AppliedCheckpointStore = 2

ClientRestoreExecutionKind
  ColdNativeSnapshot = 1
  LiveNativeRebind = 2

P13ClientRestoreDescriptor
  Mode
  SourceKind
  ExecutionKind
  ExpectedCheckpointIdentity
  TailReplayTarget
  ReconnectCredentialLineage (仅 Reconnect 有值)

P13ClientAdmission
  现有 peer / generation / lease / ready / snapshot / receipt / prefix / tail 字段
  + Mode
  + RestoreDescriptor
```

`P13ClientRestoreDescriptor` 是 admission 的 wire 语义，不能从 pending handshake 状态、旧 lease、
缺失文件或日志推断。构造器必须验证下列矩阵：

| Mode | SourceKind | ExecutionKind | 允许的状态 |
| --- | --- | --- | --- |
| Fresh | AdmissionSnapshot | ColdNativeSnapshot | 初次 admission；checkpoint revision 必须为 0，pending tail 必须为空，并且 receipt 必须精确等于 snapshot cut |
| Reconnect | AppliedCheckpointStore | LiveNativeRebind | 同一 generation 的 native world 仍可证明；从 durable checkpoint 初始化 apply frontier，不启动第二个 snapshot load |
| Reconnect | AdmissionSnapshot | ColdNativeSnapshot | 明确选择冷启动；checkpoint 必须重新与 admission snapshot cut 精确相等 |
| Fresh | AppliedCheckpointStore | 任意 | terminal 拒绝 |
| 任意 | AppliedCheckpointStore | ColdNativeSnapshot | terminal 拒绝；session checkpoint 不能充当 native snapshot |
| 任意 | AdmissionSnapshot | LiveNativeRebind | terminal 拒绝；缺少 live-native identity proof |

`P13ClientAdmission` 构造器要把 descriptor 的 peer、generation、lease revision、manifest fingerprint、
initial prefix 和 tail target 与既有字段逐项对齐。Reconnect lineage 只允许在 `Mode == Reconnect`
时出现，Fresh 带 lineage 直接拒绝。`P13ClientAdmissionCodec` 按固定字段顺序写入 mode、source、
execution、checkpoint identity、tail target 和 lineage；长度、enum、generation、digest、trailing
bytes 任一失败都 terminal。`P13SessionControlIngress` 和 host/client transport 不增加第二套 admission
消息。

#### 18.16.2 Host/Joining 的显式构造

`P13SessionAdmissionService` 仍保留 `Admit(P13ClientHello, ...)` 与 `Reconnect(P13ClientReconnect, ...)`
两个入口，区别进入 `CreateAdmission` 时必须显式传入 mode：

```text
Admit
  -> ValidateHello
  -> TryIssueInitial
  -> AttachInitial
  -> CreateAdmission(Fresh, ...)

Reconnect
  -> ValidateReconnectRequest
  -> ReserveReconnect
  -> TryIssueReconnect
  -> ReconnectReserved
  -> CreateAdmission(Reconnect, ...)
```

`CreateAdmission` 不读取旧 lease 来猜 mode，也不把 `ReconnectCredentialLineage` 从缺失值补出来。
Reconnect descriptor 的 lineage、replacement lease revision、applied receipt、tail accepted cursor
必须和 reservation 的 immutable material exact match；任何一个字段不同都拒绝并回滚 reservation。

`P13ClientHandshakeDriver` 需要增加 pending-state 与 admission-mode 的交叉校验：

```text
HelloPending     -> 只接受 Fresh
ReconnectPending -> 只接受 Reconnect
其他状态        -> Terminal
```

这个检查发生在 projection materializer 前。materializer、trusted host binding、promotion 任一失败
仍沿用现有 Terminal 语义。

#### 18.16.3 Client/Session 与 Client/Joining 的运行时类

wire descriptor 到达客户端后，由唯一的 plan factory 生成运行时 `ClientRestorePlan`。它不能复制
registry、executor、state-hash port 或 checkpoint store；这些 owner 继续由既有
`ClientSessionRuntimeFactory` 注入。

```text
ClientRestorePlan
  Admission
  AdmissionMode
  SourceKind
  ExecutionKind
  ExpectedCheckpointIdentity
  InitialCheckpoint (仅 FreshSnapshot 直接提供；Reconnect 从 store 读取)
  TailReplayTarget
  ReconnectCredentialLineage (仅 Reconnect)
  Snapshot (用于 epoch identity validation)

IClientRestorePlanFactory
  CreateFresh(admission, snapshot)
  CreateReconnect(admission, snapshot, nativeWorldProof)

ClientRestorePlanExecutor
  Read exact checkpoint when SourceKind == AppliedCheckpointStore
  Validate checkpoint identity / epoch / registry / receipt / tail
  Construct one ClientSessionRuntime for the selected execution path
  Continue tail replay and Ready proof through the same receiver/executor
```

`ClientRestorePlanExecutor` 的执行顺序是一个线性化事务：

```text
plan admission
  -> exact Read(identity)                 # 仅 durable checkpoint path
  -> ClientCheckpointRestoreValidator
  -> construct cursors/coordinator from the selected checkpoint
  -> native path proof
       ColdNativeSnapshot: BeginSnapshot once
       LiveNativeRebind: bind existing native world, never BeginSnapshot
  -> ClientTailReplayer.BeginReplay
  -> Ready proof
```

这里必须区分两个容易混淆的接口：

1. `ClientAppliedCheckpointCoordinator.Restore` 当前要求 live apply receipt 与 checkpoint receipt
   相等，它只适合在同一 native world 上恢复 exact pending journal tail。它不能把一个比当前
   `SimulationApplyCursor` 更靠后的 durable checkpoint 事后塞进 fresh runtime。
2. Reconnect 的 durable checkpoint 若已经推进到 snapshot cut 之后，必须在 runtime construction
   前成为 `SimulationApplyCursor`、`JournalReceiveCursor` 和 `ClientPendingJournalTail` 的初始值。
   `ClientSessionRuntimeFactory` 因此需要显式的 `CreateColdStart` 与 `CreateLiveRebind` 入口，
   或一个等价的 typed plan dispatch；不能调用现有 `Create` 后再用 `Restore` 伪造重连恢复。

`AuthenticatedClientSessionProjection` 也要按 plan 分叉验证：

- `CreateStart` 验证 snapshot cut 与 revision-0 empty-tail checkpoint exact match；
- `CreateReconnectRebindStart` 验证 native world proof、generation、registry fingerprint、lease
  lineage 和 persisted checkpoint，不要求 checkpoint 等于 snapshot cut；
- `CreateStart` 不再接收无法表达路径的三份独立 getter，最终只接收一个 `ClientRestorePlan`。

#### 18.16.4 Client/Syncing 的持久化与失败边界

`ClientSessionStateGate` 仍是 receive、apply、checkpoint read、restore、tail replay 的唯一线性化
边界。`ClientAppliedCheckpointCoordinator.ApplyMatchedTick` 的事务保持不变：

```text
PrepareCandidate
  -> CaptureAfter(exact envelope bytes)
  -> Store.Commit(expectedRevision, checkpoint)
  -> CommitCandidate
  -> PendingTickLedger.CommitMatch
  -> ScheduledCommandBuffer.RemoveCompleted
```

Reconnect path 新增的读恢复必须满足：

- `Read` 只接受 peer、generation、snapshot id、proposal/execution registry fingerprint、prefix
  commitment 和 bytes digest 全部 exact 的 current/previous 文件；
- store 读到的 revision 可以领先 admission snapshot cut，但必须通过 `ClientCheckpointRestoreValidator`
  和 native world proof；
- `Clear(identity)` 只在 generation rotation、reconnect terminal failure 或确认的 session close
  事务中执行；它不清除 `P13ClientSnapshotActivation.ClearExact` 所管理的 world-load router；
- 任意 read、decode、identity、native rebind、tail replay 或 Ready proof 失败都进入 terminal/freeze，
  不回退到 snapshot、旧命令文本或默认 state。

#### 18.16.5 Integration/Runtime 的 production root owner

当前 `ProductionClientAppliedCheckpointStore` 有完整 constructor 和 staging/atomic replacement
实现；本批已在唯一 root owner 中接入这个 caller：

```text
MultiplayerMod.OnLoad
  -> ProductionProcessTopology.CreateConfiguration
  -> ProductionPersistentRootComposition.PrepareOwners
       -> ProductionClientCheckpointStoreOwner
            -> one ProductionClientAppliedCheckpointStore
  -> ClientSessionPorts.CheckpointStore
  -> ProductionP13SessionFactory
  -> ClientSessionRuntimeFactory
```

`ProductionClientCheckpointStoreOwner` 的接口只有一个稳定的 `IClientAppliedCheckpointStore Store`
输出；它在 root lifetime 内持有 install-scoped path 和 Common codec，
以及 immutable identity policy。它不能创建 default/no-op store，不能从 session 名字拼路径，不能复用 host lease ledger，
不能把 checkpoint 文件当作 native save。

`ProductionGenerationRootComposition` 当前仍缺少 simulation factory、command-plane factory、genesis
executor、fresh-host origins、fresh-host control inputs、client-session start、client control inputs
以及 native layout provider。任何 blocker 未完成时，`ProductionProcessTopology.Install` 继续
terminal fail-closed。`IClientCanonicalRecoveryArtifactStore`、native save、deterministic snapshot
和完整存档另属 recovery-artifact owner；它们尚未有源码接口、constructor 或 caller，本设计不把
checkpoint store 改名代替。

#### 18.16.6 目录与文件所有权

实现时按 RWMT 的职责分层维持 owner：

```text
Multiplayer/Common/Session/
  P13AdmissionMode.cs / P13ClientRestoreDescriptor.cs
  P13SessionControlContracts.cs / P13SessionControlCodecs.cs

Multiplayer/Host/Joining/
  P13SessionAdmissionService.cs / P13SessionAdmissionContracts.cs

Multiplayer/Client/Session/
  AuthenticatedClientSessionProjection.cs / ClientRestorePlan.cs

Multiplayer/Client/Joining/
  ClientCheckpointRestoreValidator.cs / ClientRestorePlanExecutor.cs

Multiplayer/Client/Syncing/
  ClientAppliedCheckpointCoordinator.cs / ClientSessionStateGate.cs

Multiplayer/Integration/Transport/
  P13ClientHandshakeDriver.cs / ProductionP13SessionFactory.cs

Multiplayer/Integration/Runtime/
  ProductionClientCheckpointStoreOwner.cs / ProductionPersistentRootComposition.cs
```

`Common` 不依赖 `Client`、`Host`、Unity 或 native；`Host/Joining` 只负责 authority admission 和
lease reservation；`Client/Session` 只负责 authenticated projection 和 plan materialization；
`Client/Joining` 只负责 checkpoint/native proof 验证与恢复编排；`Integration/Runtime` 只负责 production
owner construction。任何跨层调用必须经过上述 typed seam，不能把逻辑重新堆进
`ReadyManager`、`ReliableSyncBacklog` 或一个新的聚合巨型文件。

#### 18.16.7 精确测试设计与 GO/NO-GO

源码实现前先冻结以下独立契约名和 ownership，测试 agent 与 production agent 分开：

| 契约 | 验证内容 | 证据边界 |
| --- | --- | --- |
| `p13-admission-mode-restore-plan-contract-red` | schema 3、mode/descriptor matrix、pending state 交叉校验、Fresh/Reconnect explicit construction | source-backed contract，不等于双机 handshake |
| `client-restore-plan-contract-red` | Read→Validate→construct cursor→native path→tail→Ready 顺序；禁止 fresh `Restore` 冒充 advanced checkpoint bootstrap | source-backed contract，不等于 native world proof |
| `client-checkpoint-root-owner-contract-red` | 唯一 concrete store owner、path injection、无 default/no-op、`ClientSessionPorts` 注入 | root composition contract，不等于文件系统重连 |
| `client-applied-checkpoint-contract-red` | codec、CAS、atomic replacement、identity/revision fail-closed | source-backed contract，仍需真实文件/runtime |

分层验收顺序保持：编译 → 精确契约 → 相邻顺序回归 → 默认 Headless 全套 → Release fixture/静态
隔离 → 小存档双机 → 完整存档 → Steam → Release UI → Workshop。未取得双机 LAN/reconnect、两端
state hash、完整存档、Steam、Release UI、Workshop 和唯一候选 hash 证据前，状态固定为
`PARTIAL / NO-GO`。

本节是 D22 的设计冻结与源码迁移记录。源码和离线证据已经确认：P13 wire schema 已升级到 3，
Fresh/Reconnect mode 已进入 admission 与 handshake，durable checkpoint read/validation 已由
`ClientRestorePlanExecutor` 和 `CreateReconnectRebindStart` 接入，production root 已构造唯一
`ProductionClientCheckpointStoreOwner` 并沿 `ClientSessionPorts` 注入。`ClientAppliedCheckpointCoordinator.Restore`
仍保持同一 live frontier 的 exact-receipt 语义，没有被用来冒充 advanced checkpoint bootstrap。

当前源码验证结果：production Debug/Release 均编译成功，Headless Debug/Release 编译和 D22
admission/restore 契约均通过；保留既有 reference-conflict warnings。默认 Headless 全套本轮实际执行
为 `97/111 passed`，剩余 14 项是既有/仓库级失败：已删除 Minion initializer 与 DeterministicSimulation
源文件契约、旧 immigrant RNG/reshuffle、world baseline root、实际 ONI catalog/status、Debug UnitTest
metadata、build-authority `CurrentContext` 和旧 world/entity lifecycle assertion。由于仓库没有真实 U59 native-world rebind port，
`Reconnect + AppliedCheckpointStore + LiveNativeRebind` 在 client runtime 与 materialization 边界终止，
不会启动第二次 snapshot load，也不会伪造成功。真实双机 LAN、重连追赶、两端 state hash、完整存档、
Steam、Release UI、Workshop 和唯一 candidate hash 仍未验证，整体状态固定为
`PARTIAL / NO-GO`。本批源码变化已使旧 candidate/hash 失效；未授权时不 commit、不 push、不部署、不上传 Workshop。

#### 18.16.8 本批源码落地清单

以下文件已按 Common/Host/Client/Integration ownership 落地：

```text
Multiplayer/Common/Session/P13AdmissionMode.cs
Multiplayer/Common/Session/P13ClientRestoreDescriptor.cs
Multiplayer/Common/Session/P13SessionControlContracts.cs
Multiplayer/Common/Session/P13SessionControlCodecs.cs
Multiplayer/Host/Joining/P13SessionAdmissionService.cs
Multiplayer/Integration/Transport/P13ClientHandshakeDriver.cs
Multiplayer/Integration/Transport/ProductionP13SessionFactory.cs
Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs
Multiplayer/Client/Session/ClientRestorePlan.cs
Multiplayer/Client/Joining/ClientCheckpointRestoreValidator.cs
Multiplayer/Client/Joining/ClientRestorePlanExecutor.cs
Multiplayer/Client/ClientSessionFactory.cs
Multiplayer/Integration/Runtime/ProductionClientCheckpointStoreOwner.cs
Multiplayer/Integration/Runtime/ProductionPersistentRootComposition.cs
Multiplayer/Integration/Runtime/ProductionGenerationOwnerBundle.cs
Multiplayer/Integration/Runtime/P13SessionMaterializationSources.cs
Multiplayer/Integration/Runtime/ProductionP13ClientSnapshotLoaderFactory.cs
```

测试入口是 `p13-admission-mode-restore-plan-contract-red`，并已接入默认 Headless 表；它验证
schema、descriptor matrix、pending mode cross-check、host explicit construction、Fresh revision-zero
checkpoint、executor ordering、runtime tail/Ready construction、Reconnect no-`StartNativeLoad` 和 root
唯一 store owner。这个测试是 source-backed contract，不等于 native world proof 或双机联机验收。

## 18.17 当前源码基线的类设计冻结（implementation contract）

本节是后续源码实现的唯一类设计入口。它以当前工作树中已经存在的真实类型和调用边界为
准，不把设计目标、source-backed contract 或构造器存在误写成 runtime 已闭合。任何新类都
必须先归入下表的一层和一个 owner；无法归属的类不得进入 production root。

### 18.17.1 分层、所有权和依赖方向

```text
Common
  Session / Syncing / Persistence
       ^                 ^
       | value-only      | codec/value-only
Host  |                 Client
  Authority / Joining   Session / Joining / Syncing
       ^                 ^
       | typed ports     | typed ports
GameBridge/U59 ----------+
  native observation, ABI, lifecycle/materialization
       ^
       |
Integration
  Bootstrap / Runtime / Transport
  唯一 process root、generation assembly、transport binding
```

依赖方向是单向的：`Common` 不依赖 `Host`、`Client`、Unity 或 U59；`Host` 和 `Client` 不直接
读取 Unity/native 私有字段；`GameBridge/U59` 只通过 value-only observation、typed ingress 和
native port 把游戏边界交给上层；`Integration` 负责构造和生命周期，但不在构造器中猜测缺失的
authority、generation、snapshot、tick 或 peer identity。

### 18.17.2 规范类矩阵

| 层 | 类/接口 | 唯一 owner | 输入 -> 输出 | 私有可变状态 | 必须拒绝 |
| --- | --- | --- | --- | --- | --- |
| Common/Syncing | `SyncRegistryBuilder` -> `SyncRegistry` | frozen production catalog | typed registration -> immutable registry/fingerprint | freeze bit、registrations（freeze 后只读） | 重复 registry/binding/fingerprint、空 catalog、freeze 后追加 |
| Common/Syncing | `SyncRegistration<TPayload,TTarget>` | `SyncRegistry` | bounded payload + `CommandExecutionContext` -> typed target/execution | 无 | kind/scope/target/codec 不匹配、未注册 executor |
| Common/Session | `WorldLoadLifecycleStateMachine` | 一个 host/client load owner | typed begin/attach/complete/fail -> capability | operation generation、phase、capability | stale generation、跨 role、非法 phase、重复 completion |
| Common/Persistence | `CanonicalSnapshotCodec`、`ClientAppliedCheckpointCodec` | 对应 persistence owner | immutable snapshot/checkpoint -> bytes/value | 无 | schema、identity、digest、trailing bytes、revision 不一致 |
| Host/Authority | `HostAuthorityCoordinator` | canonical generation | validated intent -> scheduled command、journal、cut/Ready transition | sequence、tick reservation、journal publication | 未授权 intent、无效 plan、append-after failure、重复 commit |
| Host/Joining | `P13SessionAdmissionService` | host generation session | hello/reconnect + trusted transport -> `P13ClientAdmission` | admission transaction 委托给 lease ledger | 非 P13、错误 mode、stale lease/receipt/lineage、未冻结 catalog |
| Host/Joining | `HostPeerAuthorityLeaseLedger` | host generation | attach/rebind/Ready/release -> immutable lease material | peer binding、credential lineage、tail/receipt、Ready proof | TOCTOU send、重复 lease、旧 binding、terminal lease 重用 |
| Client/Session | `AuthenticatedClientSessionProjection` | 一个 authenticated client session | verified admission + restore plan -> projection/session start | projection、invalidated generation | host/source/lease/generation 不一致、Fresh 带 reconnect lineage |
| Client/Joining | `ClientRestorePlan`、`ClientRestorePlanExecutor` | `ClientSessionRuntimeFactory` | admission + snapshot/checkpoint + native proof -> cold start/live-rebind dispatch | plan 只读；executor 是一次性执行边界 | Fresh 用 advanced checkpoint、Reconnect 伪造 cold load、缺 native rebind proof |
| Client/Syncing | `ClientSessionStateGate`、`ClientAppliedCheckpointCoordinator` | client runtime | receive/apply/checkpoint -> exact applied frontier | receive/apply cursor、pending tail、CAS revision | 越序 frame、receipt 不匹配、非原子 checkpoint、绕过 decoder |
| Client/Syncing | `ClientCommandExecutor`、`ClientSimulatorEngine` | client generation runtime | scheduled command + exact native plan -> local execution/hash/receipt | tick ledger、command window、simulation cursor | receive-time执行、无 plan tick、target unresolved、hash/frontier 漂移 |
| GameBridge/Entity | `LifecycleRegistry`、`EntityMaterializerRegistry` | 一个 `U59ProductionNativeRuntime` | lifecycle command/native spawn -> identity/native binding | allocator、lifecycle map、materializer routes | 重复 identity、无 native bind 直接执行、未知 family、destroy 后复用 |
| GameBridge/U59 | `U59HarmonyBootstrap`、`U59SimulationLoopAdapter` | process install | exact Harmony callback + plan -> tick lease/observation | callback permit、active lease、install state | duplicate patch、unarmed native call、nested lease、stale completion |
| GameBridge/U59 | `U59CanonicalSimulationStatePort` | native runtime | capture/restore exact ABI state -> immutable native state | U59 field handles、armed plan | ABI fingerprint mismatch、read-only seam、默认 `dt`/RNG |
| GameBridge/U59 | `U59NativeLayoutProductionSession`、`U59NativeLayoutProducerIngress` | process install layout owner | ordinary/batch/state producer observation -> sealed layout epoch | producer transaction、permits、epoch | 未注册 target、permit 次序错误、重复 stable key、sealed 后追加 |
| Integration/Runtime | `ProductionGenerationSimulationFactory` | `P13GenerationAssemblyCoordinator` | sealed fresh origin 或 verified client material -> simulation aggregate | tick bridge、random/native/deterministic state、driver | OnLoad/GameClock tick、default plan、跨 generation 复用、创建 control |
| Integration/Runtime | `ProductionP13SessionControlFactory` | `P13GenerationAssemblyCoordinator` | complete generation inputs + native step plans -> one P13 control | session lifecycle、activation、transport | partial install、非 coordinator caller、generation mismatch |
| Integration/Runtime | `P13GenerationAssemblyCoordinator` | `ProductionProcessTopology` | fresh Stage A/B 或 client one-stage -> published generation runtime | unpublished aggregate/runtime、promotion state | pre-J2 publish、driver recreation、partial publication、错误 teardown 顺序 |
| Integration/Runtime | `ProductionGenerationRootComposition` | `ProductionProcessTopology` | `ProductionGenerationRootEvidence` -> blocker result / atomic bind permission | immutable blocker result | 缺 provider 仍继续 root、第二 composition root、默认 provider |
| Integration/Runtime | `ProductionPersistentRootComposition` | `ProductionProcessTopology` | process owners + checkpoint owner -> persistent root | one checkpoint store、world dispatch gate、persistent ports | 无 concrete store、static lookup、把 checkpoint 当 native save |

类矩阵中的“唯一 owner”是 construction ownership，不是全局 service locator。类可以被多个
执行路径调用，但只能由列出的 owner 创建、绑定和释放。跨层调用必须经过表中列出的 typed
port；不得让 `ReadyManager`、`ReliableSyncBacklog`、旧 packet handler 或新的聚合巨型类重新
吸收这些责任。

### 18.17.3 唯一构造图

```mermaid
flowchart TD
  OnLoad["MultiplayerMod.OnLoad"] --> Topology["ProductionProcessTopology"]
  Topology --> Id["ProductionProcessIdentityGraph"]
  Topology --> NativeFactory["ProductionNativeRuntimeFactory"]
  NativeFactory --> Native["U59ProductionNativeRuntime"]
  Native --> Lifecycle["LifecycleRegistry + EntityMaterializerRegistry"]
  Native --> U59["U59HarmonyBootstrap + U59SimulationLoopAdapter"]
  U59 --> Layout["U59NativeLayoutProductionSession"]
  Topology --> Persistent["ProductionPersistentRootComposition"]
  Persistent --> Checkpoint["ProductionClientCheckpointStoreOwner"]
  Topology --> ProviderEvidence["ProductionGenerationRootEvidence"]
  ProviderEvidence --> Requirements["ProductionGenerationProviderRequirements"]
  Requirements --> Gate["Root blocker result"]
  Gate -->|all blockers satisfied| Assembly["P13GenerationAssemblyCoordinator"]
  Assembly --> Simulation["ProductionGenerationSimulationFactory"]
  Assembly --> Genesis["FreshHostGenesisBootstrapExecutor"]
  Assembly --> Control["ProductionP13SessionControlFactory"]
  Assembly --> CommandPlane["generation command-plane factory"]
  Assembly --> Publish["generation publication"]
```

`ProductionGenerationRootEvidence` 只是 root 已有事实的 immutable view，不负责构造 provider。
`ProductionGenerationProviderRequirements.All` 是 root blocker 的闭合集合；它当前包含 8 个
阻塞项（7 个无条件项和一个可由非空 `Protocol.NativeLayout` 满足的 native-layout 项）。
`ProductionGenerationAssemblyProviderIds.All` 仍然是完整的 11 个 provider id 集合，不能用
root blocker 数量替代完整 assembly closure。只有真实 provider owner 全部存在时，才允许构造
`ProductionGenerationAssemblyProviderBinding` 并把 coordinator/lifecycle bridge 绑定到
`ProductionGenerationSlots`。

### 18.17.4 Command -> tick -> entity 的运行时顺序

```text
U59/Harmony ingress
  -> bounded ClientIntent / NativeObservation
  -> HostAuthorityCoordinator.CommitProposal
  -> ONIScheduledCommand(command type, tick, scope, target, payload)
  -> AuthoritativeCommandJournal append + prefix commitment
  -> host TickStart / CanonicalNativeStepPlan
  -> client receive cursor + bounded decode
  -> SyncRegistry.Resolve + EntityLifecycleTargetResolver
  -> ClientCommandExecutor.Execute
  -> U59SimulationLoopAdapter executes the same plan
  -> state hash + completion receipt
  -> ClientAppliedCheckpointCoordinator CAS commit
```

命令 payload 只在 `SyncRegistry` 的 typed registration 中解码；实体 target 只在
`LifecycleRegistry` 已完成 native restore/bind 后解析。命令执行不创建 identity、不发送网络帧、
不修改 peer lease。peer lease、snapshot/tail 和 Ready proof 只在 Host/Joining 与 Client/Joining
的 typed session owner 中推进。这样可以把 RWMT 的 `ScheduledCommand`/tick 执行语义与 ONI 的
canonical journal、snapshot/tail、generation fence 放在同一个顺序模型中，而不是把 host snapshot
复制误称为 lockstep。

### 18.17.5 Fresh、Reconnect 和 persistence 的 class boundary

```text
Fresh:
  P13SessionAdmissionService.Admit
    -> P13Admission(Fresh, AdmissionSnapshot, ColdNativeSnapshot)
    -> ClientRestorePlanFactory.CreateFresh
    -> ClientSessionRuntimeFactory.Create
    -> ClientRestorePlanExecutor.Execute
    -> ClientSessionRuntimeFactory.CreateColdStart
    -> StartNativeLoad (exactly once)
    -> ClientTailReplayer
    -> Ready proof

Reconnect:
  P13SessionAdmissionService.Reconnect
    -> P13Admission(Reconnect, AppliedCheckpointStore, LiveNativeRebind)
    -> ClientRestorePlanFactory.CreateReconnect
    -> ClientSessionRuntimeFactory.Create
    -> ClientAppliedCheckpointStore.Read(exact identity)
    -> ClientRestorePlanExecutor.Execute
    -> ClientRestorePlanExecutor.ValidateForPlan
    -> native-world rebind proof
    -> ClientSessionRuntimeFactory.CreateLiveRebind
    -> ClientTailReplayer
    -> Ready proof
```

`ProductionClientCheckpointStoreOwner` 只拥有 client applied checkpoint 的 concrete store；它不
拥有 native save、canonical snapshot artifact、host peer lease 或完整存档。store 的 commit 必须
是 staging -> flush -> decode/re-encode validation -> atomic replace -> recoverable previous
backup；read 必须验证 peer、generation、snapshot、registry fingerprints、prefix commitment、
bytes digest、revision 和 tail commitment。当前仓库没有真实 U59 native-world rebind port，故
`Reconnect + AppliedCheckpointStore + LiveNativeRebind` 在 materialization 边界 terminal，不能
用第二次 `StartNativeLoad` 冒充成功。

### 18.17.6 当前源码 caller 事实与实现顺序

| 设计类 | 当前源码事实 | 下一步实现要求 |
| --- | --- | --- |
| `ProductionGenerationProviderRequirements` | 已有 immutable 8 项 blocker registry；唯一性和 root-blocker 闭合由静态初始化验证 | 保持 blocker registry；只在真实 provider owner 完成后解除 root gate |
| `ProductionGenerationRootComposition` | 已按 requirement registry 生成 unique blocker；operational assembly 存在时返回空 blocker | 不允许在此处创建 provider 或 fallback；最终只消费 root evidence |
| `ProductionGenerationAssemblyProviderBinding` | 可由完整 `ProductionGenerationAssemblyProviders` 构造 coordinator/lifecycle bridge | 必须由唯一 topology caller 传入完整 typed owners，失败不得 partial bind |
| `ProductionGenerationSimulationFactory` | 真实类型存在；fresh/client factory 内部可创建 generation simulation | 先补真实 tick/plan/random owner，再接入 root；不得用 default plan |
| `FreshHostGenesisBootstrapExecutor` | 真实执行 J0/J1/J2、artifact capture 和 seed | 只能消费 exact host-bootstrap completion 与 typed control slot |
| `ProductionP13SessionControlFactory` | 真实构造 P13 session control 所需 transport/handshake/activation | 只能由 assembly coordinator 在 generation facts 完整后调用 |
| `ProductionP13ClientSnapshotActivationFactory` | Fresh snapshot activation 具备 typed world-load fence；Reconnect live rebind 明确 terminal | 不得伪造 rebind；缺 native port 时保持 terminal |
| `ClientAppliedCheckpointStore` | contract、coordinator commit seam、concrete owner 和 client restore executor 的 Read caller 已存在；Reconnect 仍在无 native rebind port 时 terminal | 继续保持 concrete owner、CAS、staging/backup 和 exact read；不能复用 host lease/snapshot |
| `U59NativeLayoutProductionSession` | producer/session 类型存在，但真实 U59 registration ingress 尚未被证明接入 | 仅允许三类 closed target 通过 typed `Observe*` 进入 transaction |

实现顺序固定为：

1. 先完成真实 U59 native plan/layout witness 和 generation state owner；
2. 再构造 fresh genesis、control-input、client-start 的 typed provider bundle；
3. 用 `ProductionGenerationProviderComposer` 一次性闭合 11 个 provider；
4. 由 `P13GenerationAssemblyCoordinator` 完成 Fresh Stage A/B 和 client one-stage；
5. 再接 socket delivery/apply、reconnect tail 和真实 native-world rebind；
6. 最后才进行双机 LAN、完整存档、Steam、Release UI、Workshop 和 candidate freeze。

任何一步缺少真实游戏接口或 owner witness，都维持 `PARTIAL / NO-GO`，不增加兼容构造器、
default/no-op provider、reflection scan、日志猜测或旧文本命令。

### 18.17.7 本冻结文档的验收边界

本节只冻结类设计、ownership、依赖方向、状态和阻塞条件。它不宣称：

- `ProductionProcessTopology.Install` 已经能在真实 ONI 中发布一个 operational generation；
- 所有实体构造、方法、字段、delegate、RNG 和副作用已经进入统一 scheduled command/tick；
- client reconnect 已完成 native-world rebind、tail catch-up 或双端 hash parity；
- Release DLL、Workshop stage 或 candidate hash 已完成最终字节审计；
- LAN、Steam、完整存档、Release UI 或 Workshop 已取得 GO。

文档冻结后的源码实现必须以此节为接口清单；若真实代码无法满足某个 constructor 或调用边界，
应修改本节并重新审计全链路，不能在代码中加一个局部特例掩盖不一致。

### 18.17.8 本批源码迁移与证据状态

本批只闭合一个真实可达的边界：`logical peer`、`trusted transport sender`、lease binding 和
handshake Pending 状态必须在 admission reservation、admission publication、实际 carrier send
以及客户端同步回调之间保持同一不变量。实现落在：

- `P13SessionAdmissionService`：Fresh 与 Reconnect material 都拒绝 peer 与 binding sender 不一致；Reconnect 在 reserve 前还必须匹配旧 lease binding 和 credential lineage。
- `HostPeerAuthorityLeaseLedger`：Persisted attach、Reconnect reserve/commit 和 `HasExactBinding` 统一二次校验 peer↔sender、generation 严格递增和 lineage rotation。
- `NetworkP13HostSessionControlTransportPort`、`P13SessionControlIngress`：解码、carrier resolve、wire send 和 host promotion 前拒绝错 peer admission。
- `P13ClientHandshakeDriver`：先线性化为 `HelloPending`/`ReconnectPending`；只有 transport 仍保持对应 Pending 时，失败或异常才回滚为 `Unbound`，同步 admission 已安装时不覆盖其状态。

独立 Headless 契约位于 `ReadyClaimSendLinearizationContractTests`，覆盖 claim 验证顺序、
reserve 前的 lineage 检查、send-before-promotion、以及客户端 pending state 线性化。该批没有
解除 `ProductionGenerationRootComposition` 的 native plan/provider blocker，也没有把没有真实
U59 rebind witness 的路径伪装成成功。

本批证据：production Debug/Release build 均为 0 errors；Headless build 为 0 warnings/0 errors；
claim/send、authority receipt、admission/restore、generation transport 四个精确/相邻契约均 PASS；
该 claim/send 批次当时的完整离线 Headless 实际为 `98/112`，14 个失败属于现有删除后的旧 source/catalog/metadata/restore
契约缺口，未被本批弱化或隐藏。双机 LAN、完整存档、Steam、最终 Release DLL 字节、Workshop、
candidate hash 和真实 U59 native-world rebind 仍是 NO-GO 门禁。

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
  仍要求 durable checkpoint 和 native-world rebind proof。仓库没有真实 U59 rebind port 时，
  `CreateLiveRebind` 保持 terminal，不能回退到 `StartNativeLoad`。

独立 Headless 契约 `client-restore-execution-contract-red` 覆盖 factory delegation、single
checkpoint read、validation/cursor/dispatch 顺序、Fresh 矩阵、Reconnect terminal 和禁止递归。
该 route 的 Headless build 为 0 warnings/0 errors，CLI 为 PASS；这只证明源码契约，不证明真实
native-world rebind 或双机运行时验收。

本批没有解除 generation root 的 `IFreshGenesisNativeStepPlanSource` blocker，没有改变
Common/Host/Client/GameBridge/U59/Integration ownership，也没有生成候选、部署、commit、push 或
Workshop 包。源码变化使之前 candidate/hash 失效。

最终分层离线验证（同一源码批次，仓库根目录 `/Users/eric/OxygenNotIncludedMod/ONI_Together`）：

- production Debug：exit 0，0 errors，5 个既有 MSB3277/System.Net.Http 与 DebugConsole warnings；
- production Release：exit 0，0 errors，4 个既有 MSB3277 warnings；
- 实际 Release DLL audit：`release-audit` 返回 `success=true`、protocol `13`、5 个 P13 manifest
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

### 18.17.10 P13 client activation terminal/release 迁移批次（2026-08-01）

本批沿着真实生产 caller `ProductionP13SessionControl.TryActivateClient` 闭合 client activation
的 terminal 与 Release 边界。它不是新的 transport family，也不是对 native/provider 缺口的兼容层；
它只把已经构造的 typed client request、generation owner 和 activation slot 放进同一条一次性状态机。

源码 ownership 与调用顺序固定为：

```text
P13GenerationRuntime.TryActivateClient
  -> ProductionP13SessionControl.TryActivateClient
  -> P13NativeTransportActivationPort.TryActivateClient
  -> P13ClientSessionActivationSlot.TryArm
  -> P13SessionControlIngress.TryStartHello/TryStartReconnect
  -> P13ClientSessionActivationSlot.Advance
  -> carrier resolve
  -> typed Hello/Reconnect start
```

`P13ClientSessionActivationRequest` 只允许一个 external route：explicit native transport
configuration 加 `P13ClientHello` XOR `P13ClientReconnect`。`P13ClientSessionActivationSlot` 的状态
只有 `Unarmed -> HelloArmed|ReconnectArmed -> Starting -> Started`，或任意未完成路径进入
`Terminal`；重复 arm、无效 route、carrier lookup 异常、Hello/Reconnect start 异常和 start=false
均 terminalize。异常不会从 activation slot 逃逸为未清理的 `Starting`，并且
`IP13SessionControlIngress.TerminateClient` 通过 `_clientTerminationIssued` 最多发出一次。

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

本批未填补 `IFreshGenesisNativeStepPlanSource`、U59 native-world reconnect rebind、checkpoint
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
- Release DLL `release-audit`：exit 0、`success=true`、protocol 13，5 个 P13 manifest types 齐全，
  legacy packet、非 embedded resource、forbidden type/string/symbol 均为 0；`release-audit-fixture`
  为 `10/10 passed`；
- `git diff --check`：exit 0；本批 production 文件无 AgentBridge/DebugTools/Reflection/Fallback
  token。没有启动/重启游戏，没有部署、候选冻结、commit、push 或 Workshop 上传。

该结果只关闭本批的源码与离线契约门禁；双机 LAN、Reconnect native-world rebind、两端 hash、完整
存档、Steam、Release UI、Workshop stage 和唯一 candidate hash 仍未验证，状态保持 `PARTIAL / NO-GO`。

### 18.17.11 P13 client applied-checkpoint Release ownership 迁移批次（2026-08-01）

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
  U59 native-world rebind port，Reconnect materialization 仍在该边界 terminal fail-closed。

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

### 18.17.12 P13 U59 building lifecycle native ingress 迁移批次（2026-08-01）

本批把 U59 建筑生命周期的三个真实 native 调用点从旧的 `Patches/ToolPatches` 组织迁入
production `Multiplayer/GameBridge/U59`，并接入同一条“提案 -> 权威命令 -> typed executor”路径。
这不是给单个报错加 Prefix；三个动作必须共享 target、binding、causal sequence、execution permit
和 Release/source-boundary 不变量。旧 patch 根目录仍不属于 production compile graph，因此不会
通过保留旧入口来掩盖新旧两套语义并存。

#### 真实 caller 与类职责

提案入口的生产调用链冻结为：

```text
U59HarmonyTargetCatalog.Create
  -> U59ProductionIngressCatalog.BindTools
  -> U59SyncPatchRegistryFactory / HarmonySyncBridge
  -> U59HarmonyBootstrap.InstallPrepared
  -> PatchToolProposalIngress
  -> U59ToolProposalIngress Prefix
  -> U59WorldProposalTargetCapture
  -> NativeProposal
  -> ProposalRegistry / host planner
```

权威命令执行链冻结为：

```text
U59ToolExecutionCatalog
  -> U59ToolCommandPorts
  -> IHarmonyExecutionPermitIssuer.PermitExecution
  -> exact native method / Trigger
```

三个 ingress 的精确接口、proposal route 和 native seam 如下：

| 用户动作 | U59 exact target | proposal / commit route | typed capture 与执行 |
| --- | --- | --- | --- |
| queue deconstruction | `Deconstructable.QueueDeconstruction(bool)` | `BuildingLifecycleProposal` / `BuildingQueueDeconstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.QueueDeconstruction`；permit 内调用 `QueueDeconstruction(true)` |
| cancel deconstruction | `Deconstructable.CancelDeconstruction()` | `BuildingLifecycleProposal` / `BuildingCancelDeconstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.CancelDeconstruction`；permit 内调用 `CancelDeconstruction()` |
| cancel construction | `Constructable.OnCancel(object)` | `BuildingLifecycleProposal` / `BuildingCancelConstructionCommit` | `SyncTargetId` + `BuildingLifecycleAction.CancelConstruction`；permit 内调用 `gameObject.Trigger(2127324410)` |

`U59ToolProposalIngress` 只接受 catalog 已注册的三个 Prefix。`QueueDeconstruction` 的
`userTriggered == false` 是游戏内部调用，直接保留原生内部路径；只有用户触发路径构造提案。
三个 Prefix 都先通过 `ToolHarmonyIngressBindings.BuildingLifecycle(action)` 取得冻结 binding，
再由 `HarmonySyncBridge.Enter` 统一决定“提案并转入 host authority”或“在已授权执行 permit
内让原生调用继续”。它不创建旧 packet、不查字符串类型、不从日志推断 target，也不创建
default/no-op proposal route。

#### 跨 caller 的不变量

- **Exact native ingress**：catalog 同时冻结 declaring type、方法名、返回值和完整参数；
  `U59WorldProposalTargetCapture` 必须返回精确 `CommandScope.Building` 的 `SyncTargetId`，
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

这批没有把“有三个 Harmony Prefix”包装成完整 RWMT lockstep。U59 native producer/layout callback
仍由 `UnavailableNoSafeHarmonyCallback` 保持 terminal，generation root 的
`IFreshGenesisNativeStepPlanSource`/native layout closure 仍未 operational；snapshot/tail 的
语义执行、Reconnect native-world rebind、全量 tick command stream、RNG/state hash 也未因此批
自动成立。该批只证明建筑生命周期这一条真实可达 ingress/executor seam 已按类设计接入。

#### 本批代码与测试文件

- production：`Multiplayer/GameBridge/U59/Harmony/U59ToolProposalIngress.cs`、
  `Multiplayer/GameBridge/U59/Harmony/U59HarmonyBootstrap.cs`、
  `Multiplayer/GameBridge/U59/U59ToolCommandPorts.cs`；
- contract test：`ONI_Together.HeadlessTests/U59BuildingLifecycleIngressContractTests.cs`，
  通过 Roslyn AST 检查三种 Prefix 的签名、typed capture、三次 exact `PatchPrefix`、三种
  permit/native call、catalog route、binding route 和 source ownership；
- CLI route：`u59-building-lifecycle-ingress-contract-red`；
- `.codex_handoff.md` 记录本批 ownership、失败过的测试断言修正、验证命令和恢复入口。

#### 最终离线验证与剩余门禁

同一源码批次最后一次验证得到：

- production Debug build：exit 0，0 errors；保留既有 reference-conflict warnings；
- production Release build：exit 0，0 errors；保留既有 MSB3277 warnings；
- Headless Debug/Release build：均 exit 0，0 warnings，0 errors；
- 精确 `u59-building-lifecycle-ingress-contract-red`：PASS；相邻
  `client-checkpoint-release-contract-red`、`client-restore-execution-contract-red`、
  `p13-admission-mode-restore-plan-contract-red`、`ready-claim-send-linearization-contract-red`、
  `authority-delivery-receipt-contract-red`、`generation-command-plane-transport-contract-red`：
  全部 PASS；
- 默认 Headless 全套：`101/115 passed`，14 个既有失败，日志为
  `/tmp/oni_u59_full_headless_20260801_final.log`。失败集中在 retired source 路径、旧 immigrant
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
包和唯一 candidate hash 均未验收；U59 native producer/layout 与完整 deterministic command/tick
lockstep 仍是后续必须单独闭合的架构边界。

### 18.17.13 EntityLifecycleCommand 四态执行迁移批次（2026-08-01）

本批沿着已经存在的 U59 production registration caller，把 `EntityLifecycleCommand` 从只执行
`Create` 推进到四态协议中的三个可验证执行态：`Create`、`BindExisting` 和 `Tombstone`。
`ApplyState` 保留显式 terminal，因为当前 GenericPrefab、ElementResource 和 Building 都没有真实
native state-application seam。这里的状态是代码和离线契约的状态，不能推导出完整 RWMT
deterministic tick lockstep。

#### 真实构造链与文件边界

本批的唯一 production owner 链冻结为：

```text
U59ProductionNativeRuntime
  -> U59ProductionBoundary.NativeTargets
  -> U59DestructionNativeAdapter
  -> DestructionCoordinator
  -> U59ToolsRegistrationSource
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
| `U59ProductionNativeRuntime` | 唯一构造 `DestructionCoordinator`，使用 `U59DestructionNativeAdapter` 和共享 mutation gate | static/default/no-op destruction owner，或在 registration source 内重复构造 |
| `U59ToolsRegistrationSource` | 沿现有 production composition 注入同一个 destruction owner | 通过全局查找、隐式默认参数或独立生命周期 registry 连接 catalog |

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
  -> U59DestructionNativeAdapter.Destroy(existingTarget)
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
  `Allocated + RequiresNativeRestoreBinding`；U59 lifecycle patch 先绑定 exact native object，
  `BindExisting` 才能把状态推进回 `Bound`。
- **Tombstone 顺序**：命令执行不会直接写 `Tombstoned`；必须经过 native cleanup 和 lifecycle
  completion，原生失败时转入 poisoned generation。
- **唯一 owner**：`U59ProductionNativeRuntime` 是全生产图中唯一 `new DestructionCoordinator(...)`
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
- `Multiplayer/GameBridge/U59/Composition/U59ProductionNativeRuntime.cs`：唯一构造 destruction
  owner；
- `Multiplayer/GameBridge/U59/Composition/U59ProductionRegistrationSources.cs`：沿真实 caller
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
freeze 验收。真实 U59 native producer/layout callback、generation provider root 和完整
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

### 18.18 下一批源码前的类设计冻结：scheduled-command admission/execution frontier

本节冻结下一批源码需要遵守的类合同。范围是客户端 scheduled command 的接收、排队、tick
admission、执行和 applied frontier；它连接已有的 `ONIScheduledCommand`、authority journal 和
client checkpoint。文档先于源码落地，当前只确认类职责和调用方向，不宣称本节已经实现。

#### 18.18.1 已核对的真实 caller 链

当前生产路径已经有一条可追踪的 typed 链：

```text
P13GenerationAssemblyCoordinator
  -> ClientSessionRuntimeFactory.CreateColdStart
  -> ClientCommandPlane
  -> AuthorityFrameDecoder
  -> AuthorityFrameReceiver
  -> JournalReceiveCursor.Receive
  -> ScheduledCommandBuffer.Add
  -> ClientSimulatorEngine.AdmitControl
  -> ClientPendingTickLedger
  -> ClientSimulationLoop / U59SimulationLoopAdapter
  -> ClientSimulatorEngine.BeginTick
  -> ClientCommandExecutor.Execute
  -> SimulationApplyCursor / ClientAppliedCheckpointCoordinator
```

Host 的对应链是：

```text
U59 typed proposal ingress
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
| GameBridge/Simulation | `NativeMutationGate`、`ISessionRandomStatePort`、`U59SimulationLoopAdapter`、`StateHashCollector` | 把 exact native plan、deterministic random stream、native mutation 和 state hash 接到 typed seam | 通过日志或字符串猜测游戏方法 |
| Integration/Runtime | `ClientSessionRuntimeFactory`、`ProductionGenerationOwnerBundle`、`P13GenerationAssemblyCoordinator`、`ProductionPersistentRootComposition` | 只负责唯一构造、generation bind、release 和 port 注入 | default/no-op provider、service locator、第二个 random/store owner |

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
   同一对象和值；`U59SimulationLoopAdapter` 不得自行重建 plan、补 default `dt` 或从当前游戏时钟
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

这个 random scope 设计仍不能关闭 U59 原生代码是否消费该 stream 的问题。Harmony permit、native
target adapter 和 `U59SimulationLoopAdapter` 必须把 context 传到实际方法；只增加 `Create` 调用不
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

`U59HarmonyBootstrap.PatchSubTickCallbacks` 当前只要求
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
ONI_Together/Multiplayer/Integration/Transport/ProductionP13SessionFactory.cs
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
  `ProductionP13SessionFactory` 透传唯一 session random owner；没有新增第二个 random/store/runtime
  owner，也没有触碰 Reconnect native-world rebind、EntityLifecycle producer 或 U59 sub-tick callback。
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
sync graph、Unity/Harmony ingress、Reconnect、EntityLifecycle producer 或 U59 sub-tick callback。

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
  五个 P13 manifest type 全部存在，legacy packet、non-embedded resource、forbidden type/string/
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
  -> U59NativeObservationIngress.Capture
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
- generation provider assembly、Reconnect native-world rebind、U59 sub-tick producer 不在本批中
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
| GameBridge/U59 | `EntityMaterializerRegistry`、`U59NativeEventMaterializationPort` | ElementResource Create 经过已有 lifecycle materializer，并保留 observable-side-effect/poison 语义 | 用旧 `INativeSpawnMaterializationPort` 绕过 lifecycle registry |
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
ONI_Together/Multiplayer/GameBridge/U59/World/U59NativeEventMaterializationPort.cs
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
2107 `world.native-spawn.commit.v1` 登记为真实执行路由；`EntityMaterializerRegistry` 和 U59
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
| 真实 Release DLL audit | PASS，JSON `success:true`；protocol 13，5 个 P13 manifest type 齐全，legacy packet、non-embedded resource、forbidden type/string/symbol 均为空 | 使用显式 ONI Managed 目录；不等同于 Release UI 或 Workshop stage |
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
new P13GenerationDependencies(...)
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
| `SessionControlFactory` | `ProductionP13SessionControlFactory(preRoot.Generation.Termination, native transport factory)` | native transport factory 是明确的 LAN/Steam adapter；不得在 session factory 内隐式选择 transport；termination slot 只绑定一次。 |
| `CommandPlaneFactory` | `ProductionGenerationCommandPlaneFactory` | `ProductionGenerationCommandPlaneDependencies` 中的 codecs、execution/proposal registries、planners、authority runtime ports、host session、typed simulator、world activation、native capture planner、lifecycle projection 和 role loop 必须来自同一 owner graph。 |
| `Publication` | `ProductionP13GenerationPublicationPort(preRoot.Generation.Artifacts, preRoot.Generation.Transport, preRoot.Generation.LocalAuthority)` | publication reservation、artifact lifecycle、transport binding 和 local authority 使用同一 generation slot；不能复制 artifact 或 transport owner。 |
| `GenesisExecutor` | `FreshHostGenesisBootstrapExecutor` | executor 只绑定 typed `FreshHostGenesisExecutionPorts`；artifact capture、snapshot transfer、entropy、control slot 和 tick transaction 必须是同一 fresh-host owner graph。 |
| `NativeLayout` | `preRoot.Protocol.NativeLayout` | 只能接受 `ICanonicalNativeLayoutPort` 的真实 native provider；缺失时保持 typed blocker。不能从 serializer、default layout 或测试 manifest 猜测。 |
| `FreshHostOrigins` | `FreshHostGenesisOriginSource`，底层为 `P13FreshHostGenesisOriginFactsSource` | origin facts 只能来自真实 world-load completion、build/catalog identity、cut tick、J0 commitment 和 pre-cut hash；不能由 generation number 或 local clock 生成。 |
| `FreshHostRandomFacts` | `BootstrapWorldLifecycleEventSink` 的 `IFreshHostWorldRandomFactSource` | 必须通过 exact `NativeWorldLoadCompletion` claim/commit；claim 失败、重复或 stale operation 直接拒绝。 |
| `FreshHostControlInputs` | `P13FreshHostControlInputsFactory(P13GenerationDependencies)` | `P13GenerationDependencies` 必须先由 root-owned host/client/boundary ports 组装；不允许传半成品或复用旧 generation。 |
| `ClientSessionPreload` | `P13ClientSessionStartSource` | preload 只能消费已认证的 P13 snapshot transfer；admission mode、manifest、registry fingerprints 和 restore descriptor 必须相等。 |
| `ClientControlInputs` | `P13ClientControlInputsSource(P13GenerationDependencies)` | client catalogs、session ports、capacities、wire ingress 和 termination port 必须与 preload/activation 属于同一 generation。 |
| `ClientActivation` | `ProductionP13ClientSnapshotActivationFactory` | activation 只消费 verified snapshot material、simulation aggregate、native runtime、lifecycle/execution/proposal registries 和 world-load completion router；不能在 activation 内重新创建 checkpoint store 或 random。 |

下面这些类型不能充当 provider owner：`ProductionGenerationRootEvidence`、
`P13SealedCanonicalArtifact`、`HostAuthoritySeed`、`ClientSessionStart` 的临时局部变量、旧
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
`ProductionSessionLifecycleBridge -> P13GenerationAssemblyCoordinator -> loop/publication/session-factory/
simulation release` 的 exact 顺序执行。

Release 面只允许进入 `Multiplayer/Common`、`Multiplayer/Client`、`Multiplayer/Host`、
`Multiplayer/GameBridge`、`Multiplayer/Integration` 和明确的 LAN/Steam transport adapter。provider
composition 不得引用 `DebugTools`、AgentBridge、旧 `Networking` packet authority 或 Headless-only
路径。Workshop 包、Release DLL、调试字符串和 metadata 必须由冻结候选的独立 artifact audit 复核，
provider static contract 不能替代这个门禁。

### 18.22.5 当前不可实现项与下一批 GO/NO-GO

当前还缺少可以直接编写而不猜测的事实：

1. `P13GenerationDependencies` 的 host issuer、snapshot transfer verifier、client catalogs/ports、
   wire ingress 和 dispatch termination 的唯一生产 owner 仍没有构造调用方。
2. `ProductionAuthorityRuntimePorts` 需要 connection/carrier/sender/issuer 的 exact shared owner；
   这些对象目前由 generation session control 的运行期网络目录产生，不能提前用另一套目录替代。
3. `IFreshGenesisNativeStepPlanSource` 没有真实 production implementation。native runtime 的
   `NativeStepPlans` 只提供 arm/apply port，不证明 fresh genesis 的 schema/delta-time plan 来源。
4. `FreshHostGenesisBootstrapExecutionPorts` 所需的 tick transaction、control slot、artifact、transfer
   identity 和 entropy owner 尚未形成同一 root graph。
5. `ProductionP13ClientSnapshotActivationFactory` 的 checkpoint store 与 restore/rebind owner 必须和
   persistent root 的 store owner 对齐，不能在 activation 内临时 new。

所以本节的状态是：

- **设计 GO**：provider ID、owner 唯一性、目录、root 顺序、持久化和 Release 边界已经冻结。
- **源码 GO 条件**：只能在上述五类真实 owner 都有唯一 caller 后，实现一个完整 provider assembly；
  该 assembly 必须一次构造 12 个 owner、一次调用 composer，并通过精确和相邻契约。
- **当前源码 NO-GO**：全仓没有 `new ProductionGenerationProviderInputs(...)`、
  `new P13GenerationDependencies(...)` 或 `new ProductionGenerationProviderComposer(...)` 的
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
`ProductionGenerationProviderInputs`、`P13GenerationDependencies` 或
`ProductionGenerationProviderComposer` 的真实 caller；因此新 seam 在真实 root 创建时仍然
fail-closed。未补齐的 blocker 仍是 simulation factory、command-plane factory、fresh-genesis
executor、fresh-host origins/control inputs、client session start/control inputs，以及 reconnect 的
native-world rebind port。不能把 provider closure contract 的 PASS 写成 RWMT deterministic
command/tick lockstep 已完成。

本批集中离线证据：

| Gate | 结果 |
| --- | --- |
| Headless Debug build | PASS，0 warning、0 error |
| 精确/相邻 provider、P13、U59、generation closure contracts | 全部 PASS；integration contract 明确输出 `BLOCKED: typed root blocker remains fail-closed` |
| P14 filter | PASS，4/4 |
| 默认 Headless | `103/116 passed`；13 个失败仍来自工作树已有的删除源路径、旧 immigrant RNG/reshuffle/Harmony 断言、world baseline/source-token、actual catalog/status/Debug UnitTest metadata 和 `CurrentContext`，不是本批通过删断言隐藏 |
| Headless Release build | PASS，0 warning、0 error |
| production Release build | PASS，0 error，4 个既有 MSB3277 framework reference-conflict warnings；构建目标按仓库现有规则复制了 dev 目录产物，没有冻结候选或 Workshop 发布 |
| Release audit fixture | PASS，13/13，覆盖 P13 manifest、legacy packet、DebugTools 类型/成员/字符串/资源和 marker 重复拒绝 |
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

## 18.24 U59 native observation ingress wiring：目录、注册表、命令执行与实体生命周期边界（2026-08-01）

本批选择了一个能闭合的源码迁移边界：native target catalog 已有精确 ABI，host observation capture、
host planner、`EntityLifecycleCommand.Create`、客户端 materializer 与 lifecycle registry 也已存在；
唯一缺口是 `U59HarmonyBootstrap` 的两个安装函数仍然是 `NotSupportedException`。因此本批没有实现
尚无安全 Harmony callback 证明的 sub-tick producer 家族，也没有伪造 generation provider owner。

### 18.24.1 生产目录迁移

旧的 `Patches/GamePatches` 不属于 P13 production compile root（`ProductionSourceBoundary.props` 明确排除
整个 `Patches/`）。若只在 bootstrap 中引用旧 namespace，Headless source contract 会通过，但 production
Release 会在 `CS0234 ONI_Together.Patches` 失败。这暴露了一个真实边界不变量：**已选中的 native ingress
bridge 必须和 bootstrap、catalog、capture 一起位于 `Multiplayer/GameBridge` production graph，不能
依赖 retired P12 patch 目录。**

本批新增：

- `Multiplayer/GameBridge/U59/Harmony/U59NativeSpawnOrePatches.cs`
  - 从 exact `substance.spawn-resource` ABI 出发，保留 42 次调用、20 个 discarded-result callsite、
    20 个目标方法的 catalog-drift 审计；transpiler 只替换“结果被 `Pop` 丢弃”的调用，不能替换有返回值
    语义的调用。
  - host-live 路径只创建 `NativeSpawnCaptureParameters` 和 `HostNativeObservationCapture`；
    command-execution/no-session 路径继续调用原生 `Substance.SpawnResource`。
- `Multiplayer/GameBridge/U59/Harmony/U59IncubationIngressPatches.cs`
  - `StateMachine.Instance.GoTo` 只捕获精确 hatching transition；`IncubationMonitor.SpawnBaby` 同时
    保留 host observation prefix 和 exact SaveLoader unregister chain transpiler。
  - creature prefab identity 使用生产侧 `PrefabID().GetHashCode()`，不再引用 retired `Networking`
    entity registry。
- `Multiplayer/GameBridge/U59/Harmony/U59HarmonyBootstrap.cs`
  - `PatchNativeSpawnOreCallsites` 通过 catalog 获取 `substance.spawn-resource`，调用 callsite audit，
    对返回目标安装 production bridge transpiler。
  - `PatchIncubationIngress` 通过 catalog 获取 `world.incubation.go-to` 与
    `world.incubation.spawn-baby`，安装 exact prefix/transpiler。
  - `RequireCurrentIngressBridge` 与 `PatchSubTickCallbacks` 仍保留
    `RequireNativeProducerIngressAvailable()` 的 typed fail-closed guard；本批没有降低 producer blocker。

### 18.24.2 端到端不变量

```text
U59HarmonyTargetCatalog exact ABI
  -> U59HarmonyBootstrap Harmony patch
  -> U59NativeObservationIngress
  -> HostNativeObservationCapture
  -> HostNativeCommandPlanner
  -> EntityLifecycleCommand.Create
  -> EntityLifecycleExecutionCatalog / client materializer
  -> LifecycleRegistry bind / tombstone
```

这个批次证明的是“入口已进入 P13 production graph，并沿现有 typed command/lifecycle seam 传递”；它不
证明 generation provider assembly、完整 deterministic command/tick lockstep、native-world reconnect rebind
或运行时双机一致性。

### 18.24.3 集中验证与状态

- Headless Debug build：PASS，0 warning、0 error。
- 精确 `u59-native-ingress-patch-contract-red`：PASS。
- 相邻 U59 producer runtime、building lifecycle、host-native ElementResource lifecycle、entity materializer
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
没有 concrete `IClientNativeWorldRebindProof` 实现，也没有能把既有 U59 native world 绑定到客户端 runtime
的生产 port。`CreateLiveRebind` 不能构造一个看似可运行的 runtime，也不能把 advanced checkpoint 当作
Fresh snapshot load。

### 18.25.1 当前真实调用链

Host 侧 Reconnect admission 已经闭合：

```text
P13SessionControlIngress.HandleReconnect
  -> P13SessionAdmissionService.Reconnect
  -> HostPeerAuthorityLeaseLedger reserve/commit
  -> P13ClientAdmission(Reconnect, AppliedCheckpointStore, LiveNativeRebind)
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

真实 production 目前在 `P13SessionMaterializationSources.P13ClientSessionStartSource` 的 Fresh-only
preload 边界终止；`ProductionP13ClientSnapshotActivationFactory` 和 `AuthenticatedClientSessionPreload`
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
  - `P13AdmissionMode.Reconnect`；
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
   没有 concrete implementation 时，production root 不得创建 `ProductionP13ClientSnapshotActivation`。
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
- concrete U59 native-world rebind owner、Reconnect session materialization caller、RestoreExact/tail/Ready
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
  `world-entity-execution-lifecycle-contract-red`、`u59-native-ingress-patch-contract-red`、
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

## 18.26 Native capture local correlation：从受控 ingress 到 ScheduledCommand provenance（2026-08-01）

本批修复的是一条跨层不变量缺口，而不是为单个失败 route 加特例：`HostNativeObservationCapture`
已经带有由 native callback 产生的 `HostNativeLocalCorrelation`，但原链路在生成 observation 和
scheduled command 之间丢弃了它，gateway 重新用 native ordinal 拼出 `host-native:<ordinal>`。这会使
日志、journal、tail 和客户端收到的命令无法指向同一个 native ingress 事实。

本批只把这个本地 provenance 沿已批准的 native capture 链传递到 `ONIScheduledCommand.CausalKey`。
它不改变 host authority proof、causal ticket、random stream、canonical sequence 或 admission owner；
这些字段仍然分别承担授权、顺序和随机性职责。

### 18.26.1 真实生产调用链

```text
U59 native callback
  -> HostNativeObservationCapture(Correlation)
  -> HostNativeCaptureEvidence(Correlation)
  -> HostNativeObservation / Spawn / Incubation
  -> HostNativeObservationPort.Observe
  -> HostNativePreparedCommand(Correlation)
  -> HostNativeAuthorityGateway.AdmitLocked
  -> exact active-capture correlation check
  -> ValidateNativePrepared / payload encoding
  -> ONIScheduledCommand.CausalKey = correlation.Value
  -> CommandCodec / AuthorityFrame / journal / canonical tail
```

`HostNativeObservationCapture` 仍然只是 value-only capture record：它负责校验 correlation 非空、非空白
且不超过协议长度上限，不持有 authority context，也不自行发布命令。`HostNativeCaptureEvidence` 从
capture 读取 correlation，但不重算、不规范化、不把它提升为 authority proof。

### 18.26.2 类职责与依赖方向

| 类/目录 | 本批职责 | 禁止行为 |
| --- | --- | --- |
| `GameBridge/World/HostNativeObservationCapture` | 保存 native callback 的受控本地 correlation | 注入 host proof、ticket、random 或 sequence |
| `Host/Admission/HostNativeCaptureEvidence` | 从 capture 保留 exact correlation，并把它传给对应 observation | 重新生成 ordinal correlation；把本地值当作授权 |
| `GameBridge/World/HostNativeObservation` | 在 spawn/incubation observation 和 prepared command 中保存 immutable correlation | 允许 null、跨 capture 替换或从 command payload 推断 |
| `HostNativeObservationPort` | 将 observation correlation 原样转入 `HostNativePreparedCommand` | 在 port 层重写 causal key 或绕过 admission |
| `HostNativeAuthorityGateway.AdmitLocked` | 在 payload encoding、frame creation 和 publication 之前，与 active grant 做 ordinal exact match | 只校验日志文本、只按 ordinal 推断、先发布再补校验 |
| `NativeCaptureGrant` / `CreateNativeCommand` | 暴露已验证 correlation，并写入 `ONIScheduledCommand.CausalKey` | 用 correlation 取代 authority proof、causal ticket、random 或 sequence |
| `Common/Protocol`、journal、tail | 继续使用既有 `ONIScheduledCommand`/codec/persistence 传递 provenance | 新增 native-only 持久化旁路或改变 reconnect identity |

依赖方向固定为：

```text
native capture facts
  -> immutable observation provenance
  -> host admission exact validation
  -> scheduled command provenance
  -> existing codec/journal/tail transport
```

不得反向从 `CausalKey` 构造 authority context，也不得把本地 correlation 当成 command identity。命令
唯一顺序和去重仍由 `CanonicalGeneration + Tick + Sequence` 以及现有 journal/tail commitment 负责；
correlation 只是把 command 绑定回 native ingress 的可审计来源。

### 18.26.3 Admission、Release 与持久化边界

`AdmitLocked` 的拒绝顺序现在明确为：active grant 存在且未 published → proof、causal ticket、random
stream exact match → correlation ordinal exact match → active payload reference match → registry/target/
authority validation → payload encoding → frame creation → `PublishCommandPlan`。因此 correlation mismatch
在任何 bytes、frame、reservation publication 或 tail 可见性之前终止；既有 reservation rollback 和
published terminal 语义不变。

命令进入 `ONIScheduledCommand.CausalKey` 后，沿既有 `CommandCodec`、authority frame、journal、snapshot/
tail replay 路径保存和重放。没有新增 native-specific snapshot 字段，也没有改变 reconnect 的 checkpoint
identity；Reconnect native-world rebind 仍由 18.25 的 concrete carrier proof 和 existing-world restore
transaction 门禁负责，当前依旧是 terminal NO-GO。

这条边界保持 Release-safe：生产实现不引用 `DebugTools`、AgentBridge、测试 fake、调试字符串或 debug
metadata。local correlation 只来自 approved native capture，不接受客户端 intent、日志或旧文本命令注入。

### 18.26.4 精确契约与证据

测试 ownership 只修改 `HostNativeAuthorityContractTests.cs`，复用既有
`host-native-element-resource-lifecycle-contract-red` route，新增 source/AST contract 覆盖：

- capture correlation 的构造、非空/长度约束和 value-only 边界；
- evidence、spawn/incubation observation、prepared command 的 exact forwarding；
- `HostNativeObservationPort` 不丢弃 correlation；
- gateway 在 `ValidateNativePrepared`、编码和 publication 前做 `StringComparison.Ordinal` exact check；
- `CreateNativeCommand` 使用 `correlation.Value`，旧的 `host-native:` ordinal marker 被删除；
- 原有 ElementResource lifecycle、incubation、building 和 Release boundary assertions 保持不变。

本批一次集中验证得到：

- Headless Debug/Release build：`0 error`，Headless 两个配置均 `0 warning`；
- Production Debug/Release build：`0 error`，保留既有 framework reference-conflict warnings；
- 精确 `host-native-element-resource-lifecycle-contract-red`：`PASS`；
- 相邻 checkpoint release、Ready claim/send、authority receipt、scheduled frontier、world/entity
  lifecycle、U59 native ingress、generation provider closure、restore execution、P13 restore plan：全部
  `PASS`；
- `release-audit-fixture`：`13/13 PASS`；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：
  `7/7 OK`；
- 默认 Headless：`104/117 passed`，13 个既有失败仍来自 deleted source path、immigrant RNG/Harmony、
  world baseline、actual catalog/status、Debug UnitTest metadata 和 `CurrentContext`；本批 correlation
  route 与相邻 contract 没有失败；
- 真实 `release-audit`：`NO-GO`，当前 ONI Managed 目录缺少
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`，
  因而没有 merged Release assembly 语义证明。

### 18.26.5 状态与后续门禁

- native capture correlation 从 ingress 到 scheduled-command provenance：**GO（源码/离线契约）**；
- authority proof、causal ticket、random stream、canonical sequence 的职责分离：**GO**；
- deterministic command/tick lockstep 全覆盖、generation provider production owner、Reconnect native-world
  concrete owner、双机 LAN、Steam、完整存档、两端 state hash、Release UI、Workshop：**NO-GO / 未验证**；
- 本批没有启动游戏，没有 commit、push、部署或上传 Workshop。

以下 hash 只记录本批源码验证前的离线 build artifact，绝不构成冻结候选；本节文档和 handoff 的写入已
使它们失效：

```text
production Debug DLL    5b12f17f9897810ee292241e8f1ea7439f7d9f192298c929a634888790908604
production Release DLL  11d048842c1f272f410b1ac85179fe8da4299d15fa7997cdcae7ba1bdf666a17
Headless Debug DLL      3e94299e959ae85231940af3ccdaf15c321110a44ec8d1983771f662566df95c
Headless Release DLL    aac3ca1bdfc8c826f18d4ec559d90c2b1965f23a1b6fc4c5f8247c62001a1855
```

源码、测试或文档继续变化会让上述 hash 和全部旧 candidate 失效。项目整体仍为 **`PARTIAL / NO-GO`**。

## 18.27 Client applied frontier：CommitMatch typed result 与 coordinator fail-closed seam（2026-08-01）

本批关闭的是 applied frontier 的跨类失败语义缺口。`ClientPendingTickLedger.CommitMatch` 原来以
`void` 返回，并在 armed tick、completion、local state hash 发生竞争或过期时抛出裸
`InvalidOperationException`。`ClientAppliedCheckpointCoordinator.ApplyMatchedTick` 也无法把这个失败纳入
`ClientStepResult` 顺序，只能让异常越过 applied frontier。该形状会把“checkpoint 已持久化、pending ledger
尚未提交”的中间状态暴露给上层，调用方无法区分可重试状态和必须冻结的状态。

本批把这条跨类接口收敛为 typed terminal 结果。它没有新增 fallback、重试、回滚或第二个 frontier owner。

### 18.27.1 真实调用链与唯一提交顺序

```text
ClientSimulatorEngine.CompleteTick
  -> ClientPendingTickLedger.RecordLocalCompletion
  -> ClientPendingTickLedger.TryMatch / ClientMatchedTick
  -> ClientAppliedCheckpointCoordinator.ApplyMatchedTick
       -> SimulationApplyCursor.PrepareCandidate
       -> ClientJournalCheckpointSource.CaptureAfter
       -> IClientAppliedCheckpointStore.Commit (CAS)
       -> SimulationApplyCursor.CommitCandidate
       -> _checkpoint = committed.Checkpoint
       -> ClientPendingTickLedger.CommitMatch (typed result)
       -> ScheduledCommandBuffer.RemoveCompleted
       -> ClientJournalCheckpointSource.CommitApplied
```

`CommitMatch` 成功时返回 `ClientStepStatus.Applied`，并只清理 `_starts`、`_completions` 和
`_localStateHash`。它先在同一 lock 内返回已经锁存的 `_terminal`；exact match 不成立时调用既有
`Fail(ClientFailureCode.TickCompletionMismatch, detail)`，由 ledger 锁存并返回
`ClientStepResult.Terminal`。`matched == null` 仍属于调用方参数错误，保留既有参数异常，不把非法调用伪装成
业务 terminal。

coordinator 在 `_checkpoint = committed.Checkpoint` 后立即消费该结果：

```csharp
ClientStepResult committedMatch = _pendingTicks.CommitMatch(matched);
if (committedMatch.IsFailure)
    return committedMatch;
```

只有这个检查成功，才允许 `RemoveCompleted` 和 `CommitApplied`。因此 pending ledger 失配时不会继续删除
scheduled command，也不会推进 journal applied commitment。

### 18.27.2 类职责与深模块接口

| 类/目录 | 本批接口与 owner | 失败和持久化约束 |
| --- | --- | --- |
| `ClientPendingTickLedger` | `CommitMatch(ClientMatchedTick) -> ClientStepResult`；拥有 pending start/completion/local hash 的精确匹配与 terminal latch | 失配只产生 `TickCompletionMismatch` typed terminal；不抛裸业务异常，不清理部分索引 |
| `ClientAppliedCheckpointCoordinator` | 唯一跨类 applied frontier coordinator；消费 `CommitMatch` 结果 | store CAS 成功后仍按固定顺序推进；typed failure 立即返回，不调用 buffer/journal cleanup |
| `SimulationApplyCursor` | 拥有 candidate prepare/commit，维护 native execution receipt | `CommitCandidate` 失败仍 terminal；不由 ledger 或 buffer 重建 receipt |
| `ScheduledCommandBuffer` | 拥有 active command window 和 exact applied receipt removal | 只在 pending match 成功后按 receipt 删除；不承担永久 journal lineage |
| `JournalReceiveCursor` / `ClientJournalCheckpointSource` | 维护永久 frame lineage、tail capture 和 applied commitment | `CommitApplied` 只在 command removal 成功后执行；不在 coordinator failure 时猜测前缀 |
| `IClientAppliedCheckpointStore` | 持有 durable current/previous/staging checkpoint 与 revision CAS | store commit 是 durable boundary；后续 typed failure 不回滚已写入 checkpoint，也不调用 `Clear` |

依赖方向保持为：

```text
native execution receipt
  -> applied checkpoint CAS
  -> pending ledger exact match
  -> active command removal
  -> permanent journal commitment
```

这条 seam 的深度来自 coordinator 对所有跨模块顺序和失败边界的集中拥有；caller 不需要复制 ledger、store、
buffer、journal 的内部状态判断。

### 18.27.3 失败、重连、Release 与 generation 边界

`IClientAppliedCheckpointStore.Commit` 已经成功后，若 `CommitMatch` 发现对象、hash 或 pending indexes 不再
匹配，当前 checkpoint 仍然是 durable。coordinator 把 typed terminal 向上返回并保持 command window 与
journal commitment 未清理；进程恢复时读取该 checkpoint，再按 generation/receipt/commitment 进行 exact
recovery。代码不做内存回滚，也不把 durable checkpoint 降级成未提交状态。

该批没有改变以下边界：

1. generation identity、registry fingerprints、receipt 和 snapshot/tail commitment 仍由既有 owner 校验；
   `CommitMatch` 不负责重算 generation 或 hash。
2. `ReleaseCheckpoint` 仍是显式 Release owner，在 restore gate 中清除 durable checkpoint；typed mismatch
   不得调用 Release。
3. Reconnect 仍先读取并验证 durable checkpoint；native-world rebind concrete carrier、existing-world
   restore transaction、tail replay 和 Ready handoff 仍由 18.25 的 terminal seam 门禁，不能把本批 typed
   result 当成 rebind proof。
4. `JournalReceiveCursor` 继续拥有永久 `_lineage`，`ScheduledCommandBuffer` 不新增第二份永久 lineage；
   这批只修正 applied frontier 的提交顺序。
5. production 源码没有 `DebugTools`、AgentBridge、测试 fake、调试字符串或 Release-only 旁路。

### 18.27.4 生产与测试 ownership

生产 ownership 只修改以下两个深模块：

- `ONI_Together/Multiplayer/Client/Syncing/ClientPendingTickLedger.cs`
  - typed `CommitMatch`、terminal early return、`TickCompletionMismatch` fail-closed、成功 `Applied`
    result。
- `ONI_Together/Multiplayer/Client/Syncing/ClientAppliedCheckpointCoordinator.cs`
  - 接收 `committedMatch`，在 `RemoveCompleted` 与 `CommitApplied` 前做 failure short-circuit。

测试 ownership 只修改以下四个契约文件，没有修改 `Program.cs` 或 production：

- `ONI_Together.HeadlessTests/P13TickLifecycleContractTests.cs`
- `ONI_Together.HeadlessTests/ClientAppliedCheckpointContractTests.cs`
- `ONI_Together.HeadlessTests/WorldEntityExecutionLifecycleContractTests.cs`
- `ONI_Together.HeadlessTests/ClientScheduledCommandFrontierContractTests.cs`

测试增加的边界包括 typed return、terminal latch、mismatch `Fail`、方法内禁止裸
`InvalidOperationException`、成功清理索引、以及 coordinator 在 command/journal 清理前的失败短路；既有
persistence、cursor、journal 和 tick ordering 断言保留。

### 18.27.5 本批一次集中验证

已完成的离线证据：

- `dotnet build ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj --no-restore -c Debug`：
  `0 warning / 0 error`。
- `dotnet build ONI_Together/ONI_Together.csproj --no-restore -c Debug -p:DoNotBuildAsMod=true`：
  `0 error`，保留 4 个 framework reference-conflict warning 和 1 个既有 unused-field warning。
- `dotnet build ONI_Together/ONI_Together.csproj --no-restore -c Release -p:DoNotBuildAsMod=true`：
  `0 error`，保留既有 MSB3277 reference-conflict warnings；IL Repack 成功。
- 精确 route `client-applied-checkpoint-contract-red`：`PASS`。
- 精确 route `tick-contract-red`：`PASS`。
- 相邻 route `world-entity-execution-lifecycle-contract-red`、`client-scheduled-command-frontier-contract-red`、
  `client-checkpoint-release-contract-red`、`client-restore-execution-contract-red`、`journal-contract-red`：
  全部 `PASS`。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- `git diff --check`：目标生产与测试文件无 whitespace error。
- `release-audit` 已用本批 Release DLL、`scripts/release_forbidden_markers.txt` 和当前 ONI Managed 路径执行；
  由于 `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  不存在而停止，merged Release assembly 语义证据为 `NO-GO / BLOCKED`。

默认 Headless 全量在本轮启动后未在工具时间窗内终止，随后只终止了本轮明确启动的进程；没有形成可采信的
全量通过或失败统计，因此该层标记为 `UNKNOWN / 未完成`，不能用精确 route 代替。没有启动 ONI 游戏，未做
双机 LAN、Reconnect runtime、两端 hash/RNG parity、完整存档、Steam、Release UI 或 Workshop 验收。

### 18.27.6 GO/NO-GO 与候选状态

- `ClientPendingTickLedger.CommitMatch` 的 typed terminal interface：**GO（源码/离线契约）**。
- applied frontier 的跨类 failure short-circuit：**GO（源码/离线契约）**。
- store/CAS、command window、journal lineage、Reconnect checkpoint 和 Release clear 边界：**保持既有契约**。
- deterministic command/tick lockstep 全覆盖、generation provider production owner、Reconnect native-world
  concrete carrier、双机 LAN、完整存档、Steam、Release UI、Workshop：**NO-GO / 未验证**。

本批没有冻结候选。生产 Debug/Release 与 Headless 工件如曾计算 hash，也会因源码、测试和本文档继续变化而
立即失效；没有 commit、push、部署或上传 Workshop。项目整体仍为 **`PARTIAL / NO-GO`**。

## 18.28 P13 transport sender：native exception 到统一 fail-closed false（2026-08-01）

本批处理的是 P13 native transport sender 的跨层失败不变量。原来的显式
`IP13NativeTransportSender.TrySend` 在 `P13SessionTransportLifecycle` 中直接调用 native lifecycle；native
发送异常可以越过 transport seam，进入 handshake、reconnect、admission、client intent 或 authority 的
调用方。接口本身已经使用 `bool` 表示 send accepted/rejected，因此异常不应成为另一种未声明的结果形态。

本批把异常收敛在拥有 native lifecycle 的唯一 adapter 内：参数非法、native 未绑定和 native `TrySend`
异常全部返回 `false`。上层既有 caller 继续按原有 bool/typed receipt 语义处理，不新增吞错成功、重绑 generation、
清理 carrier 或 transport fallback。

### 18.28.1 真实调用链与四类发送入口

```text
P13NativeTransportFactory.TryCreateHost/TryCreateClient
  -> P13RiptideNativeTransportLifecycle / P13SteamworksNativeTransportLifecycle
  -> P13SessionTransportLifecycle.Bind (single-consume native owner)
  -> ProductionP13SessionControl.TransportLifecycle
  -> ProductionProcessTransportBindingSlot.TrySend
  -> BootstrapTransport / session control ports
       -> NetworkP13SessionHandshakeTransportPort.TrySendHello/TrySendReconnect
       -> NetworkP13HostSessionControlTransportPort.TrySendAdmission
       -> NetworkClientProposalTransportPort.TrySend
       -> NetworkAuthorityTransportPort.TrySend
  -> existing authority receipt / handshake state / intent outcome
```

`P13SessionTransportLifecycle` 的显式 sender 现在保持以下顺序：

```text
carrier/payload null check -> false
  -> CaptureNative
  -> native null -> false
  -> try { native.TrySend(carrier, payload) }
  -> catch (Exception) -> false
```

`ProductionAuthorityRuntimePorts.SendCommittedLocked` 已经把 sender 的 `false` 或异常映射为
`AuthorityDeliveryStatus.SendRejected`；本批保留该 typed receipt 语义。handshake/admission/client proposal
继续把 `false` 映射成各自已有的 unavailable/rejected 状态；没有把 transport fault 改成 `Applied` 或
`Queued`。

### 18.28.2 类职责与 generation/Release 边界

| 类/目录 | 本批 owner 与接口 | 保持的约束 |
| --- | --- | --- |
| `IP13NativeTransportSender` | 既有 `bool TrySend(carrier, payload)` result seam | `false` 表示未发布；异常不属于接口可见结果 |
| `P13SessionTransportLifecycle` | 唯一拥有 native lifecycle 引用的 adapter；负责异常收敛 | `Bind` 仍单次消费；`TryStop` 仍先清 `_native`，再 stop，finally 清 carriers |
| `ProductionProcessTransportBindingSlot` | 维持 exact active `ProductionP13SessionControl` 和单调 generation | 继续只转发 active lifecycle；不按 generation alone 清理，不允许旧 lifecycle 重绑 |
| `NetworkP13SessionHandshakeTransportPort` | 校验 hello/reconnect codec、carrier 和 wire payload 后发送 | sender false 让 handshake pending state 回到既有 unbound/rejected 分支 |
| `NetworkP13HostSessionControlTransportPort` | 校验 admission peer/binding/lease 后发送 | 发送失败不执行 accepted-peer promotion |
| `NetworkClientProposalTransportPort` | 校验 client host connection/carrier 后发送 intent | sender false 返回既有 unavailable outcome |
| `NetworkAuthorityTransportPort` / `ProductionAuthorityRuntimePorts` | authority payload sender 与 delivery receipt owner | sender false/exception 继续映射 `SendRejected`，reservation/publication 语义不变 |
| `P13GenerationControl` | pump、terminate、release 和 native stop 顺序 owner | `Terminate/Release` 仍关闭 activation、终止 dispatch、TryStop、再释放 exact generation |

依赖方向固定为：

```text
native lifecycle exception
  -> P13SessionTransportLifecycle false
  -> process binding sender false
  -> existing handshake/admission/intent/authority result
```

这一批没有把 exception 直接接到 root terminal。root 对 authority decode/client receive 的既有 fail-closed
语义保持不动；binding resolve 仍是 `Rejected`，跨 generation frame 仍由 receiver/buffer 按既有 `Ignored`
规则处理。sender 失败也没有新增 snapshot、tail、checkpoint 或 reconnect identity 字段。

### 18.28.3 持久化、重连和 Release

发送失败发生在 native publication 之前，不产生新的 authority bytes 可见性，不改变 journal/tail commitment，
也不创建新的 client checkpoint。authority dispatch 的 reservation 与 delivery receipt 仍由
`ProductionAuthorityRuntimePorts` 独占；本批只保证底层 sender 的异常不会绕过这个 owner。

Reconnect 仍使用同一 generation-bound connection/carrier 校验和现有 `ClientRestorePlan`；本批没有把 sender
false 当作 native-world rebind proof，也没有让 stopped lifecycle 接收旧 generation 的发送。

Release 仍遵守：

```text
close client activation
  -> terminate dispatch
  -> P13SessionTransportLifecycle.TryStop
       -> clear native reference
       -> native.Stop
       -> clear carriers
  -> exact generation owner release
```

`TryStop`、`ClearExact`、单调 generation 和一次性 Bind 均未改动。任何 reconnect/native-world owner 缺失仍保持
18.25 的 terminal NO-GO。

### 18.28.4 生产与测试 ownership

生产 ownership 只修改：

- `ONI_Together/Multiplayer/Integration/Transport/P13SessionTransportLifecycleContracts.cs`
  - 在显式 `IP13NativeTransportSender.TrySend` 中增加 native `try/catch (Exception) -> false`；
  - 保留 null、未绑定和 native bool result 语义；不修改其他 transport/generation 生命周期。

测试 ownership 只修改：

- `ONI_Together.HeadlessTests/GenerationCommandPlaneTransportContractTests.cs`
  - 复用 `generation-command-plane-transport-contract-red`；
  - 增加 sender 参数、未绑定、try/catch、false result 和禁止旧短路实现的 source contract；
  - 未修改 `Program.cs`、production 其他文件或 runtime fake。

### 18.28.5 一次集中验证结果

- Headless Debug build：`0 warning / 0 error`。
- Headless Release build：`0 warning / 0 error`。
- Production Debug build：`Build succeeded`，`0 error`；保留既有 MSBuild reference-conflict/unused-field
  warnings。
- Production Release build：`Build succeeded`，`0 error`；IL Repack 成功，保留 4 个既有 MSB3277 warnings。
- 精确 `generation-command-plane-transport-contract-red`：`PASS`。
- 相邻 `ready-claim-send-linearization-contract-red`、`authority-delivery-receipt-contract-red`、
  `p13-client-session-activation-contract-red`、`generation-publication-input-contract-red`、
  `client-scheduled-command-frontier-contract-red`、`client-checkpoint-release-contract-red`：全部 `PASS`。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- production/test ownership 文件 trailing-whitespace scan：无命中。
- `release-audit` 使用本批 Release DLL、marker file 和当前 Managed 路径执行；由于
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  不存在，merged Release assembly 语义审计为 `NO-GO / BLOCKED`。
- 默认 Headless 全量离线套件使用 20 秒有界进程组执行；未在时间窗内终止，已终止该进程组，结果为
  `UNKNOWN / 未完成`，没有用精确 route 代替全量证据。

### 18.28.6 GO/NO-GO 与候选状态

- native sender exception 不越过 transport seam，false result 继续进入既有 caller result：**GO（源码/离线契约）**。
- handshake、reconnect、admission、authority 的真实游戏发送与 transport fault recovery：**未验证**。
- generation provider production owner、Reconnect native-world concrete carrier、deterministic command/tick
  lockstep 全覆盖、双机 LAN、两端 state hash/RNG parity、完整存档、Steam、Release UI、Workshop：
  **NO-GO / 未验证**。

本批没有冻结候选。源码、测试、文档或 Release 工件继续变化都会使此前 hash/candidate 失效；没有 commit、
push、部署或上传 Workshop。项目整体仍为 **`PARTIAL / NO-GO`**。

## 18.29 U59 entity materialization composition：统一实体生命周期 owner（2026-08-01）

本批把 U59 实体构造与生命周期执行从 World/Tools 两个 registration source 的隐式分散构造，收束为一个
显式 composition owner。此前四类 entity materializer、native event port、lifecycle execution catalog 的
构造顺序分散在不同文件；调用方虽然共享 `LifecycleRegistry`，但“谁先注册、谁持有最终 catalog、谁向
World/Tools 注入”只能靠阅读多个构造函数推断，不能满足 RWMT 风格的 Common/Client/Server 分层与唯一
composition root 要求。

### 18.29.1 真实调用链与类职责

```text
U59ProductionNativeRuntime
  -> U59EntityMaterializationComposition
       -> EntityMaterializerRegistry
            -> GenericPrefabMaterializer
            -> ElementResourceMaterializer
            -> BuildingMaterializer
            -> U59NativeEventMaterializationPort
                 -> IncubationMaterializer
       -> EntityLifecycleExecutionCatalog
  -> U59WorldRegistrationSource(entities)
       -> WorldExecutionCatalog(entities.NativeEvents, entities.Incubation, ...)
  -> U59ToolsRegistrationSource(entities, toolIngress)
       -> U59BuildToolProductionPorts(entities.Building, ...)
       -> _entityLifecycles = entities.EntityLifecycles
  -> ProductionCommandCatalog.Freeze
```

| 类 | 唯一职责与依赖 | 禁止的替代职责 |
| --- | --- | --- |
| `U59ProductionNativeRuntime` | 创建唯一 `DestructionCoordinator` 与唯一 `U59EntityMaterializationComposition`，把同一 bundle 注入 World/Tools | 不直接 `new EntityMaterializerRegistry`、`new EntityLifecycleExecutionCatalog`，不复制 materializer 注册 |
| `U59EntityMaterializationComposition` | 以同一个 `LifecycleRegistry`、`U59NativeTargetHandlePort`、`NativeMutationGate`、Harmony permit、World ingress 和 destruction seam，按固定顺序构造 registry、四类 materializer、native event port 和 lifecycle catalog | 不拥有 transport、generation、snapshot、Ready 或 client restore 状态 |
| `EntityMaterializerRegistry` | 维护 typed entity-kind 到 materializer 的唯一注册/解析/执行表 | 不从反射、默认对象或未注册 kind 推断执行器 |
| `U59WorldRegistrationSource` | 只消费 `entities.NativeEvents`、`entities.Incubation` 及 world state ports，组装 `WorldExecutionCatalog` | 不注册 GenericPrefab/ElementResource/Building/Incubation，不重建 entity registry/catalog |
| `U59ToolsRegistrationSource` | 只消费 `entities.Building` 与 `entities.EntityLifecycles`，组装 tool ports、tool execution/planner catalog | 不注册 materializer，不另建 lifecycle catalog，不拥有 destruction coordinator |
| `ProductionCommandCatalog` | 在所有 registration source 完成后冻结 proposal/execution/planner registry | 不参与 native entity 构造或生命周期 identity 分配 |

composition constructor 的顺序是协议外但架构内的硬不变量：先建立 creation gate 与 registry，再注册
GenericPrefab、ElementResource、Building，随后建立 `U59NativeEventMaterializationPort` 并注册 Incubation，
最后才构造 `EntityLifecycleExecutionCatalog`。因此 catalog 只会看到完整的 typed materializer 集合；World 和
Tools 只能消费已经构造完成的 immutable-by-construction owner graph。

### 18.29.2 identity、持久化、重连与 generation 边界

本批没有新增 entity identity、wire payload、tick、journal、snapshot 或 state-hash 字段。所有 materializer
继续使用 runtime 注入的同一个 `LifecycleRegistry`，所以 lifecycle identity reservation、BindAfterNativeRestore、
tombstone 和 native destruction 的既有语义保持不变。`EntityMaterializationComposition` 不是第二个 registry，
也不保存跨 generation 的 durable state。

generation teardown 仍由既有 generation assembly/control owner 驱动；composition 没有独立 `Release`、重绑或
重建入口。旧 generation 的 native target、mutation gate、Harmony permit 或 lifecycle registry 被清理后，不能
通过重新调用 World/Tools constructor 恢复。Reconnect 仍要求真实 `IClientNativeWorldRebindProof`、existing-world
restore transaction、tail replay 和 Ready handoff；本批没有增加 concrete native-world rebind caller，因此该
路径继续保持 terminal **NO-GO**，不能把 shared composition 当成 rebind proof。

### 18.29.3 Release 与调试边界

本批新增类型位于 production GameBridge/U59 composition，未引入 `DebugTools`、`AgentBridge`、调试字符串、
测试 fake 或 Release 旁路。Composition 的唯一 owner 断言只存在于 Headless source contract；它不是 Release DLL
语义审计、Workshop stage 字节审计或双机运行时证明。任何源码、测试或本文档变更都会使已有 candidate/hash
失效；本批不冻结 candidate，不 commit/push，不部署，不上传 Workshop。

### 18.29.4 生产与测试 ownership

生产 ownership：

- `ONI_Together/Multiplayer/GameBridge/U59/Composition/U59EntityMaterializationComposition.cs`
  - 新增唯一 entity materialization composition owner。
- `ONI_Together/Multiplayer/GameBridge/U59/Composition/U59ProductionNativeRuntime.cs`
  - 只创建一次 composition，并注入 World/Tools。
- `ONI_Together/Multiplayer/GameBridge/U59/Composition/U59ProductionRegistrationSources.cs`
  - World/Tools 改为消费 bundle，删除重复 materializer/catalog 构造。

测试 ownership：

- `ONI_Together.HeadlessTests/EntityMaterializerRegistryContractTests.cs`
- `ONI_Together.HeadlessTests/EntityLifecycleCommandContractTests.cs`
- `ONI_Together.HeadlessTests/EntityLifecycleExecutionContractTests.cs`

三份契约锁定 registry、四类 materializer、native event/incubation port、lifecycle catalog 和 composition
各自的唯一构造点，并锁定 World/Tools 的消费边界；没有修改 `Program.cs` 或新增 fallback。

### 18.29.5 本批集中验证与 GO/NO-GO

本批代码落地后由主 agent 执行了一次集中验证。构建、精确 route、相邻回归、Release source isolation
和 merged-DLL audit 的结果如下；source contract 或静态 token 计数没有被当成运行时执行证据。

- Headless Debug/Release build：均 `0 warning / 0 error`。
- Production Debug/Release build（`DoNotBuildAsMod=true`）：均 `0 error`；Release ILRepack 成功；保留
  既有 framework reference-conflict warnings，Debug build 另有既有 `DebugConsole` unused-field warning。
- 三条精确 route `entity-materializer-registry-contract-red`、`entity-lifecycle-command-contract-red`、
  `entity-lifecycle-execution-contract-red`：全部 `PASS`。
- 14 条相邻 route（World/ElementResource、U59 ingress/building、generation transport、Ready/authority、
  client checkpoint/restore/frontier、journal、tick）：全部 `PASS`。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- 真实 `release-audit` 已使用本批 Release DLL、marker file 和当前 ONI Managed 路径执行，但因
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  不存在而停止，故 merged Release assembly 语义审计为 **NO-GO / BLOCKED**。
- 默认 Headless 全量执行一次并设置 20 秒窗口；运行中观察到共享工作树已有的
  `Scripts/Duplicants/MinionMultiplayerInitializer.cs` 缺失路径异常，且全量未在窗口内结束。该层记为
  **UNKNOWN / 未完成**，不能用精确 route 的通过替代。

本批局部架构目标的判定规则：

- 单一 composition owner、固定构造顺序、World/Tools 只消费 bundle：源码与精确契约通过后为 **GO（离线）**。
- deterministic command/tick lockstep 全覆盖、generation provider production owner、Reconnect native-world
  concrete carrier、双机 LAN/Steam、完整存档、Release UI 和 Workshop：即使本批离线验证通过，仍为 **NO-GO /
  未验证**。
- 默认 Headless 全量若在有界窗口内未结束，记为 **UNKNOWN**，不得用精确 route 替代全量结果。

项目整体继续保持 **`PARTIAL / NO-GO`**，直到真实双机、重连、哈希一致、Release UI 和 Workshop 门禁全部有
可追溯证据。

## 18.30 Authority egress：把 admission claim 与真实发送放进同一线性化边界（2026-08-01）

本批修复的是一个整类不变量，而不是某个失败用例：`ProductionAuthorityRuntimePorts` 之前分别通过
authenticated connection directory、carrier resolver 和 native sender 做 claim 检查、carrier 解析和真实
发送。即使每一步各自持锁，三步之间仍存在 TOCTOU 窗口，rebind 或 connection rotation 可以在最终发送前改变
授权对象。该形状不满足“最终 claim validation 与实际 transport 调用共享同一个线性化边界”。

### 18.30.1 真实类职责与调用链

```text
ProductionAuthorityRuntimePorts.Reservations.PublishCommittedLocked
  -> IP13AuthenticatedHostPeerPublisher.TryPublishHostPeer
       -> ProductionProcessTransportBindingSlot
            -> NetworkP13SessionTransportDirectory.TryPublishHostPeer
                 [directory _gate: matching peer + binding + expected connection
                  -> matching carrier identity
                  -> native sender.TrySend]
                 -> typed Published / BindingStale / SendRejected
  -> AuthorityDeliveryReceipt (observed connection generation)
```

| 类/接口 | 唯一职责 | 不能替代的职责 |
| --- | --- | --- |
| `IP13AuthenticatedHostPeerPublisher` | 定义“按 peer、binding、expected connection 在一个发布边界内发送”的 typed seam，并返回 observed connection 与 typed result | 不拥有 admission、journal、snapshot 或 Ready 状态 |
| `NetworkP13SessionTransportDirectory` | 持有 connection/carrier 目录的 `_gate`，在该锁内完成 matching peer、binding、connection identity、carrier identity 校验和 `TrySend` | 不让 caller 先解析 carrier 再直接发送；不从 stale binding 推断新连接 |
| `ProductionProcessTransportBindingSlot` | 把当前 generation 的 publisher 显式转发到 active transport binding | 不创建 fallback publisher，不绕过 active binding |
| `ProductionP13SessionControlFactory` | 创建 directory/lifecycle 后执行一次 `BindPublisher(lifecycle)`，形成 publisher 的唯一生产绑定点 | 不在 authority caller 中注入 sender/carrier 组合 |
| `ProductionAuthorityRuntimePorts` | 只消费 authenticated directory、publisher 和 admission material issuer；reservation 结果按 typed outcome 记录 | 不直接调用 `_sender.TrySend`，不直接解析 `P13AuthenticatedCarrierResolver` |

`BindPublisher` 是一次性、fail-closed 的 production composition 操作；未绑定时发布会返回
`BindingStale`，不会制造 no-op 或默认 transport。`Published` 之外的结果保留 reservation 的责任，只有真实
`Published` 才移除 committed reservation。`SendRejected` 仍返回 observed connection（若在同一边界内可见），
因此 receipt 可以保留失败发生时的 generation 证据。

### 18.30.2 persistence、reconnect、generation 与 Release 边界

本批不新增 wire 字段、command/tick、journal entry、snapshot 字段或 peer identity。publisher 只使用调用方已经
持有的 immutable `ConnectionBinding`、reservation 的 expected `P13AuthenticatedTransportConnection` 和当前
generation 的 transport carrier。generation teardown 通过既有 `ProductionProcessTransportBindingSlot` 失活
publisher；stale/rejected 结果不会误删 reservation，也不会自动重绑或重放。

该 seam 只证明 egress 的线性化，不证明 reconnect native-world rebind、snapshot/tail 追赶、state hash/RNG
parity 或 deterministic lockstep。Generation provider 的 production owner graph 仍未闭合，继续保持其
terminal fail-closed。新增类型位于 production Integration；没有 `DebugTools`、`AgentBridge`、调试字符串或
Release 旁路。源码、测试、文档或工件变化会使旧 candidate/hash 失效；本批没有冻结 candidate、commit、push、
部署或 Workshop 上传。

### 18.30.3 ownership 与集中验证

生产文件：

- `ONI_Together/Multiplayer/Integration/Transport/P13SessionTransportLifecycleContracts.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/P13TransportDirectories.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionProcessTransportBindingSlot.cs`
- `ONI_Together/Multiplayer/Integration/Transport/ProductionP13SessionFactory.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionAuthorityRuntimePorts.Reservations.cs`

测试文件：

- `ONI_Together.HeadlessTests/ReadyClaimSendLinearizationContractTests.cs`
- `ONI_Together.HeadlessTests/AuthorityDeliveryReceiptContractTests.cs`

集中验证在源码批次完成后执行：

- Production Debug/Release build：`0 error`；Release ILRepack 成功，保留既有 framework reference-conflict
  warnings（Debug 另有既有 `DebugConsole` unused-field warning）。
- Headless Debug build（`UseAppHost=false`）：`0 warning / 0 error`。
- 16 条精确/相邻 route（包括 `ready-claim-send-linearization-contract-red`、
  `authority-delivery-receipt-contract-red`、generation provider/assembly、client checkpoint/restore、
  U59 entity lifecycle、U59 native ingress）：全部 `PASS`；provider composition route 明确保留
  `BLOCKED` 语义，没有把 blocker 当成 operational assembly 通过。
- `PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- 默认 Headless 全量离线套件：在 20 秒有界执行中先通过 9 个基础生产 surface 检查，随后在
  `ProductionLifecyclePatchesAreSafe` 因共享工作树缺失
  `ONI_Together/Scripts/Duplicants/MinionMultiplayerInitializer.cs` 抛出 `FileNotFoundException`，进程未在
  时间窗内自然结束。该层记为 `UNKNOWN / 未完成`，不能用精确 route 替代，也没有修复这个无关缺失路径来制造
  全量通过。
- 真实 merged Release assembly audit 仍因当前 ONI Managed 路径缺少
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll`
  而为 `NO-GO / BLOCKED`。

本批局部目标：authority claim validation、carrier identity 和 native send 共用 directory lock 的源码与契约
证据为 **GO（离线）**。项目整体仍为 **`PARTIAL / NO-GO`**：未验证游戏内 authority egress、重连、双机 LAN、
Steam、完整存档、Release UI、Workshop 及最终候选冻结。

## 18.31 Retired legacy lifecycle source：默认 Headless 测试边界迁移（2026-08-01）

本批处理的是源码删除后遗留在默认 Headless suite 中的旧调用边界。`MinionMultiplayerInitializer.cs` 已不属于
当前 U59/GameBridge production graph；默认 suite 仍把它当作 source fixture 读取，导致全量执行在
`ProductionLifecyclePatchesAreSafe` 直接抛出 `FileNotFoundException`。这不是缺文件补丁问题，而是测试 owner
仍引用 retired P12 lifecycle surface。

### 18.31.1 迁移后的测试职责

当前默认 suite 保留与架构仍存在的纯生命周期模拟：Personality → `MinionIdentity.OnSpawn` 的关系、Flatulence
预览过滤和 controller-before-`SetMinion` 的抽象顺序。删除以下只服务于已退休 initializer source 的入口：

- `ProductionLifecyclePatchesAreSafe`
- `DetectsInvertedPreviewGuard`
- `DetectsDelayedSetMinion`
- `DetectsMissingController`
- `DetectsArmedMinionBeforeController`

它们原本依赖 `ONI_Together/Scripts/Duplicants/MinionMultiplayerInitializer.cs` 的字符串形状，不能代表当前
U59 production owner。当前实体生命周期的真实 source-backed 证明由既有
`WorldEntityExecutionLifecycleContractTests.WorldEntityExecutionLifecycleIsFailClosed`、
`EntityLifecycleExecutionContractTests` 和 `U59LifecyclePatchAdapter`/`LifecycleRegistry` contracts 提供，
并且默认 suite 仍保留 world/entity lifecycle contract，不降低其 exact identity、restore、tombstone、native
cleanup 和 terminal assertions。

`LifecycleSimulator` 同时删除仅为该 retired source parser 服务的 `TraceProductionSources`/`TraceSources`；它不
再从旧文件路径或日志文本推断 production 行为。没有新增 fallback、默认 initializer、伪造 source fixture 或
Release 旁路。

### 18.31.2 边界影响与状态

本批不改变 wire schema、command/tick、journal、snapshot/tail、generation identity、Reconnect proof 或
production runtime。它只把测试入口对齐到当前 Common/Client/Host/GameBridge owner 图。U59 native layout producer
仍没有真实 Harmony callback caller；generation provider root 和 client native-world rebind 仍保持 terminal
fail-closed，不能因为默认 suite 不再读取 retired source 就把这些架构 blocker 改写成 operational GO。

生产文件：无。测试文件：

- `ONI_Together.HeadlessTests/Program.cs`
- `ONI_Together.HeadlessTests/LifecycleSimulator.cs`

本批后仍需一次集中验证，确认 Headless build、精确 U59/entity lifecycle routes、相邻 generation/Ready/client
routes、默认 suite 的下一真实失败边界和 Release isolation。任何源码、测试、文档或 Release 工件变化都会使旧
candidate/hash 失效；不冻结 candidate、不 commit/push、不部署、不上传 Workshop。

### 18.31.3 本批集中验证结果

- Headless Debug/Release build（`UseAppHost=false`）：`0 warning / 0 error`。
- Production Debug/Release build（`DoNotBuildAsMod=true`）：`0 error`；保留既有 framework reference-conflict
  warnings，Debug 保留既有 `DebugConsole` unused-field warning。
- U59/entity 精确与相邻 routes：`entity-materializer-registry`、`entity-lifecycle-command`、
  `entity-lifecycle-execution`、`world-entity-execution-lifecycle`、`host-native-element-resource-lifecycle`、
  `u59-native-ingress-patch`、`u59-native-producer-runtime-ingress`、`u59-building-lifecycle-ingress`、
  `u59-native-layout-producer` 全部 `PASS`。
- authority、generation、client checkpoint/restore、Ready、tick/journal 相邻 routes 均 `PASS`，但
  `client-session-owner-closure-contract-red` 失败于其仍要求已迁移掉的源形状
  `AuthenticatedClientSessionProjection projection = _projections`；这是下一批 client session owner contract
  迁移边界，不属于本批 U59 lifecycle 改动。
- `release-audit-fixture`：`13/13 passed`；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- 默认 Headless 使用独立进程组执行 20 秒后终止；当前输出通过前 8 个基础 surface checks 后无进一步输出，
  结果为 `UNKNOWN / 未完成`，没有用这个有界结果替代精确 route。
- 变更文件 `git diff --check` 通过；测试文件和 `Multiplayer` production tree 的静态 stale/debug marker 检查
  通过。merged Release assembly、真实游戏、双机 LAN/Steam、Reconnect、完整存档、Release UI 和 Workshop 仍
  未验证，项目整体继续 **`PARTIAL / NO-GO`**。

## 18.32 Client session preload owner contract：按真实调用链迁移测试边界（2026-08-01）

18.31 的集中验证暴露了一个相邻测试契约问题：`ClientSessionOwnerClosureContractTests` 仍把
`P13ClientSessionStartSource.TryReadAuthenticatedPreload` 的局部变量声明和赋值当作一条旧的源码字符串形状，
要求 `AuthenticatedClientSessionProjection projection = _projections` 后紧接 `Capture();`。当前生产实现已经把
声明与赋值分开：先声明 `projection`，再执行 `projection = _projections.Capture();`。两者语义相同，但旧测试 token
无法匹配当前真实类形状。

### 18.32.1 真实 owner/caller 审计结论

当前链路固定为：

```text
P13SealedArtifactLifecycle
  -> P13ClientSessionStartSource
      -> IAuthenticatedClientSessionProjectionSource.Capture
      -> AuthenticatedClientSessionProjection.CreatePreload
      -> AuthenticatedClientSessionPreload
  -> ProductionSessionLifecycleBridge.TryActivateClient
      -> ProductionP13ClientSnapshotActivationFactory.Create
          -> SnapshotLoadCoordinator + ClientWorldLoadFence
          -> AuthenticatedClientSessionPreload.CreateStart
```

`P13ClientSessionStartSource` 只拥有已认证 artifact 到 preload 的边界；它不创建
`SnapshotLoadCoordinator` 或 `ClientWorldLoadFence`，Reconnect admission 仍在该边界 typed fail-closed。后续 loader、
world-load fence 和 start/runtime restore 属于 `ProductionP13ClientSnapshotActivationFactory`，不能为通过测试把它们
回迁到 preload source。`ProductionSessionLifecycleBridge.TryActivateClient` 是当前 production caller，负责在
preload/currentness 成功后把 material/control inputs 交给 generation coordinator。

### 18.32.2 本批实现与不变量

本批只更新测试 owner：`ONI_Together.HeadlessTests/ClientSessionOwnerClosureContractTests.cs` 将断言调整为当前
真实顺序 `AuthenticatedClientSessionProjection projection;` → `projection = _projections.Capture();`，并继续要求：

- preload 必须来自已发布 sealed artifact 和 authenticated projection；
- `SnapshotLoadCoordinator`、`ClientWorldLoadFence`、旧 `TryReadAuthenticatedStart`、default/fallback 均不得进入
  preload source；
- Reconnect 不能伪装成 cold snapshot preload；
- activation 的 generation binding、rollback、checkpoint/store owner 合同保持原样。

生产 C# 无改动；没有新增兼容 token、字符串匹配旁路、默认 owner 或 reconnect fallback。该迁移将测试从过时的
文本形状恢复到真实类设计，而不是降低断言。

### 18.32.3 状态与边界

本批目标“client session preload owner contract”在离线源码边界上 **GO**；generation provider production owner
graph、U59 native layout producer callback、Reconnect concrete native-world carrier 仍是 typed terminal，项目整体
仍为 **`PARTIAL / NO-GO`**。旧 candidate/hash 因测试源码变化失效；未 commit、push、部署或上传 Workshop。

### 18.32.4 集中验证结果

- Headless Debug/Release build（`UseAppHost=false`）：均 `0 warning / 0 error`。
- Production Debug/Release build（`DoNotBuildAsMod=true`）：均 `0 error`；Release 保留既有 4 个
  framework reference-conflict warnings，Debug 另保留既有 `DebugConsole` unused-field warning。
- `client-session-owner-closure-contract-red`：`PASS client session owner contract`。
- 相邻 client、generation、Ready、authority、U59/entity、tick/journal routes：全部 PASS；
  `generation-provider-composition-integration` 明确输出 `BLOCKED: typed root blocker remains fail-closed`，
  没有把 provider blocker 写成 operational GO。
- `client-native-world-rebind-contract-red`：明确输出
  `NO-GO: no concrete native-world proof/caller; CreateLiveRebind remains terminal`，这是预期的
  reconnect terminal，不是测试绕过。
- `release-audit-fixture`：`13/13 passed`；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- 默认 Headless 使用独立进程组有界执行 20 秒；通过 8 个基础 surface checks 后无进一步输出，进程组已终止，
  结果为 `UNKNOWN / 未完成`，没有将有界运行替代全量离线通过。
- `git diff --check`、三份变更文件 trailing-whitespace scan、retired-source stale scan 和
  `Multiplayer` production `DebugTools|AgentBridge|AgentControl` scan 均通过/无命中。

真实 ONI Release merged-DLL audit（Managed 目录缺少 `Assembly-CSharp.dll`）、游戏启动、双机 LAN/Steam、
Reconnect runtime、snapshot/tail 追赶、两端 hash、完整存档、Release UI、Workshop 和唯一 candidate freeze
仍未验证。项目整体继续 **`PARTIAL / NO-GO`**；源码变化已使旧 candidate/hash 失效。

## 18.33 Typed command-registration source graph：按 Common / GameBridge / Host 拆分真实 owner（2026-08-01）

本批先沿真实 production caller 检查三个候选边界：generation provider composition 没有合法的
`ProductionGenerationProviderInputs`/`P13GenerationDependencies` 构造链；U59 native producer 的五个目标仍只有
`UnavailableNoSafeHarmonyCallback`，没有安全的 callback provenance；Reconnect 的 `CreateLiveRebind` 仍在缺少
native-world owner 时 terminal。它们都不能用 contract facade 伪装成可运行的同步数据面。

可一次闭合的真实迁移是 registration graph：`U59ProductionNativeRuntime` 已经是 source owner，
`ProductionPreRootComposition` 是唯一 catalog freeze caller，Common registry 已提供 duplicate、binding
fingerprint、contract fingerprint 和 freeze 语义。旧的 `IProductionCommandRegistrationSource` 把 proposal decode、
GameBridge execution/native lifecycle 和 Host planner/admission 混在一个对象中，且把 entity lifecycle execution
藏在 tools source 内；这与 RWMT 的 Common/Client/Server 职责分层不一致。

### 18.33.1 类与接口职责

```text
U59ProductionNativeRuntime
  -> ProductionRegistrationSourceBundle
       -> Proposal sources      (Common / proposal codec + scope + output identity)
       -> Execution sources     (GameBridge / native executor + entity lifecycle)
       -> Planner sources        (Host / admission + revision planning)
  -> ProductionPreRootComposition
       -> ProductionCommandCatalog
            -> executions.Freeze()
            -> proposals.Freeze(executions)
            -> planners.Freeze(proposals)
  -> P13FrozenBootstrapPolicy
       -> reproduce the same bundle
       -> compare frozen registry fingerprints and source-id provenance
```

| 类型 | 唯一职责 | 禁止承担的职责 |
| --- | --- | --- |
| `IProductionProposalRegistrationSource` | 注册 Common proposal decoder、scope、authority policy 和 output identity | 不创建 native executor，不规划 Host command |
| `IProductionExecutionRegistrationSource` | 注册冻结的 typed execution descriptor、native target、codec、entity lifecycle executor | 不注册 proposal，不决定 admission |
| `IProductionPlannerRegistrationSource` | 注册 Host planner、revision planning 和 command scheduling 入口 | 不解析 wire payload，不直接触碰 native Harmony |
| `ProductionRegistrationSourceBundle` | 对三组 source 做 non-empty、non-null、跨组唯一 `SourceId` 校验并只读冻结 | 不生成第二份 registry，不持有 generation/session 状态 |
| `ProductionCommandCatalog` | 按每组 `SourceId` 的 ordinal 顺序执行一次 executions → proposals → planners freeze | 不在重连或 generation reset 时隐式重建 catalog |
| `U59EntityLifecycleExecutionSource` | 作为独立 GameBridge source 注册 entity lifecycle execution | 不属于 tools source，不承担 proposal/planner |
| `U59World/Tools/Social/Policy*RegistrationSource` | 各 domain 按 role 分别注册 proposal、execution 或 planner | 不再通过跨 role aggregate facade 暴露三种方法 |

U59 当前 bundle 的 source 数量是四个 proposal、五个 execution（包含独立 entity lifecycle）和四个 planner。
`ProductionNativeRuntime.RegistrationSources` 现在是 bundle，而不是旧的 aggregate source list；
`P13FrozenBootstrapPolicy` 从同一个 bundle 读取稳定 source-id 集合，并用同一 bundle 重放 catalog freeze 后比较
execution/proposal fingerprints。这保留了单一 owner graph，而不是通过兼容接口并存两套注册路径。

### 18.33.2 持久化、重连、generation 与 Release 不变量

本批不新增 wire 字段、scheduled tick、journal frame、snapshot 字段或 transport carrier。proposal、execution 和
planner registry 的现有 fingerprints 继续作为 frozen policy/catalog identity，供 snapshot、lease、admission
和 reconnect mismatch rejection 使用。generation reset 不得创建第二个 bundle；旧 generation 的 teardown 仍由既有
runtime/transport owner 负责。source bundle 只冻结 registration identity，不提供 native-world rebind、simulation
factory、fresh-host genesis 或 semantic applied receipt。

生产改动限定在 Common-facing contracts、Integration catalog/policy 和 U59 GameBridge composition；没有
`DebugTools`、`AgentBridge`、Headless fake、legacy packet 或 Release 旁路。测试只从真实 production source
检查 typed ownership、freeze order、provenance reproduction 和 entity lifecycle 分离，不能替代双机执行证据。

### 18.33.3 ownership 与集中验证

生产 ownership：

- `ONI_Together/Multiplayer/GameBridge/Composition/ProductionNativeRuntimeContracts.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/ProductionCommandCatalog.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/P13FrozenBootstrapPolicy.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs`
- `ONI_Together/Multiplayer/GameBridge/U59/Composition/U59ProductionNativeRuntime.cs`
- `ONI_Together/Multiplayer/GameBridge/U59/Composition/U59ProductionRegistrationSources.cs`

测试 ownership：

- `ONI_Together.HeadlessTests/ProductionRegistrationSourceContractTests.cs`
- `ONI_Together.HeadlessTests/Program.cs` 中的默认 route 注册

在本批代码和文档全部落盘后集中执行 Debug/Release 编译、source contract exact route、相邻 entity/U59、
generation/provider、client/Ready/authority、tick/journal routes、默认 Headless 有界套件、Release audit fixture、
Release isolation、whitespace 和 production debug-marker scan。局部 source-registration 目标只有在这些离线证据齐全后
才能标为 GO；项目总体验收仍需要真实 LAN/Steam、Reconnect、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release UI、
Workshop 和唯一冻结 candidate。

### 18.33.4 当前状态

typed registration graph 的源码边界在 Debug/Release build 和 exact source contract 上已具备 GO 条件；generation
provider、U59 native callback、Reconnect native-world carrier 和真实 merged Release DLL 仍是 NO-GO/未验证边界。
本批源码、测试和文档变化使旧 candidate/hash 立即失效；没有 commit、push、部署或 Workshop 上传。

## 当前批次：P13 canonical wire 与 dispatch termination owner（2026-08-01）

本批关闭了 generation owner audit 中已经能够从现有生产对象证明的两个边界缺口：canonical wire ingress 不再只有接口声明，
session dispatch termination 也不再只有未实现的 contract。其余 generation provider 依赖没有被默认值、空 adapter 或 no-op
替代，仍由 root composition fail-closed。

### 18.34.1 真实 owner 图

```text
ProductionPreRootComposition.Compose
  -> ProductionGenerationSlots.CanonicalWire
  -> CanonicalWire.BindSessionControl(Generation.Control)
  -> ProductionP13SessionControlFactory
       -> P13NativeIngress(inputs.WireIngress)
  -> ProductionPersistentRootComposition.Compose
       -> MultiplayerPersistentRoot implements IP13CanonicalWireIngress
       -> CanonicalWire.BindRoot(root)

ProductionGenerationOwnerBundle.WorldDispatch
  -> WorldLoadDispatchGate
       -> IP13SessionDispatchTerminationPort.TerminateDispatch()
       -> FailClosed()
```

`P13CanonicalWireIngressSlot` 只允许一次 session-control owner 和一次 root fallback owner。收到 canonical bytes 后，先按
`P13SessionControlIngressStatus` 处理 session-control；只有 `NotP13` 才转交已绑定的 persistent root，root 尚未绑定时直接
terminal。这样 authority、client-intent 和 Ready ingress 不能绕过 root，也不能在 root 创建前被丢到未定义的默认路径。

`MultiplayerPersistentRoot.ReceiveWire` 将 session-control 与非 session wire 处理拆开；slot 的 root fallback 只调用非 session
分支，避免 root→slot→root 递归。输入长度、source identity 和 persistent ingress status 在转换到
`P13CanonicalWireIngressResult` 前保持 fail-closed 映射。`WorldLoadDispatchGate.TerminateDispatch` 只进入既有 terminal
phase，不重置 generation、transport 或 session owner；`ProductionP13SessionControl.Terminate/Release` 仍按
dispatch → transport stop → session termination 的顺序执行。

### 18.34.2 类职责与禁止事项

| 类型 | 本批唯一职责 | 禁止承担 |
| --- | --- | --- |
| `P13CanonicalWireIngressSlot` | pre-root session-control 与 post-root canonical fallback 的一次性 typed binding | 不解析 payload，不持有 authority/client state，不创建 session |
| `MultiplayerPersistentRoot` | authority、client-intent、Ready 等非 session wire 的真实 root ingress | 不反向调用 canonical wire slot，不伪造 session-control status |
| `WorldLoadDispatchGate` | 现有 dispatch phase 的 terminal owner，并实现 `IP13SessionDispatchTerminationPort` | 不释放 transport，不清除 generation，不冒充 native-world rebind |
| `ProductionGenerationSlots` | 只持有一个 canonical wire slot、一个 session control slot 和既有 termination slot | 不在 pre-root 生成 genesis tick、client capacities 或 snapshot artifact |
| `ProductionPersistentRootComposition` | root 完成后绑定 exact fallback，再绑定 world activation/native proposal ingress | 不以 fixture 或 root 代理补齐未存在的 provider owner |

### 18.34.3 持久化、重连、generation 与 Release 不变量

- generation reset 不创建第二个 `P13CanonicalWireIngressSlot`，旧 slot 不能重新绑定另一个 session-control 或 root。
- canonical wire slot 只负责 transport ingress routing；它不改变 snapshot、journal、tail、checkpoint 或 reconnect proof 的
  identity，因此不能被误读成已经闭合 native-world rebind。
- dispatch termination 进入 `WorldLoadDispatchPhase.Terminal`，不会清空 durable checkpoint、重写 canonical cut 或替换
  session transport；具体 cleanup 仍由既有 coordinator/lifecycle owner 完成。
- Release 构建仍排除 `DebugTools` 根目录；本批没有新增 debug type、字符串、metadata 或调试产物。
- `P13GenerationDependencies`、fresh genesis plan/tick/state-hash、host admission facts、client catalogs/capacities、
  initial artifact capture 仍没有 production caller，不能因为 wire/dispatch owner 已存在就声明 generation assembly operational。

### 18.34.4 ownership 与验证

production ownership：

- `ONI_Together/Multiplayer/Integration/Transport/P13GenerationControl.cs`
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
  `generation-provider-composition-integration-contract-red`、U59 layout/producer/building ingress routes：PASS；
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
“边界已绑定但 provider assembly 仍缺真实 owner”。generation provider 的 full operational composition、U59 native
layout producer callback、Reconnect native-world carrier、真实 merged Release DLL、游戏启动、双机 LAN/Steam、完整
存档、snapshot/tail 追赶、两端 hash/RNG、Release UI、Workshop 和唯一冻结 candidate 仍未验证；项目整体继续
**`PARTIAL / NO-GO`**。本批源码、测试和文档变化使旧 candidate/hash 立即失效；没有 commit、push、部署或 Workshop 上传。

## 当前批次：entity lifecycle owner 审计与真实 Release 依赖门禁（2026-08-01）

本批对 entity lifecycle 的生产入口做了完整调用链审计，并把 Release merged-DLL 的证据边界固定为真实
ONI Managed 依赖闭包。没有为了让测试变绿而新增 lifecycle adapter，也没有用 Steam 安装目录中的其它
`Assembly-CSharp.dll` 替换当前 resolver 要求的精确布局。

### 18.35.1 entity lifecycle 的真实 owner 边界

```text
U59 native producer callback
  -> HostNativeObservationCapture
  -> HostAuthoritySessionSlot.Capture
  -> HostNativeAuthorityGateway
  -> HostNativeAuthorityAdmission
  -> HostNativeObservationPort
  -> EntityLifecycleExecutionCatalog

KMonoBehaviour.OnSpawn/OnCleanUp postfix
  -> U59LifecyclePatchAdapter
  -> LifecycleRegistry (materialization/cleanup confirmation only)
```

`U59LifecyclePatchAdapter.NativeLifecycleObservation` 只有 `Kind`、`NetId`、`Revision`、`WorldId` 和
`PrefabHash`。它不是 proposal/admission ingress，不能推导 `HostNativeAuthorityProof`、`HostCausalTicket`、
`RandomStreamId`、producer descriptor payload 或 correlation。因而不能把 lifecycle postfix 直接接到
`HostAuthoritySessionSlot`，也不能在缺少 native owner 时构造 `EntityLifecycleCommand`。

cleanup 的 owner 已经闭合为 `OnCleanUpPrefix -> LifecycleRegistry.BeginNativeCleanup ->
U59NativeTargetHandlePort.Forget -> native cleanup -> postfix/finalizer -> LifecycleRegistry.CompleteNativeCleanup`。
`HostAuthoritySessionSlot.Reset()` 只终止 session-scoped coordinator/observation route；`LifecycleRegistry` 是
process identity graph 的 canonical owner，不得在 session reset 中清空或重建。process teardown 由
`U59ProductionNativeRuntime.Teardown -> U59ProductionBoundary.Teardown -> U59HarmonyBootstrap.Teardown` 完成，
当前 topology 是 one-shot，不能据此臆造可复用的静态 callback ingress。

因此本批的正确结果是保持生产边界不变，并以显式 RED/BLOCKED contract 记录缺失 owner，而不是加入伪 authority
adapter。测试 route `entity-lifecycle-owner-graph-contract-red` 会在
`U59LifecyclePatchAdapter.Observe` 对未被 admitted 的 native entity 静默返回时明确输出 `BLOCKED`；该结果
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

本批没有关闭 generation provider、U59 native layout producer 或 reconnect native-world carrier；也没有获得真实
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
            -> P13ClientTailBuffer.TryBind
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
精确等于 `AppliedReceipt.StateHash`。这些值来自真实 `U59ProductionNativeRuntime` 观察源；没有 default、no-op、
fixture 或 Steam DLL 代理。

`ClientSessionPorts` 继续由 root 持有唯一实例。`ProductionP13SessionControlFactory` 直接消费它；generation-scoped
`IP13GenerationNativeStepPlanPort` 单独作为同一实例传给 runtime factory 和 generation components，避免通过第二份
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
5. `ClientTailReplayer.BeginReplay` 和 `P13ClientTailBuffer.TryBind` 接管 canonical tail。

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
- 相邻 `client snapshot/tail pipeline`、`P13 admission mode and restore plan` 和 `client restore execution` filters：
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

生产 reconnect activation/assembly caller 仍未闭合：`P13ClientSessionStartSource` 保持 Fresh-only preload 入口，
`P13ClientSnapshotAssemblyMaterial` 与 `ProductionP13ClientSnapshotActivationFactory` 仍没有可达的 reconnect
existing-world materialization。generation provider full assembly、U59 native layout producer callback、真实
Reconnect 运行、双机 LAN/Steam、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release UI、Workshop 和唯一冻结
candidate 仍未验证。项目整体继续 **`PARTIAL / NO-GO`**。

## 当前批次：Reconnect activation owner graph 与 P13 activation close（2026-08-02）

本批把 reconnect 的 production caller、root publication 和 generation control 连接成一条 typed owner graph，并修正
client activation 在 carrier 缺失、native start 异常、Terminate 与 Release 时的状态边界。production source boundary
仍拒绝未解析 ABI 的旧 native transport 实现；该实现保持 fail-closed，不能被解读成 LAN/Steam 已可用。

### 18.37.1 真实 production owner 图

```text
ProductionPersistentRootComposition.PrepareOwners
  -> ClientSessionPorts.NativeWorldRebind
  -> ProductionClientReconnectActivationInputsFactory
       -> P13SealedArtifactLifecycle
       -> IProductionNativeRuntime
       -> LifecycleRegistry
       -> ICanonicalDeterministicStatePort
       -> SyncRegistry / ProposalRegistry
       -> IClientNativeWorldRebindProof
       -> IClientAppliedCheckpointStore
  -> ProductionP13SessionControlFactory
       -> ProductionClientReconnectActivationSlot
       -> ProductionClientSessionRuntimePublicationSlot
  -> P13GenerationControl.AdvanceClientAfterPump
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

`ProductionP13SessionControlFactory` 不再临时创建 reconnect source。它只接收 root composition 已构造的
`ProductionClientReconnectActivationSlot`、`IClientReconnectActivationInputsFactory` 和
`IClientSessionRuntimePublication`，按 generation 绑定一个 activation instance。`ProductionGenerationOwnerBundle`
保存同一组 slot、factory 和 publication owner；`BindRoot` 将 publication slot 绑定到唯一的
`MultiplayerPersistentRoot`。generation Release 要求 exact activation instance，并在 control owner release 后清除
activation slot，禁止旧 generation 的 reconnect caller 继续发布。

### 18.37.2 P13 client activation 的状态不变量

`P13ClientSessionActivationSlot` 现在把 carrier 缺失和 carrier 查询异常分开处理。carrier 暂不可用时恢复
`HelloArmed` 或 `ReconnectArmed`，下一次 pump 可以继续等待；查询抛出异常、native start 抛出异常、start 返回失败或
重复/非法 arm 时进入 `Terminal`，并通过 `Terminalize` 关闭 control。activation close 由
`ProductionP13SessionControl.TryCloseClientActivation` 统一执行，`Terminate` 和 `Release` 共用
`_clientActivationOwned` 与 `_clientActivationCloseIssued` 的 one-shot gate。

`AdvanceClientAfterPump` 只接受 `Started`、`AlreadyStarted` 和 `AwaitingHostCarrier`，然后触发 reconnect activation。
`Terminal`、`StartInFlight` 和 `Unarmed` 不会进入 reconnect publication。fresh preload 仍是 lifecycle bridge 的后续路径，
它不能绕过 reconnect slot，也不能把缺失 reconnect proof 转成 cold-start。

### 18.37.3 source boundary、持久化与 Release 约束

旧的 `Networking/Transport/P13NativeTransportFactory.cs` 位于 production compile exclusion 目录，其中引用的
Riptide/Steam lifecycle 不能形成当前 Release 的真实依赖闭包。production graph 使用
`Multiplayer/Integration/Transport/P13NativeTransportFactory.cs` 的 typed fail-closed implementation；在 exact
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
  `ProductionClientReconnectActivationInputsFactory` 和 `ProductionP13SessionControlFactory` 各有一个 production
  construction site；caller 由 root owner graph 提供。
- `release-audit-fixture`：13/13；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7。两者只
  证明 marker/source isolation，不替代真实 merged-DLL ABI 审计。
- 当前 Headless 全套 Release 入口做了一次 60 秒有界运行；在超时前观察到 immigrant RNG/reshuffle、retired
  deterministic bucket source 和 world-baseline root 四类既有失败，未形成全套通过证据，状态为 `UNKNOWN`。
- 真实 Release merged-DLL audit：exit 2，严格 resolver 需要的
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在。
  没有使用其它 Steam DLL 替代，也没有形成当前候选的真实 ABI/字节证据。

本批闭合了 reconnect activation 的 production owner/caller seam，并修正了 P13 activation close 的错误状态转移。
generation provider full composition、U59 native producer ingress、旧 native transport 的真实 ABI、真实 reconnect
游戏运行、双机 LAN/Steam、完整存档、两端 hash/RNG、Release UI、Workshop 与唯一冻结 candidate 仍未验证。项目
整体继续 **`PARTIAL / NO-GO`**。

## 当前批次：generation provider 12-owner ABI 收敛与真实缺口复核（2026-08-02）

本批只修正 generation provider 的 owner-shape 不变量，并重新核对 production composition 的真实调用链。它没有
把缺失的 provider owner 伪装成可用实现，也没有把 integration fixture 或 default/no-op source 接入生产数据面。

### 18.38.1 12-owner typed ABI

`ProductionGenerationProviderInputs` 现在固定为 12 个不可变 typed owner：

1. `ProductionGenerationSimulationFactory`；
2. `ProductionP13SessionControlFactory`；
3. `IP13GenerationCommandPlaneFactory`；
4. `IP13GenerationPublicationPort`；
5. `FreshHostGenesisBootstrapExecutor`；
6. `ICanonicalNativeLayoutPort`；
7. `IFreshHostGenesisOriginSource`；
8. `IFreshHostWorldRandomFactSource`；
9. `IP13FreshHostControlInputsFactory`；
10. `IClientSessionPreloadSource`；
11. `IP13ClientControlInputsSource`；
12. `IP13ClientSnapshotActivationFactory`。

reconnect activation 不再作为第 13 个平行 provider。`ProductionP13SessionControlFactory.ReconnectActivation`
暴露 root-owned 的 `ProductionClientReconnectActivationSlot`，由 `P13SessionActivationSources` 作为 session-control
的嵌套 owner 消费。这样 provider ID 集合仍保持 11 个闭合 ID，其中 `generation.client.session-start` 覆盖 client
preload、client activation 以及同一 session-control 下的 reconnect activation，避免重复计数和第二份 owner。

`ProductionGenerationProviderComposer` 的生产边界保持 one-shot、owner reference 唯一性和 provider-ID closure；它只
接受已经由 root 组合的 owner，不负责自行探测、反射构造或替换依赖。

### 18.38.2 真实 production composition 缺口

当前唯一可达的 production 调用链仍为：

```text
ProductionProcessTopology.ProcessCompositionGraph.Compose
  -> ProductionPersistentRootComposition.PrepareOwners
  -> ProductionGenerationProviderComposition.Compose
  -> ProductionGenerationRootComposition.Compose
  -> fail-closed typed root check
```

`ProductionGenerationProviderComposition.Compose` 在 root evidence 通过后仍明确抛出 fail-closed 异常，生产树中没有
`new ProductionGenerationProviderInputs(...)` 和 `new ProductionGenerationProviderComposer(...)` 的真实构造调用。
因此以下 owner 仍未从游戏边界接入，不能由测试对象或空实现代替：

- U59 `ProductionGenerationSimulationFactory` 的真实 simulation step-plan/state producer；
- `IP13GenerationCommandPlaneFactory` 的共享 transport、authority、simulator、planner 和 loop owner；
- publication、`FreshHostGenesisBootstrapExecutor`、fresh-host origin/random/control 以及完整
  `P13GenerationDependencies`；
- client preload、client control、client snapshot activation 的真实游戏构造来源；
- `ICanonicalNativeLayoutPort` 与当前 ONI 版本 native layout producer 的 exact declaring type、method、参数和版本指纹。

继续保持 fail-closed 的原因是：在这些 owner 真实闭合前，解除异常会把“root shape 正确”误报成“generation data plane
可运行”，反而越过 RWMT 式 command/tick 执行的核心不变量。

### 18.38.3 本批验证与验收边界

- Production Debug/Release build：exit 0；Release 生成 merged DLL，保留既有 framework reference-conflict warnings，
  无新的 compile error；构建任务按仓库既有 CopyDLLs 逻辑写入 dev mod staging，但没有冻结候选部署。
- Headless Release build：exit 0，0 warning，0 error。
- `generation-provider-closure-contract-red`：PASS。
- `generation-provider-composition-integration-contract-red`：PASS；明确输出 typed root blocker 仍 fail-closed，
  没有宣称 operational assembly。
- `p13-client-session-activation-contract-red`：PASS，证明 nested reconnect owner 的 activation seam 未被破坏。
- `generation-provider-operational-owner-contract-red`：RED；唯一 production caller 尚未构造 12-owner inputs，
  精确阻塞为 `exactly one production caller must construct ProductionGenerationProviderInputs`。
- `git diff --check`：通过。

真实 merged-DLL audit 仍未形成证据：resolver 要求的
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在，不能用
其它 Steam 安装目录 DLL 代替。双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release
UI、Workshop 和唯一冻结 candidate 仍未验证；项目继续 **`PARTIAL / NO-GO`**。本批没有 commit、push、部署或 Workshop
上传，任何源码、测试或文档变化都会使旧 candidate/hash 失效。

## 当前批次：reconnect activation failure terminal gate（2026-08-02）

本批关闭了 reconnect activation 的一个真实 Release/生命周期阻塞：reconnect runtime 的构造或 publication 抛错时，
异常不能绕过当前 P13 generation 的 terminal teardown，也不能让旧 generation 的 activation 在 Release 后继续发布。
这不是 reconnect 成功运行证据；它只把失败路径收敛到同一 owner 边界。

### 18.39.1 类型与调用链

`IClientReconnectActivation` 新增无参 `Close()`，表示当前 exact generation 的 activation gate 已进入关闭态。实现和
调用者保持 typed owner 图：

```text
ProductionP13SessionControl.TryPump
  -> AdvanceClientAfterPump
  -> IClientReconnectActivation.TryActivate
  -> CreateReconnectRebindStart
  -> CreateLiveRebind
  -> Publish
  -> exception
  -> ProductionP13SessionControl.Terminate
       -> exact reconnect Close
       -> ClientActivation.Terminate
       -> dispatch termination
       -> native transport stop
       -> coordinator termination / Release
```

`ProductionClientReconnectActivation` 在同一 gate 下拒绝已关闭 owner；`ProductionClientReconnectActivationSlot.Close`
只向当前 active owner 转发，不接受第二个 generation 或隐式替换。`TryActivate` 在 Close 等待期间保持同一 lock，因而不会
在 Release 已经开始后启动新的 publication。

### 18.39.2 失败、重连与 Release 不变量

- `ProductionP13SessionControl.TryPump` 对 transport/activation 异常先执行 `Terminate()`，成功后返回
  `P13TransportPumpResult.Faulted`；如果 terminal teardown 自身失败，则保留 fail-closed exception，不把 generation
  伪装成可继续运行。
- `Terminate` 与 `Release` 都先关闭 exact `_reconnectActivationInstance`，再关闭 client activation、dispatch 和
  native transport；close failure 与其余 teardown failure 聚合到同一个 terminal 错误。
- `Release` 只有在 `owner.ReleaseExact` 成功后才清除 reconnect slot；清除 slot 即使抛错，仍在 `finally` 中清除 owner
  引用。owner release 失败时不伪造 `_owner = null`，保持旧 generation 可诊断且 fail-closed。
- `ProductionSessionLifecycleBridge.TryActivateClient` 捕获 reconnect activation 异常，调用 coordinator 的 exact
  `TerminateP13Session` 后返回 `Rejected`，不落入 fresh preload fallback。
- Close gate 不写入新的 snapshot、checkpoint 或 journal；generation、projection、native proof 和 checkpoint 的
  identity 仍由原有 `CreateReconnectRebindStart`/`CreateLiveRebind` 合同校验。源码或测试变化会使旧 candidate/hash 失效；
  本批没有 commit、push、部署或 Workshop 上传。

### 18.39.3 本批源码与测试 ownership

production：

- `ONI_Together/Multiplayer/Integration/Runtime/ProductionClientReconnectActivation.cs`
- `ONI_Together/Multiplayer/Integration/Transport/P13GenerationControl.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs`

tests：

- `ONI_Together.HeadlessTests/ClientNativeWorldRebindReconnectReleaseGateContractTests.cs`
- `ONI_Together.HeadlessTests/ClientNativeWorldRebindProductionWiringContractTests.cs`

测试只检查 source-backed owner/ordering/terminal invariants，不用 fixture 构造 production reconnect，也没有降低已有
fail-closed 断言。

### 18.39.4 集中验证与状态

- Production Release build：exit 0，4 个既有 `System.IO.Compression`/`System.Net.Http` reference-conflict warnings，0
  error；ILRepack 重新生成 `ONI_Together.dll`。
- Headless Release build：exit 0，0 warning，0 error。
- `client-native-world-rebind-contract-red`：PASS；包含本批 Close gate、P13 pump teardown、bridge exception 和
  Release exact cleanup contract。
- `p13-client-session-activation-contract-red`：PASS；相邻 client activation 顺序未被异常收敛改动破坏。
- `generation-provider-closure-contract-red`、`generation-provider-root-wire-termination-contract-red`、
  `generation-command-plane-transport-contract-red`、`generation-provider-composition-integration-contract-red`：PASS；
  composition integration 明确保持 typed root blocker fail-closed。
- `generation-provider-operational-owner-contract-red`：RED，精确原因为没有唯一 production caller 构造
  `ProductionGenerationProviderInputs`；没有放宽此断言。
- `u59-native-producer-runtime-ingress-contract-red`、`u59-native-ingress-patch-contract-red`：PASS；U59 producer
  callback 仍保持 `UnavailableNoSafeHarmonyCallback`，没有用 speculative Harmony wrapper 代替真实 ABI。
- `release-audit-fixture`：13/13；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7；
  `git diff --check`：通过。
- 严格 `release-audit`：exit 2，当前 resolver 要求的
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在；没有
  使用 Steam 安装目录的其它 DLL 替代，因而没有真实 merged-DLL ABI/字节证据。
- 默认 Headless 全套离线入口只做有界运行，已有 immigrant RNG、deterministic bucket、world baseline 等历史失败/超时
  仍未形成全套通过证据，状态保持 `UNKNOWN`。双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、两端 hash/RNG、
  完整存档、Release UI、Workshop 和唯一冻结 candidate 仍未验证。

本批闭合的是 reconnect activation failure 到 P13 generation terminal/release 的 owner 边界，不是完整 RWMT
deterministic command/tick lockstep，也不是运行时 GO。项目整体继续 **`PARTIAL / NO-GO`**。

## 18.40 Release merged-DLL staged resolver 尝试（2026-08-02，后续审计判定未闭合）

本批曾把 Release merged-DLL resolver 记为已关闭；18.43 的依赖闭合审计推翻了该结论。旧记录把
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed` 当作 resolver 输入；该目录没有
`Assembly-CSharp.dll`。当前生产构建实际使用的 `Directory.Build.props.user` 指向 Steam 安装的 U59 `Managed`
目录。该目录不能直接作为可替换路径使用，必须先进入冻结候选的 release-input contract。

### 18.40.1 production 修正

`scripts/build_frozen_candidate.py` 原先已经把 `releaseInputs.gameDlls` 按 manifest 的文件名、长度和 SHA-256 复制到候选
私有 `inputs/game-libs`，并在 build 和 audit 前后复核字节；但调用 `ReleaseAssemblyAudit` 时漏掉了 CLI 要求的
`--managed-dir`。结果是严格 builder 即使拿到完整 ONI 依赖，也只能在 audit 参数解析阶段退出。

现在的调用链为：

```text
freeze-release
  -> bind current worktree tree hash
  -> bind fixed game DLL/publicized DLL names, sizes and SHA-256
build_frozen_candidate
  -> copy exact game DLL bytes to isolated inputs/game-libs
  -> build Debug/Release against that copy
  -> verify copied input directory again
  -> release-audit --assembly <staged merged DLL>
                   --marker-file <frozen marker set>
                   --managed-dir <isolated inputs/game-libs>
  -> bind audit JSON to source tree hash and Release DLL SHA-256
```

resolver 不再读取调用者原始 Steam 路径，也不接受 fixture substitute。调用者路径在 staging 后变化，不会改变 audit
输入；staged `Assembly-CSharp.dll` 与 `Assembly-CSharp-firstpass.dll` 的 digest 必须继续等于冻结 manifest。

### 18.40.2 当前依赖与 PublicizedAssembly 证据

本批绑定的 Steam `Managed` 输入来自
`/Users/eric/Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed`：

- `Assembly-CSharp.dll`：13,917,696 bytes，SHA-256
  `9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095`；
- `Assembly-CSharp-firstpass.dll`：2,774,528 bytes，SHA-256
  `a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397`；
- Steam app manifest build id：`24423041`。

两个 checked-in publicized 输入也由同一组普通程序集使用仓库锁定的
`BepInEx.AssemblyPublicizer.Cli 0.5.0-beta.2` 重新生成。临时输出与仓库文件逐字节一致：

- `Assembly-CSharp_public.dll`：SHA-256
  `58ee5b1f5461313e84acb5412e7d2a218dd320c0343ee2da7e0bd0d06da5d417`；
- `Assembly-CSharp-firstpass_public.dll`：SHA-256
  `92a995175782bd4400c02053982915094bf72e85da55b7b1852ecdc2a3aaf8c6`。

冻结 manifest 仍诚实保留 `publicizedProvenance.derivationVerified:false`，因为当前 schema 只把 publicized 字节独立
hash-bind，没有把本次外部重放过程作为候选内部 artifact。逐字节重放结果是本 session 的额外证据，不能改写 manifest
已经声明的证明范围。

### 18.40.3 冻结候选与真实 merged-DLL audit

唯一冻结候选位于 `/tmp/oni-release-candidate.g9chKZ`，没有复制到 mod 目录，也没有生成 Workshop stage：

- source tree：`0b024e999a6931d41d68763dd63aeb059048639e`；
- freeze archive SHA-256：`489e16ad0715c44881890e9b542bed4ed917f580ea1da19f638522cd0307c696`；
- freeze manifest SHA-256：`0beed9f49b3600c711bb7771867a0d2b0a87881cafa53328f73a8665e7154330`；
- Release merged DLL SHA-256：`05953f63dad69d7b17e5f8e48bba455c7770af727d3ef9b7d9c03e0853667cf8`；
- audit JSON SHA-256：`79478e3efe6b7d852932df268759b6811dae65db972c78db54a995b388b01fad`。

`build_frozen_candidate.py verify` 对 tree 和 Release DLL 返回 `verified:true`。真实 audit JSON 返回
`success:true`、protocol 13、assembly version `1.10.0.0`；五个 P13 manifest type 全部存在，legacy packet、非 embedded
resource、forbidden type/string/symbol 均为空。该证据来自冻结树生成的合并 DLL和候选私有 Managed staging，fixture
没有参与 production verdict。

### 18.40.4 测试与剩余 NO-GO

- 独立测试 agent 新增 `test_release_audit_uses_hash_verified_staged_managed_directory`；修复前因缺少
  `--managed-dir` RED，修复后 GREEN。
- `scripts.test_build_frozen_candidate` 为 `20/21`。唯一失败是已有测试对 `validationInputs` 的 expected set 未包含现行
  `forbiddenMarkerSet`；它不影响本批 resolver 参数和候选真实 audit，但相邻脚本全绿证据尚未形成。
- generation provider operational composition 仍缺真实 owner graph；U59 native producer callback 仍缺 exact runtime
  ABI/provenance；typed registration 仍不能按完整 production 交付计算。
- 双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、完整存档、两端 hash/RNG、Release UI、Workshop package/upload
  都未验收。

因此，本节只能证明候选 staging 和 audit CLI 可以读取一组显式依赖，不能证明当前 resolver 要求的 exact game layout、
PublicizedAssembly 派生关系和真实 merged-DLL ABI 已闭合。该核心阻塞恢复为 **`OPEN / NO-GO`**；项目整体仍是
**`PARTIAL / NO-GO`**。没有
commit、push、部署、Workshop 打包或上传。

## 18.41 U59 原生 bucket 布局观察批次（2026-08-02，后续审计判定未闭合）

本批只收束了 `StateMachineUpdater.AddBucket` 的布局观察 owner。18.43 的完整 firstpass IL 审计证明，该 postfix 无法恢复
ordinary、batch、state 的 producer identity、loop ordinal 和 state update-table/action identity，因此不能把它计作 U59 native
producer 数据面闭合，也不能把 layout observation 改名为 producer provenance。

### 18.41.1 先否定旧生产者模型

Steam U59 的五个旧候选 MethodDef 实际位于 `Assembly-CSharp-firstpass.dll`，不是主 `Assembly-CSharp.dll`。本批复核的
firstpass 输入为：

- SHA-256：`a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397`；
- MVID：`d1331fd2-ec41-4db9-aebd-95f197063e59`；
- `StateMachineUpdater.AddBucket(UpdateRate update_rate, BaseUpdateBucket bucket)` token：`0x06000961`。

真实 IL 证明 `producerSlot` 位于 `ManifestEntry` 或 `InternalUpdate` 的循环局部变量中；它不等于 bucket 所在 frame 的当前
索引。`UpdaterManager.Add`、`Schedule`、`RegisterBatchUpdate`、`StateMachineUpdater.AddBucket` 和
`BucketGroup.AddBucket` 的任一标准 prefix/postfix 都不能独立恢复完整 caller family、producer identity 和循环 ordinal。
因此旧的五 target provenance 方案被删除，协议不再序列化 `ProducerSlot`、update-table index、action ordinal、bucket count
或推断出的 scheduler family。

### 18.41.2 唯一可证明的 canonical layout

当前观察边界只有成功完成的 `StateMachineUpdater.AddBucket`。其 postfix 从实际对象图读取：

```text
bucket.GetType().FullName
bucket.name
UpdateRate
simBucketGroups 中按引用定位的 group index
bucket.frame
bucketFrames[frame] 中按引用定位的 frame-local slot
```

这些字段共同描述已经写入游戏原生 bucket graph 的 canonical layout。`ObservationKind` 只有
`BucketRegistration` 一个值；`GlobalOrder` 是 manifest 中的观察顺序，`StableKey` 只由 target MVID/token 与上述真实布局
字段派生。它们不表示调用者 provenance。

`U59NativeLayoutProducerIngress` 在 postfix 捕获完整事实后，通过
`U59NativeLayoutProductionSession.RecordBucketRegistration` 一次性进入 transaction。旧的
`Begin -> EnterStateMachineSink -> EnterBucketGroupSink -> Complete` 人工 stage 和 permit 已删除；successor 比较也改成
layout identity，不再使用 provenance 表述。若原 `AddBucket` 抛异常，finalizer 保留原异常并把 layout session 标记为
recovery-required；失败调用不会生成 registration。

### 18.41.3 production owner 与 generation 边界

唯一 ownership 链为：

```text
U59ProductionNativeRuntime
  -> U59NativeLayoutRuntime
     -> U59NativeLayoutPort
     -> U59CanonicalSimulationStatePort
     -> U59NativeLayoutProductionSession
     -> U59NativeLayoutProducerIngress
  -> U59ProductionBoundary.Install(same ingress)
  -> U59HarmonyBootstrap.InstallPrepared
  -> exact AddBucket prefix/postfix/finalizer
```

fresh collection 在 Harmony 安装前绑定；generation identity 只在 `SealFresh(generation)` 时附着，避免在游戏构造 bucket graph
之前虚构 generation。后续 successor 仍通过同一 layout port/session 执行 transition。这个 root 是 process-lifetime owner；它
不是任意重建的 per-generation catalog。

### 18.41.4 离线证据与严格边界

- Release production build：成功，merged DLL 生成；仅保留既有 `System.IO.Compression` / `System.Net.Http` assembly
  conflict warnings，0 error；验证输出定向到 `/tmp/oni-together-validation-stage`。
- Headless Release build：成功，0 warning，0 error。
- `u59-native-layout-producer-contract-red`：PASS；锁定唯一 observation kind、真实 layout 字段、原子 record，并禁止旧
  producer slot/family/stage。
- `u59-native-producer-runtime-ingress-contract-red`：PASS；锁定 Steam firstpass ABI、参数名 `update_rate`、共享 ingress
  identity、postfix observe 与 finalizer abort。
- `u59-native-ingress-patch-contract-red`：PASS；锁定 exact target、shared ingress、安装顺序与 teardown。
- 默认 Headless 全套最终为 `103/113 passed`、exit 1；本批相关的
  `U59 native layout contracts fail closed across schema and transitions`、producer/session、runtime ingress 和 patch wiring
  均 PASS。其余 10 项失败位于 repository-root/已删除旧路径、catalog classification、legacy authority、entity reservation
  与 world/entity tail lifecycle 合同，不在本批生产修改范围；没有降低或删除这些断言。

本批没有启动或重启 ONI。Harmony 在 ONI Mono 中的真实安装、fresh/successor bucket 数量、两端 manifest digest、异常
路径、完整存档、LAN/Steam、reconnect、Release UI 和 Workshop 仍未验收。源码已经变化，18.40 的冻结候选立即失效；
没有生成、部署或上传新候选。

因此，本节只证明一个窄的 post-mutation layout observation seam；U59 native producer 核心阻塞仍是
**`OPEN / NO-GO`**，游戏运行状态是 **`UNKNOWN / NO-GO`**，项目整体继续 **`PARTIAL / NO-GO`**。

## 18.42 typed registration production owner 与 planner provenance 迁移批次（2026-08-02，未完成）

本批建立了 typed registration 的生产模型和 planner provenance 方向，但没有形成可采信的最终 production/test 交付。
真实 U59 catalog 无法完成 `Create()`，69-binding runtime graph 没有在 exact main/firstpass ABI 上实例化成功；因此 typed
registration 必须按 **`PARTIAL / NO-GO`** 计算。

### 18.42.1 method registration 的封闭模式

`SyncMethodRegistration` 不再用“是否存在 proposal route”隐式区分入口，而是必须携带一个封闭的
`SyncMethodRegistrationMode`：

- `ClientProposal`：保存 canonical `ProposalRegistryId -> RegistryId` route；允许一个 proposal 对应多个合法输出，也允许
  U59 ingress 使用多个互异 proposal 的 exact route；
- `HostNativeObservation`：只保存 execution registration id，类型上不能携带或伪造 proposal id。

两种模式共同进入 `SyncPatchRegistryBuilder.AddMethod`，由同一 canonical identity、contract fingerprint、重复 binding、重复
fingerprint 和 freeze-after-mutation 规则约束。现有 U59 binding 共 69 个：67 个 client-proposal binding、2 个 incubation
host-native observation binding。factory 对每个 binding 只执行一次 `AddMethod`；host observation 不再只做 shape check 后跳过。

`HarmonySyncBridge` 的两条入口都先查询同一 frozen patch registry。client 路径比较 descriptor、mode、proposal id 和 execution
id；host observation 路径比较 descriptor、mode 和 observation execution id。任一不匹配均在 native mutation/admission 前拒绝。
当前没有真实 U59 field/delegate ingress，因此 production registry 中保持零 field/delegate registration；没有制造 adapter、扫描
注册或默认 route。

### 18.42.2 planner fingerprint 与持久化边界

`HostCommandPlannerRegistry` 现在按 proposal id 排序，并把以下三项写入 canonical identity：

```text
proposal registry id
proposal contract type identity
concrete planner adapter type identity
```

得到的 `SyncRegistryFingerprint` 进入 `P13FrozenBootstrapPolicy`。policy provenance replay 重新从唯一
`ProductionRegistrationSourceBundle` 冻结 catalog，并同时 exact compare execution、proposal 和 planner 三个 fingerprint；planner
不再是未证明的旁路。frozen manifest 也编码 planner fingerprint，因此 client hello 对完整 manifest 的 byte equality admission
会拒绝 planner graph 漂移。

semantic state contributor 升级为 `registry.fingerprints/v3`，顺序写入 execution、proposal、patch、planner 四个 32-byte digest。
`ProductionProtocolGraph` 和 `U59ProductionNativeRuntime` 传递同一个 `Catalogs.Planners.Fingerprint`，没有 default、fallback 或第二
份运行 registry。snapshot/checkpoint 原有 proposal/execution identity 不改变；planner/patch 继续通过 frozen manifest admission 和
semantic snapshot hash 绑定，而不是扩张 reconnect DTO。

### 18.42.3 编译后测试与真实 U59 边界

HeadlessTests 新增对 production project 的直接引用，typed registry、production source bundle、planner fingerprint 和 semantic
v3 contributor tests 实际实例化 production 类型，不再以 `File.ReadAllText/Contains` 作为通过依据。集中验证结果：

- production Release build：exit 0；4 个既有 `System.IO.Compression` / `System.Net.Http` reference-conflict warnings，0 error；
- Headless Release build：exit 0；同一 production reference warnings，0 error；
- `Common/Syncing patch registrations`：`1/1 passed`；
- `production registration sources`：`1/1 passed`；该测试同时证明 planner fingerprint 对相同 graph 稳定、对 proposal id 或
  concrete planner type 变化敏感，并逐字节读取 semantic v3 的四个 digest；
- 相邻 `Common/Syncing registries`、`production topology`、`client snapshot/tail pipeline`：均 `1/1 passed`。

最初 U59 integration 报告 `58ee...` hash mismatch，根因是测试 resolver 先加载了 publicized DLL，再把 publicized 字节错误送入
真实游戏 ABI guard。修正为游戏运行时 assembly 优先后，真实 Steam `Assembly-CSharp.dll` 的 SHA-256
`9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095` 通过；随后测试在
`save.save` 暴露真实 target catalog mismatch：期望的
`SaveLoader.Save(string, bool, bool) -> void` 在该 assembly 中解析为 0 个 exact match。因此 69-target actual graph 仍是
**NO-GO**，不能用 synthetic binding 或 publicized fixture 代替。

默认 Headless 全套在首个既有 immigrant rehydration MethodInfo mismatch 后没有形成最终计数，不能声称全套通过。Release
merged-DLL audit 仍要求
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 的 exact resolver layout；
该文件不存在。Steam DLL 只用于本批实际游戏 ABI target 检查，不替代 Release resolver、PublicizedAssembly provenance 或最终
merged-DLL 字节证据。

本批没有启动或重启 ONI，没有创建冻结候选，没有 commit、push、Workshop 打包或上传。两次 subagent/ProjectReference build
越过既定集中部署边界，实际把非冻结 Release DLL 复制到了 dev mod 目录；该目录内容不是候选，必须在下一冻结候选部署前由
明确 staging、hash 校验和原子替换覆盖，不能用于运行验收。源码已变化，所有旧候选继续失效。

## 18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）

本节覆盖 18.40、18.41 和 18.42 中与完成状态冲突的旧结论。当前准确判定如下。

| 阻塞 | 当前证据 | 缺失的完成证据 | 状态 |
|---|---|---|---|
| generation operational owner | 11-provider typed contracts、slot 和 fail-closed composition 已存在；production composition 仍在 root evidence 后无条件抛异常，pre-generation tick facts、shared simulation owner、control transport authority 和 client projection/preload 形成四个未解 constructor cycle | 唯一 production caller 消除四个 cycle，构造 12 个 typed property，原子闭合 11 个 provider id 并被 persistent root 消费 | `OPEN / NO-GO` |
| U59 native producer 与 exact catalog | Steam U59 静态 IL 已定位三类 producer 的 caller scope 和两个 loop callback 点；当前 production 仍只有 `AddBucket` layout observation，无法生成 caller provenance。116 项 declaring-assembly catalog 与 69 binding 的安装收据也未闭合 | ordinary、batch、state 三类 callback 在 exact IL fingerprint 上安装并产生完整 provenance；116 项 catalog 全部 exact resolve；69 binding 实例化、安装并与 installed target set 相等 | `OPEN / NO-GO` |
| Release merged-DLL dependency closure | fixture 和 staging 能验证审计策略与显式输入；当前 resolver 要求的 `unity.Klei.../Managed/Assembly-CSharp.dll` 不存在 | exact resolver layout、真实/Publicized 派生证明、依赖闭包、merged DLL ABI 和禁止符号字节证据绑定同一冻结候选 | `OPEN / NO-GO` |
| typed registration | mode、planner fingerprint 和对象级局部 contract 已落地 | exact U59 ABI 上的完整 production registry、Harmony install、持久化 fingerprint 和独立测试交付 | `PARTIAL / NO-GO` |

每个 session 只能在至少一个前三项核心阻塞达到本节定义的关闭条件后结束。清除旧路径、补 fixture、通过局部对象测试、输出
只读审计或把 terminal fail-closed 写得更明确，都不算关闭核心阻塞。若本 session 没有形成该证据，任务继续保持 active。

### 18.43.1 顶层 module 与唯一构造顺序

```mermaid
flowchart TD
  ABI["U59GameAbiManifest\nmain + firstpass + Unity assemblies"] --> CATALOG["U59HarmonyTargetCatalog\nactive sync/native targets only"]
  CATALOG --> PATCH["SyncPatchRegistry\nmethod mode + exact target fingerprint"]
  PATCH --> POLICY["P13FrozenBootstrapPolicy\nexecution + proposal + patch + planner + ABI"]
  POLICY --> GEN["ProductionGenerationAssembly\n11 root-owned providers"]
  GEN --> ROOT["MultiplayerPersistentRoot"]
  ROOT --> HOST["Host authority command/tick/journal"]
  ROOT --> CLIENT["Client snapshot + exclusive tail + receipt"]
  ABI --> RELEASE["ReleaseDependencyClosure\nexact layout + publicized derivation"]
  POLICY --> RELEASE
  RELEASE --> CANDIDATE["FrozenCandidate\nmerged DLL + audit + package manifest"]
```

构造顺序固定为：读取并解析 ABI manifest；解析 active target catalog；冻结 typed registry；冻结 P13 manifest；组合 generation
providers；创建 persistent root；最后安装 Harmony。任何一步失败都发生在 native mutation、transport activation 和 session
publication 之前。`ProductionBuildFacts` 不得再次创建 catalog，Release audit 也不得自行选择另一组游戏程序集。

### 18.43.2 `U59GameAbiManifest`：一个 catalog、多个 declaring assembly

新增 `GameBridge/U59/Abi` 目录，承载以下不可变类型。

| 类型 | interface | implementation 责任 | 禁止行为 |
|---|---|---|---|
| `U59AssemblyIdentity` | assembly role、name、version、MVID、length、SHA-256 | 从已解析的 exact 文件或已加载 assembly 捕获身份 | 用主 DLL hash 代替 firstpass/Unity identity |
| `U59MethodContract` | target id、declaring assembly role/type、static/instance、method、generic shape、return、参数类型与 metadata 参数名 | 定义一个精确 native ingress；可附 MethodDef token 作为该 U59 build 的证据 | method-name-only、继承链猜测、忽略 return type |
| `U59FieldContract` | declaring assembly role/type、field/property kind、name、value type、token | 绑定 native layout 所需的真实 member kind | 把 property 名交给 field resolver，或用相邻字段替代缺失字段 |
| `U59ResolvedMethod` | contract、`MethodInfo`、declaring assembly identity、canonical fingerprint | 在一个位置完成 exact resolve，并保存后续 Harmony/registry 共用的结果 | caller 再次反射解析；按 target id 拼主 DLL hash |
| `U59GameAbiManifest` | `Resolve()`、`Fingerprint`、按 role 暴露 assembly identity | 一次解析 main、firstpass、Unity assemblies 及所有 active method/field contracts | 在 BuildFacts、Harmony、test resolver 各建一份 catalog |

`U59GameAbiManifest.Fingerprint` 按 assembly role 排序，写入每个 assembly identity，再按 target id 写入 method/field canonical
identity。P13 frozen manifest、semantic snapshot contributor、candidate manifest 和 Release audit 都消费同一个 digest。源码变化或
任一游戏程序集字节变化会使旧候选失效；reconnect peer 的 manifest byte equality 会在 native rebind 前拒绝 ABI 漂移。

当前 116 个 target 的修正必须按整类 ABI 不变量完成：

- main DLL 7 个 mismatch 同批修正：`save.save` 返回 `string`；`game.start-delayed` 使用 `System.Action`；
  `building.build` 使用 `Storage`；`building.try-replace-tile` 包含尾部 `layer`；`social.schedule.shift` 返回 `bool`；两个 fossil
  action 使用真实 `OnExcavateButtonPressed`；
- firstpass 的 `KInstantiate` overload-set 只比较 catalog 明确登记的四个非泛型 overload，generic MethodDef 另行记录，不能用
  `actual.Length == 4` 代表 ABI；
- 删除 `BucketGroup.subTickCount` 假字段。canonical simulation cursor 必须从 U59 真实状态变量推导并写清语义；找不到等价状态时
  对应 state contributor 保持 unavailable，不能挪用 `nextUpdateIndex`；
- bucket name 统一绑定 `BaseUpdateBucket.<name>k__BackingField` 或真实 property getter，contract 中明确 member kind；
- catalog fingerprint 使用实际 declaring assembly identity。main、firstpass、Unity target 不能共享一个伪造前缀。

### 18.43.3 `U59HarmonyTargetCatalog` 与 typed registration

`U59HarmonyTargetCatalog` 降为 `U59GameAbiManifest` 的只读投影。它只暴露被 production consumer 使用的精确 target，并为每个
target 标注 consumer role：`HarmonyIngress`、`HarmonyLifecycle`、`NativeProducer` 或 `NativeRuntimeCall`。consumer role 进入
catalog fingerprint，避免一个未安装的声明被计作同步入口。

`U59SyncPatchRegistryFactory` 只消费 `HarmonyIngress` 和 `NativeProducer`。每个 `SyncMethodRegistration` 同时携带：

```text
SyncMethodDescriptor
SyncMethodRegistrationMode
proposal route 或 host-observation execution id
U59ResolvedMethod.CanonicalFingerprint
```

69 binding 是预期数量，不是完成证据。完成证据要求 factory 在 exact U59 manifest 上构造 frozen registry，67 个
`ClientProposal` 和 2 个 `HostNativeObservation` 均能反查同一个 resolved target；Harmony 安装后再核对 installed target set 与
registry set 相等。field/delegate registration 继续为零，直到存在真实 production consumer。

`social.schedule.shift` 的 `bool` 返回值需要显式 disposition adapter。Prefix 拒绝原生执行时必须设置与本地 UI contract 一致的
`__result`；该返回语义同时进入 registration fingerprint。其它返回值 target 采用同一规则，不能逐报错补 `ref __result`。

### 18.43.4 U59 producer 数据面的精确 owner

本小节覆盖 6.2、11、18.41 中旧的 `ManifestEntry` slot emitter、两级 sink permit 和 AddBucket-only provenance 设计。当前 producer
设计由 Steam U59 的 method body 决定。18.41 的 `StateMachineUpdater.AddBucket` postfix 继续承担已写入 bucket graph
后的 layout observation；它只知道 `groupIndex`、`bucket.frame` 和 frame-local slot，无法恢复 caller family、closed generic identity、
producer name 或循环 ordinal。该 observation 不再承担 provenance owner。

#### 18.43.4.1 current static fact

当前静态 IL 已证明三条 producer 路径：

| family | caller scope | loop callback method | exact injection anchor |
|---|---|---|---|
| ordinary | closed `SimAndRenderScheduler.Schedule<T>` invocation | firstpass `SimAndRenderScheduler.ManifestEntry<T>`，MethodDef token `0x06000933` | 每个 bucket 的 `AddBucket` 成功返回后、loop ordinal 自增前 |
| batch | closed `SimAndRenderScheduler.RegisterBatchUpdate<UI,T>` invocation | 同一个 firstpass `ManifestEntry<T>`，token `0x06000933` | 每个 bucket 的 `AddBucket` 成功返回后、loop ordinal 自增前 |
| state | closed main ``GameStateMachine`4/State.InternalUpdate``，MethodDef token `0x06009226` | 该 `InternalUpdate` method body 内的 bucket loop | bucket 写入目标数组的 `stelem` 后、loop ordinal 自增前 |

`Schedule<T>` 和 `RegisterBatchUpdate<UI,T>` 只建立 caller scope。ordinary 与 batch 都在 `ManifestEntry<T>` 内逐 bucket 发出 callback；
scope 提供 family、closed generic identity、producer name、rate 和 load-balance，callback 提供当前 loop ordinal 与刚完成的 bucket。
`InternalUpdate` 同时持有 state caller scope 与 loop locals。target callback contract 要求显式传入 runtime state identity、
base-state identity、update-table/action identity、bucket count、loop ordinal 和刚写入的 bucket；缺少任一事实时停止安装。

prefix/postfix 不能读取上述 loop locals。`UpdaterManager.Add`、`Schedule<T>`、`RegisterBatchUpdate<UI,T>`、
`StateMachineUpdater.AddBucket` 和 `BucketGroup.AddBucket` 的标准 Harmony wrapper 都不能单独构造 provenance。
当前 production 仍使用 AddBucket-only observation；因此当前状态保持 `OPEN / NO-GO`，静态 IL 定位不得写成 runtime 安装完成。

#### 18.43.4.2 target class graph

`GameBridge/U59/Simulation/Producer` 由 process-owned `U59NativeProducerRuntime` 统一持有：

```text
U59NativeProducerRuntime                         # process lifetime owner
  -> U59GameAbiManifest                          # single resolved ABI instance
  -> U59NativeProducerTargetCatalog              # exact methods, tokens, IL fingerprints
  -> U59NativeProducerInstaller                  # one Harmony owner and install receipt
  -> U59NativeProducerScopeStack                 # synchronous caller scopes
  -> U59NativeProducerTransaction                # one world/layout collection attempt
  -> U59NativeLayoutProductionSession            # fresh/successor/restore value-state owner
  -> U59NativeProducerSnapshotPort               # sealed body/digest capture and restore proof
```

| 类型 | public seam | 责任 | fail-closed condition |
|---|---|---|---|
| `U59NativeProducerTargetCatalog` | `Resolve(U59GameAbiManifest)` | 保存两个 exact callback MethodDef、closed scope target、declaring assembly identity、MVID、signature、token、method-body fingerprint 和 injection-anchor fingerprint | assembly、token、signature、generic shape、IL body 或 anchor 任一不一致 |
| `U59NativeProducerInstaller` | `Prepare(catalog, callbacks)`、`InstallPrepared()` -> `U59NativeProducerInstallReceipt` | 先冻结 patch-plan fingerprint；persistent root 完成后、native mutation 前一次安装全部 scope wrapper 和两个 loop callback；安装后核对 Harmony owner、target、callback count 与 catalog | 部分安装、重复 owner、open generic target、installed set 不相等 |
| `U59NativeProducerScopeStack` | `EnterScheduler(...)`、`EnterBatch(...)`、`RequireCurrent(...)`、`Exit(...)` | 保存当前同步 caller 的 family 和 closed identity；按 thread、invocation id 和严格 LIFO 约束嵌套调用 | callback 无 scope、family 错配、跨线程、重复 exit、异常后残留 scope |
| `U59NativeProducerCallbacks` | `OnManifestBucket(...)`、`OnStateBucket(...)` | 把 loop locals 转成 typed `U59NativeProducerObservation`；每个成功 bucket 只发一次 | callback 位于 mutation 前、ordinal 缺失、bucket 为空、重复 emission |
| `U59NativeProducerTransaction` | `Begin(kind, expected?)`、`Record(observation, layout)`、`Seal()`、`Abort(error)` | 将 producer observation 与 AddBucket layout observation 按 bucket identity 一次配对，并生成 canonical ordered body | provenance/layout 零配对、多配对、顺序漂移、异常调用产生 entry |
| `U59NativeLayoutProductionSession` | `BeginFresh`、`BeginSuccessor`、`BeginSnapshotRestore`、`RebindExistingWorld`、`Seal`、`Teardown` | 管理 layout epoch、generation bind、predecessor/expected manifest 和 terminal state | 在 sealed epoch 原地追加、跨 generation 复用 transaction、recovery-required 后继续 |
| `U59NativeProducerSnapshotPort` | `CaptureSeal()`、`ValidateAndBind(snapshotSeal)` | 持久化 ABI/catalog/install/body digest，并在 native cursor restore 前验证 | 任一 digest、epoch、generation 或 ordered body 不相等 |

`U59NativeProducerRuntime` 构造时只接受同一个 `U59GameAbiManifest` 与 Harmony owner。构造阶段冻结 target catalog 和 patch-plan
fingerprint，状态停在 `Prepared`；persistent root 创建完成后调用一次 `InstallPrepared()`，成功 receipt 把状态推进到 `Installed`，
此后才开放 collection API。`ProductionBuildFacts` 和 P13 policy 在安装前读取 ABI、catalog 与 patch-plan fingerprint；snapshot、
reconnect proof 和 Release audit 在安装后读取同一 runtime 的 install receipt。所有 consumer 禁止重新 resolve catalog 或创建第二个
producer runtime。

#### 18.43.4.3 scope、callback 与 transaction 顺序

ordinary/batch 调用顺序固定如下：

```text
Schedule<T> or RegisterBatchUpdate<UI,T> prefix
  -> Enter scope(family, closed generic identity, producer facts, invocation id)
  -> ManifestEntry<T> bucket loop
     -> native AddBucket returns successfully
     -> OnManifestBucket(invocation id, loop ordinal, bucket)
     -> ordinal++
  -> source postfix/finalizer exits exact scope
```

state 调用不借用 scheduler scope：

```text
closed GameStateMachine`4/State.InternalUpdate
  -> establish state invocation identity
  -> create/update bucket loop
     -> stelem writes bucket into the native target array
     -> OnStateBucket(state facts, loop ordinal, bucket)
     -> ordinal++
  -> finalizer closes or aborts the invocation
```

callback 只接受 transpiler 显式传入的 locals。stack trace、post-hoc bucket scan、rate-to-interface map、frame-local slot 反推和
generic declaring type 猜测均不进入 canonical identity。scope finalizer 保留原游戏异常，同时把 transaction 标记为
`RecoveryRequired`；失败 bucket 不产生 observation。scope 未清空时禁止 seal、successor、snapshot capture 和 teardown。

#### 18.43.4.4 fresh、successor、reconnect 与 snapshot

- fresh world：runtime 在首个受控 native registration 前 `BeginFresh(layoutEpoch)`。collection 只记录未绑定 generation 的 ordered
  body；`SealFresh(generation)` 才写入 canonical generation、ABI/catalog/install receipt 和 manifest digest。
- successor world：global cut 之前的 typed layout-transition command 打开 `BeginSuccessor(predecessorSeal, nextEpoch)`。新 world 独立
  collection；seal 要求 predecessor policy 允许的 canonical identity 变化，并产生新的 snapshot/hash lineage。旧 sealed body 不变。
- snapshot restore：`BeginSnapshotRestore(expectedSeal)` 在 native graph 重建前验证 ABI/catalog/install fingerprint，重建时收集完整
  producer body，ordered equality 成功后才恢复 bucket cursor、tail cursor 和 Ready 状态。
- existing-world reconnect：`RebindExistingWorld(snapshotSeal)` 不重新收集、不创建 successor。它验证 live sealed body、generation、
  epoch 与 snapshot seal 后重绑 connection identity；验证完成前禁止 tail replay、native mutation 和 Ready publication。
- snapshot capture：只允许 sealed、scope-empty、transaction-empty 的 session。snapshot 同时保存 ABI manifest fingerprint、producer
  catalog fingerprint、install receipt fingerprint、layout epoch、generation、ordered producer body digest 和 native cursor digest。

fresh、successor、snapshot restore 和 existing-world reconnect 共用一个 process runtime，但每次只允许一个 active session。断线不
销毁 process runtime；world teardown 结束 session 并清除所有 scope/transaction value。teardown 发现 active scope、未配对 observation
或 recovery-required transaction 时返回 terminal failure，后续 generation 不得复用该 runtime。

#### 18.43.4.5 Release 与完成 gate

Release candidate 的 audit JSON 必须记录两个 callback MethodDef 的 declaring assembly identity、MVID、token、canonical signature、
method-body fingerprint、injection-anchor fingerprint，以及 scope targets 和 `U59NativeProducerInstallReceipt`。merged DLL audit 还要证明
transpiler callback、runtime 和 receipt 来自 Release production graph；Debug-only AgentBridge、旧 AddBucket-provenance 名称、测试 fixture
或第二个 Harmony owner 出现在 merged bytes 时直接拒绝候选。

U59 producer 数据面只在以下证据齐全时关闭：

1. exact Steam U59 manifest 解析两个 callback method 与全部 closed scope target，116 项 catalog 同时 exact resolve；
2. transpiler 对 exact method-body/anchor fingerprint 安装，反汇编后的 callback 位置分别位于 `AddBucket` 后、ordinal++ 前，以及
   `stelem` 后、ordinal++ 前；
3. ordinary、两个 stock batch 与代表性 closed state runtime probe 逐 bucket 得到 exactly-one provenance/layout pair；异常、direct sink、
   unknown specialization、duplicate install 和 fingerprint drift 全部在 mutation/publication 前失败；
4. 69 binding 的 frozen registry 与 Harmony installed target set 相等；ABI/catalog/patch-plan fingerprint 进入 P13 manifest，install
   receipt fingerprint 进入 snapshot、reconnect proof、state hash 和 Release audit；
5. fresh、successor、snapshot restore、existing-world reconnect、teardown 的状态转换通过独立测试，再完成双机 LAN/Steam、重连、
   两端 manifest/hash 与 Release UI 验收。

当前只具备两个 callback token 与 injection anchor 的静态 IL 定位事实，上述五项 gate 均未满足。尚无 transpiler production code、
安装 receipt、runtime probe、persistence wiring 或游戏内验收。U59 native producer 与 exact catalog 继续为
**`OPEN / NO-GO`**，游戏运行状态为 **`UNKNOWN / NO-GO`**。

### 18.43.5 generation operational owner：冻结设计与当前阻断

本小节覆盖 18.22 与 18.38 的 generation completion 设计。当前 production 已把 root-owned slots、12 个 typed provider property 和
11 个 provider id 写成显式类型；
`ProductionGenerationProviderComposition.Compose(preRoot, owners)` 通过 root evidence 后仍无条件抛异常。继续填 constructor 参数会
形成四个 cycle：fresh simulation 缺 pre-generation native-step/tick facts；role loop 同时被 simulation 与 command plane 持有；
`ProductionAuthorityRuntimePorts` 需要 control 内创建的 transport directory/publisher；client control 创建 projection，而 preload 又依赖
该 projection。以下设计先消除四个 cycle，再允许唯一 composer 绑定。

#### 18.43.5.1 pre-generation native-step/tick facts source

`IFreshGenesisNativeStepPlanSource` 不能由 active generation simulation、control、command plane 或本地 `Time.deltaTime` 实现。
target owner graph 为：

```text
U59ProductionNativeRuntime
  -> U59NativeTimingAbiReceipt
  -> ProductionPreGenerationNativeTickFactsSource       # process owner
       -> PreGenerationNativeTickFacts                  # immutable value
       -> ProductionFreshGenesisNativeStepPlanSource
            -> CanonicalNativeStepPlan(origin generation)
```

| 类型 | seam | 持有事实 | 禁止依赖 |
|---|---|---|---|
| `U59NativeTimingAbiReceipt` | `Capture()` | exact `Game.SimEveryTick(float)` ABI、accumulator schema、plan schema、declaring assembly fingerprint | generation、session、transport、local clock |
| `PreGenerationNativeTickFacts` | immutable value | game build/ABI fingerprint、plan schema/version、host-authored tick cadence inputs、source fingerprint | active simulation state、default/fixed/zero delta |
| `IPreGenerationNativeTickFactsSource` | `Capture(FreshHostGenesisOrigin)` | 在 generation aggregate 创建前把 origin 的 cut tick 与 process timing ABI 绑定 | `GenerationSimulationAggregate`、P13 control、command plane |
| `ProductionFreshGenesisNativeStepPlanSource` | `Create(origin)` | 从 exact facts 生成一次 `CanonicalNativeStepPlan`，并保存 facts fingerprint | `GameClock`、`Time.deltaTime`、旧 generation plan、test fixture |

facts source 属于 process root；返回值属于一次 fresh assembly attempt。source 可读取 exact U59 timing ABI 和 host 已认证配置，不能读取
尚未创建的 generation state。`CreateFreshGenesis` 将同一个 plan 写入 `GenesisSimulationAggregate`、J1 `TickStartFrame`、snapshot
native state 和后续 role loop lease。任一 consumer 得到不同 plan canonical body/fingerprint 时，fresh assembly 在 J0 mutation 前失败。

当前源码只有 `IFreshGenesisNativeStepPlanSource` interface 与 `IProductionNativeRuntime.NativeStepPlans` arm/apply port，尚无上述 process
owner 或 production caller。该小节是 target contract，状态保持 `OPEN / NO-GO`。

#### 18.43.5.2 shared `GenerationSimulationAggregate` owner

每个 canonical generation 只创建一个 `GenerationSimulationAggregateOwner`。它持有 deterministic state、native plan port、tick bridge、
random state、driver 和 role-loop binding；fresh genesis view 与 client snapshot view 都是该 owner 的不可变投影。

```text
ProductionGenerationSimulationFactory
  -> CreateFreshOwner(origin, preGenerationFacts)
     -> GenerationSimulationAggregateOwner
        -> GenesisSimulationAggregate view
        -> GenerationSimulationAggregate shared aggregate
  -> CreateClientOwner(authenticated preload)
     -> GenerationSimulationAggregateOwner
        -> GenerationSimulationAggregate shared aggregate
```

`P13GenerationAssemblyCoordinator` 在 local transaction 中保存 owner，后续 genesis executor、client activation、
`ProductionGenerationCommandPlaneFactory.Create(control, simulation)`、publication、loop slot 和 active runtime 都消费
`owner.Aggregate` 的同一 reference。`ProductionGenerationCommandPlaneDependencies` 删除预构造的 `RoleSimulationLoop`；factory 从传入的
simulation owner 读取唯一 role-loop binding。fresh 的 Genesis -> Loaded promotion 只改变 owner state，不重新创建 driver、tick bridge、
native plan port 或 deterministic state。

rollback 按 exact owner reference 清除 activation、session factories、control、loop binding 和 simulation。任何 second aggregate、second
role loop、跨 generation owner、client activation 内重建 deterministic state，或 publication 持有另一个 aggregate 都立即终止。

#### 18.43.5.3 control transport 与 command plane 的无环边界

当前 `ProductionGenerationCommandPlaneDependencies` 提前持有 `ProductionAuthorityRuntimePorts`，而 authority ports 的 exact
`IP13AuthenticatedTransportDirectory` 与 `IP13AuthenticatedHostPeerPublisher` 在 `ProductionP13SessionControlFactory.Create` 内才生成。
target design 把 authority ports 移到 `Create(control, simulation)` 的 transaction 内：

```text
ProductionP13SessionControlFactory.Create(...)
  -> ProductionP13SessionControl
       -> exact AuthenticatedTransportDirectory
       -> exact AuthenticatedHostPeerPublisher
       -> exact AdmissionMaterialIssuer

ProductionGenerationCommandPlaneFactory.Create(control, simulation)
  -> require same canonical generation
  -> new ProductionAuthorityRuntimePorts(
       control.AuthenticatedTransportDirectory,
       control.AuthenticatedHostPeerPublisher,
       control.AdmissionMaterialIssuer)
  -> HostAuthorityPorts / HostAuthoritySessionFactory
  -> P13GenerationSessionFactories(control client factory, simulation role loop)
```

`ProductionGenerationCommandPlaneDependencies` 只保留 process-stable codec、registry、planner、host session slot、host simulator、world
activation、native capture planner、lifecycle projection 和 build identity。它不再携带 authority runtime 或 role loop。control 暴露的
directory/publisher/issuer 是只读 exact reference；factory 禁止创建第二个 directory、publisher、transport lifecycle、simulation loop 或
admission issuer。

authority ports 的 lifetime 与 generation control 相同。publication reservation 成功后才允许安装 host session factory；rollback 先撤销
未发布 authority reservation，再按 exact reference teardown authority ports 和 control。existing-world reconnect 必须复用仍 current 的
directory/publisher 与 connection binding；transport rotation 由 control owner 原子替换 connection entry，command plane 不缓存旧
connection 对象。

#### 18.43.5.4 authenticated projection、preload、simulation 与 control 顺序

client 路径需要一个 generation 之前可用的 authentication owner。`ProductionP13SessionControlFactory.Create` 当前同时创建 transport
directory、handshake、`AuthenticatedClientSessionProjectionSlot` 和 generation control，导致 projection -> preload -> control inputs ->
control -> projection 的 cycle。target module 将 authentication 与 generation activation 分开：

| owner | lifetime | output |
|---|---|---|
| `P13AuthenticatedControlBootstrap` | process/session attempt | exact directory、publisher、binding resolver、wire ingress、projection slot、admission verification context |
| `AuthenticatedClientSessionProjectionSlot` | authenticated connection epoch | immutable admission projection；disconnect/rotation/terminal 使其失效 |
| `P13ClientSessionStartSource` | provider | 从 exact projection、artifact lifecycle 和 durable checkpoint 生成 preload |
| `ProductionP13SessionControlFactory` | generation factory | 把 canonical inputs、simulation native-plan port 与同一个 bootstrap 激活为 generation control |

client 的唯一顺序为：

```text
prepare P13AuthenticatedControlBootstrap
  -> native handshake verifies admission and installs projection
  -> P13ClientSessionStartSource captures exact projection
  -> AuthenticatedClientSessionPreload
  -> P13ClientControlInputsSource.Create(preload)
  -> ProductionGenerationSimulationFactory.CreateClientOwner(preload)
  -> client snapshot activation(owner.Aggregate)
  -> ProductionP13SessionControlFactory.Create(
       control inputs, owner.NativeStepPlans, same bootstrap)
  -> ProductionGenerationCommandPlaneFactory.Create(control, owner.Aggregate)
  -> atomic publication
```

fresh host 不需要 client projection。它先以 pre-generation facts 创建 simulation owner 并执行 J0/J1/J2，再从 sealed genesis result 创建
fresh control inputs，随后用预备的 bootstrap 激活 control，最后创建 command plane。两条路径都在 publication commit 前保持外部不可见。

`P13AuthenticatedControlBootstrap` 不发布 generation、创建 simulation 或写 checkpoint。preload source 不创建 control。control factory
不创建 projection slot 或第二个 bootstrap。client activation 不重新读取 projection，也不重建 preload/control inputs。任一 identity、
manifest、binding、generation、native-plan fingerprint 或 checkpoint frontier 不相等时整次 assembly rollback。

#### 18.43.5.5 11-provider 唯一 composer

`ProductionGenerationProviderComposition.Compose(preRoot, owners)` 是唯一 production composition seam。它按以下顺序创建 process
factories/sources，构造一次 `ProductionGenerationProviderInputs`，调用一次 `ProductionGenerationProviderComposer.Compose(inputs)`，再把
一个 `ProductionGenerationAssemblyProviderBinding` 原子安装到 generation slots：

```text
Require root evidence and exact preRoot ownership
  -> prepare native tick-facts source and authenticated control bootstrap factory
  -> prepare shared simulation-owner factory
  -> prepare session-control and command-plane factories
  -> prepare publication/genesis/native-layout/origin/random providers
  -> prepare fresh-control/client-preload/client-control/client-activation providers
  -> new ProductionGenerationProviderInputs(all 12 typed properties)
  -> ProductionGenerationProviderComposer.Compose exactly once
  -> verify 11 provider ids, distinct real owners and shared-reference invariants
  -> BindOperationalAssembly exactly once
```

12 个 typed property 对应 11 个公开 provider id；client preload、activation 和 session-control 内的 reconnect activation 仍归
`generation.client.session-start` 这一 id。`RequireDistinctOwners` 比较 process owner identity，同时允许一个深 module 用同一 owner 暴露
明确成组的 interface；空 wrapper、default、no-op、reflection、static lookup、late bind 和 partial bind 均不计作 owner。

`ProductionPersistentRootComposition.PrepareOwners` 只能创建 durable/process owners。per-generation aggregate、control、authority ports、
projection value、preload 和 activation 由 coordinator transaction 创建，不能塞进 `ProductionGenerationOwnerBundle` 形成隐式第二代。
composer 成功后，persistent root 才绑定 canonical wire、publication、native proposal ingress 和 lifecycle bridge。

#### 18.43.5.6 persistence、reconnect、Release 与完成 gate

持久化分工固定如下：

| artifact | 必须绑定的 identity |
|---|---|
| frozen P13 manifest | pre-generation tick-facts schema/source fingerprint、ABI/catalog/producer patch-plan fingerprint、11-provider graph fingerprint、command-plane execution/proposal/planner fingerprint |
| canonical snapshot | canonical generation、simulation aggregate state seal、native plan/current accumulator、sealed producer manifest、provider/P13 manifest digest |
| applied checkpoint | authenticated projection/admission identity、snapshot identity、received/applied prefix、tail target、checkpoint frontier |
| reconnect proof | P13/snapshot/checkpoint digest、control transport binding identity、directory incarnation、connection generation |
| state hash | deterministic state、native accumulator/plan、producer layout digest、command/tick/RNG frontier |

恢复时从 frozen P13 manifest 和 snapshot body 重建并逐项比较。日志、当前本地 clock 或旧 generation runtime 不能回填缺失字段。

existing-world reconnect 复用 active `GenerationSimulationAggregateOwner`、control bootstrap、directory/publisher 和 sealed native producer
session，只执行 connection binding rotation 并验证 snapshot/checkpoint frontier。cold snapshot restore 从 authenticated preload 创建一个新
generation owner；完整 restore 和 manifest equality 成功前不得安装 control、command plane、tail replay 或 Ready。teardown 逆序释放
publication、activation、session factories、authority ports、control、simulation owner 和 bootstrap generation binding；process tick-facts
source 与 U59 runtime 留到 mod process teardown。

Release merged-DLL audit 必须看到唯一 `ProductionGenerationProviderComposition.Compose` caller、一次 inputs construction、一次 composer、
一次 operational binding，以及 `Create(control, simulation)` 对 exact control directory/publisher/issuer 的构造引用。Release graph 出现
DebugTools、AgentBridge、Headless fixture、default provider、第二个 directory/publisher、固定 native plan 或旧无条件 terminal throw 时
候选直接拒绝。provider graph fingerprint、P13 manifest、Release DLL hash 和 candidate manifest 必须绑定同一冻结 tree。

generation operational owner 只在以下证据同时存在时关闭：

1. production root 构造 pre-generation tick-facts source，fresh plan 在 simulation owner 创建前生成并进入 J1/snapshot/hash；
2. fresh/client 每代各只有一个 aggregate owner，command plane、activation、publication 和 loop 使用同一 reference；
3. command plane 在 `Create(control, simulation)` 内从 exact control directory/publisher/issuer 构造唯一 authority runtime；
4. authenticated bootstrap -> projection -> preload -> control inputs -> simulation -> control -> command plane 的 client 顺序可达且无环；
5. 唯一 composer 构造 12 个 typed property、闭合 11 个 id，并通过 persistence、reconnect、teardown、Release merged graph 和真实
   双机运行验收。

当前五项 gate 均未满足。现有 root 仍应保留 typed terminal；本节没有把 class contract、source scan 或 fixture 写成 production closure。
generation operational owner 继续为 **`OPEN / NO-GO`**，游戏运行状态为 **`UNKNOWN / NO-GO`**。

### 18.43.6 Release dependency closure

Release 审计新增一个深 module `ReleaseDependencyClosure`，interface 只接受冻结候选 manifest 中声明的 exact resolver root，返回
`ReleaseDependencySet`。它必须完成以下工作：

1. 解析 resolver root 的完整文件布局，要求当前配置指定的 `Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll`、Unity/Harmony
   依赖全部存在；当前 `unity.Klei.../Managed` 缺文件时直接 `NO-GO`。
2. 对每个文件记录相对路径、length、SHA-256、assembly identity、MVID、引用闭包，并与 build 使用的 reference set 逐项相等。
3. 重新运行锁定版本的 publicizer，从 exact ordinary assembly 生成临时 publicized bytes；比较 type/method/token/signature/parameter
   identity 和仓库 PublicizedAssembly bytes。派生不一致时终止。
4. 只把验证后的 `ReleaseDependencySet` 原子复制到 candidate staging。Steam 安装目录只有在它本身被 manifest 指定为 exact
   resolver root 且完成上述证明时才能使用，不能自动替代缺失 layout。
5. merged DLL audit 对最终 PE 执行 type/type-ref/member-ref/ldstr/resource 和 dependency resolution；结果绑定 source tree、依赖集
   digest、P13 manifest、Release DLL SHA-256。fixture 只测试 policy，不参与 production verdict。

Release DLL、candidate manifest、audit JSON 和 Workshop stage 必须共享同一 dependency-set digest。源码或依赖变化立即使候选失效。
AgentBridge、AgentControl、DebugTools 及其字符串、类型、metadata、资源和调试产物仍是字节级拒绝项。

### 18.43.7 一批源码迁移与一次验证

实现按 owner 分为三批，但每个 session 只选择其中一个核心阻塞作为完整交付。本 session 选择 Release dependency closure；
generation 保持 terminal fail-closed，U59 保持文档冻结状态。生产源码全部落盘并完成主 agent 静态整合审计后，测试 agent 才开始
写/改测试和执行：

```text
production compile with DoNotBuildAsMod=true
  -> exact dependency-closure and publicized-derivation tests
  -> adjacent freeze/build/audit regression
  -> full offline Headless and script suites
  -> one frozen candidate audit against the explicit exact resolver root
```

本 session 的 Release 阻塞只在以下证据同时存在时关闭：显式 resolver root 的 required layout 和 assembly reference closure 完整；
PublicizedAssembly 由锁定 tool 对同一 ordinary bytes 重放并逐字节相等；freeze、build、merged audit 和 verify 消费同一个
dependency-set digest；fixture 不参与 production verdict；编译、精确测试、相邻回归、全套离线测试和一个唯一冻结候选 audit
绑定当前源码。小存档双机、完整存档、Steam transport、Release UI 和 Workshop 仍需后续运行验收，项目总状态继续
`PARTIAL / NO-GO`。

## 18.44 Release 真实依赖闭包实现与候选证据（2026-08-02）

本节覆盖 18.43 中 Release 阻塞的旧状态。Release merged-DLL dependency closure 已在 artifact 边界关闭；项目整体仍为
`PARTIAL / NO-GO`。generation operational owner、U59 exact catalog/producer、typed registration 的完整 production/runtime
交付及全部游戏内验收仍未关闭。

### 18.44.1 统一 loader binding 不变量

真实 Steam Managed 布局证明 full-identity-only 不是 ONI 当前 Mono 运行时的解析语义：`Assembly-CSharp.dll` 请求
`System.IO.Compression, Version=4.2.0.0`，同目录实际程序集为另一个版本。Mono 默认 legacy loader 允许按 simple name 绑定；
strict loader 才要求 token、culture 和 version 全部匹配。因此 `ManagedReferenceResolver` 对所有入口采用同一规则：

1. 先按完整 identity 精确匹配；
2. 精确项不存在时，只允许唯一的 ordinal simple-name candidate；
3. 零候选或多个同名候选立即 fail closed；
4. `References` 保存 requested identity，`Dependencies` 保存 resolved path，对应文件记录保存 actual identity、SHA-256、length
   和 MVID；
5. `Capture`、递归 closure、merged external closure 和 digest 生成共用同一个 resolver，不设程序集 allowlist 或名称特例。

这不是把 ABI mismatch 忽略掉。requested 与 resolved 两端都进入冻结 manifest；同名候选增加、文件字节变化、MVID 变化或路径变化
都会改变 dependency-set digest 或触发歧义拒绝。真实游戏加载仍须由后续 Release UI/Steam 验收确认，artifact audit 不替代运行时。

### 18.44.2 冻结输入与 publicizer 派生

`freeze-release` schema 2、profile `oni-together-release-v2` 只接受显式 resolver root。它拒绝 symlink/路径逃逸，递归捕获
Managed closure，并把 dependency set 复制到 candidate 私有 `release-inputs/resolver`。build 不再接受 caller 传入的 game libs 或
publicized 路径，只消费冻结 manifest 的 staged siblings。

锁定的 `bepinex.assemblypublicizer.cli` `0.5.0-beta.2` 对同一 ordinary bytes 重放。两个派生输出与仓库
`PublicisedAssembly` 逐字节相等；provenance 中的 source/output hash 与 staged dependency/publicized record 交叉绑定。Steam
Managed 目录在本轮是显式 resolver input，不是对旧 `unity.Klei.../Managed` 缺失路径的自动替换。

### 18.44.3 当前有效候选之前的验证结果

写入本节前完成的代码与测试结果如下；写入文档会使当时的 tree candidate 失效，因此最终有效候选必须在本节落盘后重新冻结。

| 层级 | 结果 | 判定 |
|---|---|---|
| production/headless Release compile | 0 error；4 条既有 `System.IO.Compression` / `System.Net.Http` reference-conflict warning | compile gate 通过，warning 保留 |
| freeze 精确测试 | 17/17 | 通过 |
| frozen build 精确测试 | 39/39 | 通过 |
| Release audit fixture | 19/19 | policy fixture 通过，不参与 production verdict |
| conda base Python 全套 | 288/297；9 failure | NO-GO：1 个 audit schema consumer 漂移、6 个 empty-dist durability fault、2 个 Workshop schema 3/4 漂移 |
| Headless 全套 | 102/113；11 failure | NO-GO：U59 exact ABI、catalog/typed registration、generation/world lifecycle 等未关闭 |

相邻 Workshop transaction 为 17/25；失败断言没有被降低。Python 3.10 的一次 192-test 运行因 `typing.NotRequired`、
`assert_never` 不可用产生 12 个 import error，已弃用，最终采用 conda base Python 3.12 的 297-test 结果。

### 18.44.4 Release 阻塞的关闭标准与总 GO 状态

最终候选只有在文档落盘后重新冻结，并同时满足以下条件时才是本 session 的唯一有效 Release candidate：current worktree tree hash
与 candidate tree hash 相同；freeze 两次独立 tree hash 相同；locked publicizer replay 相等；dependency-set digest 贯穿 freeze、build
和 audit；真实 merged DLL 的 recursive closure audit 成功；build-manifest verify 绑定同一个 tree 与 Release DLL SHA-256。

满足这些条件只关闭三个核心阻塞中的 Release artifact dependency-closure 一项。它不把 288/297 或 102/113 包装成全套通过，
也不构成小存档双机、完整存档、LAN、Steam、重连、两端 hash/RNG、Release UI 或 Workshop GO。未获授权不得部署、覆盖 dev mod、
commit、push、打 Workshop 包或上传。
