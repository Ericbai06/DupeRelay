# 18.40-18.42 ABI 收敛、reconnect terminal gate、merged-DLL resolver 与 bucket 布局观察（2026-08-02）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[批次：session canonical wire、entity lifecycle 审计、reconnect carrier 与 activation close（2026-08-01/02）](../batches/16-canonical-wire-and-reconnect-carrier.md) · 下一册：[18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）](../batches/18-three-core-blockers-frozen-design.md)

## 当前批次：generation provider 12-owner ABI 收敛与真实缺口复核（2026-08-02）

本批只修正 generation provider 的 owner-shape 不变量，并重新核对 production composition 的真实调用链。它没有
把缺失的 provider owner 伪装成可用实现，也没有把 integration fixture 或 default/no-op source 接入生产数据面。

### 18.38.1 12-owner typed ABI

`ProductionGenerationProviderInputs` 现在固定为 12 个不可变 typed owner：

1. `ProductionGenerationSimulationFactory`；
2. `ProductionSessionControlFactory`；
3. `IGenerationCommandPlaneFactory`；
4. `IGenerationPublicationPort`；
5. `FreshHostGenesisBootstrapExecutor`；
6. `ICanonicalNativeLayoutPort`；
7. `IFreshHostGenesisOriginSource`；
8. `IFreshHostWorldRandomFactSource`；
9. `IFreshHostControlInputsFactory`；
10. `IClientSessionPreloadSource`；
11. `IClientControlInputsSource`；
12. `IClientSnapshotActivationFactory`。

reconnect activation 不再作为第 13 个平行 provider。`ProductionSessionControlFactory.ReconnectActivation`
暴露 root-owned 的 `ProductionClientReconnectActivationSlot`，由 `SessionActivationSources` 作为 session-control
的嵌套 owner 消费。这样 provider ID 集合仍保持 11 个闭合 ID，其中 `generation.client.session-start` 覆盖 client
preload、client activation 以及同一 session-control 下的 reconnect activation，避免重复计数和第二份 owner。

`ProductionGenerationProviderComposer` 的生产边界保持 one-shot、owner reference 唯一性和 provider-ID closure；它只
接受已经由 root 组合的 owner，不负责自行探测、反射构造或替换依赖。

### 18.38.2 真实 production composition 缺口

当前唯一可达的 production 调用链仍为：

```text
ProductionProcessTopology.ProcessCompositionGraph.Compose
  -> ProductionPersistentRootComposition.PrepareOwners
  -> ProductionGenerationProviderComposition.Compose
  -> ProductionGenerationRootComposition.Compose
  -> fail-closed typed root check
```

`ProductionGenerationProviderComposition.Compose` 在 root evidence 通过后仍明确抛出 fail-closed 异常，生产树中没有
`new ProductionGenerationProviderInputs(...)` 和 `new ProductionGenerationProviderComposer(...)` 的真实构造调用。
因此以下 owner 仍未从游戏边界接入，不能由测试对象或空实现代替：

- Native `ProductionGenerationSimulationFactory` 的真实 simulation step-plan/state producer；
- `IGenerationCommandPlaneFactory` 的共享 transport、authority、simulator、planner 和 loop owner；
- publication、`FreshHostGenesisBootstrapExecutor`、fresh-host origin/random/control 以及完整
  `GenerationDependencies`；
- client preload、client control、client snapshot activation 的真实游戏构造来源；
- `ICanonicalNativeLayoutPort` 与当前 ONI 版本 native layout producer 的 exact declaring type、method、参数和版本指纹。

继续保持 fail-closed 的原因是：在这些 owner 真实闭合前，解除异常会把“root shape 正确”误报成“generation data plane
可运行”，反而越过 RWMT 式 command/tick 执行的核心不变量。

### 18.38.3 本批验证与验收边界

- Production Debug/Release build：exit 0；Release 生成 merged DLL，保留既有 framework reference-conflict warnings，
  无新的 compile error；构建任务按仓库既有 CopyDLLs 逻辑写入 dev mod staging，但没有冻结候选部署。
