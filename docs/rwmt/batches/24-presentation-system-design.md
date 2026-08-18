# 18.48.16 Presentation UI 系统的冻结设计（2026-08-04）

> ONI Together RWMT 类设计 · 拆分自 `RWMT_CLASS_DESIGN.md`（2026-08-03）。返回索引：[RWMT_CLASS_DESIGN.md](../../RWMT_CLASS_DESIGN.md)
> 上一册：[18.48.15 client join 握手下发身份与 host 监听面（设计，2026-08-04）](23-client-join-and-host-listener-design.md)
>
> 2026-08-13 状态更新：本文记录的 prefab 迁移方案已停用。当前产品界面由 `MultiplayerLobbyDialog` 直接使用 ONI/PLib 控件构建；旧屏幕、加载器和三平台 UI bundle 已从源码与发布链删除。下文保留为历史设计记录。

本册是 18.48 的子设计，冻结 Presentation 层的 UI 系统形状。本册与 18.48 同属**未实现**状态。

## 18.48.16.0 取舍 2 定案：主菜单 Host tab 必须有

18.48.14 第 2 条问「主菜单 Host tab 是否本批必须」。**定案：必须有。** 依据是产品目标——本 mod 面向所有玩家，
不是给能读日志、会用 Debug agent 的开发者用的。要求玩家「先自己读档再开房」等于把一个内部流程当成产品流程。
RWMT 同样两处都有：`ServerBrowser` 的 Host tab（选存档）与 in-game 选项（`MainMenuPatches.cs:66-78`）。

由此推论一条更强的约束，本册据此展开：**本批交付的不是「两个能触发 port 的按钮」，而是一个玩家可用的 UI 系统**——
入口、进行中反馈、失败原因、可重试，缺一不可。RWMT 的对应物是 `ConnectingWindow` / `DisconnectedWindow` /
`GamePasswordWindow` 这一组，而不只是 `ServerBrowser` 一个屏。

## 18.48.16.1 既有 UI 资产盘点（全部在禁编译目录下）

18.48.0 只核对了「production 图内没有 UI」。进一步核对发现：**mod 里已经有一套完整的 UI 基础设施，而且资产已随候选部署**，
只是和 P12 callsite 一起被关在 `UI/` 里。

| 资产 | 位置 | 状态 |
|---|---|---|
| UI 框架（`FScreen : KScreen`、`FButton`、`FInputField`、`FToggle`、`FDialog`、`FSlider` 等） | `UI/lib/**`，36 个文件约 6,300 行 | 完整，禁编译 |
| bundle 加载与平台分发 | `UI/lib/AssetUtils.cs:168-200` | 完整，禁编译 |
| bundle 内 Text → TMP 转换 | `UI/lib/TMPConversion/TMPConverter.cs` | 完整，禁编译 |
| 主界面 prefab（`mp_screen.prefab`）及其节点树 | bundle `oni_mp_ui_assets` | **已存在** |
| 密码与 lobby 状态 dialogue prefab | 同上 | 已存在 |
| 平台专用 bundle 实体 | `ModAssets/assets/{windows,mac,linux}/oni_mp_ui_assets` | **随候选部署** |
| bundle 装载入口 | `ModAssets.cs:20-33` | 存在，但**不在 production compile 清单里**（根目录文件，既没被 Include 也没被 `_RetiredCompile` 命中） |
| 父节点解析（frontend / game 两个场景） | `ModAssets.cs:17` | 已解决两场景差异 |
| Unity UI Extensions 第三方许可 | `THIRD_PARTY_NOTICES.md:37+` | 已登记（BSD） |

`mp_screen.prefab` 的节点树可从 `UI/UnityMultiplayerScreen.cs:29-36` 反推，已经就是本批要的形状：

```text
mp_screen
 ├─ TopBar/CloseButton
 ├─ MainMenu/HostGameButton
 ├─ MainMenu/LanJoin/JoinLANButton
 ├─ MainMenu/SteamJoin/{JoinViaSteam, OpenLobbyListButton}
 ├─ MainMenu/LobbyCodeJoin/JoinWithCodeButton
 ├─ HostMenu/{Buttons/StartHosting, AdditionalSettings}
 └─ LobbyList/SearchBar/RefreshButton
```

