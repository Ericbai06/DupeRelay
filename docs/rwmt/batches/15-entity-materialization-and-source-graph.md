# 18.29-18.33 entity materialization composition、authority egress 与 typed registration source graph（2026-08-01）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.26-18.28 native capture correlation、client applied frontier 与 transport sender fail-closed（2026-08-01）](../batches/14-native-capture-and-applied-frontier.md) · 下一册：[批次：session canonical wire、entity lifecycle 审计、reconnect carrier 与 activation close（2026-08-01/02）](../batches/16-canonical-wire-and-reconnect-carrier.md)

## 18.29 Native entity materialization composition：统一实体生命周期 owner（2026-08-01）

本批把 Native 实体构造与生命周期执行从 World/Tools 两个 registration source 的隐式分散构造，收束为一个
显式 composition owner。此前四类 entity materializer、native event port、lifecycle execution catalog 的
构造顺序分散在不同文件；调用方虽然共享 `LifecycleRegistry`，但“谁先注册、谁持有最终 catalog、谁向
World/Tools 注入”只能靠阅读多个构造函数推断，不能满足 RWMT 风格的 Common/Client/Server 分层与唯一
composition root 要求。

### 18.29.1 真实调用链与类职责

```text
NativeProductionNativeRuntime
  -> NativeEntityMaterializationComposition
       -> EntityMaterializerRegistry
            -> GenericPrefabMaterializer
            -> ElementResourceMaterializer
            -> BuildingMaterializer
            -> NativeEventMaterializationPort
                 -> IncubationMaterializer
       -> EntityLifecycleExecutionCatalog
  -> NativeWorldRegistrationSource(entities)
       -> WorldExecutionCatalog(entities.NativeEvents, entities.Incubation, ...)
  -> NativeToolsRegistrationSource(entities, toolIngress)
       -> NativeBuildToolProductionPorts(entities.Building, ...)
       -> _entityLifecycles = entities.EntityLifecycles
  -> ProductionCommandCatalog.Freeze
```

| 类 | 唯一职责与依赖 | 禁止的替代职责 |
| --- | --- | --- |
| `NativeProductionNativeRuntime` | 创建唯一 `DestructionCoordinator` 与唯一 `NativeEntityMaterializationComposition`，把同一 bundle 注入 World/Tools | 不直接 `new EntityMaterializerRegistry`、`new EntityLifecycleExecutionCatalog`，不复制 materializer 注册 |
| `NativeEntityMaterializationComposition` | 以同一个 `LifecycleRegistry`、`NativeTargetHandlePort`、`NativeMutationGate`、Harmony permit、World ingress 和 destruction seam，按固定顺序构造 registry、四类 materializer、native event port 和 lifecycle catalog | 不拥有 transport、generation、snapshot、Ready 或 client restore 状态 |
| `EntityMaterializerRegistry` | 维护 typed entity-kind 到 materializer 的唯一注册/解析/执行表 | 不从反射、默认对象或未注册 kind 推断执行器 |
| `NativeWorldRegistrationSource` | 只消费 `entities.NativeEvents`、`entities.Incubation` 及 world state ports，组装 `WorldExecutionCatalog` | 不注册 GenericPrefab/ElementResource/Building/Incubation，不重建 entity registry/catalog |
| `NativeToolsRegistrationSource` | 只消费 `entities.Building` 与 `entities.EntityLifecycles`，组装 tool ports、tool execution/planner catalog | 不注册 materializer，不另建 lifecycle catalog，不拥有 destruction coordinator |
| `ProductionCommandCatalog` | 在所有 registration source 完成后冻结 proposal/execution/planner registry | 不参与 native entity 构造或生命周期 identity 分配 |

composition constructor 的顺序是协议外但架构内的硬不变量：先建立 creation gate 与 registry，再注册
GenericPrefab、ElementResource、Building，随后建立 `NativeEventMaterializationPort` 并注册 Incubation，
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

