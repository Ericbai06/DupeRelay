# Agent Control CLI

AgentBridge 是面向开发与集成调试的本地 JSON mailbox。它不是网络服务，
不进入 Workshop 发布包，也不兼容旧的文本命令文件。

## 发布边界

Unity 端实现位于：

- `ONI_Together/DebugTools/AgentControl/`
- `ONI_Together/DebugTools/DebugMenu.AgentControl.cs`
- `ONI_Together/DebugTools/DebugMenu.AgentQueries.cs`

这些声明均受 `#if DEBUG` 保护。`scripts/oni_control*.py` 只属于仓库开发工具。
Workshop 打包器只读取 `ONI_Together/bin/Release/netstandard2.1`，只复制 Release
DLL、元数据、翻译和平台资源，并拒绝 PDB/ZIP。因此 Release DLL 和 Workshop
目录都不应出现 AgentBridge 类型、mailbox 字符串、Python CLI 或调试符号。

## Mailbox

根目录相对于 Unity 的 `Application.persistentDataPath`：

```text
ONI_Together/AgentBridge/v1/
  requests/<id>.json
  work/<id>.json
  responses/<id>.json
  artifacts/<id>.*
```

客户端以同目录临时文件加原子 rename 发布请求。游戏将请求原子 claim 到
`work/`，最终只写一个对应的 JSON response。截图等二进制产物写入
`artifacts/`，response 只返回相对路径。

请求和响应使用非对称边界：外部输入请求始终限制为 64 KiB；结构化响应限制为
1 MiB，并在 CLI 读取正文前先检查文件大小。二进制内容只走 `artifacts/`，response
只返回相对路径。当前 AgentBridge 没有注册通用实体、库存或测试运行器查询；新增
查询必须先进入运行时 capability catalog，再更新本文档。

## 最短使用路径

从仓库根目录执行：

```bash
python -m scripts.oni_control --target host --timeout 5 capabilities
python -m scripts.oni_control --target host --timeout 5 query integration_status
python -m scripts.oni_control --target host --timeout 5 query save_artifacts
python -m scripts.oni_control --target host --timeout 5 query session
python -m scripts.oni_control --target host --timeout 5 query replay
python -m scripts.oni_control --target host --timeout 5 screenshot
```

参数也可直接写 JSON：

```bash
python -m scripts.oni_control --target host --timeout 5 query session --args '{}'
```

默认端点是本机 Mac mini host（`--host local`）和 MacBook client
（`--client eric@100.87.209.104`）。可以用 `--host`、`--client`、
`--host-platform`、`--client-platform` 或对应 `ONI_CONTROL_*` 环境变量覆盖。
`--timeout` 同时限制 mailbox response 和动作回执等待时间。

`--target both` 只允许 `capabilities` 与 `query`。action、screenshot
必须明确选择一个发起端。

## CLI 命令

`session` 命令把会话请求转换为 `action.session.*`，并持续查询
`query.session`，直到目标状态成立或失败。LAN 和 Steam 的参数形状不同：

```bash
# 从存档目录选择一个 host 存档，等待 HostLive
python -m scripts.oni_control --target host session host \
  --transport lan --address 0.0.0.0 --port 8080 --artifact-id <artifact-id>

# 带密码开一个 LAN 大厅
python -m scripts.oni_control --target host session host \
  --transport lan --address 0.0.0.0 --port 8080 --password EXAMPLE_ONLY

# 用密码 join
python -m scripts.oni_control --target client session join \
  --transport lan --address <host-address> --port 8080 --password EXAMPLE_ONLY

# 在已经加载的世界上启动 LAN host，等待 HostLive
python -m scripts.oni_control --target host session host \
  --transport lan --address 0.0.0.0 --port 8080

# Steam host 通过 lobby callback 后加载指定存档；--artifact-id 是必需的
python -m scripts.oni_control --target host session host \
  --transport steam --artifact-id <artifact-id>

# LAN client 等待 ClientLive
python -m scripts.oni_control --target client session join \
  --transport lan --address <host-address> --port 8080

# Steam client 等待 lobby callback 和 ClientLive
python -m scripts.oni_control --target client session join \
  --transport steam --lobby-code <lobby-id>

python -m scripts.oni_control --target host session terminate
```

`query save_artifacts` 返回当前 host 可加载的 `artifactId`、显示名、cycle、
UTC 写入时间和 DLC 标记。Steam lobby 的创建和加入是异步操作；CLI 会先收到
`AwaitingSteamLobby`，随后根据 `query.session` 的 `HostLive` 或 `ClientLive`
完成结果。`session terminate` 在 `Terminated` 或 `Idle` 时完成。

端点参数仍使用 `--host`、`--client`、`--host-platform`、`--client-platform`
和对应的 `ONI_CONTROL_*` 环境变量。`--timeout` 限制 mailbox response、host
激活等待和 terminate 等待；client join 使用自己的连接、世界加载、同步停滞和总时长门禁。