- Headless Release build：exit 0，0 warning，0 error。
- `generation-provider-closure-contract-red`：PASS。
- `generation-provider-composition-integration-contract-red`：PASS；明确输出 typed root blocker 仍 fail-closed，
  没有宣称 operational assembly。
- `p13-client-session-activation-contract-red`：PASS，证明 nested reconnect owner 的 activation seam 未被破坏。
- `generation-provider-operational-owner-contract-red`：RED；唯一 production caller 尚未构造 12-owner inputs，
  精确阻塞为 `exactly one production caller must construct ProductionGenerationProviderInputs`。
- `git diff --check`：通过。

真实 merged-DLL audit 仍未形成证据：resolver 要求的
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在，不能用
其它 Steam 安装目录 DLL 代替。双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、两端 hash/RNG、完整存档、Release
UI、Workshop 和唯一冻结 candidate 仍未验证；项目继续 **`PARTIAL / NO-GO`**。本批没有 commit、push、部署或 Workshop
上传，任何源码、测试或文档变化都会使旧 candidate/hash 失效。

## 当前批次：reconnect activation failure terminal gate（2026-08-02）

本批关闭了 reconnect activation 的一个真实 Release/生命周期阻塞：reconnect runtime 的构造或 publication 抛错时，
异常不能绕过当前 session generation 的 terminal teardown，也不能让旧 generation 的 activation 在 Release 后继续发布。
这不是 reconnect 成功运行证据；它只把失败路径收敛到同一 owner 边界。

### 18.39.1 类型与调用链

`IClientReconnectActivation` 新增无参 `Close()`，表示当前 exact generation 的 activation gate 已进入关闭态。实现和
调用者保持 typed owner 图：

```text
ProductionSessionControl.TryPump
  -> AdvanceClientAfterPump
  -> IClientReconnectActivation.TryActivate
  -> CreateReconnectRebindStart
  -> CreateLiveRebind
  -> Publish
  -> exception
  -> ProductionSessionControl.Terminate
       -> exact reconnect Close
       -> ClientActivation.Terminate
       -> dispatch termination
       -> native transport stop
       -> coordinator termination / Release
```

`ProductionClientReconnectActivation` 在同一 gate 下拒绝已关闭 owner；`ProductionClientReconnectActivationSlot.Close`
只向当前 active owner 转发，不接受第二个 generation 或隐式替换。`TryActivate` 在 Close 等待期间保持同一 lock，因而不会
在 Release 已经开始后启动新的 publication。

### 18.39.2 失败、重连与 Release 不变量

- `ProductionSessionControl.TryPump` 对 transport/activation 异常先执行 `Terminate()`，成功后返回
  `TransportPumpResult.Faulted`；如果 terminal teardown 自身失败，则保留 fail-closed exception，不把 generation
  伪装成可继续运行。
- `Terminate` 与 `Release` 都先关闭 exact `_reconnectActivationInstance`，再关闭 client activation、dispatch 和
  native transport；close failure 与其余 teardown failure 聚合到同一个 terminal 错误。
- `Release` 只有在 `owner.ReleaseExact` 成功后才清除 reconnect slot；清除 slot 即使抛错，仍在 `finally` 中清除 owner
  引用。owner release 失败时不伪造 `_owner = null`，保持旧 generation 可诊断且 fail-closed。
- `ProductionSessionLifecycleBridge.TryActivateClient` 捕获 reconnect activation 异常，调用 coordinator 的 exact
  `TerminateSession` 后返回 `Rejected`，不落入 fresh preload fallback。
- Close gate 不写入新的 snapshot、checkpoint 或 journal；generation、projection、native proof 和 checkpoint 的
  identity 仍由原有 `CreateReconnectRebindStart`/`CreateLiveRebind` 合同校验。源码或测试变化会使旧 candidate/hash 失效；
  本批没有 commit、push、部署或 Workshop 上传。

