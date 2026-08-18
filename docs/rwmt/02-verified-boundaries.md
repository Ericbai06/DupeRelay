# 1. 已核对的真实边界与当前判定

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[0. 类设计冻结：module、interface、seam 与实例生命周期](01-module-seam-lifecycle.md) · 下一册：[2-3. 领域语言、身份域与目录依赖方向](03-domain-language-and-layout.md)

## 1. 已核对的真实边界与当前判定

### 1.1 本次刷新观察到的 production boot

本次只读刷新确认，`ProductionComposition` 的 component/constructor/codec shape 已经互相错配。
`MultiplayerMod.OnLoad` 已调用 `ProductionProcessTopology.CreateConfiguration(exact Harmony)`，但该 source
surface 在 concrete native layout manifest/provider composition 未被证明时刻意 terminal，尚未生成
configuration 或进入 install；`MultiplayerPersistentRoot`、Native simulation adapter 和 typed command plane
因而不能成为 production runtime。旧 `Networking/**` 仍大量存在，旧 `DeterministicSimulationPatch`
与部分 load patch 已从共享工作树删除。这个中间状态不能被称为旧平面可用，也不能被称为
新平面已接管。

这构成当前 session bootstrap 的明确 `NO-GO`。`OnLoad` 已抵达唯一 topology surface，但该 surface fail closed，
尚未生成 configuration 或安装完整 exact graph；
default configuration、伪造 session artifact/seed、P12 `ProtocolVerified`、
`ShouldHostAfterLoad` 与 legacy role 都不能填补这些输入。当前 UI 经
`NetworkConfig.StartServer()` 仍抵达已 retired 的 `GameServer.Start()` 并得到失败结果；
该调用链同样不能启动 session host transport 或发布 host authority。

真实 native simulation seam 是 private `Game.SimEveryTick(float)`。Native `Game.Update()` 以 local
`Time.deltaTime` 调用它；函数修改 private `simDt`、`simSubTick`、`hasFirstSimTickRun`，一次调用可执行
0/N 个 1/60 substep，并每 12 subtick 执行 200ms work。这些 accumulator field 没有被原生持久化。
旧 read-only `float` prefix seam 已淘汰；当前 `NativeHarmonyBootstrap.SimEveryTickPrefix(ref float dt, ...)`
surface 存在。它仍不能单独证明 host-authored plan 的 production execution：native cursor proof/provider
composition fail closed，`RunCatchUpTick` 也没有 production caller。故 canonical native plan、state
capture/restore 与 tail catch-up 的端到端 runtime acceptance 仍是 hard `NO-GO`；第 6.2 节只冻结合同。

这给迁移划出三个硬边界：

- `MultiplayerMod` 只能通过 `Integration/Bootstrap/ProductionProcessTopology.CreateConfiguration`
  构造完整、非空 configuration，再安装唯一 persistent root；不得安装未配置 root，也不得保留可写
  fallback plane。
- 旧 `DeterministicCommandTimeline` 与新 scheduler 不能同时对同一个 world 写入。新 command
  更不能在 executor 内反序列化旧 packet 或调用 `IPacket.OnDispatched`。
- 任何 native simulation 都要通过同一个 `NativeSimulationLoopAdapter` 生命周期执行；transport
  receive、client control queue 和 host admission 都不能直接驱动 ONI 的 native tick。没有 matching
  `CanonicalNativeStepPlan` 的 local call 必须 skip。

### 1.2 当前源代码状态矩阵

下表是设计输入，不是迁移完成清单。