`process` 命令直接通过 target adapter 控制游戏进程，不进入 AgentBridge mailbox：

```bash
python -m scripts.oni_control --target host process status
python -m scripts.oni_control --target host process quit
python -m scripts.oni_control --target host process restart
```

它支持本机 macOS、SSH macOS 和 Windows target。`process quit` 结束游戏进程，
`session terminate` 结束游戏内会话；两者不会互相替代。

## Player.log 的位置

CLI 的只读 query 只回答会话状态，绝大多数诊断仍要看 `Player.log`。macOS 上它在

```
~/Library/Logs/Klei/Oxygen Not Included/Player.log
```

这是 `scripts/oni_target.py` 里的 `LOG_REL` 常量，两机取证都用它。**不要**去
`~/Library/Application Support/unity.Klei.Oxygen Not Included/` 下面找：那是存档和
mod 目录（`cloud_save_files/`、`mods/dev/`），没有日志。Windows target 的日志在
`%USERPROFILE%/AppData/LocalLow/Klei/Oxygen Not Included/Player.log`。

游戏进程消失时，`Player.log` 会先留下 `[process-exit] the application was asked to
quit` 和它的托管调用栈：调用栈落在 Unity 消息泵里说明退出请求来自进程外（关窗、
AppleScript `process quit`、SIGTERM），落在 mod 或游戏代码里说明来自进程内。没有这
一行而日志直接中断，才是真正的硬崩溃。

## 会话控制边界

当前 Debug AgentBridge 的 capability catalog 由运行时 Debug DLL 返回。源码注册了
`capabilities`、`screenshot`、`query.integration_status`、`query.replay`、
`query.session`、`action.tool.build`、`action.tool.cell_range`、
`action.session.host`、`action.session.join`、`action.session.terminate`、
`action.diagnostics.desync_report`。`action.tool.*` 由 catalog 统一分派：
在 `AgentActionCatalog` 里注册一个 action 就等于让它可调用，不需要再往
`DebugMenu.AgentControl` 的 `Execute` 里加一条分支——早先 `tool.cell_range`
已登记但 `Execute` 只认 `tool.build`，调用返回 `unknown_action`。
`capabilities` 返回某个 action，
只表示 Debug 入口已编译；执行 session action 还要求 `ISessionActivationPort` 已由
production root 安装。端口未安装时会返回 `runtime_unavailable` 或
`precondition_failed`，不能把 capabilities PASS 当成联机已启动。

当前公开的 session 子命令只有 `host`、`join`、`terminate`。旧的 `leave`、`exit`、
`quit` 入口已经移除。调试时以 capabilities 返回的 action schema 为准，先对单端使用
`--timeout 5` 做 smoke；无响应先查 Debug DLL 和 AgentBridge，再进入联机因果分析。
CLI 层不能直接构造 `WorldLoadCapability`、`TrustedProposalIdentity`、snapshot 或
legacy transport 调用。

两端都确认运行 Debug DLL 且单端 mailbox smoke 有响应后，才执行双端只读检查：

```bash
python -m scripts.oni_control --target both \
  --host mm --client eric@100.87.209.104 --timeout 5 query integration_status
python -m scripts.oni_control --target both \
  --host mm --client eric@100.87.209.104 --timeout 5 capabilities
```

联机 activation 的正确实现顺序必须由 production root 统一拥有：菜单期 arm fresh host、同一 capability 进入 native load slot、
spawn 后完成 host fence、首个 native tick capture 后组装 session generation、再启动 typed host/client transport。未闭合这条链以前，
`query.session` 返回 `runtime_unavailable` 或 `unbound` 是正确的 fail-closed 结果，不是允许改成旧文本命令的理由。

## 协议

请求固定为四个字段：

```json
{"v":1,"id":"01Jdemo","op":"query.session","args":{}}
```

成功和失败严格互斥：

```json
{"v":1,"id":"01Jdemo","ok":true,"result":{"role":"host"}}
```

```json
{"v":1,"id":"01Jdemo","ok":false,"error":{"code":"not_ready","message":"session is not ready","retryable":true}}
```

CLI 只在顶层 `ok=true` 时返回退出码 0。`--target both` 返回
`targets.host` 与 `targets.client`；任一端失败则顶层失败。

## 查询与选择器

先执行 `capabilities` 获取当前 Debug 构建实际支持的 queries、actions 以及每个
action 的参数 schema。当前只读 query 不接受参数。

`integration_status` 返回运行时集成状态。

`save_artifacts` 直接读取 production root 的 host 存档目录；不可读取时返回
`runtime_unavailable`。

`session` 直接读取 activation owner 和 runtime status，返回
`availability`、`activationState`、`state`、`inSession`、`role`、`transport`、
`worldLoadPhase`、`lobbyPasswordRequired`、`canonicalGeneration`、`clientCanonicalGeneration`、
`connectionGeneration`、`clientEpochState`、`clientTerminal`、`isLive`、
`pending`、`pendingDetail`、`failed`、`lastError`、`teardownComplete` 和 `detail`。
`connectionGeneration` 用于 client join 和 reconnect 的进度判断；值缺失时返回
JSON null。`lobbyPasswordRequired` 见下面的"大厅密码"一节。

