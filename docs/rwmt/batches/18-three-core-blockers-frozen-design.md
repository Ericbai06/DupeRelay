# 18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.40-18.42 ABI 收敛、reconnect terminal gate、merged-DLL resolver 与 bucket 布局观察（2026-08-02）](../batches/17-abi-convergence-and-terminal-gate.md) · 下一册：[18.44-18.46 native layout source migration、Release 依赖闭包与源码迁移收口（2026-08-02）](../batches/19-native-layout-migration-and-release-closure.md)

## 18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）

本节覆盖 18.40、18.41 和 18.42 中与完成状态冲突的旧结论。当前准确判定如下。

| 阻塞 | 当前证据 | 缺失的完成证据 | 状态 |
|---|---|---|---|
| generation operational owner | 11-provider typed contracts、slot 和 fail-closed composition 已存在；production composition 仍在 root evidence 后无条件抛异常，pre-generation tick facts、shared simulation owner、control transport authority 和 client projection/preload 形成四个未解 constructor cycle | 唯一 production caller 消除四个 cycle，构造 12 个 typed property，原子闭合 11 个 provider id 并被 persistent root 消费 | `OPEN / NO-GO` |
| native producer 与 exact catalog | Steam Native 静态 IL 已定位三类 producer 的 caller scope 和两个 loop callback 点；当前 production 仍只有 `AddBucket` layout observation，无法生成 caller provenance。116 项 declaring-assembly catalog 与 69 binding 的安装收据也未闭合 | ordinary、batch、state 三类 callback 在 exact IL fingerprint 上安装并产生完整 provenance；116 项 catalog 全部 exact resolve；69 binding 实例化、安装并与 installed target set 相等 | `OPEN / NO-GO` |
| Release merged-DLL dependency closure | fixture 和 staging 能验证审计策略与显式输入；当前 resolver 要求的 `unity.Klei.../Managed/Assembly-CSharp.dll` 不存在 | exact resolver layout、真实/Publicized 派生证明、依赖闭包、merged DLL ABI 和禁止符号字节证据绑定同一冻结候选 | `OPEN / NO-GO` |
| typed registration | mode、planner fingerprint 和对象级局部 contract 已落地 | exact Native ABI 上的完整 production registry、Harmony install、持久化 fingerprint 和独立测试交付 | `PARTIAL / NO-GO` |

每个 session 只能在至少一个前三项核心阻塞达到本节定义的关闭条件后结束。清除旧路径、补 fixture、通过局部对象测试、输出
只读审计或把 terminal fail-closed 写得更明确，都不算关闭核心阻塞。若本 session 没有形成该证据，任务继续保持 active。

### 18.43.1 顶层 module 与唯一构造顺序

```mermaid
flowchart TD
  ABI["NativeGameAbiManifest\nmain + firstpass + Unity assemblies"] --> CATALOG["NativeHarmonyTargetCatalog\nactive sync/native targets only"]
  CATALOG --> PATCH["SyncPatchRegistry\nmethod mode + exact target fingerprint"]
  PATCH --> POLICY["FrozenBootstrapPolicy\nexecution + proposal + patch + planner + ABI"]
  POLICY --> GEN["ProductionGenerationAssembly\n11 root-owned providers"]
  GEN --> ROOT["MultiplayerPersistentRoot"]
  ROOT --> HOST["Host authority command/tick/journal"]
  ROOT --> CLIENT["Client snapshot + exclusive tail + receipt"]
  ABI --> RELEASE["ReleaseDependencyClosure\nexact layout + publicized derivation"]
  POLICY --> RELEASE
  RELEASE --> CANDIDATE["FrozenCandidate\nmerged DLL + audit + package manifest"]
```

构造顺序固定为：读取并解析 ABI manifest；解析 active target catalog；冻结 typed registry；冻结 session manifest；组合 generation
providers；创建 persistent root；最后安装 Harmony。任何一步失败都发生在 native mutation、transport activation 和 session
publication 之前。`ProductionBuildFacts` 不得再次创建 catalog，Release audit 也不得自行选择另一组游戏程序集。

### 18.43.2 `NativeGameAbiManifest`：一个 catalog、多个 declaring assembly

新增 `GameBridge/Native/Abi` 目录，承载以下不可变类型。

