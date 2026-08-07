# 8. GameBridge：实体、物化、销毁和随机数

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[7. Client simulator、snapshot、cut 与 reconnect](07-client-snapshot-cut-reconnect.md) · 下一册：[9. Integration：session transport 与历史协议删除边界](09-integration-p13-transport.md)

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
lookup/bind 通过 `INativeTargetHandlePort` 进入 `GameBridge/Native/**`。native `NetworkIdentity`
component 只能是 GameObject 上的 view，不是第二个 registry。
`NetworkIdentityRegistry` 不得 allocate、bind、revise、retire、tombstone 或镜像
`LifecycleRegistry` 状态；legacy lifecycle bridge 在 one-way cutover 删除。snapshot restore
把原先 `Bound` 的记录恢复为带 immutable expected binding descriptor 的 `Allocated`，只有
`BindAfterNativeRestore` 校验同一 world/net id/revision/prefab hash 后才能再次转为 `Bound`。
在此之前 `IdentityLookup` fail closed，不能用 object scan、位置、名称或旧 component 回填。

`CanonicalEpochGeneration` 和 `SnapshotGeneration` 在 snapshot/transfer/load 链中始终分域。
prefix anchor、journal 和 native artifact identity 使用前者；transfer manifest、world-load request 与
restore 使用后者。`SnapshotManifestIdentity` 同时携带两个 typed 字段，只用于证明它们属于同一
manifest；这不授权 compare、derive、convert 或把一个字段的 `.Value` 赋给另一个字段。

### 8.2 materializer

| materializer | domain payload | native adapter | 约束 |
| --- | --- | --- | --- |
| `BuildingMaterializer` | `BuildCommit` | `NativeBuildingNativeAdapter` | completed/queued/replacement 走各自 `BuildingDef` API；identity 必须与 active command target 相同。 |
| `GenericPrefabMaterializer` | `GenericPrefabCommit` | `NativeGenericPrefabNativeAdapter` | native-required prefab 和 completed building 拒绝。 |
| `ElementResourceMaterializer` | `ElementResourceCommit` | `NativeElementResourceNativeAdapter` | 资源参数、world、identity 全由 command payload 给出。 |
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
| `NativePersistentSessionSeedSource` | 在成功 worldgen/load 后读取 `SaveLoader.Instance.GameInfo`，以 `SaveGame.GetSaveUniqueID(GameInfo)` 的 strict UTF-8 SHA-256 前八字节导出 nonzero master seed，并创建空 stream canonical state。 |
| `SessionRandomStateSlot` | 在 host bind 前只接受上述 Native source，在 client bind/restore 时只接受 canonical snapshot random section；同一 persistent root 共享它。 |
| `StateHashCollector` | sorted read-only contributors 的 canonical hash；不修复 world。 |
| `NativeMutationGate` | command/load/presentation context admission；所有 native mutation 要求相应 context。 |
| `ProductionGenerationSimulationFactory` | `CreateFreshGenesis` 只创建 Stage A simulation aggregate与 temporary execution ports；verified client material 创建 normal aggregate。它不创建 control/session；最终 dispose 由 assembly coordinator 触发。 |
| target `NativeLayoutProducerTargetCatalog` / `NativeLayoutProducerContext` / `NativeLayoutSinkGuards` | catalog 精确列出 ordinary `Schedule<T>`、batch `RegisterBatchUpdate<UI,T>`、state `InternalUpdate` candidates；context 保存 actual generic/runtime identity 与 producer locals；guards 要求 `AddBucket -> BucketGroup.AddBucket` exactly ordered permit，并只在 post-call 读取 `bucket.frame`。当前无 runtime-proven implementation，保持 `BLOCKED / NO-GO`。 |
| target `NativeLayoutManifest` / `NativeLayoutTransition` / `ICanonicalNativeLayoutPort` | manifest 绑定 assembly fingerprint、canonical/layout epoch、producer stable key、global order、producer slot、sink-assigned frame/frame-local slot、cursor state 与 sealed digest。internal port 返回 fresh/client/successor 的 verified immutable identity；transition 是 target-only pre-global-cut command。当前无 production implementation，保持 `BLOCKED / NO-GO`。 |
| `NativeCanonicalSimulationStatePort` | exact ABI capture/restore `simDt`、`simSubTick`、`hasFirstSimTickRun`、current native plan 和 sealed manifest-required state-machine bucket cursors；不可从任一 `AddBucket` sink、Detached phase 或 post-hoc scan 推断 key/order。 |

