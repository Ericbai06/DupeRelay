# 18.44-18.46 native layout source migration、Release 依赖闭包与源码迁移收口（2026-08-02）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.43 三个核心阻塞的重新判定与冻结类设计（2026-08-02）](../batches/18-three-core-blockers-frozen-design.md) · 下一册：[18.47 root-owned session activation owner 与 LAN transport source migration（设计，2026-08-03）](../batches/20-session-activation-owner-design.md)

## 18.45 native layout canonical source migration（2026-08-02）

本节是当前源码的有效约束。18.43.4 保留静态 IL 审计记录和当时的候选设计；其中 producer callback、producer transaction、
`NativeLayoutProductionSession` 以及 sealed layout 的实现描述已被本节替代。

### 18.45.1 运行时事实与设计取舍

Steam Native 的真实探针给出了三个 producer MethodDef，三者均为
`IsGenericMethodDefinition=true`；`InternalUpdate` 的 declaring type 也保留
`ContainsGenericParameters=true`。合并版 `0Harmony 2.4.2.0` 没有可用的 `ILHook`。在这个 Mono 运行时上，向这些 open generic
body 安装 producer transpiler 没有可验证的安全路径。静态定位不再进入 production patch plan，也不再被测试或 Release audit
当作可安装目标。

`StateMachineManager.CreateStateMachine<T>()` 会在每种建筑第一次实例化时惰性创建 state machine。真实调用链为：

```text
Telepad.StatesInstance..ctor
  -> StateMachineManager.CreateStateMachine<T>()
  -> Telepad.States.InitializeStates
  -> GoTo -> Update -> InternalUpdate
  -> StateMachineUpdater.AddBucket
```

`AddBucket` 在 generation seal 之后仍是正常的 gameplay 事件，bucket graph 会随 gameplay 确定性增长。layout epoch 约束
manifest identity 和 cursor shape；它不把 bucket graph 视为一次性、不可增长的 collection。未知 group、null bucket、未知 frame、
缺少 name/type、错误 frame 或错误五速率 graph 仍在 canonical reader 处 fail closed。

### 18.45.2 当前 module graph

```mermaid
flowchart TD
  GRAPH["StateMachineUpdater live bucket graph"]
  GRAPH --> READER["NativeCanonicalSimulationStatePort.BuildLiveManifest"]
  READER --> PORT["NativeLayoutPort live provider"]
  PORT --> MANIFEST["NativeLayoutManifest canonical body"]
  PORT --> CURSOR["NativeLayoutCursorState mutable cursor payload"]
  MANIFEST --> SNAP["snapshot: manifest body + cursor payload"]
  CURSOR --> SNAP
  SNAP --> RESTORE["validate graph, then restore cursors"]
```

`NativeCanonicalSimulationStatePort` 是 live graph 的唯一读取 owner。它读取五个 `StateMachineUpdater.BucketGroup`，逐组读取
`bucketFrames`，并为每个 bucket 保存以下事实：

- group index、rate、frame、frame-local slot；
- bucket runtime type、`BaseUpdateBucket.<name>k__BackingField` 的 name；
- canonical global order 和由 live graph 字段组成的 stable key。

`NativeLayoutManifest.EncodeBody()` 只包含 layout identity。`NativeLayoutCursorState` 单独保存
`nextUpdateIndex`、`nextBucketFrame` 和 frame count。cursor 改变不会改变 manifest digest；graph 增长会产生新的 live manifest，
并在当前 epoch 的 canonical capture、transition 或 restore 边界重新校验。

### 18.45.3 fresh、运行期增长、snapshot、client 与 successor