### 18.39.3 本批源码与测试 ownership

production：

- `ONI_Together/Multiplayer/Integration/Runtime/ProductionClientReconnectActivation.cs`
- `ONI_Together/Multiplayer/Integration/Transport/GenerationControl.cs`
- `ONI_Together/Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs`

tests：

- `ONI_Together.HeadlessTests/ClientNativeWorldRebindReconnectReleaseGateContractTests.cs`
- `ONI_Together.HeadlessTests/ClientNativeWorldRebindProductionWiringContractTests.cs`

测试只检查 source-backed owner/ordering/terminal invariants，不用 fixture 构造 production reconnect，也没有降低已有
fail-closed 断言。

### 18.39.4 集中验证与状态

- Production Release build：exit 0，4 个既有 `System.IO.Compression`/`System.Net.Http` reference-conflict warnings，0
  error；ILRepack 重新生成 `ONI_Together.dll`。
- Headless Release build：exit 0，0 warning，0 error。
- `client-native-world-rebind-contract-red`：PASS；包含本批 Close gate、session pump teardown、bridge exception 和
  Release exact cleanup contract。
- `p13-client-session-activation-contract-red`：PASS；相邻 client activation 顺序未被异常收敛改动破坏。
- `generation-provider-closure-contract-red`、`generation-provider-root-wire-termination-contract-red`、
  `generation-command-plane-transport-contract-red`、`generation-provider-composition-integration-contract-red`：PASS；
  composition integration 明确保持 typed root blocker fail-closed。
- `generation-provider-operational-owner-contract-red`：RED，精确原因为没有唯一 production caller 构造
  `ProductionGenerationProviderInputs`；没有放宽此断言。
- `native-native-producer-runtime-ingress-contract-red`、`native-native-ingress-patch-contract-red`：PASS；Native producer
  callback 仍保持 `UnavailableNoSafeHarmonyCallback`，没有用 speculative Harmony wrapper 代替真实 ABI。
- `release-audit-fixture`：13/13；`PYTHONPATH=. python3 scripts/test_agent_bridge_release_isolation.py`：7/7；
  `git diff --check`：通过。
- 严格 `release-audit`：exit 2，当前 resolver 要求的
  `/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 不存在；没有
  使用 Steam 安装目录的其它 DLL 替代，因而没有真实 merged-DLL ABI/字节证据。
- 默认 Headless 全套离线入口只做有界运行，已有 immigrant RNG、deterministic bucket、world baseline 等历史失败/超时
  仍未形成全套通过证据，状态保持 `UNKNOWN`。双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、两端 hash/RNG、
  完整存档、Release UI、Workshop 和唯一冻结 candidate 仍未验证。

本批闭合的是 reconnect activation failure 到 session generation terminal/release 的 owner 边界，不是完整 RWMT
deterministic command/tick lockstep，也不是运行时 GO。项目整体继续 **`PARTIAL / NO-GO`**。

## 18.40 Release merged-DLL staged resolver 尝试（2026-08-02，后续审计判定未闭合）

本批曾把 Release merged-DLL resolver 记为已关闭；18.43 的依赖闭合审计推翻了该结论。旧记录把
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed` 当作 resolver 输入；该目录没有
`Assembly-CSharp.dll`。当前生产构建实际使用的 `Directory.Build.props.user` 指向 Steam 安装的 Native `Managed`
目录。该目录不能直接作为可替换路径使用，必须先进入冻结候选的 release-input contract。

### 18.40.1 production 修正

`scripts/build_frozen_candidate.py` 原先已经把 `releaseInputs.gameDlls` 按 manifest 的文件名、长度和 SHA-256 复制到候选
私有 `inputs/game-libs`，并在 build 和 audit 前后复核字节；但调用 `ReleaseAssemblyAudit` 时漏掉了 CLI 要求的
`--managed-dir`。结果是严格 builder 即使拿到完整 ONI 依赖，也只能在 audit 参数解析阶段退出。

