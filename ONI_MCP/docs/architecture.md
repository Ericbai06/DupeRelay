# ONI MCP 架构

ONI MCP 由独立游戏 Mod 和 TypeScript MCP 服务组成。目标是让 agent 完成游戏内的全部常规玩家操作；当前覆盖进度和验收要求见 [coverage.md](coverage.md)。Mod 直接加载正常安装的 ONI 程序集，程序集名称为 `OniAgentMcp.dll`，命名空间为 `OniAgentMcp`。

## 调用链与职责

```mermaid
flowchart LR
    Agent[Agent / MCP 客户端] -->|stdio| MCP[TypeScript MCP 服务]
    CLI[CLI] --> Client[共用 HTTP 客户端]
    MCP --> Client
    Client -->|127.0.0.1 / Bearer token| HTTP[C# 本机 HTTP 接口]
    HTTP --> Queue[请求登记与有界队列]
    Queue --> Main[Unity 主线程执行器]
    Main --> UI[控件观察与原生 UI 回调]
    Main --> Game[状态读取与游戏操作]
    UI --> ONI[运行中的 ONI]
    Game --> ONI
```

| 文件 | 职责 |
| --- | --- |
| `src/server.ts`、`src/mcp.ts` | 通过官方 MCP SDK v2 提供 `oni_capabilities`、`oni_call`、`oni_screenshot`，将桥接错误转换为 MCP `isError`，截图转换为原生图片内容。 |
| `src/client.ts`、`src/config.ts` | 读取当前连接文件、检查本机地址和响应身份、设置超时及请求/响应大小上限；CLI 与 MCP 共用。 |
| `bridge/OniMcp/Mod.cs` | `KMod.UserMod2.OnLoad` 创建常驻 Unity 对象。 |
| `bridge/OniMcp/BridgeServer.cs` | 监听本机 HTTP、校验令牌、解析有界 JSON 请求，等待主线程结果；生成连接文件。 |
| `bridge/OniMcp/RequestLedger.cs` | 请求去重、参数冲突检查、排队、执行前过期和短期结果查询。 |
| `bridge/OniMcp/BridgeRuntime.cs` | 每帧串行执行队列，跟踪会话/世界代次，分发状态、UI 与游戏操作。截图等待帧末。 |
| `bridge/OniMcp/UiOperations*.cs` | 读取活动 Canvas 控件、管理短期快照、校验可交互状态及遮挡、调用支持的原生控件行为、截图。 |
| `bridge/OniMcp/GameOperations*.cs` | 当前世界状态、对象引用、镜头/选择/时间、研究、原生地图工具和建造，以及允许的原生快捷动作。 |
| `bridge/OniMcp/BuildingOperations*.cs` | 根据已完成建筑实际提供的组件发现支持设置，配置滑块、容量、阈值、启停任务、存储过滤和生产配方，并返回读回值。 |
| `bridge/OniMcp/DupeOperations*.cs` | 复制人生命状态、个人工作优先级、日程、技能及消耗品许可，采用原生模型与条件检查。 |

运行时的 `system.capabilities` 返回实际注册的方法、参数与限制。扩展模块应在此登记，并提供结果读回。MCP 的通用 `oni_call` 可承载新增方法。

## 请求、身份与超时

通信为 `POST /call`，默认地址 `http://127.0.0.1:8790`。请求形状是 `{id, method, args, timeoutMs}`；成功结果包含 `{id, ok, sessionId, worldGeneration, data}`，错误结果含 `error.code`、`error.message` 和结果可能已变化的标志。细节见 [bridge-contract.md](bridge-contract.md)。

- Mod 启动时生成随机访问令牌，将连接信息写入 `ONI_MCP_RUNTIME` 指定文件，默认位于 `Application.persistentDataPath/oni-mcp/runtime.json`。macOS/Linux 文件限制为当前用户可读写。
- TypeScript 客户端每次调用重新读取连接文件，以适应游戏重启和令牌轮换；只接受 HTTP 本机 IP，禁止重定向，并核对响应请求 ID 与会话。
- 请求体最多 1 MiB，客户端响应最多 32 MiB。请求超时为 100–30000 毫秒；HTTP 并发、游戏待执行队列和结果记录均有上限。
- `id` 已存在且方法、参数相同则复用已有任务；冲突返回 `REQUEST_ID_CONFLICT`。结果登记最多保留 256 个请求，旧结果可被淘汰。客户端每次新调用生成新 ID；重复发起 MCP 调用会产生新请求，因此应先读回再决定是否重试。
- 尚未开始的过期请求不会执行；已经进入原生回调的请求可能改变了游戏。`system.request_result` 可查询已知 ID 的短期结果。客户端从不自动重放操作。

`sessionId` 标识本次游戏进程，`worldGeneration` 在 `Game.Instance` 变化时递增。对象引用包含两者，并使用有界弱引用表，读档、对象消失或缓存淘汰后必须重新查询。UI 快照额外检查场景/世界、屏幕、布局与控件状态；修改 UI 后重新获取快照。

