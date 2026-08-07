# 批次：entity execution/lifecycle source contract、owner phase 与 authority egress

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[冻结：native producer registry 与 generation provider closure](../batches/03-native-producer-registry-closure.md) · 下一册：[冻结：command execution、entity lifecycle 与 native materialization](../batches/05-command-execution-and-materialization.md)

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
  -> Native exact (NetId, revision, world, prefab) observation
  -> native handle bind
  -> BindAfterNativeRestore
  -> NativeWorldTargetPorts / IdentityLookup target validation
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
- Native lifecycle callback 只能接受 exact NetId、revision、world id 和 prefab hash；native target
  handle bind 与 lifecycle rebind 都必须在 resolver 成功前完成。
- Client epoch、tail replayer 和 simulator 只有在 snapshot validation、tail state、target state、
  native execution、completion hash 全部满足后才能推进 applied receipt。
- cleanup 继续使用 `Bound -> Retired -> Tombstoned` 两阶段 transition，和既有 Native Prefix/Postfix/
  Finalizer 以及 explicit destruction seam 共用同一 registry。

这批没有扩大到 `ProductionProcessTopology` 或 `IProductionNativeRuntime` 的 root ownership。当时的
snapshot loader 仍使用 fail-closed 的缺失 preload port；本节记录的是该批次的历史边界。随后已在
第 13 节补上显式 `LifecycleRegistry` preload port 和 post-native deterministic restore port，并把
session snapshot loader 改成要求同一 process graph 的 typed owners。没有在 loader 中添加隐藏查找、反射
或 fallback，也没有复制 lifecycle registry。

本轮 HeadlessTests Debug build：exit `0`，`0 warning / 0 error`；
`world-entity-execution-lifecycle-contract-red`、generation/provider、command-plane、publication、
journal、tick 与 client snapshot/tail 相邻 CLI 均 PASS。Release fixture 为 `10/10`，AgentBridge
isolation 为 `7/7`；完整离线 Headless 为 `95/108 passed`，失败仍是既有 retired/legacy expectation。
这些结果只覆盖源码/离线门禁；双机 LAN、重连追赶、完整存档、Steam、Release UI、Workshop 和
candidate hash 验收仍未执行，整体状态仍为 `PARTIAL / NO-GO`。

### 12. Native producer 与 generation root composition 批次

本批把 Native 真实 ABI 和 generation root 的缺口写成了可执行的类型边界。Native producer catalog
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

`NativeHarmonyBootstrap` 在安装前检查同一个 typed availability gate。缺少 producer callback 时，
安装以 `ProductionCompositionTerminalCode.NativeRuntimeUnavailable` 终止，seam 是
`native.harmony.native-producer-ingress`，detail 是
`native_native_producer_callbacks_unavailable`。现有 `Game.SimEveryTick(void,float)` 仍是唯一已闭合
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
- `native-native-producer-runtime-ingress-contract-red` 验证 firstpass nested ABI、五条 target
  family、fingerprint guard、唯一 `Game.SimEveryTick` callback owner 和 unavailable terminal；
- 两个 contract 都加入默认 Headless 测试集合，CLI 与默认过滤均通过。

本批最终离线验证使用同一工作树输入完成：

