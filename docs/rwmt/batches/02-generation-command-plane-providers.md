# 批次：generation command-plane、native transport 与 control-input provider

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[批次：SyncPatch registration、Native ingress、reservation 与 journal ordering](../batches/01-sync-registration-and-journal-ordering.md) · 下一册：[冻结：native producer registry 与 generation provider closure](../batches/03-native-producer-registry-closure.md)

## 追加批次：generation command-plane 与 native transport provider 的类设计

### 设计冻结

本批次把两个此前只有接口、缺少具体类型的 seam 写成了可构造的类。类型边界遵循现有 session 调用链：generation assembly 负责提供同一代的 control 与 simulation，command-plane factory 负责把它们装配成 Host/Client/Simulation 三个 typed 输出，native transport factory 负责把已解析的 Riptide/Steam 配置转换为对应生命周期对象。

这两个 factory 都位于 composition boundary。它们不创建新的全局 session、不从旧 `NetworkConfig` 推导身份、不把缺失依赖替换为空对象，也不在 transport 层执行 gameplay mutation。生产 root 仍需要显式实例化并绑定这些 provider；当前源码还没有完成这一步，因此本节描述的是已冻结的 class contract 和实现边界。

### 类图与所有权

```text
ProductionGenerationAssemblyProviderBinding
  -> GenerationAssemblyCoordinator
       -> IGenerationCommandPlaneFactory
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
            -> GenerationSessionFactories
                 ├─ HostAuthoritySessionFactory
                 ├─ control.ClientRuntimeFactory
                 └─ RoleSimulationLoop

NativeTransportActivationPort
  -> INativeTransportFactory
       -> NativeTransportFactory
            ├─ RiptideHostTransportConfiguration
            │    -> RiptideNativeTransportLifecycle
            ├─ RiptideClientTransportConfiguration
            │    -> RiptideNativeTransportLifecycle
            ├─ SteamworksHostTransportConfiguration
            │    -> SteamworksNativeTransportLifecycle
            └─ SteamworksClientTransportConfiguration
                 -> SteamworksNativeTransportLifecycle
```

文件所有权固定如下：

| 文件 | 类/职责 | 所在边界 |
|---|---|---|
| `Multiplayer/Integration/Runtime/ProductionGenerationCommandPlaneFactory.cs` | `ProductionGenerationCommandPlaneDependencies` 保存 immutable typed 依赖；`ProductionGenerationCommandPlaneFactory` 创建 Host authority session factory 并返回 generation session factories | Integration/Runtime，归 generation assembly composition root 使用 |
| `Networking/Transport/NativeTransportFactory.cs` | `NativeTransportFactory` 对 host/client 配置做四种精确 typed dispatch | Integration/Transport activation，归 `NativeTransportActivationPort` 使用 |
| `HeadlessTests/GenerationCommandPlaneTransportContractTests.cs` | Roslyn source-backed contract，锁定上述签名、顺序、四路 dispatch 和 forbidden mechanism | HeadlessTests，只验证源码结构与离线 CLI |

### `ProductionGenerationCommandPlaneDependencies`

这个类是 command-plane factory 的唯一依赖入口。构造器要求完整 typed bundle，并在构造期拒绝 null 或空 `gameBuildId`。其字段表达了 Host authority session 创建所需的真实对象：协议 codec、命令/提案 registry、planner、authority runtime ports、host session slot、typed simulator、world activation、native capture planner、lifecycle binding projection，以及已经由上层决定的 role simulation loop。

`RoleSimulationLoop` 必须由 composition root 注入。factory 不在内部创建 `PersistentSimulationLoop`、`ClientSessionSlot` 或新的 `MultiplayerCommandPlanes`，避免同一 generation 出现两个 command-plane owner。这个约束解决了构造阶段和 provider 绑定阶段的先后关系：simulation aggregate 先由 assembly coordinator 创建，真实 role loop 再作为 typed 依赖进入 factory。

### `ProductionGenerationCommandPlaneFactory.Create`

