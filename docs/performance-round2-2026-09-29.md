# 网络与同步性能优化，第二轮 — 2026-09-29

本轮在上一轮优化之上继续处理长日志查询、权威消息重复编码，以及主机按墙钟安排模拟步数时丢失帧时间余量的问题。自动检查已通过，组合版本的双机 LAN 验收记录与原始基准保存在独立证据目录。

## 测量结果

### 长会话日志

日志承诺值（commitment）包含代际、序号和前缀摘要，用于检查已记录消息的内容与顺序。

同一测试驱动分别加载上一轮最终 DLL 和本轮候选 DLL，交替运行各 5 个独立进程，取中位数。查询计时不包含构建日志、追加帧和恢复，也不包含实际网络或游戏加载。

| 100,000 个历史帧中的查询 | 原来耗时 | 本轮耗时 | 原来 → 本轮托管分配 |
| --- | ---: | ---: | ---: |
| 查找末尾 commitment | 229.200 µs | 0.063 µs | 88 → 0 B |
| 读取末尾 4 帧 | 200.883 µs | 0.842 µs | 200 → 112 B |
| 捕获末尾 4 帧的回放字节 | 536.044 µs | 0.186 µs | 3,304 → 112 B |
| 读取末尾之后的空尾部 | 207.269 µs | 0.095 µs | 144 → 56 B |

2,000、20,000、100,000 帧三组实验中，旧版扫描成本随历史增长；本轮查询直接定位后，仅处理实际返回的记录。绝对微秒数字受 JIT、缓存和计时噪声影响；主要结论是移除整表扫描，并降低尾部结果的分配。所有实验的 head commitment、返回序号、字节摘要、空尾部和 membership 结果相同。

`AuthoritativeCommandJournal` 依照已有的连续序号不变量，采用序号差定位。membership 为 O(1)，返回 k 条尾部记录为 O(k)。查询仍核对完整 commitment 和代际；恢复路径仍逐帧校验。差值计算避免在初始序号接近 `long.MaxValue` 时做加法。返回独立只读列表，后续追加不会改变已有结果，字节对象保持不可变。

本轮没有裁剪历史，因此日志保留内存仍随运行时间增长。优化主要服务于长会话的重连、检查点与尾部回放查询，不能将表中倍率换算成整局 FPS。

### 权威消息编码

同一驱动执行实际生产 factory、客户端 decoder 与公共 frame 构造器，运行于 macOS ARM64、.NET 8.0.29 Debug。每次创建新的生产 envelope 的两项主要结果如下：

| 实际生产路径 | 原来分配 | 本轮分配 | 减少 |
| --- | ---: | ---: | ---: |
| 主机创建 tick-start 权威帧 | 6,488.49 B/次 | 3,232.24 B/次 | 50.2% |
| 客户端解码并验证 tick-start 帧 | 5,808.49 B/次 | 3,840.36 B/次 | 33.9% |

另外，在已经使用过的同一 envelope 上重复运行公共 frame 构造校验，32 B、4 KiB、64 KiB 正文分别从 2,632、35,467、527,023 B/次降至 64 B/次。这三项专门隔离缓存命中的成本，不能当作普通整帧发送或接收的分配。

`CanonicalAuthorityEnvelope` 只缓存自身不可变字段生成的编码字节及 commitment。factory 原来至少四次编码同一 envelope，现在首次生成后复用。公共构造器继续逐字节比较外部输入和完整 commitment；decoder 继续重新解析、对照 envelope 与校验 typed body；journal 和 receive cursor 仍核对精确的当前 prior。

codec 每次仍检查 protocol、schema 和自己的最大尺寸，缓存不会让宽松 codec 绕过严格实例。原有四参数 `JournalCommitmentCodec.Append` 保持原行为。旧版固定向量、四组 wire/commitment SHA、所有单字节变异和截断、相同摘要但不同字节的输入、错误 prior 及 64 个并发读者都有验证。

每个 envelope 增加两个引用字段，64 位下为 16 B 引用存储，具体对象大小受对齐影响。没有全局缓存或逐对象锁、字典、Lazy、委托。frame 的既有字节与 commitment 属性和缓存引用同一实例，因此不会长期保存第二份完整编码。并发首次访问可以临时重复计算，最终只发布一份不可变结果。