**结论：本批不需要「设计一套 UI」，需要把已有的 UI 系统迁进 production 图并接线。** 这与 18.47.11 对
`Networking/Transport/Riptide/**` 的处理是同一件事的第二次发生。

## 18.48.16.2 裁决 U1：迁移，不放开旧目录，也不手搓 GameObject

三条路：

| 方案 | 内容 | 判定 |
|---|---|---|
| a | 放开 `_RetiredCompile` 里的 `UI/` 或其子目录 | **否**。P12 callsite（`UI/UI_Patches.cs`、`UI/UnityMultiplayerScreen.cs`）会随之回流，18.48.3 裁决 A 的前提失效 |
| b | 按 `Menus/MultiplayerScreen.cs` 的写法用代码手搓 GameObject | **否**。那条路是 P12 的半成品（克隆 `Button_NewGame`、手排 `VerticalLayoutGroup`），与「合适的 UI 系统」相悖，且放弃已做好的 prefab |
| c | 把 `UI/lib/**` 与 `ModAssets.cs` **迁入** `Multiplayer/Integration/Presentation/`，`UI/` 整体保持禁编译 | **采纳** |

迁移落点与命名空间（与 18.47.11 同款：移动文件，不放开边界）：

| 源 | 目标 | 命名空间 |
|---|---|---|
| `UI/lib/AssetUtils.cs`、`UIUtils.cs` | `Multiplayer/Integration/Presentation/Lib/` | `ONI_Together.Multiplayer.Integration.Presentation.Lib` |
| `UI/lib/TMPConversion/**` | `Multiplayer/Integration/Presentation/Lib/Tmp/` | 同上 `.Tmp` |
| `UI/lib/FUI/**`（按 18.48.16.3 裁剪） | `Multiplayer/Integration/Presentation/Lib/Fui/` | 同上 `.Fui` |
| `ModAssets.cs` | `Multiplayer/Integration/Presentation/PresentationAssets.cs` | `ONI_Together.Multiplayer.Integration.Presentation` |

全局命名空间 `UI.lib.UIcmp` 一并并入上述命名空间——production 图内不保留无前缀的顶层 `UI` 命名空间。

## 18.48.16.3 裁剪清单：只迁 prefab 实际需要的组件

`UI/lib` 的 36 个文件不是都要。按 `mp_screen` / `mp_password_dialogue` / `mp_lobby_state_dialogue` 三个 prefab 的实际组件需求裁剪：

- **必迁**：`AssetUtils`、`UIUtils`、`TMPConverter` + `TMPSettings` + `TMPImportFix`、`FDialog`（含 `FScreen`）、
  `FButton`、`FInputField`（Join 地址输入）、`Helper`。
- `TMPConverter` 删除 prefab 中的 legacy `Text` 后，必须在 prefab 实例化前遍历全部
  `TMP_InputField`，把 `textComponent` 和 `placeholder` 绑定到
  `textViewport/Text` 与 `textViewport/Placeholder` 下由转换器创建的 `LocText`；
  `FInputField` 也必须拒绝未转换的普通 TMP 文本，并接入 Klei 的输入处理栈，否则
  值和占位文字会同时显示，字段也无法编辑。
- `HostMenu/LobbySize` 当前没有对应的 Host runtime 参数，因此本批隐藏它，不把无效
  的 lobby size 设置展示成可用功能。
- **按 prefab 实测补迁**：`FToggle` / `FToggleButton` / `FExpandToggle`（`HostMenu/AdditionalSettings` 若使用）、
  `PasswordInputToggle` / `PasswordInputVisibilityToggle`（密码 dialogue，本批不接线但组件随 prefab 存在则必须能实例化）。
- **不迁**：`FColorPickerArray`、`FSlider`、`FCycle`、`FInputField2`、`ModMenuButton`、
  `Unity_UI_Extensions/**`（`ReorderableList` 等）——除非迁移时证明 prefab 上确有该组件引用。

