# 10-12. Debug/Release isolation、旧模块迁移与不变量

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[9. Integration：session transport 与历史协议删除边界](09-integration-p13-transport.md) · 下一册：[批次：SyncPatch registration、Native ingress、reservation 与 journal ordering](batches/01-sync-registration-and-journal-ordering.md)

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
| `DeterministicSimulationPatch` | `NativeHarmonyBootstrap`（唯一注册） -> `GameBridge/Native/NativeSimulationLoopAdapter`（唯一 lifecycle executor） + `HostTickScheduler` / simulator engine | `Game.SimEveryTick` 只进一个 runtime，且只有 bootstrap 能注册其 patch。 |
| bool 型 `ISimulationLoopSink`、read-only prefix `float`、client receive-time native phase | `CanonicalNativeStepPlan` + lease 型 sink + `NativeSimulationLoopAdapter` + `NativeCanonicalSimulationStatePort` + target producer-owned `NativeLayoutManifest` | `TickStart` 只 arm；prefix 以 `ref float dt` 或等价 seam enforce plan；0/N substep、accumulator/current plan、manifest seal/global order/bucket cursor 经 snapshot/hash；completion 只匹配已完成 lease。 |
| `StateMachineUpdater.AddBucket` / `BucketGroup.AddBucket` 的 Detached-only gate，或 `ManifestEntry<T>` 单点 producer | `NativeLayoutProducerTargetCatalog` + `NativeLayoutProducerContext` + `NativeLayoutSinkGuards` -> `NativeLayoutManifest` / pre-global-cut `NativeLayoutTransition` | ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> -> ManifestEntry<T>`、batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>`、state `InternalUpdate -> AddBucket` 都进入 exact candidate set；stock Game.OnSpawn 两个 batch 绕过 `UpdaterManager<T>.Add`。`ManifestEntry` 只发 slot；两个 sink 依 permit 严格推进并在 post-call 读取 `bucket.frame`。unknown/direct/duplicate/unannotated registration 或原地修改 sealed epoch terminal。动态 registration 只由 transition 打开 successor epoch 后的同构 registration 造成；不按 Detached/worldgen/loop phase freeze。 |
| `RunCatchUpTick` 无 caller、tail replay 只 buffer | `GenerationAssemblyCoordinator` 持有的 exact role driver | tail catch-up 逐 plan 经 bound loop slot 进入同一个 adapter；没有 native execution 不推进 semantic receipt。 |
| process-long `SimulationTickBridge` / random state | `ProductionGenerationSimulationFactory` + coordinator-owned simulation aggregate | 每 generation 从 sealed origin 或 verified snapshot 创建，coordinator teardown 最后 dispose；OnLoad/GameClock 不产生 tick。 |
| Native runtime install 缺 non-null generation-independent sink | `Integration/Bootstrap/GenerationSimulationLoopBindingSlot` | topology 创建一次并让 runtime 安装一次；Detached/Binding/Loading/Genesis/Bound/Terminating 控制 pass-through、skip、genesis CUT 与 normal delegation。factory 不 rebind raw adapter。 |
| simulation factory 与 control factory 无共同 generation owner | `Integration/Runtime/GenerationAssemblyCoordinator` | fresh Stage A 创建/绑定 private genesis aggregate，Stage B 用同一 driver 加 control并发布 runtime；client one-stage。failure 零 session/control publication，teardown 为 loop clear -> control release -> aggregate dispose。 |
| `ProductionComposition`、`ProductionCompositionInputs`、InputsFactory | `Integration/Bootstrap/ProductionProcessTopology` | 原子删除旧四字段 flow；只保留 one-shot `CreateConfiguration(exact Harmony)`，无 public leaf bag/interface/compatibility overload。 |
| `AuthorityFrameKind.Tick`、`AuthoritativeTickFrame`、`AuthorityFrameFactory.CreateTickFrame`、`HostAuthorityRuntime.PublishTick` 及 client tick item/codec | `TickStartFrame`、`TickCompletionFrame`、`HostTickScheduler`、`ClientSimulatorEngine` | 同一 candidate 内删除旧单一 Tick serialization、receive/apply branch；任何旧 tick bytes 均 fail closed。 |
| `PacketHandler` client gameplay ingress | 删除；native/UI owner 直接调用 typed `IIntentPort` | production 不保留 packet-to-intent decoder；旧 callsite 必须原子迁移或不可达。 |
| `GameClient` 的 `GameStateRequestPacket`、`ProtocolVerified` admission flow | `ClientHandshakeDriver` + `ISessionHandshakeTransportPort` + `ISessionAdmissionPort` | transport 先给 exact `TrustedTransportIdentity`，driver 再发 `ClientHello`；P12 packet metadata、legacy lobby proof、`PacketHandler.CurrentContext` 与 numeric transport id 不进入 session authority。 |
| `MultiplayerSession.ShouldHostAfterLoad` 和 UI 直接 native load | `HostBootstrapWorldLoadFence.BeginHostBootstrap` + `NativeWorldLoadOperationSlot` + `FreshHostGenesisBootstrapExecutor` | UI 先 arm typed host-bootstrap operation，再调用 native `LoadGame/NewGame`；prefix/postfix/`Game.OnSpawn` 只推进 matching operation，UI flag 不发布 role、origin/preparation 或 session authority。 |
| retired `GameServer.Start()` host path | generation-owned `ProductionSessionControl` activation | root host bind 后用 explicit host config 启动 selected Steam/Riptide session lifecycle；Steam lobby callback 不启动 transport。 |
| `NetworkingComponent.Update` 的 presentation flush | generation control `TryPump` | persistent main-thread runner 只 pump selected session lifecycle；Faulted 触发 dispatch terminal -> Stop -> carrier clear -> sole termination port，不驱动 native tick或重试。 |
| `PacketSender` host gameplay egress | `HostAuthorityCoordinator` internal outbox | 所有 authority frame 经 gate；没有 direct host command broadcast。 |
| proposal decoder 挂在 `SyncRegistration`、planner 按 execution `RegistryId` 查找 | `ProposalRegistry` + `HostCommandPlannerRegistry(ProposalRegistryId)` + `SyncRegistry` | proposal scope 与 command scope 分开；每个 plan output 单独按 execution registration 验证。 |
| `LifecycleRegistry.Allocate` 被 build planner 直接调用 | `EntityIdentityReservation` + command-time `LifecycleRegistry.Admit` | append 前可 abort，append 后 commit frontier；每个 `BuildCommit` 使用 host-generated building target。 |
| `ProductionSyncCatalog`、`ProductionPacketRegistration`、`PacketSyncAdapters`、`PacketPayloadCodec<TPacket>`、`PacketCommandExecutor`、`ProposalTargetAdapters`、`IPacketExecutionAdapter` | 删除 | `SyncRegistryBuilder` / `SyncRegistration<TPayload,TTarget>` 替代；新 catalog 零 `IPacket`、`PacketRegistry`、packet type-name dispatch 和 generic legacy executor。 |
| `RuntimeComposition`、`ProposalIngressRequest`、`CatalogIntentIngress`、`PacketIntentArguments`、`LegacyPacketExecution`、`ILegacyPacketExecutor` | 删除 | `MultiplayerRuntimeBootstrap` 与 typed native/UI `IIntentPort` 替代；不保留 packet-to-intent、P12 decoder 或 compatibility authority path。 |
| `HostAuthorityRuntime.SubmitProposal`、`HostAuthorityRuntime.PublishTick`、public `AuthorityEgressTransaction.Publish` | 删除或收为 `HostAuthorityCoordinator` private collaborator | 不保留 caller-supplied admission view、tick frame、sequence、ordinal、receipt 或 completion seal。 |
| `ReliableSyncBacklog` canonical tail | `AuthoritativeCommandJournal` + `HostPeerAuthorityLeaseLedger` | authority tail cursor 是 peer lease 的字段；arbitrary reliable queue 降为 after-Ready/presentation 或删除。 |
| Integration-owned `ProductionAuthorityPeerLease` / reconnect token map / live bool | `HostPeerAuthorityLeaseLedger` + persisted `HostPeerAuthorityLeaseSeed` | peer authority state 只有一个 Host owner；Integration 只做 authenticated transport currentness/outbox adapter，不能 mirror mutation。 |
| `IHostLoopbackOutbox` | 删除 | host scheduler 直接执行 frozen bucket；egress transaction 只保留 remote peer reservations。 |
| legacy immigrant offer state / order-insensitive offer commitment | `ImmigrationOfferLedger` + `ImmigrationOfferSnapshot` + `DeliveryPlan[]` | legacy UI/packet 不可升级为 session offer proof；exact Telepad observation 和 delivery materialization 完成前不注册 route。 |
| `IncubationMonitor.Instance.GoTo` 作为 exact descriptor declaring type | `StateMachine.Instance.GoTo(StateMachine.BaseState)` descriptor + incubator receiver classification | `DeclaredOnly` catalog 必须命中 installed Native MethodDef；继承反射匹配不构成 target validation。 |
| `CanonicalJoinPointCoordinator` | `CanonicalJoinPointCore` + `CanonicalPostCutJournal` + `CanonicalArtifactLifecycle` + `CanonicalReloadController` + Ready proof ledger | plan/capture/publish/subscription/failure 分开；shared gate 保留；artifact state 不再散落于 coordinator fields。 |
| `ReadyManager*` | host/client handoff services | 端侧状态分离，proof DTO 放 Common。 |
| `NetworkIdentityRegistry`、`Extensions` | `GameBridge/Entity/LifecycleRegistry` / `IdentityLookup` | lookup 无副作用；lifecycle mutation 显式。 |
| `GameBridge/Entity/LifecycleRegistry`、`BuildingMaterializer`、`NativeMaterializers` 的 Unity-bearing foundation | value-only policy classes + `GameBridge/Native/**` opaque handle/native adapter | cutover 前移除非 Native `GameObject` storage/call；不能靠 interface 名称掩盖 Unity reference。 |
| `GamePatch` / `SaveLoaderPatch` 的 `Game.OnSpawn` completion callback | `GameBridge/Native/NativeWorldLifecycleAdapter` | load operation 与 fence 绑定；native callback 不能自行解除 fence。 |
| `Networking/JoinPoints/WorldLoadLifecycleFence` | `Common/Session/WorldLoadLifecycleStateMachine` + `Integration/Bootstrap/MultiplayerPersistentRoot.WorldLoadDispatchGate` + `Host/Joining/HostBootstrapWorldLoadFence` + `Host/Joining/HostWorldReloadFence` + `Client/Session/ClientWorldLoadFence` + `GameBridge/Native/NativeWorldLoadOperationSlot` | 删除 current static/mixed owner；UI 只 arm host-bootstrap typed operation，Native prefix/postfix/`Game.OnSpawn` 只推进 matching operation；第二个 `Game.SimEveryTick` patch 删除，只保留由 `NativeHarmonyBootstrap` 注册、且 callback 唯一委托给 `NativeSimulationLoopAdapter` 的一组 patch。 |
| `DeterministicGameplayCoroutinePatch` 的 `StartDelayed` / `StartCoroutine` interception | 删除，无 generic replacement | 当前不存在 generic deferred-native abstraction。只有 separately proven named Native domain 才能定义领域专属、可恢复且可哈希的 state；不得保留 stable-ID registry、sentinel action、no-op catalog 或 coroutine closure replay。 |
| `DeterministicSimulation` 的 global `UnityEngine.Random` path | `RandomStateBridge`；仅 Debug `NativeUnityRandomObservationAdapter` | production draw 必须携带 `RandomStreamId`；删除 global RNG mutation。 |
| `SpawnPrefabPacket` / generic lifecycle ingress | materializer registry | entity family 唯一物化器；building never generic spawn。 |
| `DebugTools/AgentControl` | `DebugTools/**` | 保留 typed control/query adapter；runtime unavailable 时只返回 typed failure，不能启动 session；Release 零引用。 |