本批新增类型位于 production GameBridge/Native composition，未引入 `DebugTools`、`AgentBridge`、调试字符串、
测试 fake 或 Release 旁路。Composition 的唯一 owner 断言只存在于 Headless source contract；它不是 Release DLL
语义审计、Workshop stage 字节审计或双机运行时证明。任何源码、测试或本文档变更都会使已有 candidate/hash
失效；本批不冻结 candidate，不 commit/push，不部署，不上传 Workshop。

### 18.29.4 生产与测试 ownership

生产 ownership：

- `ONI_Together/Multiplayer/GameBridge/Native/Composition/NativeEntityMaterializationComposition.cs`
  - 新增唯一 entity materialization composition owner。
- `ONI_Together/Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs`
  - 只创建一次 composition，并注入 World/Tools。
- `ONI_Together/Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs`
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
- 14 条相邻 route（World/ElementResource、Native ingress/building、generation transport、Ready/authority、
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
  -> IAuthenticatedHostPeerPublisher.TryPublishHostPeer
       -> ProductionProcessTransportBindingSlot
            -> NetworkSessionTransportDirectory.TryPublishHostPeer
                 [directory _gate: matching peer + binding + expected connection
                  -> matching carrier identity
                  -> native sender.TrySend]
                 -> typed Published / BindingStale / SendRejected
  -> AuthorityDeliveryReceipt (observed connection generation)
