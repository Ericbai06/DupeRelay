# 18.48 UI session entry 的重新裁决与冻结设计（2026-08-04）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.47.16 host genesis 完成事实的类型迁移（设计，2026-08-03）](21-host-genesis-completion-type-migration.md) · 下一册：[18.48.15 client join 握手下发身份与 host 监听面（设计，2026-08-04）](23-client-join-and-host-listener-design.md)
>
> 2026-08-13 状态更新：本文保留当时的设计判断供追溯。产品入口现由代码构建的 `MultiplayerLobbyDialog` 承担；文中旧 prefab 屏幕和平台 UI bundle 已从源码与发布链删除。

## 18.48 UI session entry 的重新裁决与冻结设计（2026-08-04）

本节做两件事：**重新裁决 18.47 中四条阻挡 UI 入口的冻结条款**，并冻结「UI Host/Join 作为产品入口」的目标设计。
本节只描述目标状态、入口拓扑、调用链与迁移边界，**尚未实现**；在本节通过审阅前不改动任何源码，候选、部署与双机验收状态
一律沿用 `PARTIAL / NO-GO`。

参照仍固定在 RWMT revision `4a3be276bbf90cc597abfa5b299935ca8eeeb285`。每条判断必须有 RWMT 对应物；无对应物的做法登记为
显式偏离并说明代价。

### 18.48.0 触发事实：主菜单没有 multiplayer 按钮不是回归

「mod 加载后主界面没有 multiplayer 按钮」是**当前设计的既定结果**，不是坏掉的功能。已核实的静态事实：

| 事实 | 位置 | 状态 |
|---|---|---|
| production compile 清单只有 `Configuration.cs`、`Diagnostics/**`、`Multiplayer/**`、`MultiplayerMod.cs`、`STRINGS.cs` | `ProductionSourceBoundary.props:12-18` | 图内零 UI 源 |
| `UI/`、`Menus/`、`Patches/` 一旦进入 Compile 即 `Error` | `ProductionSourceBoundary.props:41,43,44` + `:54-55` | 按 18.47.13 排除 |
| 旧主菜单按钮是 P12 遗留，且用反射按名字取 `MainMenu.ButtonInfo` / `MakeButton` | `Patches/MainMenuScreenPatches/MainMenuPatch.cs:14,26-30,44` | 死代码，不在图内 |
| production 唯一 Harmony 安装点是 Native catalog，全部是 sim / load / lifecycle / ingress target | `Multiplayer/GameBridge/Native/Harmony/NativeHarmonyBootstrap.cs` | **没有任何 menu target** |
| session 入口只有 Debug 的 `action.session.*` | `ProductionSourceBoundary.props:20-34`、18.47.12 | Release 无入口 |
| `ISessionActivationPort` 在 Release 无任何 consumer | `MultiplayerRuntimeBootstrap.cs:40-42,148-150`（partial，Release 空实现） | seam 已就位，未接线 |
| `MultiplayerPersistentRoot.SessionActivation` 为 `internal`，同程序集可达 | `MultiplayerPersistentRoot.cs:59` | 可直接供 UI 层使用 |

结论：Release 侧不存在「按钮丢失」的 bug，存在的是**产品入口整体缺席**。要出现按钮，必须新增 production menu Harmony
target 与 production UI 层——两件都被 18.47.13 明令禁止。因此必须先重新裁决，再谈实现。

### 18.48.1 同因暴露的运行时缺陷：一次错时机的 host 会永久杀死 session 面

18.46/18.47 记录的实机阻塞 `precondition_failed: host is not accepted in the current session state` 根因已定位，且与 UI
入口是同一个设计缺口，必须在同一批裁决：

1. `ProductionSessionActivationOwner.HandleHost` 的第三步就是 `_snapshotArtifacts.Capture(...)`
   （`ProductionSessionActivationOwner.cs:157`），而 `NativeSnapshotArtifactAdapter.Capture` 走
   `SaveLoader.GetActiveSaveFilePath()` + `SaveLoader.Instance.Save(path)`（`NativeSnapshotArtifactAdapter.cs:66-71`）。
   **主菜单既没有 `SaveLoader.Instance` 也没有 active save path**，于是抛 `NullReferenceException`。