## 执行与操作语义

HTTP 线程只处理协议和排队。涉及 Unity、游戏世界和控件的操作进入 `BridgeRuntime.Update()`，因此模拟暂停时仍有处理请求的入口；截图在 `WaitForEndOfFrame` 后捕获。单次动作串行执行，多步骤 UI 流程由一个 agent 协调；当前没有跨请求独占租约或事务回滚。

通用 UI 提供活动控件/文字的有界分页快照，以及控件声明支持的点击、切换、文本输入、滑块、下拉和滚动。交互前检查对象仍活动、可交互且没有被其他界面遮挡。`ui.pointer` 调用 Unity UI 事件，适用于 UI 点击、滚动和拖拽；地图工具由 `game.tool` 处理。快照控件暂未涵盖的自定义界面需要新增适配器。

`game.input` 根据当前游戏枚举发现允许的原生快捷动作，向输入控制器依次排队按下/松开事件，可打开管理面板、切换 Overlay 和触发其他离散操作。它要求游戏窗口有焦点，当前界面负责是否消费事件；`queued: true` 后应在下一帧观察。`ui.pointer` 另提供受控的 UI 悬停 enter/move/exit 和原生工具提示读回。持续按键和物理鼠标位置尚无对应控制。`game.input` 和 UI 接口可以在主菜单调用，`state.*` 及其余游戏语义操作需要已加载殖民地。

语义操作遵循游戏正常规则：地图命令调用原生工具；建造检查研究、DLC、材料、朝向和放置条件，再创建正常施工任务；复制人继续承担运输与施工。工具回调返回、命令标记出现、施工完成应分别读回。`game.tool` 的批量操作保留逐格结果，前面的格子成功后，后面的失败不会撤销已有命令。

建筑先通过 `building.inspect` 发现实际可调控件，再用 `building.configure` 修改一个设置。取值范围和单位来自控件；例如阈值同时返回内部数值和显示文字。`requestSatisfied` 表示配置或排队目标与请求一致；建筑启用/禁用另外返回 `toggleQueued` 和 `completed`，由原生复制人任务执行。生产配方数量进入正常生产队列，仍需材料、电力和劳作。

观察默认受当前活动世界和已揭示格子约束。地图坐标使用全局网格、左下角原点；UI 使用 Unity 屏幕像素、左下角原点；PNG 图片查看器通常以左上角为原点。单位及小行星偏移从观察结果读取，避免把图片像素直接作为地图坐标。

## 版本与验证

TypeScript 服务使用官方 `@modelcontextprotocol/server` `2.2.0`，要求 Node.js 20 或更高版本。C# Mod 目标为 `netstandard2.1`，构建时引用本机游戏的 Managed 目录。原生方法签名和私有字段会随游戏升级变化；固定名称的适配器应返回明确不支持错误，再针对新版本修复。

验证分为三个部分：TypeScript 的 HTTP/配置/错误/截图与真实 stdio MCP 握手测试；独立于 Unity 的 C# 请求队列、过期和去重测试；运行中 ONI 的场景验收。前两类保障通信和执行约定，游戏内的完整流程按覆盖矩阵逐项保留证据。

## 参考与来源

架构参考 [Hcrab/rimUIMCP](https://github.com/Hcrab/rimUIMCP)，阅读基线为提交 [`622836a609ee1e363a149857913b0b4356d7133b`](https://github.com/Hcrab/rimUIMCP/tree/622836a609ee1e363a149857913b0b4356d7133b)。参考内容包括 [分层架构与结果语义](https://github.com/Hcrab/rimUIMCP/blob/622836a609ee1e363a149857913b0b4356d7133b/architecture.md)、[主线程分发和请求去重](https://github.com/Hcrab/rimUIMCP/blob/622836a609ee1e363a149857913b0b4356d7133b/bridge/rimUIMCP/Source/RimUIMCP/ToolSurface.cs)、[引用生命周期](https://github.com/Hcrab/rimUIMCP/blob/622836a609ee1e363a149857913b0b4356d7133b/docs/reference-lifecycle.md)。

本项目为 ONI 独立实现，未复制 RimWorld / RimBridgeServer 游戏桥接代码；参考仓库的 GABP 传输、独立 HTTP 运行时和脚本执行服务未引入此调用链。参考仓库自有代码为 [MIT](https://github.com/Hcrab/rimUIMCP/blob/622836a609ee1e363a149857913b0b4356d7133b/LICENSE)，其 RimBridgeServer 派生部分另保留 Andreas Pardeike 的 MIT 署名，详见 [第三方说明](https://github.com/Hcrab/rimUIMCP/blob/622836a609ee1e363a149857913b0b4356d7133b/THIRD_PARTY_NOTICES.md)。

MCP 实现与兼容要求依据 [官方 TypeScript SDK 文档](https://ts.sdk.modelcontextprotocol.io/v2/) 和 [server 包声明](https://github.com/modelcontextprotocol/typescript-sdk/blob/main/packages/server/package.json)。游戏程序集只用于本机构建引用。
