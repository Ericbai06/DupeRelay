# ONI MCP 验证记录

验证日期：2026-09-30 至 2026-10-01，America/Los_Angeles。原始运行文件使用 UTC 时间，因此测试名称 `20261001` 也用于当地 9 月 30 日晚间创建的殖民地。

当前已验证通信、构建以及真实游戏中新建/存读档、挖掘、正常建造、建筑和复制人配置的代表流程。覆盖范围按 [coverage.md](coverage.md) 逐项记录；本记录只将有实际结果的步骤列为通过。各类网络、生产链、DLC 和其他复杂流程继续验收。

## 自动检查

| 检查 | 结果 | 证据及范围 |
| --- | --- | --- |
| TypeScript 类型检查、客户端与 stdio MCP 测试 | 45 / 45 通过 | 最新 `work/final-verification.log`：HTTP 认证、请求/会话匹配、响应边界、超时不重试、配置重读、截图、CLI、安装器、官方 SDK 真实 stdio 会话，以及错误结果状态保留、允许字段过滤和超时结果查询。HTTP 游戏端使用测试替身。 |
| C# 请求队列与生产 HTTP 服务测试 | 31 / 31 通过 | 同一 `work/final-verification.log`：19 项请求队列检查加 12 项生产 `BridgeServer` 的真实 loopback HTTP 检查，覆盖认证/Origin、协议、去重、超时、世界代次、请求大小、凭据权限和清理。生产 `BridgeServer` / `RequestLedger` / `BridgeException` 直接参与测试，`BridgeRuntime` 元数据和错误封装由最小 stub 替代。 |
| C# Mod 构建与打包 | 0 错误，2 个已知警告 | `work/final-verification.log` 与加入星图发现后的 `work/build-delivery-final.log`。两个 `MSB3277` 警告分别为 `System.IO.Compression` 与 `System.Net.Http` 的 .NET Standard/游戏引用版本冲突。最终产物为 MCP 服务与 `dist/mod`，不含游戏程序集。 |

这些检查覆盖协议与执行约定。游戏交互是否生效，单独以如下实机结果判定。

最终交付版本的真实游戏只读 MCP 全链路检查为 **9 / 9 通过**：`work/live-smoke/final/summary.json` 返回 `complete_pass`。官方 MCP Client 经 stdio 服务、本机 HTTP 和 Unity 主线程，完成现代 `2026-07-28` 协议握手、三个工具发现、能力/状态/UI/殖民地/研究读取及原生 PNG 图片返回，最后确认会话与世界代次稳定。最终世界代次为 1；`work/live-smoke/final/screenshot.png` 为 1200 × 800 PNG，执行者另完成视觉检查。早期 `work/live-smoke/pre-build-fix/summary.json` 保留作候选版本对照。

交付 DLL 的 SHA-256 为 `68bf539dc36d8acb95332bbf6708c1c6e3cf72f25c992eb2437b47da20f4d673`。本地产物与执行者核验的远程安装副本一致，最终 MCP 检查和新增星图发现检查使用该版本。

## 实机环境

- 本地 Mac：简体中文界面；菜单截图和控件快照中游戏构建号为 `U59-744825-S`。
- Mac Mini：英文界面，同一游戏构建号；本轮新建 Spaced Out! 测试世界 `expansion1::worlds/TerraMoonlet`，选择本地保存。
- 测试殖民地名称为 `ONI MCP Live Test 20261001`。重新部署与加载分别产生新会话，具体身份保存在每份证据中。运行时返回 `OSXPlayer`、Unity `6000.3.5f2`。会话身份需在重启后重新读取。
- 前期菜单/新建流程的环境仍有多人联机 Mod；随后已切换为仅启用 ONI MCP 的纯净 Mod 配置，重新加载测试存档并完成后续游戏验证。两个阶段分别保留证据，纯净环境入口见 `work/live/mm-isolated-menu.json`，加载结果见 `work/live/mm-reloaded-status.json` 和 `work/live/mm-reloaded-overview.json`。