```

| 类/接口 | 唯一职责 | 不能替代的职责 |
| --- | --- | --- |
| `IAuthenticatedHostPeerPublisher` | 定义“按 peer、binding、expected connection 在一个发布边界内发送”的 typed seam，并返回 observed connection 与 typed result | 不拥有 admission、journal、snapshot 或 Ready 状态 |
| `NetworkSessionTransportDirectory` | 持有 connection/carrier 目录的 `_gate`，在该锁内完成 matching peer、binding、connection identity、carrier identity 校验和 `TrySend` | 不让 caller 先解析 carrier 再直接发送；不从 stale binding 推断新连接 |
| `ProductionProcessTransportBindingSlot` | 把当前 generation 的 publisher 显式转发到 active transport binding | 不创建 fallback publisher，不绕过 active binding |
| `ProductionSessionControlFactory` | 创建 directory/lifecycle 后执行一次 `BindPublisher(lifecycle)`，形成 publisher 的唯一生产绑定点 | 不在 authority caller 中注入 sender/carrier 组合 |
| `ProductionAuthorityRuntimePorts` | 只消费 authenticated directory、publisher 和 admission material issuer；reservation 结果按 typed outcome 记录 | 不直接调用 `_sender.TrySend`，不直接解析 `AuthenticatedCarrierResolver` |

`BindPublisher` 是一次性、fail-closed 的 production composition 操作；未绑定时发布会返回
`BindingStale`，不会制造 no-op 或默认 transport。`Published` 之外的结果保留 reservation 的责任，只有真实
`Published` 才移除 committed reservation。`SendRejected` 仍返回 observed connection（若在同一边界内可见），
因此 receipt 可以保留失败发生时的 generation 证据。

### 18.30.2 persistence、reconnect、generation 与 Release 边界

本批不新增 wire 字段、command/tick、journal entry、snapshot 字段或 peer identity。publisher 只使用调用方已经
持有的 immutable `ConnectionBinding`、reservation 的 expected `AuthenticatedTransportConnection` 和当前
generation 的 transport carrier。generation teardown 通过既有 `ProductionProcessTransportBindingSlot` 失活
publisher；stale/rejected 结果不会误删 reservation，也不会自动重绑或重放。

该 seam 只证明 egress 的线性化，不证明 reconnect native-world rebind、snapshot/tail 追赶、state hash/RNG
parity 或 deterministic lockstep。Generation provider 的 production owner graph 仍未闭合，继续保持其
terminal fail-closed。新增类型位于 production Integration；没有 `DebugTools`、`AgentBridge`、调试字符串或
Release 旁路。源码、测试、文档或工件变化会使旧 candidate/hash 失效；本批没有冻结 candidate、commit、push、
部署或 Workshop 上传。

### 18.30.3 ownership 与集中验证

生产文件：

- `ONI_Together/Multiplayer/Integration/Transport/SessionTransportLifecycleContracts.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/TransportDirectories.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionProcessTransportBindingSlot.cs`
- `ONI_Together/Multiplayer/Integration/Transport/ProductionSessionFactory.cs`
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
  Native entity lifecycle、native ingress）：全部 `PASS`；provider composition route 明确保留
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
当前 Native/GameBridge production graph；默认 suite 仍把它当作 source fixture 读取，导致全量执行在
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
Native production owner。当前实体生命周期的真实 source-backed 证明由既有
`WorldEntityExecutionLifecycleContractTests.WorldEntityExecutionLifecycleIsFailClosed`、
`EntityLifecycleExecutionContractTests` 和 `NativeLifecyclePatchAdapter`/`LifecycleRegistry` contracts 提供，
并且默认 suite 仍保留 world/entity lifecycle contract，不降低其 exact identity、restore、tombstone、native
cleanup 和 terminal assertions。

`LifecycleSimulator` 同时删除仅为该 retired source parser 服务的 `TraceProductionSources`/`TraceSources`；它不
再从旧文件路径或日志文本推断 production 行为。没有新增 fallback、默认 initializer、伪造 source fixture 或
Release 旁路。

### 18.31.2 边界影响与状态

本批不改变 wire schema、command/tick、journal、snapshot/tail、generation identity、Reconnect proof 或
production runtime。它只把测试入口对齐到当前 Common/Client/Host/GameBridge owner 图。native layout producer
仍没有真实 Harmony callback caller；generation provider root 和 client native-world rebind 仍保持 terminal
fail-closed，不能因为默认 suite 不再读取 retired source 就把这些架构 blocker 改写成 operational GO。

生产文件：无。测试文件：

- `ONI_Together.HeadlessTests/Program.cs`
- `ONI_Together.HeadlessTests/LifecycleSimulator.cs`

本批后仍需一次集中验证，确认 Headless build、精确 Native/entity lifecycle routes、相邻 generation/Ready/client
routes、默认 suite 的下一真实失败边界和 Release isolation。任何源码、测试、文档或 Release 工件变化都会使旧
candidate/hash 失效；不冻结 candidate、不 commit/push、不部署、不上传 Workshop。

### 18.31.3 本批集中验证结果

- Headless Debug/Release build（`UseAppHost=false`）：`0 warning / 0 error`。
- Production Debug/Release build（`DoNotBuildAsMod=true`）：`0 error`；保留既有 framework reference-conflict
  warnings，Debug 保留既有 `DebugConsole` unused-field warning。
- Native/entity 精确与相邻 routes：`entity-materializer-registry`、`entity-lifecycle-command`、
  `entity-lifecycle-execution`、`world-entity-execution-lifecycle`、`host-native-element-resource-lifecycle`、
  `native-native-ingress-patch`、`native-native-producer-runtime-ingress`、`native-building-lifecycle-ingress`、
  `native-native-layout-producer` 全部 `PASS`。
- authority、generation、client checkpoint/restore、Ready、tick/journal 相邻 routes 均 `PASS`，但
  `client-session-owner-closure-contract-red` 失败于其仍要求已迁移掉的源形状
  `AuthenticatedClientSessionProjection projection = _projections`；这是下一批 client session owner contract
  迁移边界，不属于本批 Native lifecycle 改动。
- `release-audit-fixture`：`13/13 passed`；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：`7/7 OK`。
- 默认 Headless 使用独立进程组执行 20 秒后终止；当前输出通过前 8 个基础 surface checks 后无进一步输出，
  结果为 `UNKNOWN / 未完成`，没有用这个有界结果替代精确 route。
- 变更文件 `git diff --check` 通过；测试文件和 `Multiplayer` production tree 的静态 stale/debug marker 检查
  通过。merged Release assembly、真实游戏、双机 LAN/Steam、Reconnect、完整存档、Release UI 和 Workshop 仍
  未验证，项目整体继续 **`PARTIAL / NO-GO`**。

## 18.32 Client session preload owner contract：按真实调用链迁移测试边界（2026-08-01）

18.31 的集中验证暴露了一个相邻测试契约问题：`ClientSessionOwnerClosureContractTests` 仍把
`ClientSessionStartSource.TryReadAuthenticatedPreload` 的局部变量声明和赋值当作一条旧的源码字符串形状，
要求 `AuthenticatedClientSessionProjection projection = _projections` 后紧接 `Capture();`。当前生产实现已经把
声明与赋值分开：先声明 `projection`，再执行 `projection = _projections.Capture();`。两者语义相同，但旧测试 token
无法匹配当前真实类形状。

### 18.32.1 真实 owner/caller 审计结论

当前链路固定为：

```text
SealedArtifactLifecycle
  -> ClientSessionStartSource
      -> IAuthenticatedClientSessionProjectionSource.Capture
      -> AuthenticatedClientSessionProjection.CreatePreload
      -> AuthenticatedClientSessionPreload
  -> ProductionSessionLifecycleBridge.TryActivateClient
      -> ProductionClientSnapshotActivationFactory.Create
          -> SnapshotLoadCoordinator + ClientWorldLoadFence
          -> AuthenticatedClientSessionPreload.CreateStart
