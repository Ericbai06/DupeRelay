# 18.47.16 host genesis 完成事实的类型迁移（设计，2026-08-03）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.47 root-owned session activation owner 与 LAN transport source migration（设计，2026-08-03）](20-session-activation-owner-design.md) · 下一册：[18.48 UI session entry 的重新裁决与冻结设计（2026-08-04）](22-ui-session-entry-design.md)

本册是 18.47 的一个子设计，落实路线 R 所需的 host genesis 完成事实类型迁移。本册与 18.47 同属**未实现**状态。

### 18.47.16 host genesis 完成事实的类型迁移（已定死）

#### 18.47.16.1 完成事实实际只提供三样东西

`HostBootstrapWorldLoadCompletion` 在 production 中有四个使用点，逐一核对后，被真正用到的只有三项能力：

| 使用点 | 用到什么 |
|---|---|
| `FreshHostGenesisOrigin.ValidateLineage`（`FreshHostGenesisContracts.cs:56`） | role 判定 + `ReferenceEquals(HostCompletion.Capability, NativeCompletion.Capability)` |
| `HostAuthorityLifecycleBindingSlot.ValidateFreshGenesis`（第 92 行） | `Capability.Role` |
| `HostAuthorityLifecycleBindingSlot.DeriveBinding`（第 114 行） | `OperationGeneration.Value` |
| `HostAuthorityLifecycleBindingSlot.CommitFreshGenesis`（第 49 行） | `ConsumeForFreshGenesis()` 一次性消费 |

即：**role、operation generation、与 native capability 的引用同一性、一次性消费**。没有任何使用点需要 `HostBootstrap` 这个
具体类型。

#### 18.47.16.2 不复制平行类型层级

不新增 `HostCanonicalReloadCompletion` 并把上述签名各复制一份。RWMT 只有一条 host 路径（`HostUtil.HostServer` 是单个线性
函数，`LoadPatch` 不区分角色），复制层级会造出 RWMT 没有的第二条 host 语义。目标是**一条 host genesis 路径，role 是字段
而非类型**。

#### 18.47.16.3 抽出 `IHostWorldLoadCompletion`

落在 `Multiplayer/Host/Joining/`：

```csharp
public interface IHostWorldLoadCompletion
{
    WorldLoadLifecycleRole Role { get; }
    WorldLoadOperationGeneration OperationGeneration { get; }
    bool IsSameOperationAs(WorldLoadCapability nativeCapability);  // 实现为 ReferenceEquals
    void ConsumeForGenesis();
}
```

刻意**不**把 `Capability` 放进接口：它在 `HostBootstrapWorldLoadCompletion` 上是 `internal`，放进公开接口会强制放宽可见性。
`IsSameOperationAs` 以方法形式保留原有的引用同一性判定，语义不减，可见性不变。`ConsumeForGenesis` 是
`ConsumeForFreshGenesis` 的改名，行为不变。

- `HostBootstrapWorldLoadCompletion` 实现该接口，行为不变。
- **新增** `HostCanonicalReloadCompletion` 实现该接口，由 `HostWorldReloadFence` 产出——该 fence 当前**完全没有 completion
  类型**，`CompleteCanonicalReload()` 只返回 `WorldLoadTransitionResult`。按 `HostBootstrapWorldLoadFence.CompleteBootstrap()`
  的同构形状补齐：缓存 `_completion`、幂等返回、`ConsumeForGenesis` 时回查 fence 状态为
  `Completed` + `HostCanonicalReload` + 同一 capability。
- `FreshHostGenesisOrigin`、`IFreshHostGenesisOriginSource`、`IFreshHostGenesisOriginFactsSource`、
  `IFreshHostGenesisActivationSource.CreateWithNativeFacts`、`FreshHostSessionActivation`、
  `HostAuthorityLifecycleBindingSlot` 的相应参数与属性类型由 `HostBootstrapWorldLoadCompletion` 改为
  `IHostWorldLoadCompletion`。

#### 18.47.16.4 集中角色判定

现在角色断言散在三处硬编码。统一为 `Multiplayer/Common/Session/` 下的单一谓词：

```text
HostGenesisOriginRoles.IsHostGenesisOrigin(role)
    → role is HostBootstrap or HostCanonicalReload

HostGenesisOriginRoles.RequireConsistentNativeShape(role, kind, hasSnapshotGeneration)
    HostBootstrap        ⇒ kind == GeneratedWorld    ∧ !hasSnapshotGeneration
    HostCanonicalReload  ⇒ kind == SnapshotArtifact  ∧  hasSnapshotGeneration
```