| 类型 | interface | implementation 责任 | 禁止行为 |
|---|---|---|---|
| `NativeAssemblyIdentity` | assembly role、name、version、MVID、length、SHA-256 | 从已解析的 exact 文件或已加载 assembly 捕获身份 | 用主 DLL hash 代替 firstpass/Unity identity |
| `NativeMethodContract` | target id、declaring assembly role/type、static/instance、method、generic shape、return、参数类型与 metadata 参数名 | 定义一个精确 native ingress；可附 MethodDef token 作为该 Native build 的证据 | method-name-only、继承链猜测、忽略 return type |
| `NativeFieldContract` | declaring assembly role/type、field/property kind、name、value type、token | 绑定 native layout 所需的真实 member kind | 把 property 名交给 field resolver，或用相邻字段替代缺失字段 |
| `NativeResolvedMethod` | contract、`MethodInfo`、declaring assembly identity、canonical fingerprint | 在一个位置完成 exact resolve，并保存后续 Harmony/registry 共用的结果 | caller 再次反射解析；按 target id 拼主 DLL hash |
| `NativeGameAbiManifest` | `Resolve()`、`Fingerprint`、按 role 暴露 assembly identity | 一次解析 main、firstpass、Unity assemblies 及所有 active method/field contracts | 在 BuildFacts、Harmony、test resolver 各建一份 catalog |

`NativeGameAbiManifest.Fingerprint` 按 assembly role 排序，写入每个 assembly identity，再按 target id 写入 method/field canonical
identity。session frozen manifest、semantic snapshot contributor、candidate manifest 和 Release audit 都消费同一个 digest。源码变化或
任一游戏程序集字节变化会使旧候选失效；reconnect peer 的 manifest byte equality 会在 native rebind 前拒绝 ABI 漂移。

当前 116 个 target 的修正必须按整类 ABI 不变量完成：

- main DLL 7 个 mismatch 同批修正：`save.save` 返回 `string`；`game.start-delayed` 使用 `System.Action`；
  `building.build` 使用 `Storage`；`building.try-replace-tile` 包含尾部 `layer`；`social.schedule.shift` 返回 `bool`；两个 fossil
  action 使用真实 `OnExcavateButtonPressed`；
- firstpass 的 `KInstantiate` overload-set 只比较 catalog 明确登记的四个非泛型 overload，generic MethodDef 另行记录，不能用
  `actual.Length == 4` 代表 ABI；
- 删除 `BucketGroup.subTickCount` 假字段。canonical simulation cursor 必须从 Native 真实状态变量推导并写清语义；找不到等价状态时
  对应 state contributor 保持 unavailable，不能挪用 `nextUpdateIndex`；
- bucket name 统一绑定 `BaseUpdateBucket.<name>k__BackingField` 或真实 property getter，contract 中明确 member kind；
- catalog fingerprint 使用实际 declaring assembly identity。main、firstpass、Unity target 不能共享一个伪造前缀。

### 18.43.3 `NativeHarmonyTargetCatalog` 与 typed registration

`NativeHarmonyTargetCatalog` 降为 `NativeGameAbiManifest` 的只读投影。它只暴露被 production consumer 使用的精确 target，并为每个
target 标注 consumer role：`HarmonyIngress`、`HarmonyLifecycle`、`NativeProducer` 或 `NativeRuntimeCall`。consumer role 进入
catalog fingerprint，避免一个未安装的声明被计作同步入口。

`NativeSyncPatchRegistryFactory` 只消费 `HarmonyIngress` 和 `NativeProducer`。每个 `SyncMethodRegistration` 同时携带：

```text
SyncMethodDescriptor
SyncMethodRegistrationMode
proposal route 或 host-observation execution id
NativeResolvedMethod.CanonicalFingerprint
```

69 binding 是预期数量，不是完成证据。完成证据要求 factory 在 exact Native manifest 上构造 frozen registry，67 个
`ClientProposal` 和 2 个 `HostNativeObservation` 均能反查同一个 resolved target；Harmony 安装后再核对 installed target set 与
registry set 相等。field/delegate registration 继续为零，直到存在真实 production consumer。

`social.schedule.shift` 的 `bool` 返回值需要显式 disposition adapter。Prefix 拒绝原生执行时必须设置与本地 UI contract 一致的
`__result`；该返回语义同时进入 registration fingerprint。其它返回值 target 采用同一规则，不能逐报错补 `ref __result`。

### 18.43.4 Native producer 数据面的精确 owner