2. `HandleHost` 的 `catch (Exception)` 把它折叠成 `FailHost`（`:178-181`），`FailHost` 无条件 `SetState(Terminated)`（`:287-291`）。
3. `CreateStateHandlerTable` 只为 `Idle` 与六个活动态注册 handler，**`Terminated` 行整行为空**（`:334-349`）。查表拿不到
   handler，`DispatchHost` 直接返回 `Rejected("host is not accepted in the current session state")`（`:113-116`）。

即：**在错误时机发起一次 host，本进程的 session 面永久死亡**，随后加载存档也救不回来——这正是 18.46 现场「先 NRE、进世界后仍被
拒」的完整链条。在 Debug agent 面下它只是「重启游戏」；在 UI 面下它等价于「玩家点错一次按钮，本次游戏再也开不了房」。
把 UI 纳入产品入口，就必须同时裁决**入口前置条件**与**失败后的可恢复性**。

RWMT 对应物：`Shutdown_Quit_Patch`（`MainMenuPatches.cs:211-224`）在 `GenScene.GoToMainMenu` 与 `Root.Shutdown` 之前调
`Multiplayer.StopMultiplayer()`，session 随离开世界而清空、回到可再次 host 的状态。**RWMT 没有进程级吸收态。**

### 18.48.2 RWMT 参照基线（本节新增引用）

| RWMT 源 | 结论 | 本节对应 |
|---|---|---|
| `Source/Client/UI/MainMenuPatches.cs:37-64` | 主菜单（`ProgramState.Entry`）只放一个 Multiplayer 按钮，打开 `ServerBrowser` | 18.48.4 |
| `Source/Client/UI/MainMenuPatches.cs:66-78` | Host 选项只出现在**世界已加载**的 option list，且 `Multiplayer.session == null` | 18.48.4、18.48.5 |
| `Source/Client/UI/MainMenuPatches.cs:211-224` | 离开世界即 `StopMultiplayer()`，无吸收态 | 18.48.6 |
| `Source/Client/Windows/ServerBrowser.cs:70` | Host 是 browser 的一个 tab，内容是存档列表 | 18.48.4 |
| `Source/Client/Windows/ServerBrowser.cs:509-537` | join 只收 `address[:port]`，**没有 host id、没有 epoch** | 18.48.7 |
| `Source/Client/Windows/HostWindow.cs:579-596` | 从存档 host：UI 先驱动**原版加载**，`ExecuteWhenFinished` 之后才 `HostUtil.HostServer` | 18.48.5 |
| `Source/Client/Windows/HostWindow.cs:598-601` | 从已加载世界 host：直接 `HostUtil.HostServer` | 18.48.4 |
| `Source/Client/Networking/HostUtil.cs:20-24` | 四个 host 入口全部建立在「游戏已加载」之上 | 18.48.5 |

### 18.48.3 被重新裁决的四条条款

**裁决 A（改正 18.47.13 的「`UI/`、`Menus/`、`Patches/` 一律不动」）。**
该禁令的目的是防止 P12 的 UI callsite 回流命令图，不是禁止存在任何 UI。目的可以在**不放开旧目录**的前提下达成：新的
production UI 落在 `Multiplayer/Integration/Presentation/`，被既有 `Compile Include="Multiplayer/**/*.cs"`
（`ProductionSourceBoundary.props:15`）自动覆盖，`_RetiredCompile` 的 `UI/`、`Menus/`、`Patches/` 三条**一行都不放开**。
这与 18.47.11 处理 `Networking/` 的做法同款：把真实实现搬进已授权目录，旧目录整体保持禁编译。
代价：新增两个 menu Harmony target（18.48.9），ABI 与 catalog 基线必须重新冻结。

**裁决 B（细化 18.47.7 的「UI 永远不碰游戏的加载入口」）。**
原文在 RWMT 侧不成立：`HostWindow.HostFromSpSaveFile`（`HostWindow.cs:579-596`）确实由 UI 驱动了一次原版加载
（`Current.Game = new Game { InitData = { gameToLoad } }`），只是在加载**完成之后**才排 `HostUtil.HostServer`。正确的
区分不是「UI 碰不碰加载」，而是**碰哪一种加载**：