## 已保存的实机证据

| 步骤 | 实际观察 | 证据 |
| --- | --- | --- |
| 中文主菜单读取与截图 | 读取中文按钮、控件路径和屏幕坐标；游戏截图生成 | `work/live/menu.json`、`work/live/menu.png` |
| 英文主菜单读取 | 返回英文菜单及可操作控件 | `work/live/mm-menu.json`、`work/live/mm-menu2.json` |
| 新建流程的原生多选控件 | `MultiToggle` 的 `Classic` / `Spaced Out!` / `The Lab` 被识别为可点击；后续进入世界目的地页面 | `work/live/mm-category.json`、`work/live/mm-destination.json` |
| 保存位置选择 | 目的地页面显示 `local`，新测试世界使用本地保存 | `work/live/mm-save-location.json` |
| 世界生成 | 原生世界生成页面出现，随后 `state.overview` 返回 TerraMoonlet；初始复制人选择阶段尚无已落地复制人 | `work/live/mm-worldgen.json`、`work/live/continued-overview.json`、`work/live/continued-ui.json` |
| 测试殖民地命名 | `KInputTextField` 经原生输入路径接受测试名称，结果读回相同值 | `work/live/mm-colony-name.json` |
| 进入殖民地并读取状态 | 活动世界 0、3 名复制人、周期 0、模拟时间 50.1 秒；网格与世界尺寸、镜头和研究状态可读取 | `work/live/mm-initial-overview.json` |
| 暂停读回 | `game.pause` 返回 `paused: true`、`requestedPaused: true`、`requestSatisfied: true`；暂停状态可读取殖民地 | `work/live/mm-initial-pause.json`、`work/live/mm-initial-overview.json` |
| 复制人对象读取 | 返回 Stinky、Mi-Ma、Rowan 三名复制人及本会话对象引用、格子、元素和优先级 | `work/live/mm-duplications.json` |
| 挖掘命令标记 | `(65,134)` 的 `cell: 98689` 下达挖掘后，独立格子读取返回 `digOrdered: true` 和 `DigPlacer` 对象 | `work/live/mm-dig-order.json`、`work/live/mm-dig-readback.json` |
| 取消挖掘命令 | 取消后的首次立即读取仍见标记；后续读取返回 `digOrdered: false`，格子对象列表为空，证实命令已取消 | `work/live/mm-cancel-order.json`、`work/live/mm-cancel-readback.json`、`work/live/mm-cancel-delayed-readback.json` |
| 暂停时修改速度 | 设置 3 倍档位后，独立概览仍为暂停且 `speed: 3`；随后恢复档位 1 | `work/live/mm-speed3.json`、`work/live/mm-speed3-readback.json`、`work/live/mm-speed1.json` |
| 研究目标选择 | 设置 `FarmingTech` 后，独立研究读取返回相同活动项目和队列；进度仍为 0 | `work/live/mm-research-set.json`、`work/live/mm-research-readback.json` |
| 建造目录与材料条件 | 梯子定义、尺寸、朝向和研究状态可读取；初始材料尚未发现时返回 `menu_Materials`，`canOrder: false` | `work/live/mm-ladders.json` |
| 原生快捷动作打开管理界面 | 关闭阻挡输入的暂停菜单后，`ManageVitals` 按下/松开事件进入原生输入队列，后续快照出现 `VITALS` 页面和 25 个相关元素 | `work/live/mm-vitals-input-open.json`、`work/live/mm-vitals-open-readback.json` |
| 保存测试殖民地 | 使用游戏正常保存与同名覆盖确认后，执行者确认 Mac Mini 的 `save_files/ONI MCP Live Test 20261001/ONI MCP Live Test 20261001.sav` 已存在 | `work/live/mm-save-dialog.json`、`work/live/mm-save-return-menu.json`；文件存在检查为本轮执行输出 |
| 被遮挡控件拒绝交互 | 指向被前景界面遮挡的控件时返回 `element_occluded`，测试记录为通过 | `work/live/mm-modal-block-check.json` |
| 重启后加载测试存档 | 主菜单 Resume 明确指向测试殖民地；加载后 `gameLoaded: true`，3 名复制人、TerraMoonlet 和 `FarmingTech` 队列保持，模拟时间 124.898857 秒 | `work/live/mm-resume-save.json`、`work/live/mm-reloaded-status.json`、`work/live/mm-reloaded-overview.json` |
| 复制人实际完成挖掘 | 对 `(65,134)`、`(65,135)` 下单并恢复正常模拟，124.898857 → 132.816513 秒后两格均为 `solid: false`、`digOrdered: false`；出现砂岩掉落，建造目录发现 1840 kg 砂岩，梯子变为可下单 | `work/live/mm-dig-completion.json` |
| 地图优先级 | 对储存箱施工对象所在格子设优先级 8，独立对象读取返回 `priority.value: 8`；此时仍为 `StorageLockerUnderConstruction` | `work/live/mm-storage-completion.json` |
| 建筑设置与还原 | 口粮箱容量 150 → 100、仅清扫 false → true 均由独立 `building.inspect` 读回；禁用请求返回正常切换任务已排队且 `completed: false`，恢复启用后取消该任务。最后回到容量 150、仅清扫 false、已启用且无待切换任务 | `work/live/mm-ration-controls.json`、`work/live/mm-ration-configure.json` |
| 更新版本建造下单 | 在 `(65,135)` 下达砂岩梯子，返回 `construction_queued`、`LadderUnderConstruction`、`orientation: Neutral`、材料 `SandStone`、优先级 7；当前材料可用 | `work/live/mm-final-ladder-order.json` |
| 复制人管理目录读取 | 更新版本在运行时发现 `dupe.*`；读取 Stinky 的 16 类工作优先级、1 份日程及 4 类时间块、38 项技能的首 10 项、8 项已显示消耗品 | `work/live/mm-final-capabilities.json`、`work/live/mm-dupe-methods.json` |
| 梯子与储存箱实际完工 | 恢复正常模拟，140.8849 → 170.8413 秒后返回 `Ladder` 和 `StorageLocker`，两者 `constructionOrdered: false`；完成建筑材料分别为 100 kg 和 400 kg 砂岩 | `work/live/mm-build-completion-final.json` |
| 复制人配置及还原 | 挖掘优先级 3 → 4 → 3、营养棒许可 true → false → true 均返回匹配读回；复制默认日程、重命名、分配并独立读取，随后恢复默认日程并删除测试副本 | `work/live/mm-dupe-settings.json` |
| 原生技能条件 | 当前无技能点时购买技能返回 `NeedsSkillPoints` 对应的拒绝结果；未授予技能或绕过条件 | `work/live/mm-dupe-settings.json` 的 `skillGuard` |
| 失效对象与世界前置条件 | 已完工后使用旧蓝图引用返回 `stale_reference`；故意提供错误世界代次返回 `WORLD_CHANGED`，`outcomeMayHaveChanged: false` | `work/live/mm-guards.json` |
| 未解锁建造拒绝 | 研究未完成的建筑返回 `BUILD_UNAVAILABLE`，原因包含 `research_required` 与 `menu_Tech` | `work/live/mm-guards.json` |
| 工具提示与 UI 悬停 | Dig 控件返回原生 tooltip 文字和 `pointerActions`；合成 hover enter 命中 2 个处理器并返回提示文字，exit 退出 2 个对象 | `work/live/mm-tooltip-hover.json` |
| 复制人综合观察 | `dupe.inspect` 完整返回 12 个顶层字段，包括生理值、属性、特质、当前工作、个人优先级、日程、技能和消耗品；原生无格式器字段保留数值并返回 `displayValue: null` | `work/live/mm-delivery-checks.json` 的 `dupe.inspect` |
| 镜头参数与未知区域移动 | 接受小数缩放 7.5，省略缩放的后续移动保留目标值 7.5；越过原生范围 `[4,20]` 被拒绝；可将状态读取中尚未揭示的有效格子作为镜头目标 | 同文件的 `camera.float_and_preserve` |
| 复制人移动完成 | Stinky 从 `(67,134)` 原生下单移动到 `(75,134)`；恢复正常模拟后独立读取 `cell: 98699`，确实到达目标格子 | 同文件的 `move.actual_arrival` |
| 复用侧栏的过期快照 | 为口粮箱取得容量控件快照后切换储存箱，旧 action 和旧分页均返回 `stale_snapshot`；新快照的 slider 调用成功 | 同文件的 `ui.selection_context` |
| 跨会话对象引用拒绝 | 重新部署后的会话拒绝前一会话的复制人引用，返回 `stale_reference` | 同文件的 `cross_session_reference` |
| 未激活部署流程的拒绝 | `PlaceTool` 未激活时，`tool: place` 返回 `placement_inactive`；当前没有机器人/开拓者部署测试存档，实际部署尚未验收 | 同文件的 `place.inactive_guard` |
| 星图原生控制 | 打开/关闭星图、缩放 75/100 均可读回；聚焦轴坐标 `(r:0,q:0)` 后，独立读取选中 Nutrilila、缩放 150、`focusMoving: false` | 同文件的 `starmap.native_controls`；`work/live/mm-starmap-focus-origin.json`、`work/live/mm-starmap-focus-readback.json` |
| 最终版星图发现与分页 | 返回 37 个已揭示/部分揭示格子，`limit: 1` 的相邻两页坐标不同、游标正常；未返回 Hidden 格子，每格可见实体不超过 16。由发现列表选出小行星，再聚焦并独立读回 `(0,0)`、Nutrilila、缩放 150、无待执行聚焦动画；汇总 `complete_pass` | `work/live/mm-starmap-discovery-final.json` |