本小节覆盖 6.2、11、18.41 中旧的 `ManifestEntry` slot emitter、两级 sink permit 和 AddBucket-only provenance 设计。当前 producer
设计由 Steam Native 的 method body 决定。18.41 的 `StateMachineUpdater.AddBucket` postfix 继续承担已写入 bucket graph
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

`GameBridge/Native/Simulation/Producer` 由 process-owned `NativeProducerRuntime` 统一持有：

```text
NativeProducerRuntime                         # process lifetime owner
  -> NativeGameAbiManifest                          # single resolved ABI instance
  -> NativeProducerTargetCatalog              # exact methods, tokens, IL fingerprints
  -> NativeProducerInstaller                  # one Harmony owner and install receipt
  -> NativeProducerScopeStack                 # synchronous caller scopes
  -> NativeProducerTransaction                # one world/layout collection attempt
  -> NativeLayoutProductionSession            # fresh/successor/restore value-state owner
  -> NativeProducerSnapshotPort               # sealed body/digest capture and restore proof
```

| 类型 | public seam | 责任 | fail-closed condition |
|---|---|---|---|
| `NativeProducerTargetCatalog` | `Resolve(NativeGameAbiManifest)` | 保存两个 exact callback MethodDef、closed scope target、declaring assembly identity、MVID、signature、token、method-body fingerprint 和 injection-anchor fingerprint | assembly、token、signature、generic shape、IL body 或 anchor 任一不一致 |
| `NativeProducerInstaller` | `Prepare(catalog, callbacks)`、`InstallPrepared()` -> `NativeProducerInstallReceipt` | 先冻结 patch-plan fingerprint；persistent root 完成后、native mutation 前一次安装全部 scope wrapper 和两个 loop callback；安装后核对 Harmony owner、target、callback count 与 catalog | 部分安装、重复 owner、open generic target、installed set 不相等 |
| `NativeProducerScopeStack` | `EnterScheduler(...)`、`EnterBatch(...)`、`RequireCurrent(...)`、`Exit(...)` | 保存当前同步 caller 的 family 和 closed identity；按 thread、invocation id 和严格 LIFO 约束嵌套调用 | callback 无 scope、family 错配、跨线程、重复 exit、异常后残留 scope |
| `NativeProducerCallbacks` | `OnManifestBucket(...)`、`OnStateBucket(...)` | 把 loop locals 转成 typed `NativeProducerObservation`；每个成功 bucket 只发一次 | callback 位于 mutation 前、ordinal 缺失、bucket 为空、重复 emission |
| `NativeProducerTransaction` | `Begin(kind, expected?)`、`Record(observation, layout)`、`Seal()`、`Abort(error)` | 将 producer observation 与 AddBucket layout observation 按 bucket identity 一次配对，并生成 canonical ordered body | provenance/layout 零配对、多配对、顺序漂移、异常调用产生 entry |
| `NativeLayoutProductionSession` | `BeginFresh`、`BeginSuccessor`、`BeginSnapshotRestore`、`RebindExistingWorld`、`Seal`、`Teardown` | 管理 layout epoch、generation bind、predecessor/expected manifest 和 terminal state | 在 sealed epoch 原地追加、跨 generation 复用 transaction、recovery-required 后继续 |
| `NativeProducerSnapshotPort` | `CaptureSeal()`、`ValidateAndBind(snapshotSeal)` | 持久化 ABI/catalog/install/body digest，并在 native cursor restore 前验证 | 任一 digest、epoch、generation 或 ordered body 不相等 |

`NativeProducerRuntime` 构造时只接受同一个 `NativeGameAbiManifest` 与 Harmony owner。构造阶段冻结 target catalog 和 patch-plan
fingerprint，状态停在 `Prepared`；persistent root 创建完成后调用一次 `InstallPrepared()`，成功 receipt 把状态推进到 `Installed`，
此后才开放 collection API。`ProductionBuildFacts` 和 session policy 在安装前读取 ABI、catalog 与 patch-plan fingerprint；snapshot、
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
method-body fingerprint、injection-anchor fingerprint，以及 scope targets 和 `NativeProducerInstallReceipt`。merged DLL audit 还要证明
transpiler callback、runtime 和 receipt 来自 Release production graph；Debug-only AgentBridge、旧 AddBucket-provenance 名称、测试 fixture
或第二个 Harmony owner 出现在 merged bytes 时直接拒绝候选。