**裁剪判据必须是「prefab 上是否真的挂了这个组件」，不是「看着可能有用」。** 迁移时以实机加载 prefab 后遍历组件类型为准；
缺组件会在 `KInstantiateUI` 时静默变成断链的 UI，因此这条要由启动期断言兜底（契约 35）。

## 18.48.16.4 裁决 U2：prefab 上未交付的节点一律隐藏，不是 disabled

`UnityMultiplayerScreen.Init()` 现在把七个按钮逐个 `SetInteractable(false)`（`:29-36`）。**产品里不能出现一排点不动的灰按钮。**

| 节点 | 本批处置 |
|---|---|
| `MainMenu/HostGameButton` | **接线** → Host tab |
| `MainMenu/LanJoin/JoinLANButton` | **接线** → Join tab（`address[:port]` 直连；LAN 自动发现不在本批，按钮文案按「直连」表述） |
| `HostMenu/Buttons/StartHosting` | **接线** → `TryBeginHost` |
| `TopBar/CloseButton` | **接线** |
| `MainMenu/SteamJoin/**`、`MainMenu/LobbyCodeJoin/**`、`LobbyList/**`、`HostMenu/AdditionalSettings` | **隐藏**（`SetActive(false)`），B 批交付时再打开 |

RWMT 依据：选项在不适用时**不出现**在 option list 里（`MainMenuPatches.cs:68,74,80`），而不是画出来再禁用。

## 18.48.16.5 裁决 U3：屏幕拓扑与生命周期

```text
MainMenu.OnPrefabInit ──► MultiplayerEntryScreen.Open()      （frontend 场景）
PauseScreen.ConfigureButtonInfos ──► MultiplayerEntryScreen.Open()  （game 场景）

MultiplayerEntryScreen : FScreen
 ├─ HostTab      存档列表 + StartHosting
 ├─ JoinTab      address[:port] + Connect
 └─ StatusBanner 由 SessionEntryPresenter 驱动
```

- 父节点解析沿用 `ModAssets.ParentScreen` 的既有判定（`:17`）：frontend 用 `FrontEndManager.Instance`，
  game 场景用 `PauseScreen.Instance.transform.parent`，兜底 `GameScreenManager.ScreenSpaceOverlay`。**这段逻辑照迁，不重写。**
- 场景切换时销毁并重建（`UnityMultiplayerScreen.OnSceneChanged` 的既有做法照迁）：屏幕实例不跨场景存活。
- bundle 只装载一次，落点为 `PresentationAssets`，由 `MultiplayerMod.OnLoad` 调用；装载失败必须 fail-closed 到
  「入口按钮不出现 + 一条 production 日志」，**不得**让主菜单出现一个点了报错的按钮。

## 18.48.16.6 裁决 U4：UI 无状态，全部文案由 port 派生

`SessionEntryPresenter` 每帧（或每次 `Show`）只做一件事：读 `ISessionActivationPort.Read()`，把
`(SessionState, Detail)` 映射成可见状态。**UI 不缓存 session 状态、不自行判断能否 host、不自行计时。**

| `SessionState` | 入口按钮 | 横幅 |
|---|---|---|
| `Idle` | Host/Join 可用（Host 另受 18.48.5 前置条件约束） | 空 |
| `HostArming` / `HostLoading` | 全部禁用 | `Starting host session...` |
| `ClientJoining` | 全部禁用 | `Connecting...` = RWMT `ConnectingWindow` |
| `ClientLoading` | 全部禁用 | `Receiving world data...` |
| `HostLive` / `ClientLive` | Host/Join 隐藏，显示 `Leave` | `Connected` |
| `Terminated` | Host/Join 禁用 | 原样显示 port 返回的英文失败原因 = RWMT `DisconnectedWindow` |

`Terminated` 的横幅文案直接来自 `SessionActivationStatus.Detail`——这也是 18.48.5「UI 层判断不得成为唯一防线」的
另一面：port 拒绝的理由就是玩家看到的理由，两者不允许各写一套。

**本批必须交付上表全部六行。** 只做 `Idle` 与 `*Live` 两行不构成产品 UI。

## 18.48.16.7 裁决 U5：存档列表经 typed port，UI 不碰 `SaveLoader`