`FreshHostGenesisOrigin.ValidateLineage` 现有的
`native.Role != HostBootstrap || Kind != GeneratedWorld || native.SnapshotGeneration.HasValue` 三连判定由此替换，且在
`HostCanonicalReload` 分支下**新增一条更强的断言**：`native.SnapshotGeneration.Value == facts.SnapshotGeneration.Value`。
`HostAuthorityLifecycleBindingSlot.ValidateFreshGenesis` 与 `BootstrapWorldLifecycleEventSink.Advance`（第 196–201 行）
同样改用该谓词。

#### 18.47.16.5 真正的阻塞点：SnapshotGeneration 分配顺序倒置

签名迁移是机械的；真正会卡住路线 R 的是分配顺序。

`FreshHostGenesisOriginFactsSource.cs:140` 目前用 `new SnapshotGeneration(checked(++_nextSnapshot))` 在**捕获事实时**
分配 snapshot generation，也就是在原生加载**之后**。而路线 R 要求
`HostWorldReloadFence.Begin(snapshotGeneration)` 在加载**之前**就拿到该值——`Begin` 还强制 `Value > 0`，
`NativeWorldLoadRequest.ValidateCapability` 也要求 snapshot 载入的 capability 必须携带它。fresh world-gen 路径不存在这个约束，
因为 `HostBootstrap` 的 capability 根本没有 snapshot generation。

**裁决**：把分配器从 facts source 里提出来，成为 owner 持有的独立组件
`SnapshotGenerationAllocator`（单调、不回收，与 18.47.4 的 connection generation 同规格）。顺序固定为：

```text
owner: N = snapshotGenerations.Next()
owner: HostWorldReloadFence.Begin(N)
owner: NativeWorldLoadOperationSlot.Load(request(SnapshotArtifact, capability(N)), artifacts)
...spawn...
facts source: 消费已分配的 N，不再自行分配；facts.SnapshotGeneration 必须 == N
```

facts source 的 `_nextSnapshot` 字段删除，改为从 owner 注入的 allocator 读取当前已分配值。18.47.16.4 的
`native.SnapshotGeneration.Value == facts.SnapshotGeneration.Value` 断言就是这条顺序的守卫。

#### 18.47.16.6 `HostCanonicalReload` 的相位链在无客户端时的行为

`WorldLoadLifecycleStateMachine` 对 `HostCanonicalReload` 要求的相位链比 `HostBootstrap` 多两步：
`Continuing` → `AwaitingReloadQuorum`（`TryAdvanceCanonicalContinuation`，第 91 行）→ `AwaitingTailReplay`
（`TryAdvanceTailReplay`，第 106 行）→ `Completed`（`TryCompleteCanonicalReload`，第 132 行）。`TryCompleteContinuation`
（第 74 行）明确只接受 `Standalone` 与 `HostBootstrap`，路线 R 无法走捷径。

初次 genesis 时没有任何客户端，quorum 与 tail 都是空集，但两个 transition **仍须显式调用**。这不是负担而是收益：初次 genesis
与后续 canonical reload 由此共用同一条相位链，正是 RWMT「一条 host 路径」的形状，并直接为 reconnect 里程碑铺路。
`HostWorldReloadFence.AdvanceToReloadQuorum()` / `AdvanceToTailReplay()` 已实现，无需改动。

#### 18.47.16.7 命名债务（本批记账，不清偿）

迁移后 `FreshHostGenesis*`、`FreshHostSessionActivation`、`IFreshHostWorldRandomFactSource`、`AssembleFreshHost` 等名字里的
"Fresh" 不再指「fresh world generation」，而指「该 generation 的首次 genesis」。全量改名会触及约十个公开类型并牵动 ABI
指纹（本批要求保持 116/116），**本批不改名**，在此记账，留待与 B 批 hello/admission 改造一并清偿。

#### 18.47.16.8 本节新增的契约

追加到 18.47.14：

12. `IHostWorldLoadCompletion` 的两个实现在 role、operation generation、`IsSameOperationAs`、`ConsumeForGenesis` 一次性语义
    上行为一致；重复消费 fail-closed。
13. `HostGenesisOriginRoles` 是 production 中唯一的 host genesis 角色判定点；`FreshHostGenesisOrigin`、
    `HostAuthorityLifecycleBindingSlot`、`BootstrapWorldLifecycleEventSink` 均不再各自硬编码角色。
14. snapshot generation 分配顺序契约：`SnapshotGenerationAllocator` 是唯一分配点；`fence.Begin` 的入参、capability 携带值
    与 `facts.SnapshotGeneration` 三者相等；facts source 不再自行分配。
15. `HostCanonicalReload` 相位链完整性：初次 genesis 也必须经过 `AwaitingReloadQuorum` 与 `AwaitingTailReplay`；
    绕过 `TryCompleteContinuation` 的尝试 fail-closed。
