# 不同步测试与取证

测试的输出应同时回答：哪些状态不同、最早观察到差异的位置、关联的游戏输入和代码来源，以及哪些证据没有采到。正式状态哈希失配仍会停止客机；不在已经分叉的世界上继续运行并将后续连锁变化误当成独立根因。

这套完整取证仅在 Debug 构建中存在。它不修改随机数、游戏时钟、物理输入或失配策略。采集和压缩会增加开销，报告保留 capture/spill/export 耗时，不能把带探针运行的速度当成发布版性能。

## 双机取证

已有双机测试流程现在在加入前自动开启全图取证，随后运行观察并自动冻结、收集和生成报告：

```bash
ONI_CONTROL_CLIENT=oni-client ONI_RIG_ADDRESS=192.0.2.10 ONI_RIG_ARTIFACT='<测试存档ID>' \
  ONI_RIG_DURATION=120 scripts/rig-cycle.sh ./test-results/capture
```

结果目录必须不存在，以免覆盖旧测试。这个入口使用原有 LAN 测试流程；加载失败也会尝试收集已经取得的证据。`ONI_RIG_WATCH_ARGS` 仅用于额外的旧式指定格子观察，完整全图取证不依赖它。

若手动控制 Steam 加入，先在两端主菜单打开记录器，然后执行原有 host/join 命令，再接上测试：

```bash
python3 scripts/oni_desync_capture.py arm \
  --host local --client oni-client --run-id investigation-001

# 在原有控制工具中完成 host/join，然后保留已有取证历史：
python3 scripts/oni_live_soak.py \
  --host local --client oni-client --diagnostic-run-id investigation-001 \
  --duration-seconds 120 --output-dir ./test-results/capture
```

若在进入观察脚本之前已经失败，直接收集：

```bash
python3 scripts/oni_desync_capture.py collect \
  --host local --client oni-client --run-id investigation-001 \
  --output-dir ./test-results/failed-join
```

`oni_live_soak.py` 默认完整取证。不给 `--diagnostic-run-id` 时，它从当前时刻新建取证任务；这不会覆盖加入过程，因此优先在加入前 arm。`--diagnostics off` 只用于明确选择原有轻量 seal 观察，不能产生相同粒度的诊断结论。

## 采集内容

| 层面 | 内容 |
|---|---|
| 版本和对应关系 | 两端 runId，Mod、游戏和 firstpass 程序集 SHA256；generation、tick、采集阶段、命令序号 |
| 物理网格 | 每 tick 的游戏仿真入口前、出口后，全图元素、质量、温度、疾病种类/数量；保存 float 原始位 |
| 托管物理输入 | 42 个 SimMessages 方法名的实际可观察重载；方法、格子、参数原始位、调用来源和顺序 |
| 消息超限信息 | 保留明细外仍累计方法/格子计数及完整可比输入投影序列摘要；超限明确标注 |
| 随机与时钟 | 每个被记录 tick 的 Unity 随机窗口状态、计数、仿真参数和解释用本机时钟 |
| 更新顺序 | 有界记录更新桶的实际调用顺序、桶内实体次序、身份缺失和截断情况 |
| 复制人状态 | 稳定实体ID、位置、呼吸状态、CO2累积、呼吸计时器原始字段和 Navigator 字段 |
| 采集自身状态 | 安装/读取/写盘错误、丢弃数量、内存/磁盘预算、采集/压缩/导出时间 |

PreExecution 是 **BeginSimEveryTick/sink.Begin 之后、Game.SimEveryTick 本体之前**，命令可能已执行；PostExecution 是本体和组件清理/随机窗口关闭之后、sink.Complete 之前。它们是本取证器的采集阶段，不与正式协议同名 seal 混用。

内存默认最多 128 帧 / 256 MiB。正常淘汰的帧会先落盘，因此不因为内存环滚动就丢失早期证据。存储使用原始位 XOR 增量再 gzip，每 32 帧保存完整关键帧；generation 或尺寸改变也强制完整帧。这只改变存储，解码后仍逐位恢复原始数组。

默认持久化上限为 512 MiB 压缩网格、32 MiB 元数据和 8192 帧。达到预算时淘汰最旧完整关键帧组，保持最新窗口可解码，不保留失去基底的 delta。`evicted` 明确记录正常窗口淘汰；`dropped/errors` 记录真正的采样或写入失败。报告区分全部运行范围、保留范围、双方共同范围，不将加入前主机独自推进的帧误作客机缺帧，也不宣称窗口外没有错误。`action.diagnostics.desync_capture` 支持用 `maxFrames`、`maxBytes` 调整内存上限。每次 arm 新 runId 都创建唯一目录；重复 arm 同一正在运行的 runId 是幂等操作，不清空历史。