Native producer 数据面只在以下证据齐全时关闭：

1. exact Steam Native manifest 解析两个 callback method 与全部 closed scope target，116 项 catalog 同时 exact resolve；
2. transpiler 对 exact method-body/anchor fingerprint 安装，反汇编后的 callback 位置分别位于 `AddBucket` 后、ordinal++ 前，以及
   `stelem` 后、ordinal++ 前；
3. ordinary、两个 stock batch 与代表性 closed state runtime probe 逐 bucket 得到 exactly-one provenance/layout pair；异常、direct sink、
   unknown specialization、duplicate install 和 fingerprint drift 全部在 mutation/publication 前失败；
4. 69 binding 的 frozen registry 与 Harmony installed target set 相等；ABI/catalog/patch-plan fingerprint 进入 session manifest，install
   receipt fingerprint 进入 snapshot、reconnect proof、state hash 和 Release audit；
5. fresh、successor、snapshot restore、existing-world reconnect、teardown 的状态转换通过独立测试，再完成双机 LAN/Steam、重连、
   两端 manifest/hash 与 Release UI 验收。

当前只具备两个 callback token 与 injection anchor 的静态 IL 定位事实，上述五项 gate 均未满足。尚无 transpiler production code、
安装 receipt、runtime probe、persistence wiring 或游戏内验收。native producer 与 exact catalog 继续为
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
NativeProductionNativeRuntime
  -> NativeTimingAbiReceipt
  -> ProductionPreGenerationNativeTickFactsSource       # process owner
       -> PreGenerationNativeTickFacts                  # immutable value
       -> ProductionFreshGenesisNativeStepPlanSource
            -> CanonicalNativeStepPlan(origin generation)
```

| 类型 | seam | 持有事实 | 禁止依赖 |
|---|---|---|---|
| `NativeTimingAbiReceipt` | `Capture()` | exact `Game.SimEveryTick(float)` ABI、accumulator schema、plan schema、declaring assembly fingerprint | generation、session、transport、local clock |
| `PreGenerationNativeTickFacts` | immutable value | game build/ABI fingerprint、plan schema/version、host-authored tick cadence inputs、source fingerprint | active simulation state、default/fixed/zero delta |
| `IPreGenerationNativeTickFactsSource` | `Capture(FreshHostGenesisOrigin)` | 在 generation aggregate 创建前把 origin 的 cut tick 与 process timing ABI 绑定 | `GenerationSimulationAggregate`、session control、command plane |
| `ProductionFreshGenesisNativeStepPlanSource` | `Create(origin)` | 从 exact facts 生成一次 `CanonicalNativeStepPlan`，并保存 facts fingerprint | `GameClock`、`Time.deltaTime`、旧 generation plan、test fixture |

facts source 属于 process root；返回值属于一次 fresh assembly attempt。source 可读取 exact Native timing ABI 和 host 已认证配置，不能读取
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

`GenerationAssemblyCoordinator` 在 local transaction 中保存 owner，后续 genesis executor、client activation、
`ProductionGenerationCommandPlaneFactory.Create(control, simulation)`、publication、loop slot 和 active runtime 都消费
`owner.Aggregate` 的同一 reference。`ProductionGenerationCommandPlaneDependencies` 删除预构造的 `RoleSimulationLoop`；factory 从传入的
simulation owner 读取唯一 role-loop binding。fresh 的 Genesis -> Loaded promotion 只改变 owner state，不重新创建 driver、tick bridge、
native plan port 或 deterministic state。

rollback 按 exact owner reference 清除 activation、session factories、control、loop binding 和 simulation。任何 second aggregate、second
role loop、跨 generation owner、client activation 内重建 deterministic state，或 publication 持有另一个 aggregate 都立即终止。

#### 18.43.5.3 control transport 与 command plane 的无环边界

当前 `ProductionGenerationCommandPlaneDependencies` 提前持有 `ProductionAuthorityRuntimePorts`，而 authority ports 的 exact
`IAuthenticatedTransportDirectory` 与 `IAuthenticatedHostPeerPublisher` 在 `ProductionSessionControlFactory.Create` 内才生成。
target design 把 authority ports 移到 `Create(control, simulation)` 的 transaction 内：

```text
ProductionSessionControlFactory.Create(...)
  -> ProductionSessionControl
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
  -> GenerationSessionFactories(control client factory, simulation role loop)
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