process graph 的唯一 owner 是 `Integration/Bootstrap/ProductionProcessTopology`；bootstrap 只执行
configuration guard 和委托。`MultiplayerMod.OnLoad` 只能 one-shot 创建 configuration，调用
`Configure`，再安装 topology。此时 root 保持 session unbound；它不能用 default input、P12
authority、empty artifact、fake seed 或 local tick 提前 bind session，
也不能先或后 `AddComponent<NetworkingComponent>`、安装旧 authority tick patch、启动旧 canonical
packet plane 或调用 retired `GameServer.Start()` 再尝试“替换”为新 runtime。topology 在 root install
前完成 Native target catalog validation、explicit registry construction/fingerprint、session transport/session
ports、host/client slot construction、persistent transport-pump runner、GameBridge adapters 与 runtime
install。fresh host 仅在 exact world-ready/J0 后由 generation assembly coordinator 组装；client 仅在
exact session admission、verified snapshot/`SnapshotGeneration` 后组装。任一 concrete dependency 或 later bind proof 失败都使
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
11. 每个 production session 恰好由 `NativeHarmonyBootstrap` 注册一组
    `Game.SimEveryTick(float)` patch；prefix 必须以 `ref float dt` 或等价 seam enforce exact plan，
    prefix/native/postfix/finalizer 只能由 `NativeSimulationLoopAdapter` 执行。无计划 local call skip；
    catch-up 走同一 adapter；旧 patch、第二注册者或 replay-only native bypass 不得并存。