| 区域 | 本次刷新观察到的半成品 | 本次 class contract 的处理 |
| --- | --- | --- |
| process bootstrap | `MultiplayerRuntimeBootstrap` 有 `Configure`/`Install` 分离；旧 `ProductionComposition` 已错配。`OnLoad` 已有 target topology callsite，但 `CreateConfiguration(exact Harmony)` 因未证明的 concrete native layout manifest/provider composition 而 terminal。 | `OnLoad` 一次调用 `ProductionProcessTopology.CreateConfiguration(exact Harmony)`；configuration 持有 topology 并委托 install/teardown。slot 可保持 unbound，generation mutable state 不在 OnLoad 创建。 |
| `Common/Host/Client` | 已有 typed command、split tick、planner registry 等类，但 proposal/command 仍一对一绑定。 | proposal registry 和 execution registry 分开；一个 proposal 可以产生有不同 scope 的多个 command。 |
| `GameBridge/Build` | 共享工作树已有 proposal/commit 原型和 Native planning leaf；它们尚未接入可实例化 production root。 | proposal 只实现 `ICommandProposal`；host 通过可回滚 reservation 生成每个 building 的 `BuildCommit`。 |
| native tick | client receive-time native phase、旧 read-only seam 与无 production caller 的 `RunCatchUpTick` 均不能闭合 native execution。`ref float` prefix、`CanonicalNativeStepPlan` 和 adapter source surfaces 已存在，但 native cursor proof/provider composition fail closed；native accumulator 与 producer-owned layout manifest 也没有可验收 persistence。 | `TickStartFrame` 只 arm；它与 lease 携带 versioned `CanonicalNativeStepPlan`。唯一 adapter 通过可控 `ref float dt` 或等价 seam 执行 plan；target manifest 由 ordinary scheduler、batch scheduler、state `InternalUpdate` 三组 candidate context 注解，并经两级 sink guard seal，再与 accumulator/current plan/ordered cursor state 一同 capture/restore/hash；tail catch-up 走同一 generation driver。 |
| generation simulation | `GenerationSimulationLoopBindingSlot`、`GenerationAssemblyCoordinator`、`ProductionGenerationSimulationFactory` 与 native plan/adapter source surfaces 均存在；但没有 valid tick bridge provider 或能从 fail-closed topology 抵达这些 surfaces 的 complete production root/end-to-end composition。 | fresh host Stage A 从 sealed origin 创建 simulation aggregate并绑定 Genesis，J2 后 Stage B 才以同一 driver 加 one control；client 从 verified snapshot one-stage assemble。两端都不从 OnLoad/GameClock 取 tick。 |
| historical P12 paths | 旧 packet/pattern 仍散布在 `Networking/**` 与 tool/world patches。DLC 那一支已不在：`GameBridge/Dlc` 与 `GameBridge/Native/Dlc` 已在 2026-08-18 下线，最后剩下的 24 个 `dlc.*` Harmony target（`NativeHarmonyTargetCatalog.Dlc.cs`）同日一并退役，没有任何 DLC patch 残留。 | production 不保留 packet-to-intent 或 P12 decoder path。P12 是被 session decoder 拒绝的非权威历史协议；Riptide/Steam 只作为 session byte carrier。 |
| lifecycle | `LifecycleRegistry` 已有 Allocated/Bound/Retired/Tombstoned，但 allocate 和 admission 仍混在一起。 | allocation reservation、command-time admission、native bind 三步分离；snapshot 只保存已提交 allocation frontier 和持久 scheduler state。 |
| Debug/Release | non-Debug 项目项已排除完整 `DebugTools/**` 与 `Tests/**`，production source 的禁止标识静态复扫为零；尚未构建、检查 DLL 或 Workshop stage。 | 保留完整 `DebugTools/**` source-root 排除，并让 source/item、IL/Cecil 与 Workshop byte audit 消费同一个 canonical forbidden-marker set，再绑定冻结 DLL、stage 和候选哈希。 |

### 1.3 已核对的 Native seam 与目标物理边界

下面列的是迁移涉及的 source family 与目标唯一 owner，不把历史文件名当作当前可达性的
证明。本次刷新确认 `NativeHarmonyBootstrap`、`NativeBuildCommitPlanningAdapter`、
`NativeWorldLoadOperationSlot` 和 materialization adapters 已出现；它们仍不能替代完整 composition。
特别是 build planner 的直接 allocation、client receive 路径的 native phase，以及 legacy
patch/packet 调用方残留都必须在 implementation audit 中归零。