本项降低编码处理与托管分配，传输的权威消息字节数保持一致。短耗时实验没有换算成 Unity 帧率或 LAN/Steam 延迟。

### 主机节拍

原来的公式在每次执行后从实际帧到达时间重新等待整个间隔，丢掉帧超时的余量。这会让稍大于一帧的计划退化成隔帧执行。

同一 60 秒理想帧时间序列、相同 float32 计划值，比较旧公式与真实生产 `HostTickPacer`：

| 计划步长 / 受控渲染频率 | 原来 tick/s | 本轮 tick/s | 原来 → 本轮名义模拟时间 / 墙钟时间 |
| --- | ---: | ---: | ---: |
| 17.1 ms / 60 Hz | 30.000 | 58.467 | 0.513000 → 0.999780 |
| 17.1 ms / 144 Hz | 48.000 | 58.483 | 0.820800 → 1.000065 |
| 133 ms / 60 Hz | 7.500 | 7.533 | 0.997500 → 1.001933 |
| 17.1 ms / 30 Hz | 30.000 | 30.000 | 0.513000 → 0.513000 |

这是调度准确性实验，渲染频率作为输入给定。首次 tick 可以立即执行，统计窗口有最多一个 tick 的边界误差。名义推进量只适用于实验中持续运行的模拟；暂停时协议 tick 继续，而原生输入为零，不能用协议 tick 数推算世界推进。

调度器保留普通帧超时余量，每次 native invocation 仍最多执行一个 tick。同一时间戳不重复执行；长卡顿最多保留一个 tick 的追赶额度，不使用多步追赶循环。冷启动、主动 hold/unarmed、会话 Reset 的 finally，以及成功安排 join point 后的加载入口都会清除余量；拒绝 join point 不改变正常节奏。队友限速间隔增大时给予完整的新预算，原有减速公式与四倍上限保留。

本轮不修改已执行首帧的 timing facts，也不重选 native plan。启动首帧影响计划步长的问题仍待独立的主机 cadence 策略处理。低于目标 tick 频率的机器仍受每帧一个 tick 的上限限制；改善这一点需要另行设计多步执行或计划选择。

当前 canonical 执行按 armed plan 覆盖原生 delta，墙钟节拍不读取速度档位；速度档位与 canonical 推进的完整映射属于现有独立问题，本轮没有宣称完成 2x/3x 行为。快照、重连和原生计划的保存恢复方式保持一致。