12. authority commit 先完成无可见副作用的 plan/outbox reservation，再 append journal，
    再 commit allocation frontier、写 `TailAcceptedCursor` 并 commit outbox；reserve/append failure
    不能改变 journal head，append 后 commit 失败只能 terminal。
13. authority data-plane 的非 `GameBridge/Native/**` source 不得 import、store、return 或 accept
    Unity/Harmony/native types；opaque native handle 不得 expose 这些 types。无关 UI/presentation
    code 也不得借此取得 authority port。Harmony/Native host-native patch 只能构造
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
    `CanonicalNativeStepPlan` 的 immutable `SimulationTickLease` 穿过 Native lifecycle；native accumulator、
    current plan、sealed `NativeLayoutManifest` 和 required state-machine bucket cursor 进入
    snapshot/hash。candidate set 必须覆盖 ordinary `Add -> UpdaterManager<T>.Add -> Schedule<T> ->
    ManifestEntry<T>`、batch `RegisterBatchUpdate<UI,T> -> ManifestEntry<UI>` 与 state `InternalUpdate ->
    AddBucket`；`ManifestEntry` 只发 slot，两个 `AddBucket` sink 只接受
    `Pending -> EnteredStateMachineSink -> EnteredBucketGroupSink -> Completed(frame, frameLocalSlot)` permit。
    rate `3..7` 进入 sim layout，rate `0..2` 精确排除。unknown batch/state specialization、rate/UI mismatch、
    duplicate/unannotated、reflection direct `ManifestEntry` 或 external direct 两级 sink 均 terminal。普通 registration
    不得修改 sealed epoch；只有 target-only
    `NativeLayoutTransition` 在 global cut 前打开 successor epoch、两端注册同一 producer layout 并 seal
    successor manifest，才能进入下一 snapshot/hash lineage。client 只有 matching local hash 与 host
    completion seal 均存在时才推进 `AppliedSimulationReceipt`。