Host tab 需要列出可开房的存档。Presentation 层**不得**直接调用 `SaveLoader`（那会违反 18.48.9 的依赖禁令）。
新增只读 port，由 `NativeSnapshotArtifactAdapter` 实现——它已经持有存档根解析逻辑
（`GetCloudSavesDefault()` / `GetCloudSavePrefix()` / `GetSavePrefixAndCreateFolder()`，`:19-21`）：

```text
ISaveArtifactCatalogPort
  IReadOnlyList<SaveArtifactSummary> ListHostableArtifacts()   // 名称、周期、时间、DLC 标记
  bool TryResolve(string artifactId, out SaveArtifactIdentity)
```

选中存档后的流程按 18.48.3 裁决 B 与 RWMT `HostFromSpSaveFile`（`HostWindow.cs:579-596`）：
**UI 触发原版加载 → 加载完成回调 → 才 `TryBeginHost`**。UI 不 arm、不碰已认领加载。

## 18.48.16.8 本地化

新增文案落 `STRINGS.cs`（图内，已含 `UI.MAINMENU.MULTIPLAYER.LABEL`，`:279-286`），命名空间沿用现有层级。
**不引入 `STRINGS.MultiplayerScreen.cs`**（`using Steamworks;` 会把 Steam 依赖拉回图内，18.48.9 已裁）。
`ModAssets/translations/*.po` 的既有机制不变；本批新增 key 需补进 po 模板，缺翻译时回落英文，不得显示 key 本身。

## 18.48.16.9 Release 打包与审计

- bundle 与 `assets/{platform}/` 必须随 Release 候选部署——这条已经成立（候选内含 assets/translations），
  本批只需在 release audit 里**显式断言**其存在，避免以后被当成 Debug 资产裁掉。
- `scripts/release_forbidden_markers.txt` 不需要新增条目；需确认迁移后的类型名不含 `DebugTools`/`AgentControl` 等既有标记子串。
- Release 程序集必须出现 `Multiplayer.Integration.Presentation` 与 `...Presentation.Lib` 类型（接 18.48.11 契约 21）。

## 18.48.16.10 本册新增的契约（接 18.48.15 的 24-31）

32. **UI 目录边界**：`_RetiredCompile` 的 `UI/`、`Menus/`、`Patches/` 三条仍不放开；迁移后 `UI/lib/**` 在 production 图内
    没有任何引用者。
33. **依赖禁令扩展**：`Presentation/**`（含 `Lib/**`）不出现 18.48.9 列出的六个 session 内部类型名，且不直接引用
    `SaveLoader`、`SaveGame`、`Game` 的存档 API。
34. **bundle 装载 fail-closed**：bundle 缺失或 prefab 解析失败时，主菜单与暂停菜单不出现入口按钮，且写一条 production 日志；
    不抛异常到 `MainMenu.OnPrefabInit` 的调用栈。
35. **prefab 组件闭包**：启动期断言三个 prefab 上引用到的自定义组件类型全部存在于迁移后的 `Lib`；缺一即 fail-closed。
36. **未交付节点隐藏**：`SteamJoin`、`LobbyCodeJoin`、`LobbyList`、`AdditionalSettings` 在本批为 `SetActive(false)`，
    图中不存在指向它们的接线。
37. **状态映射完备**：`SessionState` 的全部 8 个取值在 presenter 中都有显式映射；新增状态未映射即编译期或启动期 fail-closed。
38. **文案同源**：`Terminated` 横幅文案等于 `SessionActivationStatus.Detail`；presenter 不自造失败原因。
39. **存档列表来源**：Host tab 的列表只来自 `ISaveArtifactCatalogPort`；`Presentation/**` 内无存档路径拼接。

## 18.48.16.11 本册显式不做的事

Steam 入口与 lobby 列表、lobby code、密码保护（prefab 与组件迁移但不接线）、LAN 自动发现、聊天、玩家列表、
光标同步与 network indicator（`Assets/bundles/*` 的另两个 bundle 保持现状）、UI 主题与美术调整。
`Menus/**` 的 P12 屏幕（`ChatScreen`、`NetworkIndicatorsScreen`、`MultiplayerOverlay` 等）不迁移、不参考。