下面的唯一 owner 是目标 contract，不能描述为当前集中实现。
`Common`、`Host`、`Client` 和 `Integration` 在 cutover 后不直接引用这些游戏 API；所有调用
集中在 `GameBridge/Native/**` 的精确 adapter，并由启动时的 `NativeHarmonyTargetCatalog` 验证完整
签名、重载集合和必要的 IL fingerprint。

| Native / Unity seam | 迁移涉及的 source family | target 唯一 owner | cutover rule |
| --- | --- | --- | --- |
| `Game.Update()` -> private `Game.SimEveryTick(float)` | local `Time.deltaTime`；private `simDt`、`simSubTick`、`hasFirstSimTickRun`；0/N 个 1/60 substep；每 12 subtick 的 200ms work；原生不持久化。 | `NativeHarmonyBootstrap`（唯一 patch registration） -> `NativeSimulationLoopAdapter`（唯一 plan executor） -> `NativeCanonicalSimulationStatePort`（exact ABI state capture/restore） | `TickStartFrame`/lease 必须给 host-authored versioned plan；prefix 必须可控制 `dt`。无 plan local call skip；catch-up 走相同 adapter。禁止 fixed/default delta、GameClock mapping 或 read-only prefix。 |
| `Game.OnSpawn` | `GamePatch` completion callback，`SaveLoaderPatch` 等待其完成。 | `GameBridge/Native/NativeWorldLifecycleAdapter` | 只完成 generation-bound native world-load operation；不自行解除 fence。 |
| `SaveLoader.LoadFromWorldGen`、`SaveLoader.Load(IReader)` | old load patch/helper 分散调用。 | `GameBridge/Native/NativeWorldLoadOperationSlot` implements `GameBridge/Loading/INativeWorldLoadPort` | 只在 generation-bound load transaction；旧 load callback routing 删除。 |
| `SaveLoader.Instance.Save`、`SaveLoader.GetActiveSaveFilePath` | old save helper/join-point path 持有。 | `GameBridge/Native/NativeSnapshotArtifactAdapter` | 只在 global cut capture；不在 protocol 类中调用。 |
| `Game.StartDelayed`、`MonoBehaviour.StartCoroutine` | `DeterministicGameplayCoroutinePatch` 直接 interception。 | 删除；不存在 generic deferred-native replacement。 | 只有一个 separately proven named Native domain 具备其 own recoverable/hashable native state 后，才可引入该领域专属合同；不得复活 generic registry、sentinel action 或 no-op catalog。 |
| `BuildingDef.Build`、`TryPlace`、`TryReplaceTile` | current building handlers 分散 native call。 | `GameBridge/Native/NativeBuildingNativeAdapter` | 只在已执行 `BuildCommit` 的 command context。 |
| 四个 `GameObject` 返回型 `Util.KInstantiate` overload | `NativeMaterializers` / generic spawn path 直接使用。 | `GameBridge/Native/NativeGenericPrefabNativeAdapter` | 只用于明确允许的 generic prefab。 |
| `Substance.SpawnResource` | current native resource handler 直接使用。 | `GameBridge/Native/NativeElementResourceNativeAdapter` | 只在元素资源 command execution。 |
| `Util.KDestroyGameObject` | current lifecycle/destruction path 直接使用。 | `GameBridge/Native/NativeDestructionNativeAdapter` | lifecycle 已进入 retire/tombstone 的 execution。 |
| `KMonoBehaviour.OnSpawn/OnCleanUp` | legacy lifecycle bridge / patch 分散注册。 | `GameBridge/Native/NativeLifecyclePatchAdapter` | 只报告或 bind 已 admission 的 identity；cleanup 不创建 identity。 |
| global `UnityEngine.Random` | `DeterministicSimulation` 直接 mutation。 | `GameBridge/Native/NativeUnityRandomObservationAdapter` | 仅 Debug observation；production deterministic draw 只来自 `RandomStateBridge`。 |

完成建筑使用 `BuildingDef.Build`。通用 `KInstantiate` 没有 construction material、
`PrimaryElement`、`Deconstructable` 等完成建筑的原生初始化语义，不能用于完成建筑。