| 加载类型 | 判据 | UI 是否可触发 | RWMT 对应 |
|---|---|---|---|
| 未认领原生加载 | `NativeWorldLoadOperationSlot` 空槽放行 | **允许** | `LoadPatch.gameToLoad == null → return true` |
| 已认领原生加载 | 由 `WorldLoadCapability` arm | **永远禁止** | arm 与 `LoadInMainThread` 同方法相邻 |

18.47.7 的 seam 结论保持不变：UI 进入 session 面的唯一途径仍是 `ISessionActivationPort`，arm 与触发仍必须在 owner 内部
相邻，不暴露「已 arm、待触发」中间态。新增的只是一条允许项：UI 可以先经**原版路径**把世界带起来，再调 port。

**裁决 C（收缩 18.47.15 的「仍不可声称 Release UI」）。**
该条是 18.47 那一批的 gate，不是永久禁令。本节把它替换为按 gate 分级的可声称边界（18.48.12）。

**裁决 D（18.47.5 已知设计倒置的清偿时点）。**
`ClientActivationRequest` 强制 `hostSenderId != 0` 与 `sessionEpoch`（`SessionActivationContracts.cs:50-53`），双机验收
时靠人工带外对齐。**产品 UI 不可能要求玩家输入这两个值**：`hostSenderId` 是 host 端 transport 内部分配的 sender id，
`sessionEpoch` 是双端约定的整数；RWMT 的 join 只收 `address[:port]`（`ServerBrowser.cs:509-537`）。
裁决：**UI Join 的入口契约固定为 `address[:port]`，不暴露这两个字段，也不允许 UI 层代填。** 由此得到一条硬依赖——
18.47.5 登记的倒置必须在 UI Join 上线**之前**由 B 批的 hello/admission 握手清偿。这条依赖决定了本批的拆分（18.48.8）。

### 18.48.4 入口拓扑（裁决）

按 RWMT 的两处入口同构落位，不多不少：

```text
MainMenu（世界未加载）
  └─ [MULTIPLAYER] ──► MultiplayerEntryScreen
                         ├─ Join tab ：address[:port] + Connect      = ServerBrowser Direct
                         └─ Host tab ：存档列表 → 选中 → 原版加载 → host = ServerBrowser Host tab

PauseScreen（世界已加载、且 session 为 Idle）
  └─ [HOST] ──► 直接 TryBeginHost                                    = HostFromSpIngame
```

- 主菜单只挂**一个**按钮，与 RWMT 一致；所有分支在入口屏内展开，不往主菜单堆按钮。
- **主菜单的 Host tab 不直接 host。** 它只能选择存档并触发原版加载，host 激活发生在世界加载完成之后。这是路线 R
  （18.47.8「host 从已加载的世界起步」）在 UI 层的唯一正确投影，也是 18.48.1 那个 NRE 的结构性答案。
- 游戏内 Host 按钮的可见/可用条件对应 RWMT 的 `Multiplayer.session == null`（`MainMenuPatches.cs:68`）。
- 旧 `Menus/MultiplayerScreen.cs`、`UI/UnityMultiplayerScreen.cs` 的多按钮布局（Host / SteamJoin / LobbyCode / LanJoin 四个
  并列）不予继承：Steam 与 lobby 属 B 批，C 批不做半截 Steam 入口。

### 18.48.5 Host 前置条件必须是 typed 判定，不是异常

现状是 `IdleSessionStateHandler.HandleHost` 直接进 `Owner.HandleHost`（`ProductionSessionActivationOwner.cs:411-413`），
世界状态检查被隐藏在 `Capture` 的 NRE 里。裁决：

`TryBeginHost` 在进入 `HostArming` **之前**必须通过一个 typed 前置条件，判据取自 production 已有的世界生命周期权威，
不由 UI 自行判断：

1. 世界维度：`WorldLoadDispatchGate` 的 phase 必须不是 `Quarantined`（`WorldLoadDispatchGate.cs:17,41`），即当前确有一个
   已完成的原生世界；