上述序列已贯通菜单、新建世界、观察、正常挖掘和建造、复制人移动、建筑/复制人配置、研究选择、星图控制以及测试存档保存和重新加载，并验证失效引用、过期侧栏快照、错误世界代次和未解锁建筑的拒绝。`mm-delivery-checks.json` 的七组检查汇总为 `complete_pass`，各步骤原始结果及个别断言重查说明保存在文件中。取消场景的连续读回说明部分原生效果在后续帧才可见。

## 环境问题、修复与收尾

安装器最初使用的本地 Mod 版本标记与 ONI 的目录版本算法不匹配，会使游戏安排重新安装并在后续启动时禁用 Mod。现已改用目录名对应的原生 Mono 字符串哈希，修复本 Mod 的待重新安装状态，并保留其他 Mod 和 DLC 选择。安装器的首次启用、修复、重复安装不改时间戳、备份及无效配置处理已纳入自动回归检查。

新建页面使用的 `MultiToggle` 已加入通用 UI 发现和原生点击路径，并由英文世界创建流程验证。UI 操作仍需遵循实时返回的焦点、遮挡和控件支持限制。

暂停菜单打开时曾发送 `ManageVitals`，目标管理界面没有出现；关闭暂停菜单后，同一原生动作成功打开 Vitals。这与“事件已排队，当前界面决定是否接收”的返回语义一致，调用方应先观察当前前景界面。

