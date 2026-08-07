# 冻结：command execution、entity lifecycle 与 native materialization

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[批次：entity execution/lifecycle source contract、owner phase 与 authority egress](../batches/04-entity-execution-and-owner-phase.md) · 下一册：[18. 类设计冻结：client apply checkpoint 与恢复](../batches/06-client-apply-checkpoint.md)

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

GameBridge/Native
  NativeTargetHandlePort
  NativeProductionRegistrationSources
  native adapters / Harmony ingress / simulation state port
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

#### 17.3 `LifecycleRegistry`、identity lookup 与 native handle

`LifecycleRegistry` 是 process-long identity owner，也是 reservation observer。它的实体状态只有：

```text
Allocated -> Bound -> Retired -> Tombstoned
```

状态含义和允许调用如下：

| 状态 | 可执行操作 | 拒绝条件 |
| --- | --- | --- |
| `Allocated` | creation materialization、exact native bind、snapshot restore 后的 rebind | 普通 command target lookup；重复 bind；未完成 native restore 的直接执行 |
| `Bound` | command target lookup、state apply、native cleanup | revision/world/prefab 不同；重复 bind；没有 live Native handle |
| `Retired` | cleanup complete -> tombstone | 继续执行 command；跳过 cleanup 直接恢复 bound |
| `Tombstoned` | 仅作为 terminal identity 留存 | 任何重新绑定、执行或复用 net id |

`LifecycleRegistry.Lookup(SyncTargetId)` 先验证 net id，再验证 lifecycle revision、world id 和 prefab
hash；只有 `Bound` 返回 found。`IdentityLookupTargetResolver<TPayload>` 接着调用
`INativeTargetHandlePort.ValidateBoundTarget`，所以 registry 中有 identity 不能替代 live native
handle。`NativeTargetHandlePort` 负责真实 `GameObject` handle、`NativeIdentity`、world/prefab/
revision exact match 以及 `Forget`；它不改变 lifecycle state。

snapshot restore 的顺序固定为：

```text
LifecycleRegistry.RestoreSnapshot
  -> prior Bound entries become Allocated + RequiresNativeRestoreBinding
  -> native world load / entity reconstruction
  -> NativeTargetHandlePort bind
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
和现有孵化 native-event 对应的 `Creature`。`NativeProductionNativeRuntime` 把这个 registry 传给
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
NativeProductionNativeRuntime
  -> one LifecycleRegistry
  -> one NativeMutationGate
  -> one EntityCreationMaterialization
  -> one EntityMaterializerRegistry
       -> family-specific IEntityMaterializer
            -> exact native adapter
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
- `IGenerationNativeStepPlanPort`：arm exact `CanonicalNativeStepPlan`；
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

`NativeProductionRegistrationSources` 当前拥有真实的 world、tools、social、policy registration
source。每个 source 通过 `FrozenProductionCommandCatalog` 注册 proposal、execution 和 host planner。
本批把 materializer ownership 上移到 `NativeProductionNativeRuntime`：world/tools source 只向共享
registry 注册各自的 exact Native adapter，并把 registry-owned typed materializer 传入 execution catalog。
这闭合了生产 construction root 的 single-owner 约束，但没有创造不存在的 world factory caller，也
没有把 opaque lifecycle command decoder 当作已实现。

当前 caller 状态按证据分类：

| 类/入口 | 当前状态 | 设计结论 |
| --- | --- | --- |
| `ClientSessionRuntimeFactory -> ClientCommandExecutor` | 有真实 caller | 保留为唯一 client execution seam |
| `ProductionProtocolGraph.Freeze -> ProductionCommandCatalog` | 有真实 pre-root caller | 保留；root blocker 解除前不宣称 operational generation |
| `NativeProductionRegistrationSources` | 有真实 native runtime construction caller | 保留 registration source 分层 |
| `EntityMaterializerRegistry` | `NativeProductionNativeRuntime` 唯一 production owner；通过 shared instance 注册 GenericPrefab、ElementResource、Building、Creature(incubation) | 保留 single owner；`EntityLifecycleCommand` 仍需显式 typed registration 才能执行 |
| `ProductionWorldModuleFactory.CreateNative` | 已改为显式接收 shared registry，当前仍没有 production caller | 不在 factory 内重复构造；未来 caller 必须传入同一 runtime-owned registry |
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
NativeProductionNativeRuntime
  -> EntityCreationMaterialization(inputs.Lifecycles)
  -> EntityMaterializerRegistry(creation, mutationGate)
  -> NativeWorldRegistrationSource(shared registry)
       -> RegisterGenericPrefab(NativeGenericPrefabNativeAdapter)
       -> RegisterElementResource(NativeElementResourceNativeAdapter)
       -> NativeEventMaterializationPort(shared registry)
       -> RegisterIncubation(native-event port)
  -> NativeToolsRegistrationSource(shared registry)
       -> RegisterBuilding(NativeBuildingNativeAdapter)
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
0 error`；新 route 与相邻 world/entity、generation provider、Native producer、tick、journal、snapshot/tail、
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

construction root 仍只创建一个 `EntityMaterializerRegistry`。D21 在所有 Native family route 注册完成
后，由 `EntityLifecycleExecutionCatalog` 调用 registry-owned lifecycle materializer registration：
GenericPrefab、ElementResource、Building 的 `Create` descriptor 有显式 binary decoder；Creature
incubation、Minion、通用 state apply、BindExisting 和 Tombstone 没有完整 native seam，保持 terminal
unsupported。现有 `Register(IEntityMaterializer)` 的显式扩展语义保留，typed native route 注册不会
偷偷覆盖外部 family materializer。

这个边界让 `ClientCommandExecutor` 可以消费同一个 frozen registration fingerprint，但它没有把
native save/rebind、所有 creature/minion method、完整 command/tick lockstep 或 reconnect restore
伪装成已完成。D21 的下一步仍然是显式 admission mode、唯一 client restore plan 和真实 native
caller；不能从这条 registration 线推断 host/client 两端 hash parity。