| 边界 | 当前 owner 与动作 | 拒绝条件 |
|---|---|---|
| fresh | `NativeLayoutPort.SealFresh(generation)` 在 exact cut 调用 live provider，直接记录当前 graph | provider 未绑定、ABI 不完整、graph 不可枚举、空 registration |
| 运行期 AddBucket | 原生 AddBucket 正常返回；canonical port 下一次读取时重新枚举 live graph | 只因已有 manifest 或 epoch 存在就抛出 terminal fault |
| capture | 读取当前 live manifest，再读取 cursor；对两者做 shape 和 live bucket identity 校验 | cursor group/frame shape 不一致，manifest slot 不存在或字段漂移 |
| client layout | 解码 snapshot 后，在绑定 `_current` 前从本机 live graph 生成同 epoch manifest，并要求 body digest 相等 | generation、assembly fingerprint、epoch、manifest body 或 graph identity 不一致 |
| successor | `BeginSuccessor` 比较当前 live manifest；`SealSuccessor` 在 successor epoch 从 live graph 重新生成 body | predecessor digest、generation、epoch、scope 或 provider 不匹配 |
| restore/reconnect | 先验证 live graph 与 snapshot manifest，再恢复 cursor 和 native accumulator | 未完成 manifest equality 前发布 Ready、重放 tail 或修改 native cursor |

`NativeLayoutSnapshotCodec` 的 schema 为 2：envelope 分别编码 manifest body 和 cursor payload。native simulation snapshot schema
随该格式迁移提升为 4，避免旧 producer-owned payload 被当作新 canonical state 接受。layout schema 为 3，cursor schema 为 4。

### 18.45.4 Harmony、Release 与 Debug 边界

producer target catalog、producer callback patch、producer ingress、producer transaction 和 producer collection session 已从
production graph 删除。`NativeHarmonyTargetCatalog` 当前 active ABI inventory 为 116 项，其中 115 项 protocol target 与 1 项 runtime
infrastructure target；它只注册仍有真实 caller 的 native runtime targets。`AddBucket` 的正常确定性相位
patch仍负责原生 bucket frame 对齐，它不向 RWMT layout session 发 provenance callback。

Release candidate 必须满足以下字节和依赖边界：

1. production source、Release DLL 和 Workshop stage 不包含 producer callback type、producer ingress type、producer patch-plan
   token 或相关调试字符串；
2. `AgentBridge`、`AgentControl`、`DebugTools`、SIM probe marker 和 Debug metadata 只存在于 Debug 构建；
3. Release audit、snapshot codec、reconnect proof 和 state hash 共同消费 live manifest digest；
4. unknown/null/malformed live graph 仍在 mutation、publication 和 Ready 之前 fail closed；
5. 每个 candidate 的 source tree、依赖集、Release DLL、audit JSON 和 Workshop stage 绑定同一个 freeze manifest。

### 18.45.5 SimEveryTick 诊断证据的边界

单机加载候选期间，`SimEveryTickPrefix` 的 Debug-only probe 捕获 4,201 次调用。全部记录为
`SimulationTickStart+PassThrough`，`dt_before` 与 `dt_after` 相等；当时 session 为 `role=none`、
`world=Quarantined`、`generation=none`、`live=False`、`client_bound=False`。该次日志没有
`mismatched handle version`、`BadImageFormat`、`InvalidCast` 或 `ProductionCompositionTerminal`。

这组证据确认单机无 multiplayer session 时 prefix 没有跳过原生 `Game.SimEveryTick`，也没有改写 dt。它没有关闭双机 LAN/Steam、
reconnect、Release UI 或 Workshop gate；这些 gate 必须继续使用 typed state query、candidate manifest 和两端 hash/receipt 证据。

### 18.45.6 当前验证状态

本节源码迁移完成后，主 agent 需要按下列固定顺序重新绑定验证结果，之前基于 producer-owned layout 的数字不能沿用：

```text
production compile
  -> exact live-graph/cursor/snapshot contracts
  -> adjacent deterministic bucket and lifecycle regression
  -> full offline Headless and script suites
  -> one frozen small-save dual-machine candidate
  -> complete-save dual-machine, Steam, Release, Workshop
```