2. 存档维度：`ISnapshotArtifactPort` 必须能**查询**到 active save artifact——新增 `bool TryDescribeActiveArtifact(out ...)`，
   把 `SaveLoader.GetActiveSaveFilePath()` 的空值判定从 `Capture` 的异常路径提到显式查询路径。

不满足时 `TryBeginHost` 返回 `Rejected`，且 **`_state` 保持 `Idle`**。本批由此引入一条新语义：
**前置条件拒绝不是会话失败，不进 `Terminated`。** 只有 `HostArming` / `HostLoading` 途中的失败才是会话失败。

RWMT 对应物：`MainMenuPatches.cs:66-78` 靠「主菜单分支根本不提供 Host 选项」表达前置条件。ONI 两层都要有——UI 层按
`ISessionActivationPort.Read()` 决定按钮可用性（体验），port 层 fail-closed（正确性）；**UI 层的判断不得成为唯一防线**。

### 18.48.6 `Terminated` 不再是进程级吸收态

三种改法中取第三种：

| 方案 | 内容 | 判定 |
|---|---|---|
| a | 给 `Terminated` 行补 Host/Join handler | 否。抹掉「本次会话已死」的信息，且无法区分 live session 崩溃 |
| b | 拆 `Failed` 与 `Terminated` 两个终态 | 否。RWMT 无对应物，且状态集从 8 涨到 9 只为表达一次重试 |
| c | 前置拒绝不改状态 + `Terminated` 经显式 `Reset` 回 `Idle`，触发者是**世界卸载** | **采纳** |

理由是 RWMT 的作用域：`Shutdown_Quit_Patch` 把 session 清空绑定在 `GoToMainMenu` / `Root.Shutdown`，不是绑定在某个「重试」
按钮。方案 c 保留了「一次会话生命周期内失败即终止」的 fail-closed 语义，只把作用域从**进程**收缩到**世界**——这才是正确的
作用域。

落点已经存在，且与 18.47 发现的其它 owner 一样是「已预留、零 caller」：

| 需要的能力 | ONI 对应 | 现状 |
|---|---|---|
| RWMT `Multiplayer.StopMultiplayer()` | `MultiplayerPersistentRoot.ResetSession()`（`:359-363`）→ `ResetSessionCore()`（`:374-381`） | 已实现 |
| 静态转发 | `MultiplayerRuntimeBootstrap.ResetSession()`（`:93-99`） | 已实现，**零 caller** |
| gate 复位 | `WorldLoadDispatchGate.ResetSession()`（`:187-193`） | 已实现，仅被 `ResetSessionCore` 调 |
| 世界卸载观测点 | 既有 catalog target `lifecycle.on-clean-up`（`NativeHarmonyTargetCatalog.cs:183`，即 `KMonoBehaviour.OnCleanUp`） | 已安装 |

`NativeLifecyclePatchAdapter.OnCleanUpPrefix`（`:82-97`）当前按 `NativeIdentity` 组件过滤，`Game` 实例不带该组件，因此需要在
既有 adapter 内补一条「被清理者是 `Game` 实例」的分支。**这不新增 Harmony target，ABI 不因此变化。**

owner 侧的 `Reset` 契约：只接受来自世界卸载的 typed 通知；复位时必须丢弃 `_bootstrap`、`_localAuthority`、`_hostArtifact`、
`_runtime`；若复位时 transport lifecycle 仍 live 则 fail-closed 抛错，不静默复用。

### 18.48.7 状态表的隐式空格是缺陷本身

`CreateStateHandlerTable` 用「未注册即拒绝」表达非法组合（`ProductionSessionActivationOwner.cs:334-349`），`Terminated` 整行
为空是它的直接产物。18.47.14 契约 1 只要求「非法请求在查表阶段被拒」，没要求每格显式声明，因此这个吸收态在离线 gate 全绿的
情况下漏了过去。