首轮储存箱下单暴露了建造结果观察时机问题：原生施工对象已经创建，尚未进入格子索引，立即查询格子会误报放置失败。现以新增施工对象识别订单，更新版本的梯子下单和正常完工证据均已通过。复制人综合读取中，原生部分属性没有显示格式器；修复后这些属性仍返回数值，以空显示文本明确表示格式器缺失。镜头接口已采用当前原生缩放范围，支持小数及省略缩放时保持当前值。

测试结束后使用游戏原生 **Save and Quit**，保留新建的本地测试存档。`work/live/cleanup.json` 记录进程检查 `gameProcessRunning: false`，运行时连接文件 `runtimeAbsent: true`。远程安装的最终 DLL 保留，哈希与交付产物一致；下次启动游戏后会重新生成连接信息。

临时测试配置已经恢复原始备份字节：

| 恢复项 | 恢复后的验证 |
| --- | --- |
| `mods/mods.json` | 与隔离测试前备份一致，1113 字节，`byteExact: true`。 |
| `kplayerprefs.yaml`（含显示设置） | 与本轮实机调整前备份一致，1174 字节，`byteExact: true`。 |

本轮经营操作的对象是新建测试世界。存档哈希基线 `work/live/save-manifest-before.json` 在测试殖民地创建后建立；收尾时对基线中的 **37 份非测试 `.sav`** 逐项比较，`differences: []`、`unchanged: true`。因此可以确认这些存档自该基线建立后保持字节不变，证据边界不延伸到基线之前。新测试存档单独保留，最终为 1,133,775 字节，路径及哈希见 `cleanup.json`。