`RandomStreamId` 是 canonical tagged union：`Command(generation, world, sequence)`、
`Tick(generation, world, tick)`、`Control(generation, control kind, control revision)`、
`Load(generation, snapshot digest)`。`RandomStateBridge` 用固定 algorithm version、session seed 和
domain-separated canonical `RandomStreamId` bytes 派生 seed；每次 draw、algorithm state 和 draw
count 均进入 persistence/state hash。zero-command tick 必须使用 `Tick` stream，不能回退 global
RNG。`UnityEngine.Random` 仅可由 `NativeUnityRandomObservationAdapter` 在 Debug observation
读取，不能进入 receipt、baseline、cut proof 或 convergence claim。任何 handler 使用 Unity
global RNG 时，要么改为 `RandomStateBridge`，要么在 multiplayer session 中 fail closed。

`NativePersistentSessionSeedSource` 不能在 bootstrap、连接建立或 client local startup 调用。fresh host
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
proven named Native domain 才可增加领域专属的可恢复、可哈希 pending state。

### 8.4 Native 专用实体构建合同

以下类属于 `GameBridge/Native/**` 的 implementation。它们的 value contract 在 `GameBridge/World`、
`GameBridge/Social`、`GameBridge/Dlc`；`Common`、`Host`、`Client` 与 `Integration` 不保存 native
object 或 `ITelepadDeliverable`。

| 领域 | value-side class | Native adapter | 精确规则 |
| --- | --- | --- | --- |
| incubation Start/Complete | `IncubationTransitionCommit`、`IncubationPendingCommandLedger` | `NativeEventMaterializationPort` | Start 只进入 hatching；Complete 以 Start 已提交 child identity 调用 `IncubationMonitor.SpawnBaby(IncubationMonitor.Instance)`。Native 不提供 template 参数，schema 显式编码 `TemplateArguments.Count == 0`。 |
| incubation ingress | `IncubationTransitionObservation` | `NativeLifecyclePatchAdapter` / `NativeHarmonyTargetCatalog` | `GoTo` 的 descriptor 精确指向 `StateMachine.Instance.GoTo(StateMachine.BaseState)`；`IncubationMonitor.Instance` 只作 receiver/state 分类。`SpawnBaby` 是 `IncubationMonitor` 的 private static exact target。 |
| bionic assignment | `BionicAssignmentProposal` -> `BionicAssignmentCommit` | `NativeBionicAssignmentIngressAdapter` / `NativeDlcNativePort` | ingress 只 canonicalize `MinionIdentity`、`StoredMinionIdentity` 或 `MinionAssignablesProxy.GetTargetGameObject()`；null、`AssignmentGroup` 与未知 `IAssignableIdentity` 拒绝。commit 不含 invented slot id 或 `target_instance_id`；native execution 使用 permit 后的 `BionicUpgradeComponent.Assign` / `Unassign`。 |
| immigration | `ImmigrationOfferStateMachine`、slot-only `ImmigrantSelectionProposal`、`ImmigrantDeliveryPlan` | `NativeImmigrationOfferObservationPort`、`NativeImmigrationDeliveryMaterializer` | offer order、selection slot、delivery shape、commitment 与 generation/reshuffle RNG 是 host state。selection 以 exact active deliverable 进入 `Telepad.OnAcceptDelivery`；reject 调 `Telepad.RejectAll`。UI `ImmigrantScreen` 只捕获 proposal，不执行 authority mutation。任何 deferred native delivery 必须先作为具名领域证明其可恢复、可哈希 state；当前没有该合同。 |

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
descriptor 组成。Host planner 从 package id/quantity 的 Native catalog 计算 content batch：element
为一个 resource，discrete prefab 为 exact `ceil(quantity)` 个 child。child family 必须逐 package
catalog 证实；未知 package 拒绝，不能默认 `GenericPrefab`。所有 wrapper/content identity 由一次
reservation transaction 批量预留。

`IImmigrationSelectionMaterializerPort.Materialize(plan, printingPod)` 复用通用 planned/batch creation
scope 与 `AdmitCreation -> exact observed binding -> Bind` 路径。duplicant delivery 可以在 command
内完成。care package 的任何 deferred native delivery 当前没有 production contract，因而不得登记
generic pending action、调用 `CarePackage.SpawnContents` 自行产生未计划 child，或假称进入
snapshot/state hash。只有该具名 Native domain 另行证明其 native state 可恢复且可哈希后，才能引入
domain-specific contract；native side effect 后任一 binding 或 offer completion 失败仍须
session poison/resync/terminal，没有可信 rollback 或 retry path。

当前 production path 仍使用 legacy packet、legacy offer state 与 order-insensitive commitment；
`IImmigrationHostPlanner` 和 `IImmigrationSelectionMaterializerPort` 也没有 concrete session source。
在上述 aggregate、Native observation、planner、具名 domain contract 和 legacy authority path 证明完成前，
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
内部选择 empty slot，因此 command schema 没有 slot field。执行侧的 `NativeDlcNativePort` 只在 active
`HarmonyExecutionPermit` 下调用 exact `Assign(IAssignableIdentity)` 或 `Unassign()`；planner/adapter
都不把 `AssignmentGroup`、unknown assignee 或 native instance id 转成 canonical identity。