裁决：`SessionState` × `SessionAction` 的 8×4 全表必须**逐格显式声明**为 `Accept` / `Reject(reason)` / `Reset` 三者之一，
构造时校验无空格，缺格则 composition fail-closed。RWMT 对应物是 `MpConnectionState` 的 `packetHandlers[state, packetId]`
静态表——一份权威、显式填充。

### 18.48.8 Host 与 Join 同批交付（2026-08-04 定案）

初版按裁决 D 的依赖把本批拆成 C1（Host）/ C2（Join，排在 B 批之后）。**该拆分的前提在静态核对后不成立，已作废。**

前提错在：把「hello/admission 握手」当成尚待建造的东西。实际上 session 握手平面（`ClientHandshakeDriver`、
`ISessionHandshakeTransportPort`、`IHostSessionControlTransportPort`）**已经完整实现**，而且 `ClientAdmission`
本身就携带 host 下发的 `Peer` / `CanonicalGeneration` / `LeaseBinding`——它只是从未被 production 调用过，与 18.47 发现的
其它 owner 同一形态。真正的倒置只有三处「双方各自算一遍、比对相等」，加上一处「host 根本没有监听面」。

因此本批一次交付 Host 与 Join。join 侧的完整设计见独立分册：
[18.48.15 client join 握手下发身份与 host 监听面](23-client-join-and-host-listener-design.md)。结论摘要：

- **J1** 客户端对 host 的 transport 身份改为结构化保留常量，`sessionEpoch` 因从不上线而整体删除，**无需协议改动**；
- **J2** lease binding 由客户端 **采纳并钉死**（adopt-and-pin），不再本地重算后比对；
- **J3** client 的 `TrustedProposalIdentity` 由 admission 派生，`CreateClientIdentityPlaceholder` 删除；
- **H1/H2** host 侧补 composite lifecycle（loopback + Riptide LAN 共存，对应 RWMT `netManagers` 列表），
  并把 host transport 的 `SessionEpoch` 统一到 canonical generation。

`ClientActivationRequest` 由此收缩为 `{HostAddress, Port}`，18.47.5 登记的已知设计倒置在本批清偿注销。
**替代方案「在 Join 表单里暴露 hostSenderId / sessionEpoch 高级字段」仍然否决**：它会把该倒置固化进产品 UI。
该分册追加的契约 24-31 视为 18.48.11 的一部分。

### 18.48.9 目标 class graph

```text
Multiplayer/Integration/Presentation/
  MultiplayerEntryInstaller     唯一 UI 安装点：注册两个 menu target 的 Harmony 安装
  MainMenuEntryPoint            MainMenu.OnPrefabInit postfix 的 typed 承载者
  PauseMenuEntryPoint           PauseScreen.ConfigureButtonInfos postfix 的 typed 承载者
  MultiplayerEntryScreen        Join / Host 两个 tab + 状态横幅（基于 mp_screen.prefab）
  HostFromSaveFlow              选存档 → 原版加载 → 加载完成回调 → TryBeginHost
  SessionEntryPresenter         只读 ISessionActivationPort.Read() + RuntimeStatusPort，决定可用性与文案
  PresentationAssets            bundle 装载与父节点解析（由 ModAssets.cs 迁入）
  Lib/**                        UI 框架（FScreen/FButton/FInputField/TMPConverter…，由 UI/lib 迁入）
```

`Lib/**` 的迁移清单、裁剪判据与 prefab 节点处置见 [18.48.16](24-presentation-system-design.md)。

依赖方向硬约束（与 18.47.12 对 `DebugTools/**` 的禁令同款，由 Headless 契约断言）：`Presentation/**` 只允许依赖
`ISessionActivationPort`、`RuntimeStatusPort`、`STRINGS` 与 BCL/Unity；**不得出现** `WorldLoadCapability`、
`TrustedProposalIdentity`、`HostAuthoritySeed`、`ClientSessionStart`、`SnapshotArtifact`、`Riptide*Configuration`
任一类型名。这保证 UI 与 Debug 走完全同一条码路，UI 不是第二条 session 实现。

port 获取方式：`MultiplayerRuntimeBootstrap` 增加 `public static bool TryReadSessionActivation(out ISessionActivationPort)`，
与既有 `TryReadRuntimeStatus`（`:44-52`）同形。**不新增第二个 partial 钩子**，Debug 侧继续用
`InstallOptionalRuntimeDiagnostics`（`:148-150`）。