真实接口是：

```csharp
GenerationSessionFactories Create(
    ProductionSessionControl control,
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

generation identity 的比较发生在所有 Host 对象创建之前。比较失败会抛出 `ArgumentException`，不会产生半成品 session。成功返回的 `GenerationSessionFactories` 是 assembly coordinator 后续安装到 `GenerationSessionFactoriesSlot` 的唯一结果；客户端运行时 factory 仍来自当前 `ProductionSessionControl`，不会复用上一代实例。

该 factory 的语义仍是“组装已存在的权威执行端口”。它没有把所有 ONI 方法自动变成 `ScheduledCommand`，也没有替代 `SyncMethod`/`SyncField`/`SyncDelegate` 注册体系。command/tick 的完整覆盖范围仍取决于现有 `SyncRegistry`、`ProposalRegistry`、native ingress 和 role loop 是否已经绑定到真实 root。

### `NativeTransportFactory`

`NativeTransportFactory` 实现 `INativeTransportFactory`，提供两个 typed 方法：

```csharp
bool TryCreateHost(
    NativeIngress ingress,
    INativeHostTransportConfiguration configuration,
    out INativeTransportLifecycle lifecycle);

bool TryCreateClient(
    NativeIngress ingress,
    INativeClientTransportConfiguration configuration,
    out INativeTransportLifecycle lifecycle);
```

两条路径都先把 `out lifecycle` 置空，再检查 ingress 和 configuration。Host 只接受 host 配置，Client 只接受 client 配置；Riptide 和 Steamworks 各自映射到对应 native lifecycle。未知类型、空对象和 host/client 错配都返回 `false` 且保持 `lifecycle == null`。实现没有 reflection、`Activator.CreateInstance`、默认 transport、no-op transport 或字符串类型名分派。

factory 只负责生命周期对象的选择。配置中的 address、port、lobby、peer identity 和 capability 仍由各自的 `session*TransportConfiguration` 持有，并在 `TryStartHost`/`TryStartClient` 边界由具体 Riptide/Steamworks lifecycle 验证。这样 transport 选择和网络启动各自只有一个 owner，重连与 generation binding 仍由上层 session/activation 事务负责。

### 与 RWMT `ScheduledCommand` 的对应关系

本批次建立的是 RWMT 范式中的 composition 和 transport seam：

```text
typed proposal/command registry
  -> HostAuthorityConfiguration
  -> HostAuthoritySessionFactory
  -> generation-bound session factories
  -> native transport lifecycle