失配报告生成或仿真中止会立即冻结本端；观察脚本的 finally 先冻结客机，再冻结主机，让主机继续保留到客机最后执行或失败的 tick。冻结的是记录器，正式仿真停止仍由既有失配策略负责。正常退出游戏前也会导出；控制接口随后消失时，脚本可按 arm 时确认的精确目录恢复文件。原生崩溃或断电未执行退出回调时，未导出的内存尾部仍可能丢失，不能把该类失败声称为已覆盖。

会话失效不会阻止脚本读取已经保存的 seal 和文件。若加入后尚未启动观察脚本就已失配，脚本直接收集该次已冻结证据，不要求重新开启记录。远端使用一次有界 SSH/tar 获取清单内文件，不把大网格塞进 1 MiB 控制响应；传输预算与查询预算分开，默认 120 秒，可通过 `--diagnostic-transfer-timeout-seconds` 调整。旧报告和成功抓到的部分文件不被覆盖或删除，超时原因不会被大量文件缺失记录淹没。

## 读取结果

结果通常位于 `diagnostics/comparison/`：

- `report.md`：中文可读报告，区分首次状态差异和首次物理网格差异，展示不同的字段、格子、对象、消息参数及候选调用来源。
- `report.json`：结构化统计、首次坐标、最后相等点、空间范围、字段计数和完整性问题。
- `differences.jsonl.gz`：所有已比较帧的完整格子字段差异、状态/输入差异和空间分布；主报告只展示有界样例。
- `collection.json`：各端冻结/传输是否成功及部分证据缺失。
- 两端 `manifest.json` 和 `.bin.gz`：可重复离线比较的原始输入。

离线重跑：

```bash
python3 scripts/oni_desync_report.py \
  --host-dir ./test-results/host --client-dir ./test-results/client \
  --output-dir ./test-results/comparison
```

报告严格按 generation/tick/phase/ordinal 配对，不对齐不同瞬间的实时格子。版本、阶段边界或网格尺寸不匹配，重复坐标、缺帧、回退、空交集、坏文件、截断和未声明的覆盖范围都会标记证据不完整。

`observed_divergence` 表示观察到了差异；`incomplete` 表示证据不足；`no_divergence_observed` 只表示采集范围内没有观察到差异，不是完整联机验收。`complete` 独立记录声明的采集范围是否完整，不能解释为整个游戏状态已覆盖。原生 handle、指针、绝对 Unity 时间和 Timer.startTime 不作为跨端相等条件。相同格子附近的托管消息只列为候选来源，不冒充已证明的原生写入者。

当前尚未记录 SimDLL 内部逐消息消费/完成帧身份、全部原生内部数组或所有游戏组件状态；当前任务/复杂对象图也不做无界反射。这些限制明确保留。多个字段同时不同会全部统计，而不会在第一条不匹配时停止离线分析。

物理网格的最后相等点与较早的其他状态差异分开记录。首个物理差异还关联前 16 个采样点的同格消息，帮助检查有延迟的物理输入；这些关联仍不是写入原因证明。读取失败或截断造成的诊断列表差异会归入证据缺口，不当成游戏状态分歧。

## 手动检查

在仓库根目录使用 `scripts/debug.sh status` 查看双方会话，使用 `scripts/debug.sh capture` 采集状态及错误。设置 `ONI_CONTROL_HOST` 和 `ONI_CONTROL_CLIENT` 以选择本机或 SSH 目标。采集默认写入 `test-results/debug/`，可通过 `ONI_DEBUG_OUTPUT_ROOT` 更改目录。

`scripts/debug.sh elements` 和 `scripts/debug.sh temperatures` 按网格 band 读取封存的元素或温度，均可接收 band 编号。使用 `scripts/debug.sh compare-elements` 或 `scripts/oni_compare_temperature.py` 比较双方导出。比较要求相同 generation、tick、phase、join anchor 和网格尺寸。

`ONI_CONTROL_CLIENT=oni-client scripts/rig-deploy.sh ./test-results/new-deploy` 会退出本机和 SSH 客机的游戏，备份并部署已有 Debug 构建。运行前先通过 `scripts/verify.sh`。双机部署和取证使用独立测试存档与新的输出目录。

## 自动化验证

回归测试要主动制造可辨别的错误：多个格子和多个字段同时变化、随机或实体顺序先变而网格后变、signed zero/NaN位差、命令序号回退、异期/异阶段、缺帧、消息溢出、坏压缩文件、抓取一半失败等。验证报告列出所有差异并准确表示未知与缺失，不能只验证“能生成一个JSON”。

运行项目完整检查 `scripts/verify.sh`，它会执行 C# 取证缓冲/消息行为回归、实际游戏消息ABI检查和 Python 的收集/比较/传输错误场景。所有构建均使用 `DoNotBuildAsMod=true`，避免验证过程顺便改动测试游戏。