`GameBridge/Native/**` 是所有**同步权威** Native/Unity/Harmony target reference、patch registration、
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
| `NativeBuildCommitPlanningAdapter.Plan` 读取 `Assets`/`Grid` 后直接 `LifecycleRegistry.Allocate`。 | planner 在 journal append 前同时改变 allocator 与 lifecycle registry，append failure 不能恢复。 | 拆成只读 placement port、identity reservation port、command-time `Admit` 和 post-append allocation frontier commit。 |
| `ClientSimulatorEngine.ProcessControl` 执行 native phase/hash，`PersistentSimulationLoop` 的 client branch 跳过 original tick。 | transport/control 收到 frame 就可驱动 native simulation，无法证明每端原游戏 tick 的一次性边界。 | `TickStart` 只 arm；lease 型 Native prefix/original/postfix 完成所有 native execution。 |
| `ProductionComposition` 与 command-plane/codec constructor 已错配；target topology callsite 已存在，但 `CreateConfiguration(exact Harmony)` 以未证明的 native layout manifest/provider composition fail closed。 | production root 无法被完整构造，任何 partial adapter 都不是可验收 runtime。 | `ProductionProcessTopology.CreateConfiguration(exact Harmony)` 是唯一 replacement；旧 composition/input/factory 全部删除，不加兼容 overload。 |
| `LifecycleRegistry` 只有 `Allocate`/`Admit` 两个独立入口，却把 host preallocation 与 client command-time admission 混在同一使用方式。 | creation target 的 lifecycle 时序不明，snapshot/replay 可能重复或遗漏 identity state。 | `EntityIdentityReservation`、`PlannedCreationTargetBinding` 与 command-time `Admit/Bind` 形成唯一 creation path。 |

### 1.5 当前不可冻结的结构性阻塞

下列事实来自当前 checkout 的直接调用链。它们决定 class design 的边界；不能用空
registry、默认 seed、假的 Native binding 或 legacy packet adapter 把它们绕开。

