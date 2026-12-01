# Agent Control CLI

AgentBridge 是面向开发与集成调试的本地 JSON mailbox。它不是网络服务，
不进入 Workshop 发布包，也不兼容旧的文本命令文件。

## 发布边界

Unity 端实现位于：

- `ONI_Together/DebugTools/AgentControl/`
- `ONI_Together/DebugTools/DebugMenu.AgentControl.cs`
- `ONI_Together/DebugTools/DebugMenu.AgentQueries.cs`

这些声明均受 `#if DEBUG` 保护。`scripts/oni_control*.py` 只属于仓库开发工具。
Workshop 打包器从[已验证的冻结构建](frozen_candidate_release_chain.md)读取 Release DLL，并按白名单添加元数据、许可证和翻译。Release 审计及打包检查拒绝 AgentBridge 类型、mailbox 标记、Python CLI 和调试符号。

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
python -m scripts.oni_control --target host --timeout 5 query state_hash_seals
python -m scripts.oni_control --target host --timeout 5 screenshot
```

参数也可直接写 JSON：

```bash
python -m scripts.oni_control --target host --timeout 5 query session --args '{}'
```

默认端点是本机 host（`--host local`）和 SSH 别名为 `mm` 的 client。
请在本机 SSH 配置中定义该别名，或用 `--host`、`--client`、
`--host-platform`、`--client-platform` 或对应 `ONI_CONTROL_*` 环境变量覆盖。
`--timeout` 同时限制 mailbox response 和 `action --verify` 的执行等待时间。

`--target both` 只允许 `capabilities` 与 `query`。action、screenshot
必须明确选择一个发起端。

## CLI 命令

`session` 命令把会话请求转换为 `action.session.*`，并持续查询
`query.session`，直到目标状态成立或失败。LAN 和 Steam 的参数形状不同：

```bash
# 从存档目录选择一个 host 存档，等待 HostLive
python -m scripts.oni_control --target host session host \
  --transport lan --address 0.0.0.0 --port 8080 --artifact-id <artifact-id>

# 输入本次测试大厅的密码。输入不会回显。
IFS= read -r -s -p 'Lobby password: ' lobby_password
printf '\n'

# 带密码开一个 LAN 大厅
python -m scripts.oni_control --target host session host \
  --transport lan --address 0.0.0.0 --port 8080 --password="$lobby_password"

# 用密码 join
python -m scripts.oni_control --target client session join \
  --transport lan --address <host-address> --port 8080 --password="$lobby_password"
unset lobby_password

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

### 游戏操作与实机对应

`session host --artifact-id` 选择游戏存档并进入联机主机流程；已经加载世界时省略
`--artifact-id`。`action tool.cell_range` 与游戏的挖掘等拖拽工具共用
`NativeToolProposalIngress.CreateCellRangeProposal`。操作后加 `--verify`，CLI 会等两端
执行同一条序列并比较同 tick 状态封印；不加时 `queued` 只表示本机入口收下了请求。

```bash
python -m scripts.oni_control --target client --timeout 30 action tool.cell_range \
  --args '{"action":"dig","cell_start":145763,"cell_end":145763,"distance_from_origin":0,"animation_delay":0,"priority_class":"basic","priority_value":5,"enabled_filters":[]}' \
  --verify
```