静态源码检查、编译、Headless 通过只代表对应 gate 通过。当前总状态在真实小存档双机、完整存档、Steam、Release 和 Workshop 证据
全部落盘前保持 `PARTIAL / NO-GO`。

本批当前离线证据如下：production Debug 与 Headless Debug 编译均为 0 error；5 个 Native 精确 route 均 exit 0；generation
operational runtime 为 11/11，Steam Native ABI 为 116/116，patchability 为 116 inspected / 0 unpatchable。默认 Headless 为
110/111。唯一失败项是 `actual ONI project catalog audit`，具体 unresolved entry 是
`NativeHarmonyBootstrap.PatchFinalizer(Harmony, MethodInfo, string, Type)` 经 `Harmony.Patch:target` 的动态 helper 调用；它没有被本批
live-graph migration 改写，当前仍阻断全套离线 GO。该失败不能用 Native 精确 route 的通过结果覆盖。

### 18.43.7 一批源码迁移与一次验证

实现按 owner 分为三批，但每个 session 只选择其中一个核心阻塞作为完整交付。本 session 选择 Release dependency closure；
generation 保持 terminal fail-closed，Native 保持文档冻结状态。生产源码全部落盘并完成主 agent 静态整合审计后，测试 agent 才开始
写/改测试和执行：

```text
production compile with DoNotBuildAsMod=true
  -> exact dependency-closure and publicized-derivation tests
  -> adjacent freeze/build/audit regression
  -> full offline Headless and script suites
  -> one frozen candidate audit against the explicit exact resolver root
```

本 session 的 Release 阻塞只在以下证据同时存在时关闭：显式 resolver root 的 required layout 和 assembly reference closure 完整；
PublicizedAssembly 由锁定 tool 对同一 ordinary bytes 重放并逐字节相等；freeze、build、merged audit 和 verify 消费同一个
dependency-set digest；fixture 不参与 production verdict；编译、精确测试、相邻回归、全套离线测试和一个唯一冻结候选 audit
绑定当前源码。小存档双机、完整存档、Steam transport、Release UI 和 Workshop 仍需后续运行验收，项目总状态继续
`PARTIAL / NO-GO`。

## 18.44 Release 真实依赖闭包实现与候选证据（2026-08-02）

本节覆盖 18.43 中 Release 阻塞的旧状态。Release merged-DLL dependency closure 已在 artifact 边界关闭；项目整体仍为
`PARTIAL / NO-GO`。generation operational owner、Native exact catalog/producer、typed registration 的完整 production/runtime
交付及全部游戏内验收仍未关闭。

### 18.44.1 统一 loader binding 不变量

真实 Steam Managed 布局证明 full-identity-only 不是 ONI 当前 Mono 运行时的解析语义：`Assembly-CSharp.dll` 请求
`System.IO.Compression, Version=4.2.0.0`，同目录实际程序集为另一个版本。Mono 默认 legacy loader 允许按 simple name 绑定；
strict loader 才要求 token、culture 和 version 全部匹配。因此 `ManagedReferenceResolver` 对所有入口采用同一规则：

1. 先按完整 identity 精确匹配；
2. 精确项不存在时，只允许唯一的 ordinal simple-name candidate；
3. 零候选或多个同名候选立即 fail closed；
4. `References` 保存 requested identity，`Dependencies` 保存 resolved path，对应文件记录保存 actual identity、SHA-256、length
   和 MVID；
5. `Capture`、递归 closure、merged external closure 和 digest 生成共用同一个 resolver，不设程序集 allowlist 或名称特例。

这不是把 ABI mismatch 忽略掉。requested 与 resolved 两端都进入冻结 manifest；同名候选增加、文件字节变化、MVID 变化或路径变化
都会改变 dependency-set digest 或触发歧义拒绝。真实游戏加载仍须由后续 Release UI/Steam 验收确认，artifact audit 不替代运行时。

### 18.44.2 冻结输入与 publicizer 派生

