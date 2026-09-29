# 4. 同步注册与 typed execution seam

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../RWMT_CLASS_DESIGN.md)
> 上一册：[2-3. 领域语言、身份域与目录依赖方向](03-domain-language-and-layout.md) · 下一册：[5. 单一 host authority commit](05-host-authority-commit.md)

## 4. 同步注册与 typed execution seam

RWMT 的 `Sync` 将注册成员与 Harmony patch 放在同一体系。ONI 不接受自动反射暴露任意
游戏方法；每一个动作都必须有显式 registration。native interception 与已排程 command execution
使用不同 descriptor，避免把 Native adapter method name 伪装成 Harmony target。

### 4.1 `SyncRegistry`

`SyncRegistryBuilder` 在 bootstrap 中构造 registry，`SyncRegistry` 在 handshake 前冻结。
每个 registration 由下列类组成：

| 类 | 职责 | 必须具备的内容 |
| --- | --- | --- |
| `ProposalRegistryId` / `ProposalRegistration<TProposal>` | 未授权意图的稳定入口。 | proposal codec、proposal scope、authority policy、允许产生的 execution registry 集合；它不复用 `RegistryId`，也不携带已分配 command target。 |
| `SyncCommandDescriptor` | 已排程 authority command 的执行身份。 | stable handler id、execution schema id、binding fingerprint；key 由 handler id 派生；不含 native method identity。 |
| `SyncMethodDescriptor` | 精确 native/Harmony ingress 方法协议。 | declaring type、method、参数类型、return policy、Native binding fingerprint；只属于 ingress catalog。 |
| `HarmonyExecutionPermit` | command executor 进入一个精确 native ingress 时的短生命周期 permit。 | 绑定 current `CommandExecutionContext`、ingress binding key、generation/tick/sequence；不可序列化、不可缓存、不可授权其他 ingress。 |
| `SyncFieldDescriptor` | 版本化领域字段更新。 | field revision、read adapter、apply adapter、value schema；禁止通用 reflection write。 |
| `SyncDelegateDescriptor` | 可重放回调。 | target/capture codec；禁止 closure、Unity graph 和 arbitrary delegate serialization。 |
| `SyncRegistration<TPayload,TTarget>` | 一个**已排程 command**的封闭 typed binding。 | `SyncCommandDescriptor`、registry id、kind、scope、command codec、payload-aware target resolver、executor、authority policy；不解码 UI proposal。 |
| `ICommandPayload` | command payload marker。 | 每个 payload 是 immutable domain DTO；没有 `IPacket` 或 raw dispatch context。 |
| `ICommandProposal` | host planning 前的 proposal marker。 | 和 `ICommandPayload` 是两个不兼容的 marker；一个类型不能同时实现二者。 |
| `IResolvedSyncTarget` | 已验证的执行 target marker。 | 只含 `SyncTargetId` 和 value-only resolution facts；不含 `GameObject`、Unity object 或 Native type。 |
| `INativeTargetHandlePort` | policy 到 native object 的窄 bridge。 | public members 不暴露 Unity type；实现和唯一 opaque handle 均在 `GameBridge/Native/**`。 |
| `INativeWorldLoadPort` | `SnapshotLoader` 到 native save/load 的窄 bridge。 | 位于 `GameBridge/Loading`，唯一实现是 `GameBridge/Native/NativeWorldLoadOperationSlot`；只接受 immutable artifact identity/read port、generation 和 value-only request，返回 typed success/failure；不暴露 Unity/Native type，不直接改变 `WorldLoadDispatchGate` phase、Ready/session/journal。 |
| `ITypedCommandExecutor<TPayload,TTarget>` | 唯一 domain executor。 | 只接收 matching typed payload/target 和 `CommandExecutionContext`。 |
| `SyncCommandDescriptorValidator` | authority registry startup validator。 | 验证 handler/schema id、derived binding key、fingerprint、registration uniqueness 与 command binding schema；不能把 unknown descriptor 默认判为 valid。 |
| `NativeHarmonyIngressValidator` | ingress catalog startup validator。 | 只验证 `SyncMethodDescriptor` 与 target catalog 的 `MethodInfo`、overload、return policy、fingerprint 完全一致。 |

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
handler id。这样 `world.assignment.execute.v1` 和 `social.schedule-add.execute.v1` 可以稳定进入
candidate fingerprint，却不会要求 Native 中存在同名方法。