```

`ClientSessionStartSource` 只拥有已认证 artifact 到 preload 的边界；它不创建
`SnapshotLoadCoordinator` 或 `ClientWorldLoadFence`，Reconnect admission 仍在该边界 typed fail-closed。后续 loader、
world-load fence 和 start/runtime restore 属于 `ProductionClientSnapshotActivationFactory`，不能为通过测试把它们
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
graph、native layout producer callback、Reconnect concrete native-world carrier 仍是 typed terminal，项目整体
仍为 **`PARTIAL / NO-GO`**。旧 candidate/hash 因测试源码变化失效；未 commit、push、部署或上传 Workshop。

### 18.32.4 集中验证结果

- Headless Debug/Release build（`UseAppHost=false`）：均 `0 warning / 0 error`。
- Production Debug/Release build（`DoNotBuildAsMod=true`）：均 `0 error`；Release 保留既有 4 个
  framework reference-conflict warnings，Debug 另保留既有 `DebugConsole` unused-field warning。
- `client-session-owner-closure-contract-red`：`PASS client session owner contract`。
- 相邻 client、generation、Ready、authority、Native/entity、tick/journal routes：全部 PASS；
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
`ProductionGenerationProviderInputs`/`GenerationDependencies` 构造链；native producer 的五个目标仍只有
`UnavailableNoSafeHarmonyCallback`，没有安全的 callback provenance；Reconnect 的 `CreateLiveRebind` 仍在缺少
native-world owner 时 terminal。它们都不能用 contract facade 伪装成可运行的同步数据面。

可一次闭合的真实迁移是 registration graph：`NativeProductionNativeRuntime` 已经是 source owner，
`ProductionPreRootComposition` 是唯一 catalog freeze caller，Common registry 已提供 duplicate、binding
fingerprint、contract fingerprint 和 freeze 语义。旧的 `IProductionCommandRegistrationSource` 把 proposal decode、
GameBridge execution/native lifecycle 和 Host planner/admission 混在一个对象中，且把 entity lifecycle execution
藏在 tools source 内；这与 RWMT 的 Common/Client/Server 职责分层不一致。

### 18.33.1 类与接口职责

```text
NativeProductionNativeRuntime
  -> ProductionRegistrationSourceBundle
       -> Proposal sources      (Common / proposal codec + scope + output identity)
       -> Execution sources     (GameBridge / native executor + entity lifecycle)
       -> Planner sources        (Host / admission + revision planning)
  -> ProductionPreRootComposition
       -> ProductionCommandCatalog
            -> executions.Freeze()
            -> proposals.Freeze(executions)
            -> planners.Freeze(proposals)
  -> FrozenBootstrapPolicy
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
| `NativeEntityLifecycleExecutionSource` | 作为独立 GameBridge source 注册 entity lifecycle execution | 不属于 tools source，不承担 proposal/planner |
| `NativeWorld/Tools/Social/Policy*RegistrationSource` | 各 domain 按 role 分别注册 proposal、execution 或 planner | 不再通过跨 role aggregate facade 暴露三种方法 |