现在的调用链为：

```text
freeze-release
  -> bind current worktree tree hash
  -> bind fixed game DLL/publicized DLL names, sizes and SHA-256
build_frozen_candidate
  -> copy exact game DLL bytes to isolated inputs/game-libs
  -> build Debug/Release against that copy
  -> verify copied input directory again
  -> release-audit --assembly <staged merged DLL>
                   --marker-file <frozen marker set>
                   --managed-dir <isolated inputs/game-libs>
  -> bind audit JSON to source tree hash and Release DLL SHA-256
```

resolver 不再读取调用者原始 Steam 路径，也不接受 fixture substitute。调用者路径在 staging 后变化，不会改变 audit
输入；staged `Assembly-CSharp.dll` 与 `Assembly-CSharp-firstpass.dll` 的 digest 必须继续等于冻结 manifest。

### 18.40.2 当前依赖与 PublicizedAssembly 证据

本批绑定的 Steam `Managed` 输入来自
`/Users/eric/Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed`：

- `Assembly-CSharp.dll`：13,917,696 bytes，SHA-256
  `9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095`；
- `Assembly-CSharp-firstpass.dll`：2,774,528 bytes，SHA-256
  `a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397`；
- Steam app manifest build id：`24423041`。

两个 checked-in publicized 输入也由同一组普通程序集使用仓库锁定的
`BepInEx.AssemblyPublicizer.Cli 0.5.0-beta.2` 重新生成。临时输出与仓库文件逐字节一致：

- `Assembly-CSharp_public.dll`：SHA-256
  `58ee5b1f5461313e84acb5412e7d2a218dd320c0343ee2da7e0bd0d06da5d417`；
- `Assembly-CSharp-firstpass_public.dll`：SHA-256
  `92a995175782bd4400c02053982915094bf72e85da55b7b1852ecdc2a3aaf8c6`。

冻结 manifest 仍诚实保留 `publicizedProvenance.derivationVerified:false`，因为当前 schema 只把 publicized 字节独立
hash-bind，没有把本次外部重放过程作为候选内部 artifact。逐字节重放结果是本 session 的额外证据，不能改写 manifest
已经声明的证明范围。

### 18.40.3 冻结候选与真实 merged-DLL audit

唯一冻结候选位于 `/tmp/oni-release-candidate.g9chKZ`，没有复制到 mod 目录，也没有生成 Workshop stage：

- source tree：`0b024e999a6931d41d68763dd63aeb059048639e`；
- freeze archive SHA-256：`489e16ad0715c44881890e9b542bed4ed917f580ea1da19f638522cd0307c696`；
- freeze manifest SHA-256：`0beed9f49b3600c711bb7771867a0d2b0a87881cafa53328f73a8665e7154330`；
- Release merged DLL SHA-256：`05953f63dad69d7b17e5f8e48bba455c7770af727d3ef9b7d9c03e0853667cf8`；
- audit JSON SHA-256：`79478e3efe6b7d852932df268759b6811dae65db972c78db54a995b388b01fad`。

`build_frozen_candidate.py verify` 对 tree 和 Release DLL 返回 `verified:true`。真实 audit JSON 返回
`success:true`、protocol 13、assembly version `1.10.0.0`；五个 session manifest type 全部存在，legacy packet、非 embedded
resource、forbidden type/string/symbol 均为空。该证据来自冻结树生成的合并 DLL和候选私有 Managed staging，fixture
没有参与 production verdict。

### 18.40.4 测试与剩余 NO-GO

- 独立测试 agent 新增 `test_release_audit_uses_hash_verified_staged_managed_directory`；修复前因缺少
  `--managed-dir` RED，修复后 GREEN。
- `scripts.test_build_frozen_candidate` 为 `20/21`。唯一失败是已有测试对 `validationInputs` 的 expected set 未包含现行
  `forbiddenMarkerSet`；它不影响本批 resolver 参数和候选真实 audit，但相邻脚本全绿证据尚未形成。