字符串：复用图内 `STRINGS.cs:279-286` 的 `UI.MAINMENU.MULTIPLAYER.LABEL`。**不引入 `STRINGS.MultiplayerScreen.cs`**——
它第 2 行 `using Steamworks;` 会把 Steam 依赖拉回 production 图。

### 18.48.10 Harmony catalog 与 ABI 代价

新增两个 **infrastructure** target（与 `game.update` 同类，不进 sync ingress registry，
参照 `NativeHarmonyTargetCatalog.Abi.cs:12-14`）：

| target id | 精确签名 | 用途 |
|---|---|---|
| `menu.main-prefab-init` | `MainMenu.OnPrefabInit`（instance, void, 无参） | 主菜单按钮 |
| `menu.pause-configure-buttons` | `PauseScreen.ConfigureButtonInfos`（签名以实机 Native 为准，注册时按 `ResolveExact` 校验） | 暂停菜单 Host |

必须在本批一次性重新冻结的基线，不允许「顺手改数字」：

- `NativeGameAbiManifest.Targets.Count` 116 → **118**，同步更新 `GenerationOperationalOwnerRuntimeTests.Abi.cs:64-65` 的常量与
  `ExpectedManifestFingerprint`（`:12`）；
- patchability：116 inspected → **118 inspected / 0 unpatchable**；
- 实机 catalog audit 的 installed target 记账 8 → **10**。

`MainMenu.MakeButton` 与嵌套的 `MainMenu.ButtonInfo` 经 publicised assembly（`Directory.Build.props:74-84`）**直接引用**；
**禁止**沿用 P12 的 `GetNestedType` / `GetMethod` 按名字反射（`MainMenuPatch.cs:26-30`）——按名字反射与 `ResolveExact` 的精确
签名纪律冲突，且 Native 变动时不会 fail-closed。

### 18.48.11 Headless 契约（接 18.47.14 的 1-11 与 18.47.16 的 12-15）

16. **Presentation 类型禁令**：`Multiplayer/Integration/Presentation/**` 不出现 18.48.9 列出的六个 session 内部类型名。
17. **前置条件契约**：世界未加载时 `TryBeginHost` 返回 `Rejected`，状态仍为 `Idle`，且 `ISnapshotArtifactPort.Capture` 未被调用。
18. **复位契约**：只有世界卸载通知能把 `Terminated` 复位为 `Idle`；复位时 transport 仍 live 则 fail-closed；复位后
    `_bootstrap`/`_localAuthority`/`_hostArtifact`/`_runtime` 均为空。
19. **状态表完备性**：8×4 全表逐格显式声明为 `Accept` / `Reject(reason)` / `Reset` 三者之一（**不是「非空」**——全填一个通用
    reject handler 也能过非空校验却丢掉 `Reset` 类），构造时校验无空格，缺格 fail-closed。
    **该契约必须由运行时断言验证**：构造 owner、对 8×4 每一格发真实请求、验证返回码与状态迁移。
    现有 `SessionActivationOwnerContractTests.cs` 有 15 处 `Require(source, ...)` 源码字符串匹配，并且钉住的正是缺陷形状
    （`"return handler == null"` 的隐式空格分派、用 `Count(source, "AddTerminate(handlers")` 冒充格子数、连拒绝文案都钉死），
    **这正是 111/111 全绿却漏掉吸收态的原因**。本批必须把这些静态匹配替换为运行时断言，不得为迁就旧断言而保留缺陷形状。
    对应 `CONTEXT.md` 对「执行证据」与「源码搜索结果、静态计数」的区分。
20. **UI 只读契约**：`SessionEntryPresenter` 对 port 只调用 `Read()`；按钮 disabled 的理由与 port 的 reject 理由同源。
21. **入口存在性**：Release 程序集含两个 menu target 的安装点；catalog target count == 118 且 fingerprint 匹配新常量。
22. **未认领加载契约**：`HostFromSaveFlow` 触发的原版加载在 `NativeWorldLoadOperationSlot` 上表现为空槽放行；加载完成前
    `TryBeginHost` 被 17 拒绝。