client 路径需要一个 generation 之前可用的 authentication owner。`ProductionSessionControlFactory.Create` 当前同时创建 transport
directory、handshake、`AuthenticatedClientSessionProjectionSlot` 和 generation control，导致 projection -> preload -> control inputs ->
control -> projection 的 cycle。target module 将 authentication 与 generation activation 分开：

| owner | lifetime | output |
|---|---|---|
| `AuthenticatedControlBootstrap` | process/session attempt | exact directory、publisher、binding resolver、wire ingress、projection slot、admission verification context |
| `AuthenticatedClientSessionProjectionSlot` | authenticated connection epoch | immutable admission projection；disconnect/rotation/terminal 使其失效 |
| `ClientSessionStartSource` | provider | 从 exact projection、artifact lifecycle 和 durable checkpoint 生成 preload |
| `ProductionSessionControlFactory` | generation factory | 把 canonical inputs、simulation native-plan port 与同一个 bootstrap 激活为 generation control |

client 的唯一顺序为：

```text
prepare AuthenticatedControlBootstrap
  -> native handshake verifies admission and installs projection
  -> ClientSessionStartSource captures exact projection
  -> AuthenticatedClientSessionPreload
  -> ClientControlInputsSource.Create(preload)
  -> ProductionGenerationSimulationFactory.CreateClientOwner(preload)
  -> client snapshot activation(owner.Aggregate)
  -> ProductionSessionControlFactory.Create(
       control inputs, owner.NativeStepPlans, same bootstrap)
  -> ProductionGenerationCommandPlaneFactory.Create(control, owner.Aggregate)
  -> atomic publication
```

fresh host 不需要 client projection。它先以 pre-generation facts 创建 simulation owner 并执行 J0/J1/J2，再从 sealed genesis result 创建
fresh control inputs，随后用预备的 bootstrap 激活 control，最后创建 command plane。两条路径都在 publication commit 前保持外部不可见。

`AuthenticatedControlBootstrap` 不发布 generation、创建 simulation 或写 checkpoint。preload source 不创建 control。control factory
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
| frozen session manifest | pre-generation tick-facts schema/source fingerprint、ABI/catalog/producer patch-plan fingerprint、11-provider graph fingerprint、command-plane execution/proposal/planner fingerprint |
| canonical snapshot | canonical generation、simulation aggregate state seal、native plan/current accumulator、sealed producer manifest、provider/session manifest digest |
| applied checkpoint | authenticated projection/admission identity、snapshot identity、received/applied prefix、tail target、checkpoint frontier |
| reconnect proof | session/snapshot/checkpoint digest、control transport binding identity、directory incarnation、connection generation |
| state hash | deterministic state、native accumulator/plan、producer layout digest、command/tick/RNG frontier |

恢复时从 frozen session manifest 和 snapshot body 重建并逐项比较。日志、当前本地 clock 或旧 generation runtime 不能回填缺失字段。

existing-world reconnect 复用 active `GenerationSimulationAggregateOwner`、control bootstrap、directory/publisher 和 sealed native producer
session，只执行 connection binding rotation 并验证 snapshot/checkpoint frontier。cold snapshot restore 从 authenticated preload 创建一个新
generation owner；完整 restore 和 manifest equality 成功前不得安装 control、command plane、tail replay 或 Ready。teardown 逆序释放
publication、activation、session factories、authority ports、control、simulation owner 和 bootstrap generation binding；process tick-facts
source 与 Native runtime 留到 mod process teardown。

Release merged-DLL audit 必须看到唯一 `ProductionGenerationProviderComposition.Compose` caller、一次 inputs construction、一次 composer、
一次 operational binding，以及 `Create(control, simulation)` 对 exact control directory/publisher/issuer 的构造引用。Release graph 出现
DebugTools、AgentBridge、Headless fixture、default provider、第二个 directory/publisher、固定 native plan 或旧无条件 terminal throw 时
候选直接拒绝。provider graph fingerprint、session manifest、Release DLL hash 和 candidate manifest 必须绑定同一冻结 tree。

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
   digest、session manifest、Release DLL SHA-256。fixture 只测试 policy，不参与 production verdict。

Release DLL、candidate manifest、audit JSON 和 Workshop stage 必须共享同一 dependency-set digest。源码或依赖变化立即使候选失效。
AgentBridge、AgentControl、DebugTools 及其字符串、类型、metadata、资源和调试产物仍是字节级拒绝项。