17. `IIntentPort` 的返回值只描述 structured ingress status；Debug CLI 的完成条件来自
    `IReadOnlyQueryPort` 的 session/replay/receipt state，不能靠日志或一次 Submit 返回值猜测。
18. 每个 authority frame 的 canonical envelope bytes 必须认证 exact frame identity、body、
    prior-prefix identity 和 resulting last-command sequence；`JournalReceiveCursor` 只能由这些 bytes
    推导 resulting `JournalPrefixCommitment`。TickCompletion、persistence、tail replay、reconnect 和
    Ready 都不得接受 synthesized 或 side-channel prefix proof。
19. `SyncMethodDescriptor` 只描述真实 Native/Harmony ingress；每个 authority execution registration
    只使用 `SyncCommandDescriptor`。command descriptor validator 与 Harmony ingress validator 都必须
    fail closed；unknown descriptor 不能因 validator 的默认分支而通过。
20. proposal 的任何 validation 路径都不能实例化、缓存或比较假的 `StateRevisionTransition`。revision
    由 host planner 在 authority gate 内读/预留，且只进入 prepared command/commit。
21. `CanonicalSessionArtifact` 内的 legacy bytes 永远不是 Protocol 13 envelope lineage。host/client
    seed/start provider 缺失，或 non-empty tail 未能给出 exact session carrier 时，session bind 必须拒绝。