### 4.2 Harmony 的三个明确模式

Harmony ingress 与 authority execution 是两个相邻但不重叠的 catalog：

```text
real Native method/property
  -> NativeHarmonyIngressCatalog + SyncMethodDescriptor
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
  -> narrow native port
```

`NativeHarmonyTargetCatalog` 只保存上半图的真实 target。`WorldExecutionCatalog` 和
`SocialExecutionCatalog` 不得把 adapter 的 `Apply(...)` 或 wishful
`ApplyXxx(...)` 放入该 catalog；它们使用 `SyncCommandDescriptor`。`SyncFieldDescriptor` 和
`SyncDelegateDescriptor` 也不能成为绕过 command registry 的 generic execution path。

已注册 Harmony ingress 只有三个模式：

1. **proposal mode**：没有 `CommandExecutionContext`。它从已注册 native call 捕获
   stable domain arguments，构造 `ClientIntent`，提交 `IIntentPort`，并跳过原方法。
   host 本地 UI 与 remote client 都走同一 admission path。
2. **host-native capture mode**：host-side Native/Harmony patch 只读取 exact native facts，构造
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

`NativeMutationGate` 现在只承认 `CommandExecutionContext`。所有 scope 必须在 `finally`
中恢复（gate 的 `Scope` 就是 `IDisposable`，且强制按栈序退出）。

原文还列了 `LoadApplicationContext` 与 presentation-only context。两者都已删除，理由相同：
没有生产者。presentation plane 整棵已退休；load context 的入口 `EnterLoad` 从未被调用，
而且没有地方可以调用它——restore 不 materialize 任何东西，joiner 的世界由游戏自己的 save
loader 装回，`ProductionLifecycleSnapshotRestorePort` 只负责把 loader 交还的 identity 重新
bind。entity materializer 与 destruction coordinator 只能经由 `NativeMutationCommandExecutor`
到达，即"native effect 只是执行 canonical command 的后果"这条规则本身。
`CommandExecution | LoadApplication` 这类 mask 因此只剩下前半有效，已一并收紧。要重新引入
load context，必须在同一次改动里带上它的入口；`WiredSeamContractTests` 拒绝任何没有 entry
point 的 context kind。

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
-> Native materializer creates/places native object
-> LifecycleRegistry.Bind(observed descriptor)   # only after exact native binding
```

现有实体操作使用 `ExistingTargetBinding`，要求 lifecycle 已 `Bound` 且 Native opaque-handle port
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
      -> IBuildPlanningReadPort validates Native definition/Grid and returns ordered placements
      -> IBuildingIdentityReservationPort reserves N lifecycle identities
      -> N x PreparedCommand(BuildCommitRegistration, Building target, BuildCommit)
  -> canonical command frames
  -> tick execution: admit -> BuildingDef.Build/TryPlace/TryReplaceTile -> bind
```

`IBuildPlanningReadPort` 和 `IBuildingIdentityReservationPort` 是 `GameBridge/Build` 的 narrow
contracts；实现可以在 `GameBridge/Native/**` 读取 `Assets`/`Grid` 和 allocator，但不能 materialize
或 mutate world。`NativeBuildCommitPlanningAdapter` 不能继续直接调用
`LifecycleRegistry.Allocate`，因为当前 `Allocate` 同时推进 allocator 与 registry entry，不能在
journal append failure 时回滚。它要拆为 allocator reservation 和 command-time `Admit`。

完成建筑只允许 `NativeBuildingNativeAdapter` 的 `BuildingDef.Build`、`TryPlace` 或
`TryReplaceTile` 分支。四个 `Util.KInstantiate` overload 只属于明确许可的 generic-prefab
family，不能成为完成建筑的替代 materializer。