- generation provider operational composition 仍缺真实 owner graph；native producer callback 仍缺 exact runtime
  ABI/provenance；typed registration 仍不能按完整 production 交付计算。
- 双机 LAN/Steam、真实 reconnect、snapshot/tail 追赶、完整存档、两端 hash/RNG、Release UI、Workshop package/upload
  都未验收。

因此，本节只能证明候选 staging 和 audit CLI 可以读取一组显式依赖，不能证明当前 resolver 要求的 exact game layout、
PublicizedAssembly 派生关系和真实 merged-DLL ABI 已闭合。该核心阻塞恢复为 **`OPEN / NO-GO`**；项目整体仍是
**`PARTIAL / NO-GO`**。没有
commit、push、部署、Workshop 打包或上传。

## 18.41 Native 原生 bucket 布局观察批次（2026-08-02，后续审计判定未闭合）

本批只收束了 `StateMachineUpdater.AddBucket` 的布局观察 owner。18.43 的完整 firstpass IL 审计证明，该 postfix 无法恢复
ordinary、batch、state 的 producer identity、loop ordinal 和 state update-table/action identity，因此不能把它计作 native
producer 数据面闭合，也不能把 layout observation 改名为 producer provenance。

### 18.41.1 先否定旧生产者模型

Steam Native 的五个旧候选 MethodDef 实际位于 `Assembly-CSharp-firstpass.dll`，不是主 `Assembly-CSharp.dll`。本批复核的
firstpass 输入为：

- SHA-256：`a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397`；
- MVID：`d1331fd2-ec41-4db9-aebd-95f197063e59`；
- `StateMachineUpdater.AddBucket(UpdateRate update_rate, BaseUpdateBucket bucket)` token：`0x06000961`。

真实 IL 证明 `producerSlot` 位于 `ManifestEntry` 或 `InternalUpdate` 的循环局部变量中；它不等于 bucket 所在 frame 的当前
索引。`UpdaterManager.Add`、`Schedule`、`RegisterBatchUpdate`、`StateMachineUpdater.AddBucket` 和
`BucketGroup.AddBucket` 的任一标准 prefix/postfix 都不能独立恢复完整 caller family、producer identity 和循环 ordinal。
因此旧的五 target provenance 方案被删除，协议不再序列化 `ProducerSlot`、update-table index、action ordinal、bucket count
或推断出的 scheduler family。

### 18.41.2 唯一可证明的 canonical layout

当前观察边界只有成功完成的 `StateMachineUpdater.AddBucket`。其 postfix 从实际对象图读取：

```text
bucket.GetType().FullName
bucket.name
UpdateRate
simBucketGroups 中按引用定位的 group index
bucket.frame
bucketFrames[frame] 中按引用定位的 frame-local slot
```

这些字段共同描述已经写入游戏原生 bucket graph 的 canonical layout。`ObservationKind` 只有
`BucketRegistration` 一个值；`GlobalOrder` 是 manifest 中的观察顺序，`StableKey` 只由 target MVID/token 与上述真实布局
字段派生。它们不表示调用者 provenance。

`NativeLayoutProducerIngress` 在 postfix 捕获完整事实后，通过
`NativeLayoutProductionSession.RecordBucketRegistration` 一次性进入 transaction。旧的
`Begin -> EnterStateMachineSink -> EnterBucketGroupSink -> Complete` 人工 stage 和 permit 已删除；successor 比较也改成
layout identity，不再使用 provenance 表述。若原 `AddBucket` 抛异常，finalizer 保留原异常并把 layout session 标记为
recovery-required；失败调用不会生成 registration。

### 18.41.3 production owner 与 generation 边界

唯一 ownership 链为：

```text
NativeProductionNativeRuntime
  -> NativeLayoutRuntime
     -> NativeLayoutPort
     -> NativeCanonicalSimulationStatePort
     -> NativeLayoutProductionSession
     -> NativeLayoutProducerIngress
  -> NativeProductionBoundary.Install(same ingress)
  -> NativeHarmonyBootstrap.InstallPrepared
  -> exact AddBucket prefix/postfix/finalizer
```

