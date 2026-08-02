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
1 MiB，并在 CLI 读取正文前先检查文件大小。这样 `test.All` 的逐用例状态、
错误和耗时可以完整返回，同时不会把无界结果读入内存。实体、生命周期和库存等
可增长查询仍必须使用各自的 `cursor`/`limit` 分页，二进制内容仍只走
`artifacts/`。

## 最短使用路径

从仓库根目录执行：

```bash
python -m scripts.oni_control --target host capabilities
python -m scripts.oni_control --target both query entities --args @query.json
python -m scripts.oni_control --target client action tool.dig --args @action.json
python -m scripts.oni_control --target host screenshot
python -m scripts.oni_control --target host test --name BuildAuthority
python -m scripts.oni_control --target host test --name run \
  --args '{"name":"Release UI embedded resources use loadable manifest names"}'
```

参数也可直接写 JSON：

```bash
python -m scripts.oni_control --target host query cell --args '{"cell":94290}'
```

默认端点是本机 Mac mini host（`--host local`）和 MacBook client
（`--client eric@100.87.209.104`）。可以用 `--host`、`--client`、
`--host-platform`、`--client-platform` 或对应 `ONI_CONTROL_*` 环境变量覆盖。
`--timeout` 同时限制 mailbox response 和动作回执等待时间。

`--target both` 只允许 `capabilities` 与 `query`。action、screenshot、test
必须明确选择一个发起端。

## 会话控制

CLI 在提交 `session.*` 后持续查询 `query.session`，直到联机完成或超时。
Debug 双端 LAN 的最短路径：

```bash
python -m scripts.oni_control --target host session host \
  --transport lan --address 100.90.102.77 --port 7777
python -m scripts.oni_control --target client session join \
  --transport lan --address 100.90.102.77 --port 7777
python -m scripts.oni_control --target both query session
```

Steam 建房、加入和退出：

```bash
python -m scripts.oni_control --target host session host --transport steam
python -m scripts.oni_control --target client session join \
  --transport steam --lobby-code <code>
python -m scripts.oni_control --target client session leave
```

调试内循环优先复用现有进程：

```bash
# 正常断开并返回主菜单；游戏进程继续运行，可直接再次 host/join
python -m scripts.oni_control --target client session exit

# 只有替换 DLL 等确需重载程序集时，才正常退出游戏进程
python -m scripts.oni_control --target client session quit
```

`session quit` 会先持久化成功 response，再调用游戏的正常退出路径；CLI 会等待
进程停止。不要用固定的 kill/restart 作为常规 reconnect 流程。

`query.session` 返回 transport、lobbyCode、connectionGeneration、role、
连接状态、远端人数和协议版本。会话操作都不是 replay-safe，不能复用旧请求 id。

`query.simulation` 的 `syncDiagnosticHistory` 和 `unityRandomTraceHistory`
按 `epoch` 保留跨重连的有界历史。`unityRandomObserved` 仅用于定位引擎/展示层
对进程级 Unity RNG 的消费，`unityRandomIncludedInOpinion=false` 明确表示它不属于
可由 deterministic baseline 持久化的协议状态。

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

先执行 `capabilities` 获取当前 Debug 构建实际支持的 queries、actions、tests
以及每个 action 的参数 schema。实体查询使用稳定选择器，不依赖对象名或 UI：

- `netId`
- `worldId`
- `cell`
- `prefab`
- `tag`

列表查询使用 `cursor` 和 `limit`，单页最多 200 条。

## 动作成功条件

action response 首先返回生产 packet 的 `packetHash` 和 `scheduled` 状态。CLI
随后在 host 与 client 查询 `query.action_receipt`。只有两端都报告相同的：

- `packetHash`
- `sequence`
- `scheduledTick`
- `executedTick`
- `afterHash`

且两端状态都为 `executed`，CLI 才返回 `state=verified` 和退出码 0。这条路径
复用游戏当前的 packet、host 调度和 deterministic dispatch，不建立第二套状态
修改接口。

`capabilities.actionCatalog` 会明确报告每个已发现的用户动作 packet：
`available=true` 才能调用；无法从稳定语义参数安全构造的动作会返回
`available=false` 和具体原因，不接受 raw packet、类型名、反射方法或任意 payload。

## 故障语义

主要错误码：

- `invalid_request` / `invalid_arguments` / `invalid_args`
- `invalid_operation` / `unsupported_operation`
- `invalid_selector` / `precondition_failed`
- `schedule_failed` / `execution_failed` / `verification_failed`
- `test_failed`
- `game_not_running` / `response_timeout`
- `request_id_conflict` / `interrupted_unknown_outcome`

如果游戏在 claim action 后、写 response 前退出，结果是
`interrupted_unknown_outcome`。不要盲目重放 mutation；先用新的只读 query 检查
实际状态，再决定是否发起新 action。每个新请求必须使用新 id，现有 request 和
response 不会被覆盖。