Native 当前 bundle 的 source 数量是四个 proposal、五个 execution（包含独立 entity lifecycle）和四个 planner。
`ProductionNativeRuntime.RegistrationSources` 现在是 bundle，而不是旧的 aggregate source list；
`FrozenBootstrapPolicy` 从同一个 bundle 读取稳定 source-id 集合，并用同一 bundle 重放 catalog freeze 后比较
execution/proposal fingerprints。这保留了单一 owner graph，而不是通过兼容接口并存两套注册路径。

### 18.33.2 持久化、重连、generation 与 Release 不变量

本批不新增 wire 字段、scheduled tick、journal frame、snapshot 字段或 transport carrier。proposal、execution 和
planner registry 的现有 fingerprints 继续作为 frozen policy/catalog identity，供 snapshot、lease、admission
和 reconnect mismatch rejection 使用。generation reset 不得创建第二个 bundle；旧 generation 的 teardown 仍由既有
runtime/transport owner 负责。source bundle 只冻结 registration identity，不提供 native-world rebind、simulation
factory、fresh-host genesis 或 semantic applied receipt。

生产改动限定在 Common-facing contracts、Integration catalog/policy 和 Native GameBridge composition；没有
`DebugTools`、`AgentBridge`、Headless fake、legacy packet 或 Release 旁路。测试只从真实 production source
检查 typed ownership、freeze order、provenance reproduction 和 entity lifecycle 分离，不能替代双机执行证据。

### 18.33.3 ownership 与集中验证

生产 ownership：

- `ONI_Together/Multiplayer/GameBridge/Composition/ProductionNativeRuntimeContracts.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/ProductionCommandCatalog.cs`
- `ONI_Together/Multiplayer/Integration/Bootstrap/FrozenBootstrapPolicy.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionPreRootComposition.cs`
- `ONI_Together/Multiplayer/GameBridge/Native/Composition/NativeProductionNativeRuntime.cs`
- `ONI_Together/Multiplayer/GameBridge/Native/Composition/NativeProductionRegistrationSources.cs`

测试 ownership：

- `ONI_Together.HeadlessTests/ProductionRegistrationSourceContractTests.cs`
- `ONI_Together.HeadlessTests/Program.cs` 中的默认 route 注册

在本批代码和文档全部落盘后集中执行 Debug/Release 编译、source contract exact route、相邻 entity/Native、
generation/provider、client/Ready/authority、tick/journal routes、默认 Headless 有界套件、Release audit fixture、
Release isolation、whitespace 和 production debug-marker scan。局部 source-registration 目标只有在这些离线证据齐全后
才能标为 GO；项目总体验收仍需要真实 LAN/Steam、Reconnect、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release UI、
Workshop 和唯一冻结 candidate。

### 18.33.4 当前状态

typed registration graph 的源码边界在 Debug/Release build 和 exact source contract 上已具备 GO 条件；generation
provider、native callback、Reconnect native-world carrier 和真实 merged Release DLL 仍是 NO-GO/未验证边界。
本批源码、测试和文档变化使旧 candidate/hash 立即失效；没有 commit、push、部署或 Workshop 上传。
