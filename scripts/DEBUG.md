# 双机调试命令

在仓库根目录运行；也可从任意目录使用 `debug.sh` 的绝对路径。

```sh
scripts/debug.sh verify
scripts/debug.sh status
scripts/debug.sh capture
scripts/debug.sh capture cell_samples grid_cells
scripts/debug.sh both query bucket_layout
scripts/debug.sh host query grid_cells --args '{"band":12}'
scripts/debug.sh elements
scripts/debug.sh temperatures 7 8 9
scripts/debug.sh compare-elements /absolute/path/to/elements-capture
```

`verify` 复用已有验证流程，生产构建使用 `DoNotBuildAsMod=true`。
`verify --no-build` 仅在对应源码未变且已有成功构建时使用。
验证的完整子进程日志和摘要，以及每次采集的原始 JSON、stderr、起止时间和退出码，
分别保存在 `test-results/debug/` 下的新目录中。单个查询失败后仍采集其余项目，最后返回非零状态。
可用 `ONI_DEBUG_OUTPUT_ROOT` 指定输出根目录。

默认本机为主机、`mm` 为客机，Python 使用 conda base。
目标反过来时：

```sh
ONI_CONTROL_HOST=mm ONI_CONTROL_CLIENT=local scripts/debug.sh capture
```

`host`、`client`、`both` 后面的参数原样交给 `oni_control.py`，包括 JSON 参数；
`both` 支持的操作仍由该工具限定。`ONI_DEBUG_TIMEOUT` 调整每条控制命令的超时秒数。

采集是顺序读取。物理状态比较必须在响应中按相同的
`canonicalGeneration / tick / phase` 配对；不能把两份当前状态直接当作同一 tick。
`grid_cells` 中保留的封存记录也按上述键配对；不带封存键的即时字段仅用于定位。
哈希相等和采集成功均不代表元素、质量、温度一致。
大响应被既有 1 MiB 限制拒绝时，错误会保存在 stderr/JSON 中，不会截断后假报成功。

`grid_cells` 每个 band 的 `components` 分别记录 `massBitsDigest`、
`temperatureBitsDigest`、`diseaseIdxDigest`、`diseaseCountDigest`、`worldIdxDigest`。
这些摘要均包含绝对格子编号；质量和温度使用原始float32位模式，因此相同总和或正负零不能掩盖逐格变化。
它们覆盖全部32个保留封存点；旁路响应预算为960 KiB，仍低于1 MiB硬限。

`elements` 采集全部 16 个 band 的封存元素数组，也可以传一个或多个 band 编号。
每 band 最早保留四个 join 后封存点。`compare-elements` 验证封存键、join anchor、
尺寸、元素表与编码长度，报告具体不同格子、元素名称和数量；缺失有效位或截断不会报作完整覆盖。

`temperatures` 读取同一封存遍历中的float32温度位模式，默认全部band，也可指定编号。
用 `scripts/oni_compare_temperature.py HOST_JSON CLIENT_JSON --output COMPARISON_JSON`
验证相同封存键、join anchor、尺寸和有效位，并输出格子坐标、两端位模式和温差。

启用 `diagnostics.watch_cells` 后，最早四个 `grid_cells` 封存点中的 `thermalObjects`
记录附近已注册换热对象及相关物理量。`receiveOrdinal` 是注册回调接收顺序，
不能直接当作删除后的原生密集数组顺序。`readbackTemperatureK` 是seal时游戏可见缓冲区值，
可能已经包含managed callback的覆盖，不代表native刚返回瞬间的冻结值。
`dropped`、`errors`非零时不可把缺失对象当作不存在。

## 重复部署和开局

以下两个入口会停止或重启测试游戏，仅在已授权实机调试时运行。部署前先完成验证。
输出目录必须不存在，避免覆盖前一轮证据。

```sh
scripts/debug.sh verify
scripts/rig-deploy.sh ../test-results/debug/new-candidate-deploy
ONI_RIG_ADDRESS=192.0.2.10 scripts/rig-cycle.sh ../test-results/debug/new-candidate-run
scripts/debug.sh elements
scripts/debug.sh capture
```

`rig-deploy.sh` 面向本机 host 与 SSH client：先停止两端游戏，备份现有 DLL/PDB，
部署编译产物，再核对候选、本机和远端的 SHA256。本机备份在输出目录，远端备份路径
记录在 `client-backup.txt`。它只部署已有 Debug 产物，不代替验证。

`rig-cycle.sh` 重启两端、启用格子诊断、从 `ONI Together Session/ONI Together Session`
测试存档建 LAN 会话，再让客机加入。`ONI_RIG_ADDRESS` 必须指定主机可达地址，
可用 `ONI_RIG_ARTIFACT`、`ONI_RIG_PORT` 覆盖存档和端口。每一步完整输出都写入该轮目录。

`ONI_RIG_WATCH_ARGS` 可覆盖重启时的格子监测参数，例如
`ONI_RIG_WATCH_ARGS='{"cells":[125404,125405,126040,126041]}'`。

`bucket_snapshots` 的 `ordinals` 以状态声明路径区分同名bucket，并保留每个bucket内部条目顺序。
`dispatchOrder` 单独记录seal时各frame内非空bucket的列表顺序；它是列表快照，
不是执行回调日志。完整dispatch行仅保留首个join后封存点，后续保留摘要。