- Debug mod build：exit `0`，4 条既有 reference-conflict warning，0 error；
- Release mod build：exit `0`，4 条既有 reference-conflict warning，0 error；
- Headless build：exit `0`，0 warning，0 error；
- 精确 contract CLI：11/11 PASS；
- 相邻过滤：root composition、Native producer runtime ingress、native layout producer，3/3 PASS；
- Release fixture：`10/10 passed`；AgentBridge isolation：`7/7 passed`；
- 全套离线 Headless：`97/110 passed`。13 个失败分别是旧 Minion initializer admission、旧 immigrant
  RNG/reshuffle、旧 DeterministicSimulation bucket ownership、旧 world-baseline root、四个旧
  initializer source-gate、旧 actual ONI catalog audit、旧 catalog status classification、旧
  Debug UnitTest skip metadata、旧 build authority architecture。它们都依赖已经删除或退休的
  P12/legacy source、旧 catalog 形状或旧 metadata 断言；本批没有恢复这些 source，也没有降低测试
  断言。新 root/Native contract 在全套 Headless 中均 PASS。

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
NativeHarmonyTargetCatalog.cs
f9c397896110ee0da2848c03e54644f15465a117b06feea91ba040d7bc30d0e9
NativeHarmonyTargetCatalog.Native.cs
664d2e4a6e109dbe3d0e1dbceea2841c31c0665d0ae144f940e4430f5622e8f2
NativeHarmonyTargetCatalog.Producers.cs
eb6c1708f9cdc71d46defcac08feab405542762007e6c76f6f569e71be86d75a
NativeHarmonyBootstrap.cs
3dd7ced71e7692c2b6faf3d78f2fce8cde0eca955117e00897dcb672a0f01e3b
NativeProducerRuntimeIngressContractTests.cs
1e5755d3d0081065bddab690d75864f56a3a975e10c3ee6cb4ed33c3e46ba8a6
GenerationProviderRootCompositionContractTests.cs
ca6e74b2222a76fa3968cd55ca229131fe71485896d8ae6dae9a6005f8f68111
HeadlessTests/Program.cs
112ea0384524adcd064690f6e3591315e029aedc307e50db0c4daf3cac747b11
```

这些 hash 只绑定本批源码和离线验证输入。Native runtime 安装、真实 sub-tick producer callback、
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
没有合法 production caller；缺少 `GenerationDependencies`、fresh genesis authority/material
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

`ProductionClientSnapshotLoaderFactory` 现在要求 `ProductionClientSnapshotStatePorts`
同时提供同一 `LifecycleRegistry`，并要求 deterministic state 是
`CanonicalDeterministicStatePort`。缺少这些 typed owners 会直接终止 loader composition；旧的两参
`CanonicalSnapshotRestorePort` 只保留 fail-closed 诊断构造，不能作为生产 session caller。

本批的源码 contract 要求：

- owner bundle 只能由一个 pre-root 生成，persistent root 必须消费 exact references；
- provider composition 必须保持 11 个 ID 闭合、owner reference 唯一、one-shot bind；
- lifecycle preload、post-native restore、abort、release 必须是同一 snapshot state 的线性流程；
- post-native restore 不得恢复 lifecycle，semantic seals 必须在 apply 后再次完全相等；
- Release/Workshop 仍只允许 DebugTools 在 Debug 构建面出现，AgentBridge 相关类型、字符串、元数据
  和调试产物不得进入 Release。

本节不提升验收等级。provider caller、真实 Native callback、socket delivery/ACK、客户端 native
materialization、双机 LAN、重连追赶、双端 hash、完整存档、Steam、Release UI、Workshop 和 candidate
hash 仍是独立门禁；任一门禁没有证据时，整体保持 `PARTIAL / NO-GO`。

### 14. 本批最终离线门禁

owner phase、生命周期 preload、post-native restore 和对应 source contract 接线完成后，最后一轮
离线验证使用 `/tmp/oni-final-validation.vEizEV/` 与
`/tmp/oni-final-posttest.4iX2EV/` 两个连续证据目录。第二个目录是在修正
`GenerationAssemblyCompositionContractTests` 的 overload 断言后重新编译和复跑的结果；它覆盖
最终工作树中的所有 generation/provider/lifecycle contract。

最终结果：

- Headless Debug/Release build：均 exit `0`，`0 warning / 0 error`。
- 12 个精确 CLI：全部 exit `0`，包括 tick、journal、client snapshot/tail、generation assembly、
  command-plane/native transport、publication/input、native layout producer、provider closure、
  typed root blocker、provider composition integration、native producer runtime ingress 和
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
ProductionClientSnapshotLoaderFactory.cs         fac7f438290206c8ad6239764232ce6e605728093cc9735120ceff8be4dd39a8
ProductionGenerationOwnerBundle.cs                  7354e111828b0208aaa8a313cce826451c6f6c07d71c70f2fc7011fe39e51c2a
ProductionPersistentRootComposition.cs              a5072ef6d18067f49b8e94f5d85aa98edc4a11d0eef59576dd4490c8668166ee
WorldEntityExecutionLifecycleContractTests.cs       15264fe2fcc23cc388b06852181ffb2c7d69c15023b017220c24937fdc65562c
GenerationAssemblyCompositionContractTests.cs    bae22e350da2630a84e87ea6c0b93e380e252154c1d0d13886f5c638e560965f
GenerationProviderCompositionIntegrationContractTests.cs b61b51af3c52e9dc5cb1dc588bcf86f3eb93ec36cd569c0b23ef8fb6dfdf9d59
```