```

`GenerationSessionFactories` 的 Host 输出接到已有 Host admission、journal、tick scheduler、publication 和 simulation loop；Client 输出接到已有 snapshot/tail/Ready 追赶链。每个 command 的 tick、sequence、frame commitment 和 applied receipt 仍由已有 Common/Host/Client 类型维护。本批次没有把这些字段降级成字符串或日志协议，也没有把 snapshot/tail recovery 声称为全局 deterministic lockstep。

### 独立契约与一次性验证

新增 `GenerationCommandPlaneTransportContractTests`，通过 Roslyn 解析生产源码，检查以下可观察边界：

- `IGenerationCommandPlaneFactory.Create` 的两个 typed 参数与 typed 返回值；
- command-plane dependencies 的完整依赖集合和 fail-fast 入口；
- generation identity 检查先于 Host construction；
- Host factory、Client runtime factory 和 role loop 都进入同一个 `GenerationSessionFactories`；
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

本批次让两个具体 provider class 达到 source-backed/compile-level GO。`ProductionGenerationAssemblyProviderBinding` 仍没有真实调用方完成全 bundle 绑定；publication、native layout、fresh-host origins/random facts/control inputs、client start/control inputs 仍缺少生产实例。`NativeTransportFactory` 也尚未通过真实 Riptide/Steam 进程启动证明 ingress 到 lifecycle 的端到端行为。

因此整体结论保持 `PARTIAL / NO-GO`。未完成的验收包括真实 ONI 双机 LAN、重连追赶、双端 state hash、完整存档、Steam、Release UI、Workshop stage 字节审计和冻结候选双端 hash。源码变化已经使旧 candidate/hash 失效；本批次未 commit、未 push、未部署、未上传 Workshop。

## 追加批次：generation control-input provider 与 publication reservation

本批次把上一节仍停留在接口层的三个 generation seam 写成了具体 class，但没有伪造 production root 所缺的 provider。实现范围严格限定为：fresh-host control inputs、client control inputs，以及 sealed artifact 到 transport/local-authority slot 的 publication reservation。

### `FreshHostControlInputsFactory`

该类实现 `IFreshHostControlInputsFactory`，构造器只接受完整的 `GenerationDependencies`。`Create(FreshHostGenesisResult result)` 的 generation 来源固定为：

```text
result.Seed.Position.CanonicalGeneration
```

它在返回 `CanonicalGenerationInputs` 之前检查同一 generation 是否同时出现在：

- `PublishedArtifact.Manifest.PrefixAnchor`；
- `Seed.Snapshot.Manifest.PrefixAnchor`；
- `TickStart` 与 `TickCompletion`；
- `TickCompletion.RequiredJournalCommitment`；
- `RetainedTail.Anchor`。

任一对象缺失、generation 为零或 frontiers 不一致都会 fail-fast。该类不读取 legacy session 字段，不创建默认 receipt、默认 prefix 或新的 simulation/session object。

### `ClientControlInputsSource`

该类实现 `IClientControlInputsSource`，同样只接受显式 `GenerationDependencies`。client generation 来源固定为：

```text
start.Epoch.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration
```

它同时校验 `InitialReceipt`、`InitialJournalCommitment` 和 `TailReplayTarget` 的 generation 与 snapshot manifest 完全一致，然后返回同一份 typed dependencies。没有 `start.CanonicalGeneration`、legacy snapshot generation 或默认 control input 的 fallback。

### `ProductionGenerationPublicationPort`

该类实现内部接口 `IGenerationPublicationPort`，构造器只接受三个真实 owner：

```text
SealedArtifactLifecycle
ProductionProcessTransportBindingSlot
LocalAuthorityIdentitySlot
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
- `ICanonicalNativeLayoutPort` 的 Native concrete provider；
- fresh-host origins/random-facts 的完整 activation composition；
- authenticated client session-start source；
- `ProductionAuthorityRuntimePorts` 所需的 authority admission material issuer；
- native ingress/configuration/lifecycle 与 generation transition 的唯一绑定点。

因此 `ProductionGenerationSlots.RequireOperationalAssemblyBinding()` 仍保持 fail-closed。重连、snapshot/tail、transport clear 和 Release isolation 不得把本批次的 staged publication 误当作已完成的 runtime session。任何源码变化也会使旧 candidate/hash 失效。

### 独立 contract 与验证边界

新增 `GenerationPublicationInputContractTests`，通过 Roslyn 解析真实生产源码，检查：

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
- 全套离线 Headless：`92/105 passed`。13 个失败均为既有退休 source/旧契约：缺失 `MinionMultiplayerInitializer.cs`、退休 `DeterministicSimulation.cs`、旧 immigrant RNG/reshuffle 反射、旧 world-baseline 根探测、旧 catalog kind/status、旧 Debug UnitTest metadata、旧 `PacketHandler.CurrentContext`。本批次三个 session/P14 generation contract 均通过，没有恢复退休源文件，也没有降低断言。

本轮没有启动 ONI、没有双机 LAN/Steam、没有完整存档或 Release UI/Workshop 验收；没有冻结 candidate，也没有 commit、push、部署或上传 Workshop。最终 Release DLL SHA-256 为 `9993b6037332de56878ebbc18ffb7488bcfe8a116c20f91eb7c1614d530078a3`，但由于源码仍未完成全 provider root binding，这只是本轮构建产物证据，不是可发布候选。