| 阻塞 | 已观察到的事实 | 目标类合同 |
| --- | --- | --- |
| process topology 未闭合 | stale `ProductionComposition` 仍在。`OnLoad` 已将 `ProductionProcessTopology.CreateConfiguration(exact Harmony)` 作为 target callsite，但该 surface 因未证明的 native layout manifest/provider composition terminal，尚未形成可运行 topology。 | topology 内部创建 exact process identity graph、native runtime、catalog/codec/policy、root/session、proposal ingress/policy bind；configuration 委托 install/teardown。 | 缺 leaf 或顺序不符即拒绝；无 public leaf bag、interface、compatibility overload。 |
| stale descriptor/component graph | World execution 已改用 `SyncCommandDescriptor`，且 `ProductionNativeRuntimeFactory` 已是唯一目标 Native bundle creator；但现有 `ProductionComposition` 仍引用 stale component/constructor graph。 | authority execution 使用 `SyncCommandDescriptor`；Harmony interception 使用 `SyncMethodDescriptor`；Native bundle 只来自 `ProductionNativeRuntimeFactory`。 | 当前 graph 在 atomic composition rewrite 前不能宣称 compile/runtime 可达；不得恢复 `BootstrapCatalogs` 或假 wrapper。 |
| session artifact 不能伪装成 Protocol 13 journal | `CanonicalSessionArtifactSource`、host/client source wrapper 已出现，但 provider 和 lifecycle bridge wiring 尚未出现。artifact 内是 exact legacy wire frames，不是 `CanonicalAuthorityEnvelope`。 | `CanonicalArtifactLifecycle` 只发布已 seal 的 artifact；两个 typed input provider 只能提供可验证的 Protocol 13 snapshot/envelope lineage。non-empty legacy tail 没有真实 session lineage 时必须拒绝 seed/start materialization。 |
| generation graph 不完整 | loop binding slot、assembly coordinator、canonical native plan、state port 与 adapter source surfaces 均存在；但没有 proven valid tick-origin/bridge provider、native layout manifest/provider composition，或 `RunCatchUpTick` production caller，因此 complete production root/runtime path 未闭合。 | coordinator 对 fresh host 执行 private Stage A/Stage B，对 client 执行 verified-material one-stage assembly；只有 Stage B/client normal bind 涉及 control/root/session publication。 | 缺经过证明的 provider/composition、bridge/state proof 或 tail-catch-up caller 时维持 `NO-GO`；不使用 OnLoad、GameClock、local delta 或 default state。 |
| admitted World mutation 集合超过 native mapping | `NativeBuildingConfigurationHandlers` 只覆盖一小组 exact ID，legacy/patch ingress 仍可产生更多 config family。host-native spawn/incubation 也仅有 contract，没有 installed admission port 或 patch callsite。 | `IBuildingConfigurationAdmissionPort` 必须在 revision reservation/journal append 前拒绝无 exact Native handler 的 ID。Harmony/Native patch 只构造 `HostNativeObservationCapture` 并调用 GameBridge-owned `IHostNativeObservationCapturePort`；Host 在 `AuthorityTransactionGate` 内验证 raw capture、签发 authority context，并构造 `HostNativeObservation`。Host-side `IHostNativeObservationPort` 再把它转为 prepared command；capture、observation 和 admission seam 都不能 materialize、append journal 或直接发送。 |
| Protocol 12 与 13 同时存在 | typed authority plane 固定 Protocol 13，旧 `Networking` session/handshake 仍留有 Protocol 12 状态。 | production 删除 P12 decoder/authority path。P12 只作为被 session 拒绝的历史协议名称；Riptide/Steam 只承载 session bytes。Protocol 13 不接受兼容性假装升级。 |
| peer authority lease 没有唯一 owner | 现有 `HostAuthoritySeed` 只保存 `PeerReplayState`；草案 `ProductionAuthorityPeerLease` 另存明文 reconnect token 和 `bool Live`，两份状态的 rotate/Ready 不能原子化。 | `HostPeerAuthorityLeaseLedger` 成为 Host 唯一可写 aggregate。它持有 binding、credential verifier lineage、tail/receipt、Ready proof 与 live ownership；Integration 只验证当前 transport binding 和发送 immutable frame。 |
| Native incubation ingress 的 declaring type 错配 | installed Native 的 `GoTo(StateMachine.BaseState)` 声明在 `StateMachine.Instance`，不是 `IncubationMonitor.Instance`；用派生 receiver 的 reflection 能找到继承方法，却会让 exact catalog 的 `DeclaredOnly` 校验失败。 | `world.incubation.go-to` 的 `SyncMethodDescriptor` 以 `StateMachine.Instance.GoTo(StateMachine.BaseState)` 为 target，另把 `IncubationMonitor.Instance` 作为 receiver classification。没有 exact target 时 module 不注册。 |
| immigration data plane 尚无可信 offer producer | 当前 legacy UI 能持有 `ITelepadDeliverable`，但没有 session host-owned offer snapshot、delivery materializer 或 revision source；UI preview 不能生成权威 offer。 | `ImmigrationOfferLedger` 与 `NativeImmigrationOfferObservationPort` 必须先提供 exact offer snapshot/commitment，再允许 `ImmigrantSelectionCommit` 或 reshuffle command 注册。没有 producer 时维持 fail-closed。 |

### 1.6 session session reachability、长期 provider slot 与唯一 owner

当前 `OnLoad -> Install` 的未配置异常、retired `GameServer.Start()`、没有 persistent transport
pump、没有 concrete semantic snapshot seal、没有 session hello/admission producer，以及没有 authenticated
client projection、canonical native plan、generation observer/bridge 和 native tail catch-up 都是
`NO-GO`。下表固定 value type、port、slot 与 adapter 的 owner。`OnLoad` 只构造 process topology 与
unbound slot；generation simulation、session control、issuer、transport lifecycle、admission/client
activation 和 DTO 只由 generation assembly coordinator 在 exact verified material 后创建/绑定。