23. **Join 入口契约**：`Presentation/**` 构造 `ClientActivationRequest` 时只提供 `hostAddress` / `port`；该类型不得再暴露
    `HostSenderId` / `SessionEpoch`（由 18.48.15 的契约 30 交叉断言）。

24-31. 见 [18.48.15](23-client-join-and-host-listener-design.md)：握手接线、host carrier 结构化、adopt-and-pin、身份来源、
    composite host、host epoch、入参对等、握手超时。

回归门槛（须全绿方可冻结候选）：Production/Headless 的 Debug 与 Release 编译 0 error；Headless 全套 ≥ 111 passed + 本节新增
契约且 exit 0；Python 297 tests + integration 35 tests exit 0；generation operational 11/11；Steam Native ABI **118/118**；
patchability **118 inspected / 0 unpatchable**；actual ONI catalog audit 通过且 active Harmony catalog 为 **10** 个 installed target。

### 18.48.12 完成 gate 与可声称边界（替代 18.47.15 的 Release UI 条）

**本批完成后可以声称**：主菜单出现 `MULTIPLAYER` 入口；从暂停菜单、或从主菜单选存档，可经 UI 到达 `HostLive`；
Join 只填 `address[:port]` 即可到达 `ClientLive`；双机 LAN 全程走 UI 验收；在错误时机点 Host 只被拒绝且状态保持 `Idle`；
任何一次失败都不会永久锁死入口，回主菜单后可再次 host 或 join。

**本批完成后仍不可声称**：Steam、reconnect、完整存档、Workshop。

### 18.48.13 本批显式不做的事

`Networking/Transport/Steamworks/**`、`Networking/Packets/**`、旧 `UI/`、`Menus/`、`Patches/` 一律不动，也不迁移、不参考其
反射写法；不做 LAN 服务发现（RWMT `LanListener` 的对应物留待后续）；不做 lobby / 密码 / 玩家列表 / 聊天；不 commit、不 push、
不上传 Workshop。

### 18.48.14 待确认取舍

1. ~~C1 / C2 拆分是否接受~~ **已定案（2026-08-04）：Host 与 Join 同批交付，见 18.48.8 与
   [18.48.15](23-client-join-and-host-listener-design.md)。**
2. ~~主菜单 Host tab 是否本批必须~~ **已定案（2026-08-04）：必须有。** 产品面向所有玩家，要求玩家先自己读档再开房等于把
   内部流程当产品流程。由此推出的更强约束（入口、进行中反馈、失败原因、可重试缺一不可）与 UI 系统形状见
   [18.48.16](24-presentation-system-design.md)。
3. **`PauseScreen.ConfigureButtonInfos` 的精确签名**须以实机 Native assembly 为准登记；若该方法在 Native 上不可精确解析，需改选同
   语义的 exact ingress，ABI 代价重新核算。
4. **握手超时的具体时长**（18.48.15.7）未定；需要一个既能容忍 LAN 抖动、又不会让 UI 长时间无反馈的值。

### 18.48.15 client join 握手下发身份与 host 监听面

该改造的完整设计见独立分册：
[18.48.15 client join 握手下发身份与 host 监听面（设计，2026-08-04）](23-client-join-and-host-listener-design.md)。

### 18.48.16 Presentation UI 系统

UI 系统的完整设计见独立分册：
[18.48.16 Presentation UI 系统的冻结设计（2026-08-04）](24-presentation-system-design.md)。结论摘要：mod 里已有完整的
UI 框架（`UI/lib`，约 6,300 行）、bundle 与 `mp_screen.prefab`，且资产已随候选部署，只是与 P12 callsite 一起被关在禁编译的
`UI/` 下；本批**迁移**它们进 `Presentation/Lib/`（旧目录仍不放开），按 prefab 实际组件裁剪，未交付的节点隐藏而非置灰，
并交付 `SessionState` 全 8 态的可见反馈。该分册追加的契约 32-39 视为 18.48.11 的一部分。