`freeze-release` schema 2、profile `oni-together-release-v2` 只接受显式 resolver root。它拒绝 symlink/路径逃逸，递归捕获
Managed closure，并把 dependency set 复制到 candidate 私有 `release-inputs/resolver`。build 不再接受 caller 传入的 game libs 或
publicized 路径，只消费冻结 manifest 的 staged siblings。

锁定的 `bepinex.assemblypublicizer.cli` `0.5.0-beta.2` 对同一 ordinary bytes 重放。两个派生输出与仓库
`PublicisedAssembly` 逐字节相等；provenance 中的 source/output hash 与 staged dependency/publicized record 交叉绑定。Steam
Managed 目录在本轮是显式 resolver input，不是对旧 `unity.Klei.../Managed` 缺失路径的自动替换。

### 18.44.3 当前有效候选之前的验证结果

写入本节前完成的代码与测试结果如下；写入文档会使当时的 tree candidate 失效，因此最终有效候选必须在本节落盘后重新冻结。

| 层级 | 结果 | 判定 |
|---|---|---|
| production/headless Release compile | 0 error；4 条既有 `System.IO.Compression` / `System.Net.Http` reference-conflict warning | compile gate 通过，warning 保留 |
| freeze 精确测试 | 17/17 | 通过 |
| frozen build 精确测试 | 39/39 | 通过 |
| Release audit fixture | 19/19 | policy fixture 通过，不参与 production verdict |
| conda base Python 全套 | 288/297；9 failure | NO-GO：1 个 audit schema consumer 漂移、6 个 empty-dist durability fault、2 个 Workshop schema 3/4 漂移 |
| Headless 全套 | 102/113；11 failure | NO-GO：Native exact ABI、catalog/typed registration、generation/world lifecycle 等未关闭 |

相邻 Workshop transaction 为 17/25；失败断言没有被降低。Python 3.10 的一次 192-test 运行因 `typing.NotRequired`、
`assert_never` 不可用产生 12 个 import error，已弃用，最终采用 conda base Python 3.12 的 297-test 结果。

### 18.44.4 Release 阻塞的关闭标准与总 GO 状态

最终候选只有在文档落盘后重新冻结，并同时满足以下条件时才是本 session 的唯一有效 Release candidate：current worktree tree hash
与 candidate tree hash 相同；freeze 两次独立 tree hash 相同；locked publicizer replay 相等；dependency-set digest 贯穿 freeze、build
和 audit；真实 merged DLL 的 recursive closure audit 成功；build-manifest verify 绑定同一个 tree 与 Release DLL SHA-256。

满足这些条件只关闭三个核心阻塞中的 Release artifact dependency-closure 一项。它不把 288/297 或 102/113 包装成全套通过，
也不构成小存档双机、完整存档、LAN、Steam、重连、两端 hash/RNG、Release UI 或 Workshop GO。未获授权不得部署、覆盖 dev mod、
commit、push、打 Workshop 包或上传。

## 18.46 当前源码迁移收口与验证边界（2026-08-02）

本节位于文档末尾，作为当前源码状态的裁决记录。

native layout 已完成一次完整 source migration：producer callback、producer ingress、producer transaction、producer
collection session 和对应 catalog target 从 production graph 删除；`NativeCanonicalSimulationStatePort` 直接读取 live bucket graph，
`NativeLayoutPort` 负责 manifest provider、fresh/client/successor transition，snapshot envelope 分离 manifest body 与 mutable
cursor。native simulation snapshot schema 为 4，layout schema 为 3，cursor schema 为 4。active ABI inventory 同步为
115 protocol + 1 infrastructure = 116 targets，新的 manifest fingerprint 是
`native-game-abi-v1:01a9b5d54c736422e274eb944a02cf7e565cda61fc986f08cd1ec14e8e0c9294`。

当前源码与候选级 evidence：