`generation-provider-composition-integration-contract-red` 的 PASS 文本仍明确包含
`BLOCKED: typed root blocker remains fail-closed; operational assembly is not claimed`。因此本节只
关闭源码和离线 contract 门禁，不能把生产 root、真实 Native producer、socket delivery/ACK、客户端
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
  -> INativeTransportSender.TrySend under the same _gate
  -> client NativeIngress / ClientCommandPlane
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

本批不能关闭的边界保持显式：native observation 仍没有可证明的 proposal ABI；11-provider
generation assembly 仍缺少真实 owner witness；client snapshot/tail materialization 的完整
generation caller 仍未由 root 绑定；client receive/apply receipt 尚未反向传输；Release DLL 的
外部游戏程序集解析和真实双机 LAN、重连、Steam、完整存档、Release UI、Workshop、候选冻结及两端
字节 hash 仍必须单独验收。整体状态继续为 `PARTIAL / NO-GO`。

本批最终离线验证（同一当前工作树输入）为：mod Debug/Release build 分别 exit `0`（Debug 5 条
既有 warning，Release 4 条既有 reference-conflict warning，均为 0 error）；Headless Debug/Release
build 均 exit `0` 且 0 warning/0 error；authority delivery receipt 加上 12 个既有 session/generation/
Native/lifecycle contract 共 13 个精确 CLI 全部 PASS；相邻 world/entity `1/1`、generation provider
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
ClientSessionStartSource
  -> AuthenticatedClientSessionProjection.CreatePreload
  -> AuthenticatedClientSessionPreload
  -> ClientSnapshotAssemblyMaterial
  -> ProductionGenerationSimulationFactory.CreateClient
  -> GenerationSimulationAggregate.DeterministicState
  -> ProductionClientSnapshotActivationFactory.Create
  -> ProductionClientSnapshotLoaderFactory.Create
  -> ClientWorldLoadFence + WorldLoadCompletionRouter.BindClient
  -> AuthenticatedClientSessionPreload.CreateStart
  -> ClientSnapshotActivation
  -> publication / control-plane install
```

`AuthenticatedClientSessionProjection` 只负责把已认证 admission 转成
`AuthenticatedClientSessionPreload`；它不持有 `SnapshotLoadCoordinator` 或 `ClientWorldLoadFence`。
`ClientSnapshotAssemblyMaterial` 只携带 preload、snapshot generation 和 canonical generation，
所以 simulation 可以在没有 native loader 副作用的情况下先构造 deterministic state。只有
`ProductionClientSnapshotActivationFactory` 才能把这个 exact state 交给
`ProductionClientSnapshotLoaderFactory.Create`，再把同一个 generation 绑定到
`ProductionWorldLoadCompletionRouter`。缺少 loader、fence、registry、lifecycle 或 deterministic
state 时，factory 必须终止；不允许 default、空 loader、fallback generation 或重新读取旧
`ClientSessionStart`。

`GenerationAssemblyCoordinator.AssembleClient` 的参数因此是
`(ClientAssemblyRequest, IClientSnapshotActivationFactory)`。执行顺序为 native layout
require、loading loop、simulation、exact activation、generation re-check、control/command plane
creation、publication、role/loaded loop bind 和 atomic commit。rollback 与 terminate 都先调用
`ClientSnapshotActivation.ClearExact`，再清理 world-load loop、publication、session factories、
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
0 error`；14 个精确 client/generation/Native/lifecycle/authority CLI 全部 exit `0`；完整 Headless 为
`97/110 passed`，剩余 13 项仍是旧 Minion initializer、旧 immigrant RNG/reshuffle、旧
DeterministicSimulation/world-baseline、旧 catalog kind/status、旧 Debug UnitTest metadata 和旧
build-authority/PacketHandler 断言。Release fixture 为 `10/10`，AgentBridge Release isolation 为
`7/7`，Workshop transaction contract 为 `8/8`。当前 Release DLL 的直接 Cecil audit 仍 exit `134`，
因为本地 resolver 缺少外部 `Assembly-CSharp-firstpass`；因此没有把 Release binary、Release UI、
Workshop stage bytes 或 candidate hash 标为 GO。