本机游戏原生 IL 已重新读取并记录程序集 SHA：`Game.Update` 读取 `Time.deltaTime`，`SimEveryTick` clamp 到 0.2f，累积 `simDt`，按原始 float32 的 1/60 子步推进，每 12 个子步执行 200 ms 工作。该证据说明原生时序，不能单独决定最佳网络 tick 批量大小。实现也参考了 [Glenn Fiedler 的时间步长说明](https://gafferongames.com/post/fix_your_timestep/)，最终行为以本项目实际代码与受控时钟回归为准。

## 双机真实游戏验收

最终组合版本在本机与 Mac Mini 通过 LAN 连接，主机和客机均成功进入 Live。使用新存档副本 `PerformanceRound220260929`；源存档 `ManualSync20260929Fixed` 的 SHA-256 在复制后及验收后均为 `59e2e11f33270e739145f7900e7a07d02ebb5663c2f7ce65cc35dcf6df642d33`，保持不变。

1. 主机暂停，两端 `canonicalPaused=true`、`timeScale=0`。两个时间点的 8 个格子数据完全一致，两端也一致；期间新增 29 个物理网格短摘要保持不变。
2. 客机退出会话并重连成功，进入 ClientLive；两端仍为暂停，8 格数据与退出前一致。实际经过主机 join-point reload 路径。
3. 客机提交 cell 89142 的挖掘指令，动作验证显示序列 6 已在两端执行，并比对 198 个对齐校验记录，全部一致；两端都出现挖掘标记。
4. 恢复运行后，两端该格均由砂岩变为非固体、挖掘标记消失。最终均为 Live，`canonicalPaused=false`。
5. 最终按 generation / tick / phase 对齐的 **241 个查询校验记录全部一致**，范围 tick 540 至 7800，比较完整的贡献者集合和执行序列。查询提供短摘要，因此另外比较日志中 **29 个完整 256 位校验记录**及贡献者值，也全部一致。
6. 结束会话后两端回到 Idle、`teardownComplete=true`，随后退出测试游戏；两端进程状态为 `running=false`。

本次启动选择的计划为 66.48587 ms。真实运行仍受到队友报告的限速、渲染帧抖动、加载停顿与游戏工作量影响，不把受控时钟数据当作实机 FPS 或速度档位表现。实时格子读取在两台机器上不处于同一 tick；运行中的流体数值可以随读取时刻变化，一致性判断使用上述对齐校验记录。

真实网络验收覆盖双 Mac 的 LAN；本轮没有 Steam 远程或 Windows/Linux 实机验收。初次调试暂停请求用了未支持的 `pause` 参数，入口拒绝后按实际 catalog 的 `paused` 重试，后续验收成功；拒绝记录保留在 `unsupported-pause-argument.json`。

## 自动检查与独立审查

- Headless：250/250 通过。
- Python：480 + 25 项通过，233 + 55 项子测试通过。
- 最终 Debug 和 Release 构建：0 errors；原有 4 条 MSB3277 程序集版本冲突警告仍存在。
- 三个新增专项 CLI 均通过：`journal-query-regression`、`authority-encoding-performance`、`host-tick-pacing-regression`。
- 独立只读审查完成；发现的跨会话 Reset 与 join-point 加载时钟余量问题已修复，并加入真实方法执行回归。

节拍测试执行真实 helper，以及从生产代码抽取的 `Begin`、`ResetSession`、`Complete`、Root join-point 方法和 Persistent 转发方法。控制时钟、authority 与加载服务由替身提供，覆盖抖动、浮点边界、5 秒停顿、间隔变化、active/stale lease、异常清理、拒绝路径和同步加载期间没有 Begin 的情况。

## 构建身份与证据

上一轮基线 DLL：`a3ce7f72c01d7275c00cd535ca02ac835112f38b56de91641cc9f8f7d3bd7871`。

日志与编码子项测量候选：`67d1d5b89e972de4d38ff36ba215e51333ccee787ae4a8d3414aff5409dba550`。

本轮最终组合、两端部署 DLL：`584521bdf014b8fc0748b933f5b5d48ce7b4c2aac4f8ebedcdd4db0bf42ecd84`。

子项基准的旧、新二进制和相同测试驱动已冻结，最终组合还包含节拍和加载边界改动。所有构建使用 `DoNotBuildAsMod=true`；部署独立执行，校验候选、本机和 Mac Mini 相同，旧开发版备份保留。

工作区原始证据：[`../../test-results/2026-09-29-performance-round2/`](../../test-results/2026-09-29-performance-round2/)，不随源码提交。

- `journal-benchmark/README.md`、`summary.json`、`manifest.json` 与 10 份原始 JSONL：相同输入、进程中位数、结果一致性及复现方法。
- `encoding-benchmark/README.md`、`before.jsonl`、`after.jsonl`：实际生产 factory/decoder 的数据、固定字节向量、引用存储成本。
- `pacing-benchmark/README.md`、`results.csv`、`reproduced-results.csv`：真实 helper 的受控时钟实验，复跑逐字节一致；目录还含 native IL、程序集指纹和最终源文件快照。
- `verification-summary.txt`、`verification/`、`build-final.log`、`release-build.log`：组合检查。
- `deploy/`：最终候选、两端部署哈希与旧版备份。
- `save-copy.json` 与游戏会话 JSON：新的验收存档副本 `PerformanceRound220260929`、源存档身份、实时状态与动作记录。
- `live-validation-summary.json`、`final-seals.json`、`host.log`、`client.log`：各阶段的对齐校验及最终完整日志比较；`*-process-final.json` 为退出后的进程状态。

修改保留在 `publish-duperelay` 工作树；本轮未提交、推送或发布 Workshop。