- production Debug/Release 与 Headless Debug/Release compile：均 0 error；既有 reference-conflict warning 保留；
- Native live-graph layout、runtime regression、runtime wiring、ingress retirement、SimEveryTick probe 五个精确 route：全部 exit 0；
- generation operational runtime：11/11；Steam Native ABI：116/116；patchability：116 inspected / 0 unpatchable；
- 默认 Headless 全套：**111/111，exit 0**；actual ONI catalog audit 已通过，active Harmony catalog 为 8 个 installed target，
  不再残留未调用的 generic `PatchFinalizer` helper；
- Release audit：schema 4，protocol 13，session contract 5，legacy/non-embedded/forbidden type/string/symbol 均为空；dependency set 与
  merged closure digest 已写入 audit result；
- 冻结候选已完成 Debug/Release build、candidate verify、Release artifact audit；候选 Debug DLL 的两端部署字节 hash 相同，且两端
  `capabilities` 与 `query.integration_status` 都有 typed response。

SimEveryTick 的单机诊断仍只证明 `PassThrough` 与 `dt` 不变；它不证明 session activation 或联机锁步。

### 18.46.1 双机运行时边界

两台实际运行的 Debug 候选均输出 AgentBridge mailbox，截图可见 Debug menu 和 typed status。两端的真实查询结果都是：

```text
role=unbound;live=false;worldLoad=Quarantined;worldGeneration=unbound;
clientBound=false;clientEpoch=unbound;clientGeneration=unbound;
clientTerminal=false;nativeMutationContext=unbound
```

两端 capabilities 的实际 operation 集合只有 `capabilities`、`screenshot`、`query.integration_status`、`query.replay`、
`query.session` 和 `action.tool.build`。`session.host`/`session.join` 请求被 typed ingress 以 `invalid_operation` 拒绝；这不是
transport 失败，而是当前 Debug AgentBridge capability catalog 没有 session mutation operation。

源码审计确认这不是单个 CLI 参数遗漏：`ProductionSessionLifecycleBridge` 的 fresh/client activation 方法没有 production caller，
`HostBootstrapWorldLoadFence` 没有 production 实例，`NativeWorldLoadOperationSlot.ArmFreshHost` 没有 caller，
`TryCommitHostWorldActivation` 也没有 caller。`MultiplayerRuntimeBootstrap` 当前只把 `IIntentPort` 装入 Debug diagnostics，
没有把 session activation port 下传给 Debug；`UnityMultiplayerScreen` 还明确禁用了 host/join 按钮。因而当前实现可以证明 Debug
控制面已启动，但不能声称 host/client 已进入 `Live`。

### 18.46.2 未关闭的真实 gate

以下 gate 在新的 root-owned activation seam 完成前均保持 **`NO-GO / 未验证`**：

- fresh-host 的菜单期 arm、同一 `WorldLoadCapability` 到 `NativeWorldLoadOperationSlot` 的传递、spawn 后 completion 与首个 native tick
  activation pump；
- host transport 启动、host world activation commit、client hello/admission、snapshot native load、tail replay 与 Ready；
- 双机 LAN、Steam、重连、两端 canonical state hash/RNG、完整存档、Release UI 和 Workshop runtime stage；
- 正式 Release/Workshop 包的外部发布。当前未 commit、未 push、未上传 Workshop。

正确的下一批不是给 CLI 加一个绕过 production root 的特殊命令，而是由 root 持有一个 typed session activation owner：它必须同时拥有
同一生命周期状态机、`HostBootstrapWorldLoadFence`、native fresh-load arm、`ProductionSessionLifecycleBridge` 和 host/client transport
activation；Debug CLI 只能调用这个 root-owned port，不能构造 `WorldLoadCapability`、`TrustedProposalIdentity` 或直接调用 legacy
transport/UI。完成该 seam 后才能重新冻结候选并按本文件 18.45.6 的顺序进入双机验收。

在该 seam 未实现前，项目总体状态为 **`PARTIAL / NO-GO`**。静态、编译、Headless、AgentBridge capabilities 或截图都不能替代真实
双机 session、reconnect、Release 和 Workshop 证据。