fresh collection 在 Harmony 安装前绑定；generation identity 只在 `SealFresh(generation)` 时附着，避免在游戏构造 bucket graph
之前虚构 generation。后续 successor 仍通过同一 layout port/session 执行 transition。这个 root 是 process-lifetime owner；它
不是任意重建的 per-generation catalog。

### 18.41.4 离线证据与严格边界

- Release production build：成功，merged DLL 生成；仅保留既有 `System.IO.Compression` / `System.Net.Http` assembly
  conflict warnings，0 error；验证输出定向到 `/tmp/oni-together-validation-stage`。
- Headless Release build：成功，0 warning，0 error。
- `native-native-layout-producer-contract-red`：PASS；锁定唯一 observation kind、真实 layout 字段、原子 record，并禁止旧
  producer slot/family/stage。
- `native-native-producer-runtime-ingress-contract-red`：PASS；锁定 Steam firstpass ABI、参数名 `update_rate`、共享 ingress
  identity、postfix observe 与 finalizer abort。
- `native-native-ingress-patch-contract-red`：PASS；锁定 exact target、shared ingress、安装顺序与 teardown。
- 默认 Headless 全套最终为 `103/113 passed`、exit 1；本批相关的
  `native layout contracts fail closed across schema and transitions`、producer/session、runtime ingress 和 patch wiring
  均 PASS。其余 10 项失败位于 repository-root/已删除旧路径、catalog classification、legacy authority、entity reservation
  与 world/entity tail lifecycle 合同，不在本批生产修改范围；没有降低或删除这些断言。

本批没有启动或重启 ONI。Harmony 在 ONI Mono 中的真实安装、fresh/successor bucket 数量、两端 manifest digest、异常
路径、完整存档、LAN/Steam、reconnect、Release UI 和 Workshop 仍未验收。源码已经变化，18.40 的冻结候选立即失效；
没有生成、部署或上传新候选。

因此，本节只证明一个窄的 post-mutation layout observation seam；native producer 核心阻塞仍是
**`OPEN / NO-GO`**，游戏运行状态是 **`UNKNOWN / NO-GO`**，项目整体继续 **`PARTIAL / NO-GO`**。

## 18.42 typed registration production owner 与 planner provenance 迁移批次（2026-08-02，未完成）

本批建立了 typed registration 的生产模型和 planner provenance 方向，但没有形成可采信的最终 production/test 交付。
真实 Native catalog 无法完成 `Create()`，69-binding runtime graph 没有在 exact main/firstpass ABI 上实例化成功；因此 typed
registration 必须按 **`PARTIAL / NO-GO`** 计算。

### 18.42.1 method registration 的封闭模式

`SyncMethodRegistration` 不再用“是否存在 proposal route”隐式区分入口，而是必须携带一个封闭的
`SyncMethodRegistrationMode`：

- `ClientProposal`：保存 canonical `ProposalRegistryId -> RegistryId` route；允许一个 proposal 对应多个合法输出，也允许
  Native ingress 使用多个互异 proposal 的 exact route；
- `HostNativeObservation`：只保存 execution registration id，类型上不能携带或伪造 proposal id。

两种模式共同进入 `SyncPatchRegistryBuilder.AddMethod`，由同一 canonical identity、contract fingerprint、重复 binding、重复
fingerprint 和 freeze-after-mutation 规则约束。现有 Native binding 共 69 个：67 个 client-proposal binding、2 个 incubation
host-native observation binding。factory 对每个 binding 只执行一次 `AddMethod`；host observation 不再只做 shape check 后跳过。

`HarmonySyncBridge` 的两条入口都先查询同一 frozen patch registry。client 路径比较 descriptor、mode、proposal id 和 execution
id；host observation 路径比较 descriptor、mode 和 observation execution id。任一不匹配均在 native mutation/admission 前拒绝。
当前没有真实 Native field/delegate ingress，因此 production registry 中保持零 field/delegate registration；没有制造 adapter、扫描
注册或默认 route。