## 尚待完成的验收

1. 其他地图命令的读回。
2. 其他建筑材料/朝向、特殊放置规则与非法位置拒绝；梯子下单、梯子/储存箱正常完工和研究未解锁拒绝已验证。
3. 其他建筑设置、存储过滤和配方读回，以及真实生产结果；口粮箱容量/仅清扫/启停任务已验证。
4. 原生研究进展与完成。
5. 日程时间块等剩余编辑分支和条件满足时的技能学习；综合观察、四类目录、个人优先级、食物权限、日程复制/重命名/分配/删除及技能点不足拒绝已通过。
6. 攻击/捕捉、对象搬运、复制设置、断开连接、已激活 `PlaceTool` 的实际部署；复制人实际移动与星图打开/缩放/聚焦/关闭已验证。
7. 网络、牧场、DLC 航行和自定义界面的完整流程继续按矩阵验收；最终版星图发现分页和真实 MCP 全链路检查已通过。

`work/` 保存本机运行证据和敏感连接信息。公开分享应只提取必要的已脱敏证据，连接文件和访问令牌不进入文档或发布包。


## 0.2.0 chat adapter checks

`scripts/verify.sh` passes 50 TypeScript tests and 39 linked-production C# bridge tests. Added coverage exercises optional API absence, incompatible version/signature, sanitized invocation exceptions, backend errors and malformed JSON, Unicode and closed argument bounds, official SDK stdio discovery/calls for dedicated and generic chat tools, and natural CLI chat read/send. The Release bridge builds with the existing two MSB3277 game-library version warnings. These are adapter checks with a fake public chat backend and do not establish two-machine delivery; that requires the installed multiplayer mod and real room.


## 0.2.1 utility path checks

The production path contract is linked into C# tests for bent/reversed paths, 128-cell acceptance and 129-cell rejection, duplicate and diagonal rejection, row wrapping, and matching existing pieces versus new construction. The game bridge compiles against the actual build 744825 native WireBuildTool/UtilityBuildTool callbacks. These checks do not establish live two-machine power flow; installed-mod path execution and battery charging require real room validation.


## 0.2.2 move boundary checks

The normal verification builds the bridge before its C# contract checks so they can inspect the compiled MoveObject IL. Both production routes must call the shared native-tool dispatch and contain no direct monitor/Movable MoveToLocation call. Adapter tests exercise single-player effects, asynchronous canonical capture, exact target/cell retention, finally restoration on native failure, and wrong-module rejection. Native IL checks use the installed build-744825 tool/monitor, with no Unity/game operation. These checks do not replace fresh two-machine move acceptance.