| 层 | 类 / contract | 职责与拒绝边界 |
| --- | --- | --- |
| `Common/Session` | `ClientHello` | 只携带 `protocol = 13`、game build id、proposal/execution registry fingerprint、frozen mod/DLC build manifest 与 optional opaque reconnect proof。wire sender、legacy client id、P12 metadata 或 `ProtocolVerified` 不能写入其 authority identity。 |
| `Common/Session` | `ClientAdmission` | Host 签发的 immutable control value：`LogicalPeerId`、exact `ClientEpochLease`/`ConnectionBinding`、canonical snapshot manifest + artifact identity/transfer reference、initial `AppliedSimulationReceipt`、initial `JournalPrefixCommitment`、explicit capacities 与 `ReadyCommitToken`。 |
| `Common/Session` | `ReconnectCodec` | canonical session reconnect request/response codec；只编码 opaque proof 与 session binding/replay fields，不能把 P12 token、packet registry metadata 或 transport-local numeric id 升格为 credential lineage。 |
| `Host/Joining` | `ISessionAdmissionPort` + `HostPeerAuthorityLeaseLedger` | generation-owned host-only session control entry。one exact `IAuthorityAdmissionMaterialIssuer` instance 同时注入 `SessionAdmissionPorts` 与 production authority runtime ports。initial verifier 在所有 nonterminal persisted leases 中唯一；reconnect request/reservation 显式携带 `PriorLease + Replacement`，issuer 独立验证 prior proof/lineage/revision/binding/tail/receipt。facts 绑定由 one verifier 创建的 exact snapshot-transfer identity。transport 只传 trusted identity 与 immutable bytes。 |
| `Host/Authority` | `HostAuthorityLifecycleBindingSlot` | `OnLoad` 创建的 long-lived real slot。它只在 fresh-host genesis snapshot/journal/seed 已由 exact world-ready transaction 产生后绑定 `HostAuthorityCoordinator`；unbound、stale generation 或 incomplete seed 均拒绝 activation。 |
| `Host/Joining` | `HostBootstrapWorldLoadFence` | shared `WorldLoadLifecycleStateMachine` 上的 host-bootstrap owner。UI 只能请求它 arm `WorldLoadOperationGeneration`/`WorldLoadCapability`；它不从 `ShouldHostAfterLoad`、legacy role 或 raw `long` 推断 host state。 |
| `Client/Session` | `AuthenticatedClientSessionProjectionSlot` | `OnLoad` 创建的 long-lived real projection source。它只接受 exact `ClientAdmission` 与 current `TrustedTransportIdentity`，验证 binding/generation、snapshot、两份 fingerprint、receipt/prefix coverage、capacities 与 Ready token；disconnect、reconnect reservation、rotation 或 terminal ingress 立即 invalidate。 |
| `Integration/Transport` | `ISessionHandshakeTransportPort` + `ClientHandshakeDriver` | exact current connection/generation 上发送/接收 hello、admission、reconnect control bytes。driver 只在 transport 给出 `TrustedTransportIdentity` 后发送 hello，并把 verified admission 交给 client projection slot。它不经过 `GameStateRequestPacket`、`ProtocolVerified` 或 `PacketHandler.CurrentContext`。 |
| `Host` | `FreshHostGenesisBootstrapExecutor` + `FreshHostGenesisOrigin` / `Preparation` / `Result` / `ExecutionPorts` | executor 位于 normal host coordinator 之前，只接受 exact world-ready origin。它临时绑定 `CanonicalControlExecutionSlot` sink，以 registered simulator/state hash 执行 CUT，随后 capture/publish，并以同一 snapshot reference + manifest 形成 seed、entropy、cut hash 和 retained TickStart/TickCompletion tail。公开 activation 输入没有 raw `CanonicalSnapshotCaptureRequest`。 |
| `Integration/Runtime` | `ProductionGenerationSimulationFactory` | 唯一 per-generation simulation-state creator。fresh host 只接受 exact completion/J0 后 sealed origin；client 只接受 verified `CanonicalSnapshot + SnapshotGeneration`。创建 tick bridge、deterministic/native state/seal 和 role driver；不创建 session control。 |
| `Integration/Runtime` | `GenerationAssemblyCoordinator` | topology-owned、两个 factory 的唯一 caller。fresh Stage A 私有持有 simulation aggregate并绑定 Genesis，J2 result 后 Stage B 用同一 driver 构造/publish runtime；client one-stage。failure 清 exact loop state并 dispose unpublished aggregate；terminal order 不变。 |
| `Integration/Bootstrap` | `GenerationSimulationLoopBindingSlot` | process-owned internal sink。Detached ordinary PassThrough；Binding/Loading/Terminating Skip；Genesis 仅 exact registered ControlCut J1；Bound normal exact driver。promotion 保留同一 reference并校验 generation。 |
| `GameBridge/Native/Simulation` | `CanonicalNativeStepPlan` + `NativeCanonicalSimulationStatePort` + target `NativeLayoutProducerTargetCatalog` / `NativeLayoutProducerContext` / `NativeLayoutSinkGuards` / `NativeLayoutManifest` / `NativeLayoutTransition` / `ICanonicalNativeLayoutPort` | plan 是 host-authored/versioned，进入 `TickStartFrame` 与 lease。state port 依 exact Native ABI capture/restore accumulator、current plan、layout manifest 和 ordered bucket cursors。catalog 覆盖 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>`、state `InternalUpdate`；context-bound `ManifestEntry` 只发 slot，两级 guard 完成 sink permit。fresh/client/successor layout 分别经 `SealFresh`、`RequireClientLayout`、`BeginSuccessor`、`SealSuccessor`；缺 proof 时不得省略 cursor 或伪造 layout key。 |
| `Integration/Transport` | `ProductionSessionControlFactory` + `SessionControlSlot` + bind-once `SessionTerminationSlot` | control 只由 generation assembly coordinator 创建和发布，explicit activation 发生在完整 bind 后。`TryPump` 只有 `Unbound/Pumped/Faulted`；fault 依次 terminalize dispatch、Stop、clear carriers、调用 termination port，之后无 tick/retry。termination 汇入 coordinator 的 exact-generation teardown；prebind termination fail closed。 |
| `Networking/Transport` | Steam/Riptide session byte carriers | 只承载 `WirePayload` 的 `{SessionControl, Authority, ClientIntent, Ready}`，且只有 generation lifecycle 能发送。Steam lobby callback 只校验并捕获 typed lobby fact；不调用 activation、不启动 adapter、不推导 config、不建立 session authority。 |
| `GameBridge/Native/Loading` | `NativeWorldLoadOperationSlot` + `ProductionSemanticSnapshotSealSource` | operation slot 只把已 arm 的 exact load operation 附着到 Native prefix/postfix/`Game.OnSpawn`，不推断 role。semantic source 只从 frozen real grid/world、lifecycle binding、两份 fingerprint、native simulation state 与 domain-ledger contributors 产生 seal；empty bytes、empty contributor registry、native-save digest alone 或 synthetic frontier 均拒绝 capture。 |

`ProductionProcessTopology.CreateConfiguration(exact Harmony) -> Configure -> Install()` 可以安装一个
process identity graph 已闭合、所有 session slot 仍 unbound 的 persistent root，并把 runtime 一次安装到
Detached loop slot；它不要求 `OnLoad` 已有 session artifact、peer lease、snapshot、client admission 或
tick origin。session activation 只发生在 coordinator 从 fresh-host sealed material 或 client verified
material 完成对应 assembly 之后。fresh host 的 Stage A 只发布 private genesis execution capability，不发布
session control/session fact；Stage B 在 J2 result 后才发布 complete runtime。每次终止均由 coordinator 按固定
teardown order 销毁 control 和 simulation；同一对象不得 restart/rebind，transport family 也不得原位切换。
任何 default/no-op slot、legacy session field、P12 proof 或 synthetic seed 使 construction 或 bind 拒绝。

这些是当前的 `PARTIAL / NO-GO` 原因。它们不是在这一轮通过文档“补齐”的实现，也不授权
提前运行 build、LAN、Steam、Release 或 Workshop 验收。