22. `CanonicalEpochGeneration` 只标识 journal/cut/prefix anchor，`SnapshotGeneration` 只标识
    transfer/load；`SnapshotManifestIdentity` 显式绑定二者。两域不得 compare、derive、convert 或经
    raw `long` 赋值。native artifact identity 从 prefix anchor canonical generation 派生，load/restore
    原样转发 SnapshotGeneration。world-load、connection、coordinator revision 同样使用独立 typed value。
23. `HostPeerAuthorityLeaseLedger` 是 reconnect、tail/receipt、Ready proof 与 live ownership 的唯一
    可写 owner。binding rotate、credential lineage rotate、Ready transfer 和 persisted seed 要在同一个
    authority transaction 中线性化；`string token + bool live`、client id 或 legacy barrier 都不构成
    lease proof。
24. host 不消费自身 authority frame。host 从 scheduler 的 frozen bucket 直接执行；authority egress
    只面向 frozen remote live lease。任何 local loopback queue、receipt 或 outbox reservation 都是
    禁止的第二数据面。
25. persistent session master seed 只来自成功 Native load/worldgen 后的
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
    `ProductionComposition*` flow 删除。`SessionControlSlot` 初始 unbound；每 generation 只 install
    one new control；它只由 generation assembly coordinator 创建和发布。
31. 每 generation one exact `IAuthorityAdmissionMaterialIssuer` instance 同时注入
    `SessionAdmissionPorts` 与 authority runtime ports。initial verifier 在全部 nonterminal persisted
    leases 中唯一；reconnect request/reservation 携带 `PriorLease + Replacement`，issuer 独立验证 prior
    proof/lineage/revision/binding/tail/receipt。facts 绑定 one verifier 创建的 exact snapshot-transfer
    identity。P12/lobby/packet metadata 不构成任何 session proof。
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
33. client activation request 显式携带 external `ClientHello` XOR `ClientReconnect` 与 explicit
    native client config；不推断 proof/endpoint/identity。native activation 只有 `Started` 才 arm；
    `TryPump == Pumped` 且 exact carrier 已存在后 driver 才能 Advance。snapshot load、tail、receipt、
    Ready 完成前不能发布 client activation 或 multiplayer native tick。Steam lobby callback 只发布
    typed lobby fact，不能 activation/start/config derivation/session authority。