### 18.42.2 planner fingerprint 与持久化边界

`HostCommandPlannerRegistry` 现在按 proposal id 排序，并把以下三项写入 canonical identity：

```text
proposal registry id
proposal contract type identity
concrete planner adapter type identity
```

得到的 `SyncRegistryFingerprint` 进入 `FrozenBootstrapPolicy`。policy provenance replay 重新从唯一
`ProductionRegistrationSourceBundle` 冻结 catalog，并同时 exact compare execution、proposal 和 planner 三个 fingerprint；planner
不再是未证明的旁路。frozen manifest 也编码 planner fingerprint，因此 client hello 对完整 manifest 的 byte equality admission
会拒绝 planner graph 漂移。

semantic state contributor 升级为 `registry.fingerprints/v3`，顺序写入 execution、proposal、patch、planner 四个 32-byte digest。
`ProductionProtocolGraph` 和 `NativeProductionNativeRuntime` 传递同一个 `Catalogs.Planners.Fingerprint`，没有 default、fallback 或第二
份运行 registry。snapshot/checkpoint 原有 proposal/execution identity 不改变；planner/patch 继续通过 frozen manifest admission 和
semantic snapshot hash 绑定，而不是扩张 reconnect DTO。

### 18.42.3 编译后测试与真实 Native 边界

HeadlessTests 新增对 production project 的直接引用，typed registry、production source bundle、planner fingerprint 和 semantic
v3 contributor tests 实际实例化 production 类型，不再以 `File.ReadAllText/Contains` 作为通过依据。集中验证结果：

- production Release build：exit 0；4 个既有 `System.IO.Compression` / `System.Net.Http` reference-conflict warnings，0 error；
- Headless Release build：exit 0；同一 production reference warnings，0 error；
- `Common/Syncing patch registrations`：`1/1 passed`；
- `production registration sources`：`1/1 passed`；该测试同时证明 planner fingerprint 对相同 graph 稳定、对 proposal id 或
  concrete planner type 变化敏感，并逐字节读取 semantic v3 的四个 digest；
- 相邻 `Common/Syncing registries`、`production topology`、`client snapshot/tail pipeline`：均 `1/1 passed`。

最初 Native integration 报告 `58ee...` hash mismatch，根因是测试 resolver 先加载了 publicized DLL，再把 publicized 字节错误送入
真实游戏 ABI guard。修正为游戏运行时 assembly 优先后，真实 Steam `Assembly-CSharp.dll` 的 SHA-256
`9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095` 通过；随后测试在
`save.save` 暴露真实 target catalog mismatch：期望的
`SaveLoader.Save(string, bool, bool) -> void` 在该 assembly 中解析为 0 个 exact match。因此 69-target actual graph 仍是
**NO-GO**，不能用 synthetic binding 或 publicized fixture 代替。

默认 Headless 全套在首个既有 immigrant rehydration MethodInfo mismatch 后没有形成最终计数，不能声称全套通过。Release
merged-DLL audit 仍要求
`/Users/eric/Library/Application Support/unity.Klei.Oxygen Not Included/Managed/Assembly-CSharp.dll` 的 exact resolver layout；
该文件不存在。Steam DLL 只用于本批实际游戏 ABI target 检查，不替代 Release resolver、PublicizedAssembly provenance 或最终
merged-DLL 字节证据。

本批没有启动或重启 ONI，没有创建冻结候选，没有 commit、push、Workshop 打包或上传。两次 subagent/ProjectReference build
越过既定集中部署边界，实际把非冻结 Release DLL 复制到了 dev mod 目录；该目录内容不是候选，必须在下一冻结候选部署前由
明确 staging、hash 校验和原子替换覆盖，不能用于运行验收。源码已变化，所有旧候选继续失效。
