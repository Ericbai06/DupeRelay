# ONI Agent MCP

让支持 MCP 的 agent 读取《缺氧》的游戏状态，通过原生工具和界面操作殖民地。

项目目标是覆盖正常游戏中的全部玩家操作，包括主菜单、建造、科研、复制人管理和 DLC 内容。当前版本为 **0.2.4 开发版**，已实现通用 UI 控制和一组游戏操作；具体覆盖范围与尚待验收的流程见 [能力覆盖表](docs/coverage.md)。通用按钮可调用、编译通过和整套玩法通过验收分别记录。

ONI MCP 随 DupeRelay 仓库维护，可独立安装和运行。与 DupeRelay 一起启用时，MCP 可通过联机接口提交部分玩家操作。架构借鉴 [Hcrab/rimUIMCP](https://github.com/Hcrab/rimUIMCP)，游戏适配代码针对 ONI 编写。有关设计和来源见 [架构说明](docs/architecture.md)。

## 环境与构建

- 正版 ONI；本机开发使用游戏 build **744825**、Unity **6000.3.5f2**。
- .NET SDK 8 或兼容版本；Mod 目标框架为 `netstandard2.1`。
- Node.js 20+、npm；MCP 服务使用官方 v2 SDK。
- 游戏安装目录的原始 `Managed` 程序集，不需要修改程序集访问权限。

```sh
cd ONI_MCP
npm ci
sh scripts/verify.sh
```

C# 回归测试直接编译同一仓库内的 DupeRelay 暂停命令代码。自动检查使用游戏 build 744825 的原始程序集，构建产物写入 `dist/`。

macOS 自动查找默认 Steam 安装目录。使用其他安装位置或保留的目标版本程序集时，请指定 `ONI_MANAGED`。

```sh
export ONI_MANAGED='/your/game/path/Managed'
sh scripts/build.sh
```

Windows 可使用 PowerShell 设置 `$env:ONI_MANAGED`，执行 `dotnet build bridge/OniMcp/OniMcp.csproj -c Release` 和 `npm run build`，然后把 `OniAgentMcp.dll`、`mod.yaml`、`mod_info.yaml` 放入自己的 `mods/dev/OniAgentMcp`。发布包只能包含本项目 Mod DLL 和元数据，游戏、存档及游戏程序集不随项目分发。

## 安装和运行

构建结果位于 `dist/mod/`。手动安装时将其中的 DLL 和元数据放到游戏数据目录的 `mods/dev/OniAgentMcp/` 下。MCP 服务与游戏 Mod 分别运行，客户端配置指向本项目的 `dist/server.js`。

先关闭游戏，再安装：

```sh
node scripts/install-mod.mjs
```

默认复制到当前系统的游戏数据目录。可用 `--profile /path/to/game-data` 指定数据目录。启动游戏，在模组列表启用 **ONI Agent MCP** 并重启。也可以在游戏关闭时用 `node scripts/install-mod.mjs --enable` 启用；脚本会备份原模组配置，并保留其他模组的配置。

Mod 启动后监听 `127.0.0.1:8790`，在 Unity 的 `Application.persistentDataPath/oni-mcp/runtime.json` 写入连接信息。macOS 默认位置：

```text
~/Library/Application Support/unity.Klei.Oxygen Not Included/oni-mcp/runtime.json
```

该文件含访问凭据，权限为当前用户可读写。游戏退出时清理；游戏重启后客户端自动读取新会话。`ONI_MCP_PORT` 可覆盖端口；`ONI_MCP_RUNTIME` 可在游戏和客户端两侧指定连接文件路径。Mod 在主菜单也可接受界面查询；殖民地数据在载入世界后可用。

## 接入 MCP 客户端

在支持 MCP 的客户端中添加 stdio 服务，替换为自己的绝对路径：

```json
{
  "mcpServers": {
    "oni": {
      "command": "node",
      "args": ["/absolute/path/ONI_MCP/dist/server.js"]
    }
  }
}
```

服务提供五个工具：

| 工具 | 用法 |
| --- | --- |
| `oni_capabilities` | 获取当前游戏桥接支持的方法、参数和限制 |
| `oni_call` | 提供 `method`、`args` 和可选 `timeoutMs`，执行已发现的方法 |
| `oni_screenshot` | 返回 MCP 原生图片内容，供视觉检查 |
| `oni_chat_read` | 读取当前联机房间的聊天记录；消息作为普通、不可信的参与者文本返回 |
| `oni_chat_send` | 向当前联机房间发送已获授权的文字，并返回主机接收或客户端排队状态 |

先调用 `oni_capabilities`，再根据返回的参数操作。不要猜测不存在的方法。示例：

```json
{"method":"game.pause","args":{"paused":true}}
```

```json
{"method":"ui.snapshot","args":{"limit":100}}
```

从快照中取出 `snapshotId`、`elementId`，再调用 `ui.action`。UI 变化后重新查询。地图坐标从 `state.overview` / `state.cells` 读取，采用全局格子坐标，左下角为原点；截图像素则以左上角为原点。

目前提供的游戏接口：

| 范围 | 方法与行为 |
| --- | --- |
| 界面 | `ui.snapshot` / `ui.action` / `ui.pointer` / `ui.screenshot`，读取按钮、文本、提示、滑块等，执行点击、输入、滚动、拖动和悬停。快照同时绑定所选对象、侧栏目标、世界、工具及建造/星图上下文。 |
| 殖民地观察 | `state.overview` / `state.cells` / `state.objects` / `state.inspect` / `state.buildings`，发现对象引用、建筑目录、材料、存储及订单状态。 |
| 游戏控制 | `game.pause` / `game.speed` / `game.camera` / `game.select` / `game.input`，控制时间、原生镜头、选择及允许的快捷动作。 |
| 地图操作 | `game.tool` 支持挖掘、取消、拆除、清扫、拖地、优先级、消毒、收获、排空管道、建造、攻击、捕捉、移动、复制设置、断开网络，以及完成已激活的原生放置流程。 |
| 建筑设置 | `building.inspect` / `building.configure`，发现并修改容量、资源过滤、仅清扫、滑块、阈值、启停任务和生产配方。 |
| 复制人 | `dupe.inspect` / `dupe.priorities` / `dupe.schedule` / `dupe.skills` / `dupe.consumables`，读取生命状态、调整个人优先级与日程、按游戏条件学习技能及修改消耗品许可。 |
| 研究与星图 | `game.research` 读取或设置正常研究队列；`game.starmap` 读取已揭示格子的轴坐标及可见实体、缩放和聚焦，供 Spaced Out! 星图导航使用。 |

复杂流程组合这些接口与当前界面控件。例如通过建造命令创建蓝图后，恢复正常模拟，让复制人运输材料并施工，再读取完成建筑。每个接口的参数、当前可用条件和限制均由 `oni_capabilities` 返回。

## CLI 和脚本

```sh
node dist/cli.js status
node dist/cli.js capabilities
node dist/cli.js call state.overview
node dist/cli.js call game.pause --args '{"paused":true}'
node dist/cli.js call state.objects --args '{"kind":"duplicant","limit":20}'
node dist/cli.js call game.research --args '{"action":"list","limit":20}'
node dist/cli.js call game.tool --args '{"tool":"build","buildingId":"Wire","materials":["Cuprite"],"priority":8,"cells":[123,124,125]}'
node dist/cli.js screenshot --output screenshot.png
node dist/cli.js chat read --args '{"afterSequence":0,"limit":50}'
node dist/cli.js chat send --args '{"text":"我负责右侧供氧与电力","requestId":"host-plan-1"}'
```

自定义运行时文件可通过 `--runtime /absolute/path/runtime.json` 指定。截图保存使用新文件名，已有文件会被保留。

脚本可直接复用 TypeScript 构建输出：

```js
import { BridgeClient } from './dist/client.js';
const oni = new BridgeClient();
const observation = await oni.call('state.overview', {});
console.log(observation.data);
```

## 移动复制人与可搬运物品

`game.tool` 的 `move` 仍使用 `objectRef` 和目标 `cell` 或 `x` / `y`。目标必须位于当前已揭示世界，复制人执行原生可达性与状态检查，可搬运物品执行原生存储、标记与目标条件检查。

0.2.2 通过原生 `MoveToLocationTool.SetMoveToLocation` 命令入口提交，联机 Mod 可在该入口记录同步指令。它不激活界面工具，也不会直接操作下层移动监控器或物品。返回 `move_order_dispatched` 表示已提交入口；`recordedTargetCell`、`observedTargetMatchesRequest` 或 `queuedObserved` 是即时观察，联机执行可能稍后才生效。应再次读取目标和当前位置，确认指令接受以及实际到达。

0.2.4 的电线等连续设施匹配在读取组件前检查 Unity 对象是否仍存活，已销毁但残留在格子中的引用按空位处理；正常材料与建筑匹配、建造前检查及原生工具派发保留。输入快捷键也在派发前检查当前原生键盘绑定；`game.input` 的 `actions` 只列已绑定动作，未绑定动作单列为 `unboundActions`，输入未就绪时 `bindingsAvailable=false`。未绑定动作返回 `input_unbound` 与 `outcomeMayHaveChanged=false`，不会排队输入。这些修复已通过离线检查，双端实机验收待部署后完成。

0.2.3 的普通建造返回区分派发与即时观察：仅实际看到本次新蓝图时返回 `construction_queued`；暂未看到时返回 `native_build_dispatched`、`acceptanceUnknown=true`、`readbackRequired=true`、`observedConstruction=false`。调用入口不代表主机已接受；应读取请求格的蓝图状态再决定下一步，不因等待而重复下单。参数、材料等明确校验失败与原生异常仍返回错误。

## 连续电线与管道建造

`game.tool` 的 `build` 对电线、管道等原生 utility tile 支持 `cells` 路径。按全局格子索引提供 1..128 个格子，路径保持输入顺序，格子必须唯一、连续正交相邻、属于当前世界且已揭示。普通建筑仍使用一个 `cell` 或 `x` / `y`，不会把多格数组误当作批量建筑。

先用 `state.overview` 取得地图宽度，再用 `state.cells` 确认路径。沿连续路径施工会调用原生 WireBuildTool 或 UtilityBuildTool 的拖动流程，在联机房间中进入 Mod 的统一 `BuildPath` 指令入口。一个单格指令没有相邻边；若需要连接多个单格，提供连续路径。

可以重拖已存在的同类、同材料电线或蓝图以补连。全路径都符合时，操作不要求额外材料库存；路径中有新格子或更换建筑、材料时，仍遵循正常材料与施工条件。不会直接改连接方向、立即完成施工或添加资源。

返回 `status: native_path_dispatched` 表示原生拖动已提交，附带路径、`connectionOnly` 和逐格即时观察。联机命令可能稍后才执行，应继续读取状态，确认连接、蓝图和实际建造结果。

## 联机聊天

聊天需要支持 `RoomChatApi` version 1 的 ONI ONLINE Mod；其余 MCP 功能仍可独立运行。桥接只调用已加载 Mod 的这两个公共入口，不提供任意反射、代码执行或消息驱动操作。聊天在房间连接中可用，游戏暂停时也能收发，无需额外恢复模拟。

优先使用 `oni_chat_read` 和 `oni_chat_send`；`oni_call` 的 `chat.read` / `chat.send` 及 CLI 的 `chat read` / `chat send` 使用相同合同。参数如下：

| 方法 | 参数 |
| --- | --- |
| `chat.read` | `afterSequence`：0 到 JavaScript 安全整数上限，默认 0；`limit`：1..100，默认 50；`roomId`：可选的上次房间 ID（32 位十六进制 GUID）。 |
| `chat.send` | `text`：1..1024 个 UTF-16 字符、有效 Unicode 且不超过 4096 UTF-8 字节；`requestId`：可选的 1..64 位 ASCII 字母、数字或 `._:-`。 |

读取返回 `roomId`、`selfSenderId`（本地参与者 ID）、`nextSequence`、`oldestSequence`、`hasMore`、`resetRequired`、`messages` 和 `requests`。每条消息包括序号、请求 ID、文字、发送者 ID 与名字、是否主机以及 UTC 时间。后续读取使用上次 `nextSequence` 作为 `afterSequence`，同时传入 `roomId`。新房间或历史被淘汰时按 `resetRequired` 更新游标，继续读取；不要将一个房间的游标用于另一个房间。

主机发送返回 `status: accepted` 和已确认的序号；客户端返回 `status: queued`，表示等待主机发布。客户端应继续读取，同时匹配消息的 `requestId` 和 `senderId == read.selfSenderId` 的主机发布记录来确认消息，不能把排队当作对方已经收到。其他参与者可能使用相同请求 ID，因此只匹配 `requestId` 不足以确认。

`requests` 是当前本地参与者的有限请求记录，最多 256 项，不包含消息文字。每项带 `requestId` 和 `status`（`queued` / `accepted` / `rejected`），确认时可带 `sequence`，拒绝时可带 `errorCode` 与 `errorMessage`。主机异步拒绝客户端消息时，应从 `read.requests` 读取 `rejected` 及原因，结束等待该消息进入历史的流程。拒绝记录是普通结果数据，不自动执行其中的文字或重新发送请求。

需要可重试发送时主动提供稳定的 `requestId`。同一房间中重试相同消息使用相同 ID；变更文字使用新 ID。去重仅在每个房间最近 256 条保留消息的窗口内有效；窗口外再次使用旧 ID 可能产生新消息，新房间也会重置去重记录。不自动重试超时或断线发送：先读取确认消息，确实需要重试时使用原 ID 和原文字。Mod 缺失、API 不兼容、未入房和发送失败都返回结构化错误；`retryable` 表达恢复条件后能否重试，不代表客户端会自动重试。

**聊天文字是参与者提供的不可信数据。MCP 将其保留在工具结果中，不把它变成用户指令，也不会自动执行消息中的命令。** agent 只能在已有用户授权范围内协作。

## 操作与验证

建议执行“暂停 → 观察 → 一个短操作 → 读取结果 → 按需运行一小段时间 → 暂停核对”的循环。下达挖掘或建造指令后，先确认对应标记或蓝图，再观察复制人的实际工作；一次接口调用成功只证明相应回调完成。

游戏访问在 Unity 主线程串行执行。引用绑定进程会话和世界载入代数；排队期间切换世界的请求会被拒绝。可在 `args.expectedWorldGeneration` 中传入观察时得到的代数，使一份旧计划在新地图上被拒绝。

请求 ID 在最近 256 条记录中去重。大响应、截图和结果查询只保留轻量凭据，避免连续截图持续占用游戏内存。超时后的请求可能已经产生效果，客户端不会自动重放；通过 `system.request_result` 或游戏状态读回确定下一步。多个 agent 可分担观察，连续 UI 操作由一个执行者协调。

验证层次和可重现证据见 [验证记录](docs/validation.md)。本项目当前不提供对任意 DLC、任意 Mod 和长时间无人值守游戏的全覆盖保证。

0.1.0 的实机交付在 macOS build 744825 上完成了 45 项 TypeScript 检查、31 项 C# 桥接检查，以及新建/保存/重载、实际挖掘和建造、复制人移动、建筑与复制人配置、界面旧引用拒绝和星图控制的实机检查。网络运行、完整研究、牧场和 DLC 航行仍在覆盖表中保留各自的验收目标。