34. generation-owned `SessionTransportLifecycle.TryPump` 是唯一 transport update/receive owner，
    结果只有 `Unbound/Pumped/Faulted`。Faulted 后按 dispatch terminal、Stop、carrier clear、sole
    `SessionTerminationSlot -> ISessionTerminationPort.TerminateSession()` 顺序终止；target
    验证 exact active generation并进入 coordinator teardown。不执行 tick/retry，slot prebind fail closed；
    teardown 先 clear loop slot，再 terminate/release control，最后 dispose simulation。
35. 在 canonical snapshot anchor，`ClientAdmission.InitialPrefix` 必须与
    `ClientAdmission.InitialReceipt.RequiredJournalCommitment` exact equality，并与
    `SnapshotTransfer.Manifest.PrefixAnchor` 的 canonical generation/anchor identity 一致；manifest 的
    exact `SnapshotGeneration` 另行传给 transfer/load，不参与 prefix equality。该 equality 建立
    client 的 initial session lineage；只有 snapshot anchor 之后的 exact canonical session tail frame 才能
    推进 receive cursor、tail state 或后续 receipt。transfer metadata、page checkpoint、Ready input
    或 side-channel digest 都不能替代或提前推进它。这是 peer/client admission receipt invariant，
    不适用于 fresh-host seed receipt。后者的 `RequiredJournalCommitment` 是 CUT 后 TickStart
    commitment，必须经 validated retained session tail 因果覆盖 snapshot CUT anchor，不能与 anchor 做
    equality；其 state hash 是 J2 的 post-genesis/post-native cut state，artifact 与 Stage B seed 必须
    绑定该 hash。`PreCutStateHash` 仍仅证明 sealed Stage-A baseline，不能要求与 J2 相等。typed
    `CanonicalSnapshot` 与 transfer identity 分开传播，wire identity 不能替代 snapshot material。
36. `ISessionAdmissionPort` 的 admission 只 attach 一个 `HostPeerLeaseStage.Loading` lease，附带
    Host-issued、sender-free `ReadyHandoffBinding` 与 opaque `ReadyCommitToken`。admission 不接受或
    产生 `ReadyHandoffProof`/`ReadyHandoffRecord`，不进入 `Prepared`、`ReadyReserved` 或 `Live`。
    client 完成 exact snapshot 与 session tail materialization，并形成相应 semantic receipt 后，
    `HostReadyHandoffService` / ledger 才能开始 `Prepared -> PreparedAcknowledged -> Committed`、
    `ReadyReserved -> Live` 的 Ready transition。
37. `ClientAdmission.TailReplayTarget` 是 Host 在同一 `AuthorityTransactionGate` admission
    transaction 内冻结的 exact `JournalPrefixCommitment`。它与 `InitialPrefix` 同 generation，且在
    exact session lineage 中等于或后继于 `InitialPrefix`；它不含 `AuthorityFrame` bytes、frame batch、
    `IPacket` 或任何 legacy metadata。client 只从 ordinary exact canonical session envelope 接收 frame，
    并只 replay 到该 target；`TailReplayTarget == InitialPrefix` 表示 zero tail。target 之后的 frame
    保留给 live buffer，不能混入 snapshot/tail materialization 或 Ready proof。
38. `FrozenBootstrapPolicy` 只保存 immutable build/registry/codec/capacity/schema/version/native
    descriptor/native-simulation-schema facts；live runtime、tick bridge、generic deferred-native state、
    semantic seal、random state 和 current tick 不得进入 policy。
39. `ProductionGenerationSimulationFactory` 是 generation simulation state 的唯一 creator。fresh host 只从
    sealed origin，client 只从 verified `CanonicalSnapshot + SnapshotGeneration` 创建；它返回 disposable
    simulation aggregate，coordinator 在 teardown 最后 dispose。factory 不创建、持有或发布 session control。