`action.world.speed` 使用游戏暂停按钮所属的 `GameplaySpeedProposal` 生产入口。
`paused` 暂停，`resume` 恢复暂停前的档位；切换三个速度档的界面入口尚未接入生产
Harmony 前缀，因此 CLI 暂不提供档位切换。
`query.world_speed` 还提供 `canonicalPaused`，表示已排序指令决定的共享暂停。它与本地对话框使用的暂停计数分开；实际物理冻结仍需格子与同刻状态摘要验证。当前实测见 [暂停与重入验证](validation.md#gameplay-observations)。

`query.world_speed` 读取游戏实际的 `SpeedControlScreen.IsPaused`、`GetSpeed()`
与 `Time.timeScale`。
操作返回 `queued` 时仍应查询两端的实际状态。

```bash
python -m scripts.oni_control --target host action world.speed --args '{"speed":"paused"}'
python -m scripts.oni_control --target both query world_speed
```

本次实机操作还遇到一个未覆盖的功能：打印舱的蓝图列表、选择复制人和物资包。
`Social/ImmigrationModule` 尚未注册到生产命令目录，缺少主机权威的精确 offer
快照和交付实现。CLI 不提供绕过这条生产路径的“直接生成复制人”命令；打印舱操作
仍由游戏界面完成，并需单独核对两端结果。macOS SSH 会话发出的 Quartz/AppleScript
输入在这次实机检查中没有到达游戏，不能把“系统事件已发送”当作 UI 操作成功。

2026-09-25 两机实机验收：客户端提交单格挖掘并使用 `--verify`，两端执行序列 7，
对齐的 326 个状态封印没有差异；目标格从实心砂岩变为氧气，两端 `tool_targets`
结果一致。随后两端加载相同 Debug DLL，客户端提交 `world.speed paused`（序列 10）
和 `resume`（序列 11），`--verify` 分别比较 36、92 个同 tick 封印，均无差异；
两端 `world_speed` 在暂停时同为 `paused=true, timeScale=0`，恢复后同为
`paused=false, timeScale=1`。主机游戏按钮单击暂停也通过同一命令路径，
`query.replay.lastExecutedSequence` 增加。该局随后在 tick 13740 发生状态哈希分歧，
所以这些结果证明已执行的动作对齐，不代表长时间运行已稳定。

端点参数仍使用 `--host`、`--client`、`--host-platform`、`--client-platform`
和对应的 `ONI_CONTROL_*` 环境变量。`--timeout` 限制 mailbox response、host
激活等待和 terminate 等待。

`session join` 不受 `--timeout` 约束，它有自己的门禁，**判据是"有没有推进"，
不是"用了多久"**：

- **无推进（`no_progress`，120 秒）**：连续 120 秒 `query.session` 的所有 join
  相关字段都没有前进过一步，才判失败。**前提是对端在应答**——对端死了或不应答
  由下面"会话等待期间的三种卡住"单独判，不会拖满这 120 秒。
- **总上限（`total`，600 秒）**：兜底，防止不断重启的 join 无限等待。

这样写是因为 Steam 的 lobby 解析本身就比 LAN 慢一大截，而且解析期间
`query.session` 观察不到任何变化——它没有"慢"和"卡死"之分。旧实现给连接阶段设了
30 秒墙钟，两次 Steam join 都在状态还是 `ClientJoining`/`ClientLoading` 时被判失败，
而它们在无人干预的情况下 10–15 秒后就 `ClientLive` 了。

CLI 认可的推进信号全部取自 `query.session` 实际返回的字段：`state` /
`worldLoadPhase` / `clientEpochState` 的有序推进、`connectionGeneration` /
`canonicalGeneration` / `clientCanonicalGeneration` 的递增、`inSession` 与
`isLive` 首次为真、`lobbyCode` / `role` / `transport` 首次绑定。推进是单调的：
两个读数来回摆动不会续租。generation 变小算一次新的 join point，会清空高水位并
续租一次；`restarts` 计在失败详情里。

失败详情返回 `lease`、`phase`、`lastProgressAgeMs`、`milestones`（走到过哪里）
和最后一次 `session` 读数。密码不匹配之类的**拒绝**不走这两道门禁——它们由
`failed` / `lastError` / 终态直接判 `session_failed`，很快返回。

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

当前 Debug AgentBridge 的 capability catalog 由运行时 Debug DLL 返回。以下是
**实机 `capabilities` 返回的完整列表**（两端一致）：

| 类别 | 名称 |
| --- | --- |
| 通用 | `capabilities`、`screenshot` |
| query | `query.bucket_layout`、`query.bucket_snapshots`、`query.cell_samples`、`query.desync_capture`、`query.grid_cells`、`query.integration_status`、`query.proposal_refusals`、`query.replay`、`query.save_artifacts`、`query.session`、`query.state_hash_seals`、`query.tool_targets`、`query.world_speed` |
| action | `action.tool.build`、`action.tool.cell_range`、`action.world.speed`、`action.session.host`、`action.session.join`、`action.session.terminate`、`action.diagnostics.desync_capture`、`action.diagnostics.desync_report`、`action.diagnostics.watch_cells`、`action.ui.open_lobby`、`action.ui.simulate_invite` |

`query.bucket_layout` 报告五个 sim bucket 组里每个 bucket 的 frame 归属与 entry 数，
外加组游标 `nextUpdateIndex` / `nextBucketFrame` / `accumulatedTime`。它只读，不接受参数，
`placements` 已按序排好，两机的列表可以直接逐行 diff。用途是判定"两台机器把同一个 bucket
放进了不同的 frame"——那意味着托管 updater 在不同 sub-tick 上被派发。没有加载世界时返回
`runtime_unavailable`。

但这个查询是**未对齐**的：两台机器在不同瞬间领到请求，所以它分不清"真的分歧"和
"看的时刻差了一点"。要判定 bucket 轴本身，读 cell watch 在同一个
`StateHashCollector.Collect` 封印里采的那份：每次封印的 `buckets[].slotDigest`
是该 rate 全部 bucket 的 `name|owner@frame` 行集合的 FNV-1a（`buckets[].buckets`
是行数），最早两次封印额外带上 `slots` 全量行。行里不含 entry 数、也不过滤空 bucket，
所以它只回答一个问题：同一个 updater 在两机是不是被派发在同一个 sub-tick 上。
两机在同一 canonical tick 上 `slotDigest` 全等，就是 bucket 轴规范化的直接证据。

`query.cell_samples` 和 `query.bucket_snapshots` 是**两次读**，取的是同一批封印。
拆开不是为了方便：控制 CLI 对超过 1 MiB 的响应是整份拒收，一次实测量到 1,439,773
字节，代价是整轮采样全废而不是超出的那部分。cell_samples 里每一项都由声明常量定界
（环容量 128、最多 8 个 cell、16 条 grid band、5 个 sim rate、详细行预算 8），所以它
的大小可以在开跑之前算出来，headless 套件里 `VerifyTheSampleDumpStaysUnderTheControlResponseCap` 就是按字段逐个计价再乘上这些常量算的——新加一个字段而没有计价，测试直接红。
`bucket_snapshots` 不行：一份 snapshot 是每个 bucket entry 一行，没有任何声明常量能兜住，
所以它在**读取时**自己按 768 KiB 字节预算裁剪，从锚点最远的那份先丢，并把 `dropped`
一起返回——少了几份是能读出来的，不是静默的。

`query.grid_cells` 是第三次读，取的还是同一批封印。它按 band 报**可动质量**——
`fluidMass` / `fluidCells` / `heavyCells`（>=100 kg 的格子数，把气体排除掉）——外加每个
band 最重的 8 个非固体格子，一行 `cell:element:milligrams:millikelvin`。整数，不是浮点
字符串：没有 culture 决定小数点，两机的报告直接相减就行。

同一条封印记录里还有 `solidMass` / `solidCells`：**实测的固体那一侧**，不是
`bandMass - fluidMass` 推出来的。band 12 那一步（tick 420-450 之间一次 -74.2 kg，之后
永久持平）此前是靠这个减法归给固体的，而两个上报数相减会把两边的舍入都带上。现在
`fluidMass + solidMass == bandMass`、`fluidCells + solidCells == bandOccupied` 是单机
就能自查的恒等式。

`query.grid_cells --args '{"band": 12}'` 会在响应里多出 `solidDump`：**该 band 全部固体
格子的实时清单**，行格式与上面那 8 行完全相同（`cell:element:milligrams:millikelvin`，
按 cell 升序，两机逐行相减）。选择器是严格的——多一个不认识的字段就返回
`invalid_selector`，因为一个"格式正确但没有 dump"的响应在两台机器上读起来正好像"这个
band 没有固体格子"。band 上限是 16，行数上限 `SolidDumpRowLimit=6144`（240x380 的 band
是 5,700 格，全固体也放得下），超了在 `dropped` 里报出来。

这一份是**实时取的，不在封印里**，理由要说清楚：封印里那些是可动质量，每 tick 都在动，
两机差一瞬间读就会读出一个不存在的差异；固体格子只在离散事件（挖、建、熔、冻）时变，
而要读的那一步是"发生一次就再也不动"。而且它不要求你相信这一点——`solidDump` 自带该
band 的 `solidMass` / `solidCells`，先跟最新那次封印的同两项对上再看行；对不上就说明两次
读之间落了一次挖掘，这份 dump 是过期的，而不是分歧。

`solidWrites` 是第三件东西：**会改动固体质量的游戏侧写入**，按 canonical tick 和 cell 记。
行格式 `tick:cell:element:milligrams:millikelvin:operation`，operation 0 是 `SimMessages.Dig`，
1/2/3 是 `SimMessages.ModifyCell` 的 `None` / `Replace` / `ReplaceAndDisplace`。

选这两个入口是有取舍的，取舍写在这里：`ModifyCell` 是**唯一的漏斗**——
`AddRemoveSubstance`（两个重载）、`ReplaceElement`、`ReplaceAndDisplaceElement`、
`ModifyMass` 全部化约到它（已对 U59 的 Assembly-CSharp 逐个核过，headless 里有 IL 级
检查钉住）；`Dig` 是唯一不经过它就能移走一个固体格子的消息。代价是**拿不到调用者的名字**：
每个 wrapper 都带一个 `CellEventLogger` 事件（`WorldDamageDelayedSpawnFX`、`ConstructTile`
这些），而每个 wrapper 在调 `ModifyCell` 之前都把它丢掉了。选覆盖率而不选归因——
一行只在一台机器上出现，(tick, cell, element, mass) 已经把事件定死了；而漏掉的写入是找
不回来的。

界限有两道，都会报出来：`IsSolidWrite` 只放行"目标格现在是固体"或"写进去的元素是固体"的
调用（落水每 tick 上千次调用两条都不满足，代价是一次数组读），`RowsPerTickLimit=64` 是
单 tick 配额（陨石雨一 tick 能写几百格，没有它一个 tick 就能把整个预算花光、把那一步盖
掉）。`saturatedTicks` / `saturatedRows` / `unstamped` / `dropped` 四个计数分开报——被截断
的 tick 和安静的 tick 结论正好相反。保留预算按 `CanonicalSealDistance.Of` 花（离 anchor
最远的先丢），不是按本进程先看到几行。

`saturatedTick` 是**第一个**撞到配额的 tick 号（没撞过是 -1）。只报个数会让读的人在
上千个 tick 的封印里逐个翻；报了 tick 号就只剩一次封印要看，而这个字段不花什么。

`burst` 是**写得最多的那一个 tick 的独立记录**：`tick` / `count`（那个 tick 的真实写入
数，不是留下的行数）/ `rowLimit` / `truncated` / `rows`（最多 `BurstRowLimit=256` 行，
格式和上面完全一样）。它存在的理由：实测里 host 有一个 tick 拒收了 930 行固体写入而
client 一行没拒，那是个计数，点不出任何一个 cell。要看那些行不能去调大
`RowsPerTickLimit`——那道闸每个保留 tick 都要付，而这份记录只付一次。取"最多"而不是
"第一个撞线"，因为 65 次写入和 1000 次写入都叫"撞线"，只有一个是那个事件。
`truncated` 不能省：256 行里装 256 次写入和 256 行里装 994 次写入，结论相反。
join point 之前的 burst 会被丢掉，和保留行同一条规则——joiner 那时候还没在跑这个世界。

`elements` 是**行里那个元素下标的名字表**，`{"29": "SlimeMold", ...}`，`elementsDropped`
是超出 `ElementLegendLimit=64` 之后没能收进来的下标数。下标不是名字：
`ElementLoader.FinaliseElementsTable` 是在读完所有 yaml 和所有 mod 之后，先按相态、再按
元素 hash 排的序，所以下标是**这套已加载元素集合**的坐标而不是元素的属性——开着 Spaced
Out 时 29 是 SlimeMold，只有本体时同一个 29 是 Polypropylene。名字放在行**旁边**而不是
行**里**：同样几个元素反复出现，一张表一个元素一条，写进行里则是 1,024 条保留行加 256
条 burst 行每条各付一次。两机的 `elements` 在同一个下标上给出不同名字，本身就是一个比
质量分歧大得多的发现——那说明两边根本不是在比同一个元素。

tick 戳只取 **PostExecution** 封印：client 每 tick 只封一次（执行后），host 还会在创世时
封一次 PreExecution，任何一次封印都取的话两机的行会整场差一个 tick。所以一行的 tick 读作
"这台机器提交这次写入时最后封印过的 canonical tick"，两边同一条规则。

为什么要单开一个查询：cell_samples 的投影是 912,082 字节，上限 1 MiB 再扣 128 KiB 余量，
只剩 5,422 字节，而里面每个字段都要乘 128 次。16 个 band × 8 行大约是每次封印 5 KB，
放不进去，而 CLI 是整份拒收——挤进去的代价是验收读数一起废掉。所以行留在自己的响应里，
自带 768 KiB 预算和 `dropped` 计数；保留 32 次封印的总量、其中最早 4 次带行，都按同一条
canonical 顺序（join point 之后按 tick 升序）来花，不是按本进程先采到哪几次。

`samples[].grid.bandFluidColumn` 与 `bandFluidRow` 成对，是同一批非固体质量的列质心
（百分之一列，整数；band 里没有可动质量时是 -1）。band 是横条，本身就说了是哪 24 行，
说不出是 240 列里的哪一列——band 12 的偏差是恒定的（37 次配对封印上 102 kg，总漂移
1.3 kg，两机 occupied 格子数相同），行质心对它没有反应，列质心动了就说明地方在哪。

环容量从 256 降到 128 丢的是同一采样步长下的跨度，不是分辨率，也不是验收读数本身
（那读数是 join point 处的一对样本，环保留的正是最新的那些）。需要长跨度就调
`intervalTicks`（上限 600），用分辨率换跨度。

`samples[].navigators.rows` 每行是
`id|prefab|world|cell|navType/moving|chore#id|calories|machines@dwell/<N>e<M>l`。
末段是这次读数的**来源计数**：`N` 个 state machine 实例的 dwell 戳是在进入状态时打的
（`StateMachine.BaseTransition.Register` 的 postfix），`M` 个是被读的时候才补打的。
两者不必加起来等于 `machines`——完全没有记录的实例两边都不算。

这个区分是可证伪的：进入时打的戳，两机在同一 canonical tick 进入同一状态就必然是同一个
数，dwell 必须逐位相等；补打的戳是"谁先问就从谁那一刻算"，两机没有理由在同一 canonical
瞬间去问。所以 join point 之后 dwell 还在差的那些 navigator，如果正好就是 `M` 不为零的
那些，残差就被定位并且被 bucket 周期界住了；如果不是，这条假设当场作废，读数本身会说
下一个该看哪里。实测：只有 tag / event transition 会走到那个 postfix，`.Transition(...)`
这个最常用的写法根本不注册 transition，所以 `M` 大不代表出错。

`action.tool.*` 的 `submissionKind` 是 `ProposalIntent`，`action.session.*` 和
`action.diagnostics.*` 是 `SessionActivation`。这个区分不是标注：只有
`ProposalIntent` 会进入模拟并推动执行游标，所以也只有它能被 `--verify` 验证。

`action.tool.*` 由 catalog 统一分派：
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
  --host mm --client mm --timeout 5 query integration_status
python -m scripts.oni_control --target both \
  --host mm --client mm --timeout 5 capabilities
```

联机 activation 的正确实现顺序必须由 production root 统一拥有：菜单期 arm fresh host、同一 capability 进入 native load slot、
spawn 后完成 host fence、首个 native tick capture 后组装 session generation、再启动 typed host/client transport。

**这条链现在是闭合的**：LAN 与 Steam 双机实测，host 到 `HostLive`、client 到
`ClientLive`，`query.session`、`query.replay`、`query.state_hash_seals` 三个查询在
两端都返回真实数据。端口未安装时 `query.session` 仍然返回 `runtime_unavailable`，
那是正确的 fail-closed 结果，不是允许改成旧文本命令的理由。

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
action 的参数 schema。除 `tool_targets` 外，当前只读 query 不接受参数。

`tool_targets` 读取已加载殖民地的格子内容，不修改模拟。默认返回镜头中心附近
半径 8 格的矩形，最多 289 格；也可用 `{"cells":[123,124]}` 指定最多 32 个
不重复的有效格子编号。返回网格宽高、镜头中心和各格子的坐标、世界、物质、
质量、可见性、实体格/地基状态、建筑名、施工计划以及挖掘标记。

先读取真实格子，再提交操作，最后在两端按相同编号回读。例如挖掘后检查
`digPlaced=true`，取消后检查它恢复为 false。执行序号前进但格子未发生预期变化，
不能单独算作玩法验收通过。主菜单或网格尚不可读时，该查询明确返回不可用。

`integration_status` 返回运行时集成状态。

`save_artifacts` 直接读取 production root 的 host 存档目录；不可读取时返回
`runtime_unavailable`。

`session` 直接读取 activation owner 和 runtime status，返回
`availability`、`activationState`、`state`、`inSession`、`role`、`transport`、
`lobbyCode`、`lobbyPasswordRequired`、`worldLoadPhase`、`worldLoadSettle`、
`canonicalGeneration`、`clientCanonicalGeneration`、
`connectionGeneration`、`clientEpochState`、`clientTerminal`、
`clientTransportFaultCause`、`clientTransportState`、`clientTransportEndReason`、
`clientTransportEndDebug`、`clientTransportConnectionDescription`、`isLive`、
`pending`、`pendingDetail`、`failed`、`lastError`、`teardownComplete` 和 `detail`。
`connectionGeneration` 用于 client join 的进度判断；值缺失时返回 JSON null。
（reconnect 整棵子树已删除，每次 join 都是一次全新 admission。）
`lobbyPasswordRequired` 见下面的"大厅密码"一节。

`worldLoadSettle` 是 joiner 等待 live bucket graph 那一段的进度串；没跑过这个等待时
为 JSON null。**它存在的理由就是那一段里别的字段全都不动**：`state`、
`worldLoadPhase`、`clientEpochState` 一起停在原地，于是"joiner 在等"和"joiner 没了"
在门禁眼里长得一模一样。看到它在变就是 joiner 还在干活，看到它冻住就是没有。

这张字段表就是 join 门禁能读到的全部。它不返回 `transportConnected`、
`syncPhase`、`snapshotGeneration`、`appliedThrough`、`progressRevision` 之类的字段
——那批字段随 reconnect 子树一起删掉了。任何按"推进"判断 join 的工具都必须只用
上面列出的字段：CLI 的 join 门禁曾经消费那批已删除的字段，于是永远读不到一次推进，
静默退化成一条 30 秒墙钟。

`replay` 需要已安装的 `IReadOnlyQueryPort`。**该端口现在由 production
composition 安装，两端实测均可用**，返回 `availability`、`canonicalGeneration`、
`lastAppliedTick`、`lastExecutedSequence`、`stateHash` 和 `detail`。

注意区分两种"不可用"，它们的响应形状不同：

- **端口没装**：整个查询 fail-closed，`ok=false` + `runtime_unavailable`。
- **端口装了但没有绑定联机角色**：`ok=true`，而 `availability="Unavailable"`、
  `canonicalGeneration=null`、`stateHash=null`、`detail="no multiplayer role is
  bound."`。

判断"能不能拿这条数据做结论"要看 `canonicalGeneration` 是不是 null，不能只看
`ok`。CLI 不生成伪造的 replay 状态。

`lastExecutedSequence` 是这条链上唯一的**语义执行回执**读侧：它是该 simulator
真正执行到的命令前缀，只在目标解析、执行和状态校验都成功后才前进。它不是
"已入队"，也不是"已收到 packet"。两端各读一次并锁步比较，是判断一个动作是否真的
过线的方式。

`state_hash_seals` 返回最近的逐 tick state hash 封印，用于两机比对：

```json
{
  "canonicalGeneration": 4,
  "count": 176,
  "seals": [
    {"canonicalGeneration": 4, "tick": 41, "lastExecutedSequence": 16,
     "phase": "PostExecution", "combined": "a1b2c3d4e5f60718",
     "contributors": {"...": "..."}, "observations": {"...": "..."}}
  ]
}
```

`contributors` 的 digest 截断为 16 个 hex 字符，`observations` 截断为 8 个——
1024 条封印乘完整 digest 会撑爆 1 MiB 响应上限，而 observations 现在每条封印有
15 项（1 个注册游标 + 13 个抽样窗口 + 1 个抽样计数向量），是这个通道里最大的一笔。`combined` 是上线
的那一个；`contributors` 和 `observations` 是分项，wire 上只带 combined，所以出现
分歧时这里是唯一能说清**哪一个贡献者**发散的地方，而各贡献者指向互不相关的原因。

`rng/00`…`rng/12` 是每个 canonical tick 内 13 个 UnityEngine.Random 播种窗口
收尾时的状态：`rng/00` 是 native frame 自己的窗口（含 UnsafeSim200ms 的抽样），
`rng/01` 起是各个 sim sub-step。每个窗口开头都会重新播种，所以窗口之间互不传染
——不一致的那几项就精确地指出**哪几个 sub-step** 的抽样序列不同，而不是整个
tick。它们只记录、不参与 `combined`：目前仍有无法打补丁的表现层抽样（`Game` 的
FX spawner 是编译器生成的 lambda），放进判定会把一次镜头移动变成掉线。

`rnc` 是同一个 tick 里**每个窗口的可计数抽样次数**组成的向量的 digest。窗口状态
不同只有两种原因：抽样**次数**不同，或次数相同而**种类**不同（每个 Random 入口
推进状态的方式不一样）。这两者指向的方向相反——次数不同说明两端跑了不同的代码，
种类不同说明同一段代码走了不同分支——单看 `rng/NN` 分不出来，`rnc` 就是缺的那一半。

读法是不对称的，必须记住：**`rnc` 不同**是两端跑了不同代码的证据；**`rnc` 相同而
`rng/NN` 不同**什么都不能证明。原因是覆盖率：`UnityEngine.Random` 里只有
`Range(int,int)` 和 `insideUnitCircle` 有托管方法体，可以打补丁计数；`value` 和
`Range(float,float)` 是 InternalCall，没有 IL，Harmony 无从下手。按两个游戏程序集
统计，游戏一共只调用这四个入口——`Range(int,int)` 203 处、`Range(float,float)`
115 处、`value` 56 处、`insideUnitCircle` 2 处——所以计数覆盖 376 个调用点中的 205
个，剩下 171 个看不见。

它是一项而不是十三项，纯粹是预算：一条封印实测 548 字节，环形缓冲区存 1024 条，
控制 CLI 拒绝超过 1 MiB 的响应。13 个窗口状态已经占掉每封印 260 字节，只剩 96
字节，而 13 项计数要 247 字节。测量本身仍然是按窗口的（payload 就是整个向量），
被合并的只是渲染。

### 按模拟时刻配对，再检查命令顺序和状态

**两端按 `(canonicalGeneration, tick, phase)` 配对，再分别比较
`lastExecutedSequence` 和 `combined`。** 同一模拟时刻必须执行相同的命令前缀，
并得到相同状态。把执行序号放进配对键，会让序号不同的两条记录无法配对；
只要另一个时刻相同，旧比较器就可能跳过分歧并报告通过。

- `canonicalGeneration`：tick 编号在每次 rehost 后从 1 重新开始，跨 generation
  比较同一个 tick 号会凭空造出分歧。验收期间就发生过：host 侧 563 条记录里，
  generation 边界只表现为 index 535 处 tick 号变小。
- `phase`：`"PreExecution"` 或 `"PostExecution"`。一个 generation 的**首个 tick 会被
  封印两次**——跑之前一次（pre-CUT hash），跑完一次（completion hash）。两个生产者
  用的是同一个 genesis sequence，所以这两条封印的 tick **和** `lastExecutedSequence`
  必然相同，只有 `phase` 能把它们分开。普通 tick 只有 `PostExecution`。

少了 `phase`，这一对里必然有一条被悄悄丢掉。实测 generation 2 和 5 都各带了这样
一对：tick 1 / sequence 1，`combined` 不同。老的比对按 tick 建索引，留下后到的那条，
再拿它去和对端随便一条比——不是报错，是**少比一条还说自己比过了**。

同一端在相同 generation、tick、phase 下返回两条记录时，`--verify` 直接失败。
即使它们的执行序号不同，也不能丢掉一条继续验收。

### `query.proposal_refusals`：权威拒绝的读侧

`proposal_refusals` 返回**本机自己提交的提案被权威拒绝的记录**，最多保留最近 64 条：

```json
{
  "count": 1,
  "refusals": [
    {"ordinal": 7,
     "proposalId": "tools.cell-range.proposal.v1",
     "causalKey": "agent-control.tool.cell_range:01Jdemo",
     "reason": "InvalidCommand: Tool priority is invalid."}
  ]
}
```

**按 `causalKey` 关联，不要按 `proposalId`。** `proposalId` 是冻结注册项的名字，同一个
action 的每一次提交都共用它，分不开两次提交；`causalKey` 由提交方生成，随提案上行、
随拒绝原路返回，只有这一次提交带着它。`action.*` 的 queued 回执里就有它。

`ordinal` 在本进程内单调递增，用来区分"这条拒绝是我提交之后才出现的"和"它本来就在那"。

host 自己提交的提案不会走这里：host 是权威，它的拒绝是同步的，直接以
`precondition_failed` 返回。这个查询存在是为了 client 提交的那一路——权威在对面，
拒绝是一条异步回程消息。

## 动作成功条件

`action.tool.build` 和 `action.tool.cell_range` 提交一个 typed proposal，成功
response 返回 `correlation`、`proposalId`、`causalKey`、`state=queued` 和
`scope=intent_port`。

**`queued` 和"已执行"是两件不同的事实，不要把前者当验收结论。** `queued` 只说明
提案被本端 intent ingress 接收了（RWMT 语言里的"提案已受理"），它既不表示 host
已排程，也不表示任何一端已经执行。

加 `--verify` 才读第二件事实——语义执行回执：

```bash
python -m scripts.oni_control --target host action tool.cell_range --verify \
  --args '{"action":"dig","cell_start":200,"cell_end":200,"distance_from_origin":0,
           "animation_delay":0,"priority_class":"basic","priority_value":5,
           "enabled_filters":[]}'
```

它在**提交之前**先读两端 `query.replay` 的执行游标，提交之后轮询到两端
`lastExecutedSequence` 都越过提交前的较高者、且停在同一个值，再读两端
`query.state_hash_seals` 按 generation、tick、phase 配对，检查执行序号和
`combined` 都相同。全部成立才把 `state` 改写为
`executed`，并带上 `sequence`、`verifiedRoles`、`executionCursors`（两端各自的
before/after）和 `stateHashAgreement`（比对了多少 tick）。

`stateHashAgreement` 报 `comparedSeals`（按模拟时刻及阶段配上的封印条数）、
`comparedTicks`（这些封印覆盖多少个不同 tick）、`firstTick` / `lastTick` 和
`mismatches`。**注意 `comparedSeals` 可以大于 `comparedTicks`**：首个 tick 的
pre/post 一对算两次比对，这正是它们不该被合并成一条的原因。

`mismatches` 的每一项都带 `canonicalGeneration`、`tick`、`phase`、
`hostSequence`、`clientSequence`，以及 `host`、`client` 两端的状态摘要。
执行序号不同会返回 `command_order_mismatch`；序号相同但状态不同会返回
`state_hash_mismatch`。

任一端出现两条 generation、tick、phase 相同的封印时，`--verify` 以
`verification_failed` 失败，不会
排除后继续——那说明 collector 产出了读者无法区分的东西。封印完全没有 `phase` 字段
时错误会直接说明该游戏构建早于这个判别字段，也就是该换 DLL 了。

**选 `cell_start` / `cell_end` 时注意世界边界。** 两个角落 cell 相距太远时，
`tool.cell_range` 会被 `precondition_failed: Native cell-range ingress crossed
world boundaries` 拒绝。这不是缺陷，是入口在拒绝一个跨越两个世界的框选。Spaced
Out 星群里各世界在 **cell 索引空间**上挨得比直觉近得多：实测两角相距超过约
10–14 就会触发。做区域操作时先用小框，需要更大范围就拆成多次提交。

**被权威拒绝的提案以 `proposal_refused` 结束等待，不会拖到超时。** 提交之后
`--verify` 除了轮询两端的执行游标，还轮询提交端的 `query.proposal_refusals`，按
`causalKey` 认领属于这一次提交的拒绝；认领到就立刻带上权威的原话失败：

```json
{"ok": false, "error": {
  "code": "proposal_refused", "retryable": false,
  "message": "the authority refused this proposal: InvalidCommand: Tool priority is invalid.",
  "details": {"submitter": "client", "causalKey": "agent-control.tool.cell_range:01Jdemo",
              "proposalId": "tools.cell-range.proposal.v1",
              "reason": "InvalidCommand: Tool priority is invalid."}}}
```

这不是 `verification_*`：验证没有失败，它读到了一个明确的裁决；被拒的是**动作**。
按 rwmt 的模型，权威拒绝掉的 Intent 是有裁决的，缺的只是执行——所以不能把它当成
"回执没来"。这条路以前的表现是 `verification_timeout`：从 client 提交一个
`priority_class=top_priority`+`priority_value=9` 的 `tool.cell_range`，host 立刻拒绝
并把原因送回了 client，CLI 却等满预算然后报"没有推进"。同一个提案从 host 提交，
一直都是同步的 `precondition_failed`，带着同一句原因。

`--verify` 需要两端都可达，所以它是显式开关而不是默认行为；不加时 CLI 只报告
它真正掌握的事实，也就是 `queued`。几条边界：

- 只有 `submissionKind=ProposalIntent` 的 action 能验证。对 `session.*` 或
  `diagnostics.*` 使用 `--verify` 会在**提交之前**以 `verification_unsupported`
  拒绝——不会先改状态再说验不了。
- `query.replay` 不可用时同样在提交之前以 `verification_unavailable` 拒绝。
- `query.proposal_refusals` 读不到时同样在提交之前以 `verification_unavailable`
  拒绝：读不到拒绝，"被拒"和"没动静"就是同一个观测，而这正是要修的东西。
  这次读取顺带记下水位线，之后只认水位线之上的新记录。
- queued 回执里没有 `causalKey` 时返回 `verification_failed` 并直说：认不出回来的
  裁决属于谁，每一次拒绝都会退化回超时。
- 两端没有共同的封印 tick 时返回 `verification_failed`。没有可比的 tick 就什么都
  没证明，这种情况不能报成功。
- 执行序号不一致返回 `command_order_mismatch`；序号相同但状态不一致返回
  `state_hash_mismatch`。两种错误都带上前 16 条分歧。
- 动作在途中 canonical generation 变了（比如同进程 rehost），提交前后的游标不可比，
  返回 `verification_failed`。

游标前进本身**不能**单独证明"是这一个提案推动了它"——并发的另一个动作同样会推动
它。所以两端的 before/after 游标都原样带在结果里，由使用者判断，而不是由 CLI 断言。

`action.session.host`、`action.session.join` 和
`action.session.terminate` 返回 `code`、`state`、`detail`；若 activation port 不可用，
返回 `runtime_unavailable`，参数或运行时前置条件不满足时返回 `invalid_args` 或
`precondition_failed`。这条边界保持所有状态修改经过现有 typed ingress。

`action.diagnostics.desync_report` 按需写出 desync 诊断包，返回
`{"directory": "<写入目录>"}`（未绑定时为 `"(unbound)"`）。它不接受参数，两端各写
各的目录。它存在的意义是让这条路径在**不是**事故现场的时候也被走一遍。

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

密码不匹配时 host 回一条 refusal，joiner 以 `HostRefusedAdmission` 失败并带上原因，
不会拖到 30 秒的 admission deadline。CLI 侧实测约 6–7 秒返回
`session_failed`，`detail` 为 `transport fault: HostRefusedAdmission: ...`。
（这是穿过 mailbox 轮询测到的墙钟；CLI 看不到模拟帧，所以这里不声称"第几帧"。）两端
Player.log 都会出现同一句 `the lobby password does not match this host's lobby
password.`

`query.session` 增加 `lobbyPasswordRequired`：当前会话的大厅是否设了非空密码
（不在会话中时为 JSON null）。它只回答"要不要密码"，不回答密码是什么。当前没有大厅
浏览器 UI，这就是读侧的全部。它描述的是**当前会话**，所以退出会话后应当回到 null；
不要拿一次失败 join 之后的读数去推断下一次要不要带密码。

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
- 会话对端存活：`peer_process_gone`（对端游戏进程没了）、
  `peer_unresponsive`（进程还在但 mailbox 长时间不应答）
- `--verify` 专有：`verification_unsupported`（提交类型不进模拟）、
  `verification_unavailable`（`query.replay`、`query.state_hash_seals` 或
  `query.proposal_refusals` 读不到）、
  `verification_timeout`（两端没有都越过提交点，**且没有属于这次提交的拒绝**）、
  `verification_failed`（没有共同封印 tick、generation 在途中变了，或 queued 回执
  没带 `causalKey`）、`command_order_mismatch`（同一模拟时刻执行序号不同）、
  `state_hash_mismatch`（执行序号相同但状态不同）
- `proposal_refused`（不可重试）：权威明确拒绝了这个提案，`details.reason` 是权威的
  原话。它**不是** `verification_*`——验证成功地读到了一个裁决，被拒的是动作本身。

`verification_unsupported` 和 `verification_unavailable` 一定在动作提交**之前**
返回：验不了就不动手，而不是先改状态再报告验不了。

### 会话等待期间的三种"卡住"

`session host` / `join` / `terminate` 在等待期间会把三件不同的事分开报，不再一律
按"没有推进"结账：

| 现象 | 错误码 | 何时判定 |
| --- | --- | --- |
| 对端游戏进程没了 | `peer_process_gone`（不可重试） | 下一次轮询，约 0.1 秒 |
| 进程还在，但 mailbox 一直不应答 | `peer_unresponsive`（可重试） | 静默 90 秒 |
| 在应答，但 join 没有推进 | `session_timeout` / `lease=no_progress` | 无推进 120 秒 |

第一条不需要额外探测：`MailboxClient.call` 每次发送前都做一次真实进程检查
（`pgrep`，远端走 ssh），所以进程一没就是下一跳的 `game_not_running`。此前这个信号
被吞进 `lastQueryError` 一直重试到预算耗尽，于是"对端在 t+3 秒就死了"被报成
"120 秒没有推进"——字面为真，但说的不是发生过的事。

失败详情带 `peer`、`target`、`silenceMs`，用来把"死了"和"慢"分开读。

如果游戏在 claim action 后、写 response 前退出，CLI 可能报告
`interrupted_unknown_outcome`。不要盲目重放 mutation；先用新的只读 query 检查
实际状态，再决定是否发起新 action。每个新请求必须使用新 id，现有 request 和
response 不会被覆盖。