`replay` 需要已安装的 `IReadOnlyQueryPort`。当前 production composition 没有安装
该端口，因此会 fail-closed 返回 `runtime_unavailable`；CLI 不生成伪造的 replay
状态。端口安装后，查询才会返回 canonical generation、last applied tick、last
executed sequence、state hash 和 detail。

## 动作成功条件

`action.tool.build` 当前只提交一个 typed building proposal，成功 response 返回
`correlation`、`proposalId`、`state=queued` 和 `scope=intent_port`。`queued` 只代表
proposal 已进入 intent ingress，不代表游戏内已经执行；执行结果需要通过后续只读
状态和 Player.log 观察。`action.session.host`、`action.session.join` 和
`action.session.terminate` 返回 `code`、`state`、`detail`；若 activation port 不可用，
返回 `runtime_unavailable`，参数或运行时前置条件不满足时返回 `invalid_args` 或
`precondition_failed`。这条边界保持所有状态修改经过现有 typed ingress。

`session.host` 的 LAN 参数为 `bindAddress`、`port`、`transport`，可以增加
`artifactId` 触发 production root 的存档加载。Steam host 使用固定的本地绑定参数
`127.0.0.1:7777`，并且必须提供 `artifactId`。`session.join` 的 LAN 参数为
`hostAddress`、`port`、`transport`；Steam 参数为 `lobbyCode`、`transport`。
两者都接受可选的 `lobbyPassword`（CLI 的 `--password`，最长 128 字符）。

## 大厅密码

大厅密码是**每次开局的会话输入**，不是持久化设置：它写在 `action.session.host` /
`action.session.join` 的参数里，不进 `Configuration`，不落盘。

**空密码是一个合法密码，不是"不校验"。** 省略 `--password` 等于声明空密码：CLI
不发 `lobbyPassword` 字段，游戏内把它读成空密码，host 照样逐字节比对。因此

- host 空密码 + joiner 空密码（或不带 `--password`）→ 放行；
- host 非空 + joiner 不带 `--password` → **拒绝**，不是被当成"无需密码"放行；
- host 空密码 + joiner 带非空密码 → 拒绝（比较是对称的：开放大厅的密码就是空串，
  一个以为自己需要密码的 joiner 连的不是它以为的那个大厅，直接告诉它比放它进来好）。

校验发生在 host 的准入序列里，和 `ValidateHello` 比对程序集指纹是同一处、同一次
调用：joiner 的 hello 携带一个**必填的** 32 字节 proof，host 用本次会话的密码算出
期望值做常量时间比较。没有第二条通道——Steam lobby metadata 的 `has_password` 只是
广播，不做决定；LAN 没有 metadata，两种传输走的是同一个闸门。

密码不匹配时 host 回一条 refusal，joiner 在**下一帧**以
`HostRefusedAdmission` 失败并带上原因，不会拖到 30 秒的 admission deadline。两端
Player.log 都会出现同一句 `the lobby password does not match this host's lobby
password.`

`query.session` 增加 `lobbyPasswordRequired`：当前会话的大厅是否设了非空密码
（不在会话中时为 JSON null）。它只回答"要不要密码"，不回答密码是什么。当前没有大厅
浏览器 UI，这就是读侧的全部。

session action 的 response 只表示请求被 typed activation owner 接收。CLI 随后读取
`query.session`：host 必须达到 `HostLive` 且 role 为 `host`，join 必须达到
`ClientLive` 且 role 为 `client`，terminate 必须达到 `Terminated` 或 `Idle`。
`AwaitingSteamLobby`、`AwaitingNativeSpawn` 和 `AwaitingClientMaterial` 都属于
等待状态，不能作为 CLI 完成结果。

`capabilities.actionCatalog` 会明确报告 typed action 的名称、提交类型、参数 schema
和可用性。只有 `available=true` 的 action 才能调用；入口不接受 raw packet、类型名、
反射方法或任意 payload。

## 故障语义

主要错误码：

- `invalid_request` / `invalid_arguments` / `invalid_args`
- `invalid_operation` / `unsupported_operation` / `unsupported_query` / `unsupported_action`
- `invalid_selector` / `runtime_unavailable` / `precondition_failed` / `action_unavailable`
- `screenshot_unavailable` / `execution_failed`
- `response_timeout` / `interrupted_unknown_outcome` / `session_failed` / `session_timeout`
- `game_not_running` / `target_not_allowed`

如果游戏在 claim action 后、写 response 前退出，CLI 可能报告
`interrupted_unknown_outcome`。不要盲目重放 mutation；先用新的只读 query 检查
实际状态，再决定是否发起新 action。每个新请求必须使用新 id，现有 request 和
response 不会被覆盖。