40. generic deferred-native observer、registry 和 pending queue 均不存在。tail catch-up 必须由同一
    generation driver/adapter 执行 native plan；`CanonicalNativeStepPlan` 与 driver/adapter source surfaces
    已存在，但 production root 缺有效 bridge provider、native cursor/layout provider composition 与
    `RunCatchUpTick` production caller，保持 `NO-GO`。只有 separately proven named Native domain 才能定义领域专属、可恢复
    且可哈希的 pending state。
41. topology 创建 one process-owned internal `GenerationSimulationLoopBindingSlot`，并以它作为 non-null
    sink 只执行一次 `IProductionNativeRuntime.Install`。状态为 Detached/Binding/Loading/Genesis/Bound/
    Terminating。Genesis 只接受 same-generation registered global ControlCut J1 plan；ordinary/normal/unarmed
    call 均拒绝。promotion 只允许同一 exact driver `Genesis -> Bound`。stale callback/lease、duplicate/
    cross-generation bind/promotion、wrong-generation clear 或 active-lease clear 均 terminal；factory 不
    rebind raw adapter。该 loop-state machine 不授权 native layout registration，也不决定 manifest 的
    freeze：target-only `NativeLayoutTransition` 才可在 global cut 前打开 successor layout epoch；两端
    完成相同 producer registration 并 seal successor manifest 前，任何 runtime registration 都 terminal
    divergence。
42. topology 持有 one `GenerationAssemblyCoordinator`，它是 simulation/control factory 的唯一 caller。
    fresh Stage A 私有持有 `GenesisSimulationAggregate`，不发布 control/session/admission/lease/transport；
    Stage B 只在 exact result 与 prerequisites 后以 same driver 构造并发布
    `GenerationRuntime(driver, control)`。client 保持 one-stage verified-material assembly。任何 failure 清
    exact loop state并 dispose unpublished aggregate；terminal/reset 固定 clear loop、terminate/release control、
    dispose driver/aggregate。
43. `NativeLayoutManifest` 是 producer-owned native value state，不是 `ManifestEntry<T>` 单点推断、
    `BucketGroup.AddBucket` sink-side patch result，也不是 Detached/worldgen/generation-loop phase flag。它绑定
    exact Native assembly fingerprint、canonical epoch、only-sim entry、producer family/stable key、global order、
    producer slot、sink-assigned frame/frame-local slot、cursor state 和 sealed digest；snapshot/hash/restore 对同一 canonical body 做 exact validation。
    scheduler ordinary context 来自 exact `Schedule` args 与 actual generic context；batch context 来自原始
    `ldtoken T`、rate 和 actual `MakeBucketId` local。state identity 只来自 `__instance.GetType()`，helper 必须
    generic-neutral；action ordinal 是 append 前的 `updateActions.Count`，并与真实 `updateTableIdx`/action/
    `bucketCount`/slot/bucket locals 一起捕获。manager prefix 在 `Activator.CreateInstance` 前准备 target，created
    callback 已太晚。shared generic body 只有 actual instance identity 与 exactly-one wrapper-hit probe 均 green
    才可接受。sealed manifest 对一个 layout epoch immutable；target-only `NativeLayoutTransition` 只能在
    global cut 前打开 successor epoch，并要求两端 producer registration 与 successor manifest seal 一致。
44. `ICanonicalNativeLayoutPort` 是 layout generation 的唯一 internal seam：fresh 走 `SealFresh`，client 在任何
    cursor restore 前走 `RequireClientLayout(generation, snapshotState)` 并验证 payload/digest，successor 走
    matching `BeginSuccessor(transition) -> SealSuccessor(scope)`。`SealFresh`、`RequireClientLayout` 与
    `SealSuccessor` 这三个 manifest-returning method 将同一个 immutable manifest identity 交给
    snapshot/transfer/admission/reconnect/Ready lineage；`BeginSuccessor` 只返回 transition scope，不参与该
    identity 传播。reconnect 复用同
    generation manifest/digest，不重新收集；client load failure 先撤销未发布 layout bind/restore，再清
    world-load 与 generation binding。
